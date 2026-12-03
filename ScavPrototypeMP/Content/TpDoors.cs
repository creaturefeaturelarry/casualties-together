using HarmonyLib;
using LiteNetLib;
using LiteNetLib.Utils;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Together;

// named surgery doors. two with the same name teleport into each other.
// after a jump you stay put until you walk out of that door and back in.
static class TpDoors {
    const float Radius = 1.15f;
    const string FileName = "tpdoors.json";
    const string Msg = "together.tpdoor";
    const string AskMsg = "together.tpdoor.ask";
    const string Prefab = "surgerydoor";

    sealed class SavedDoor {
        public string name;
        public float x, y, rz;
    }

    sealed class TpDoor : MonoBehaviour {
        public string Name;
        public bool authority;
    }

    static readonly Dictionary<string, List<TpDoor>> doors = new Dictionary<string, List<TpDoor>>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<Body, TpDoor> held = new Dictionary<Body, TpDoor>();
    static readonly List<SavedDoor> pending = new List<SavedDoor>();
    static bool registered;
    static bool pendingReady;
    static int spawnedWorld;

    internal static void Register() {
        if (registered)
            return;
        registered = true;
        Multiplayer.RegisterCustomClientReceiver(Msg, OnClient);
        Multiplayer.RegisterCustomServerReceiver(AskMsg, OnAsk);
        WorldMP.OnWorldgenFinish += OnWorldReady;

        Con.RegisterCommand(new Command("tpdoor", "MP dev - spawn a named surgery door. Two with the same name teleport.", (string[] args) => {
            Con.ConFailIfCheatsDisabled();
            Con.ConFailIfNetworkIsRunningAndIsClient();
            Con.con.CheckForWorld();
            Con.con.CheckArgumentCount(args, 1);
            string name = args[1];
            if (!ValidName(name)) {
                Say("Door name must be 1-24 letters, numbers, _ or -.");
                return;
            }
            if (Count(name) >= 2) {
                Say("There are already two doors named " + name + ".");
                return;
            }
            Vector2 pos = SpawnPos();
            TpDoor door = Spawn(name, pos, 0f, true);
            if (door == null) {
                Say("Could not spawn surgerydoor.");
                return;
            }
            BroadcastAdd(door);
            int n = Count(name);
            Say("Spawned door " + name + " (" + n + "/2) at " + Fmt(pos) + ".");
            if (n == 2)
                Say("Walking into either " + name + " door teleports to the other.");
        }, null, ("name", "identifier, shared by a pair")));

        Con.RegisterCommand(new Command("tpdoorlist", "MP dev - list teleport doors", (string[] args) => {
            Con.ConFailIfNetworkIsRunningAndIsClient();
            Prune();
            if (doors.Count == 0) {
                Say("No teleport doors.");
                return;
            }
            foreach (KeyValuePair<string, List<TpDoor>> pair in doors) {
                List<TpDoor> list = pair.Value;
                for (int i = 0; i < list.Count; i++) {
                    TpDoor door = list[i];
                    if (door == null)
                        continue;
                    Say(door.Name + " (" + (i + 1) + ") at " + Fmt(door.transform.position));
                }
            }
        }, null));

        Con.RegisterCommand(new Command("tpdoordelete", "MP dev - delete the door or pair with this name", (string[] args) => {
            Con.ConFailIfCheatsDisabled();
            Con.ConFailIfNetworkIsRunningAndIsClient();
            Con.con.CheckArgumentCount(args, 1);
            string name = args[1];
            int n = Delete(name);
            if (n == 0) {
                Say("No teleport door named " + name + ".");
                return;
            }
            BroadcastDel(name);
            Say("Deleted " + n + " door" + (n == 1 ? "" : "s") + " named " + name + ".");
        }, null, ("name", "identifier to delete")));
    }

    internal static void Write(string folder) {
        Prune();
        var saved = new List<SavedDoor>();
        foreach (List<TpDoor> list in doors.Values) {
            for (int i = 0; i < list.Count; i++) {
                TpDoor door = list[i];
                if (door == null || !door.authority)
                    continue;
                Vector3 p = door.transform.position;
                saved.Add(new SavedDoor {
                    name = door.Name,
                    x = p.x,
                    y = p.y,
                    rz = door.transform.eulerAngles.z,
                });
            }
        }
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, FileName), JsonConvert.SerializeObject(saved));
    }

    internal static void Read(string folder) {
        pending.Clear();
        pendingReady = true;
        string path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
            return;
        List<SavedDoor> saved = JsonConvert.DeserializeObject<List<SavedDoor>>(File.ReadAllText(path));
        if (saved == null)
            return;
        for (int i = 0; i < saved.Count; i++) {
            SavedDoor door = saved[i];
            if (door != null && ValidName(door.name))
                pending.Add(door);
        }
    }

    static void OnWorldReady() {
        WorldGeneration world = WorldGeneration.world;
        int id = world != null ? world.GetInstanceID() : 0;
        if (id != 0 && id != spawnedWorld) {
            spawnedWorld = id;
            if (!pendingReady)
                pending.Clear();
            pendingReady = false;
            DropDead();
            for (int i = 0; i < pending.Count; i++) {
                SavedDoor door = pending[i];
                Spawn(door.name, new Vector2(door.x, door.y), door.rz, true);
            }
            pending.Clear();
            if (Net.IsRunning && Net.IsServer)
                BroadcastAll();
        }
        if (Net.IsRunning && Net.IsClient)
            Ask();
    }

    internal static void Tick() {
        if (Net.IsRunning && !Net.IsServer)
            return;
        if (doors.Count == 0)
            return;
        Prune();
        foreach (ScavPlayer plr in ScavPlayer.AllPlayers) {
            if (plr == null || plr.body == null || !plr.body.alive)
                continue;
            Body body = plr.body;
            Vector2 at = body.transform.position;
            if (held.TryGetValue(body, out TpDoor stay)) {
                if (stay == null || Vector2.Distance(at, stay.transform.position) > Radius)
                    held.Remove(body);
                else
                    continue;
            }
            TpDoor door = Closest(at);
            if (door == null)
                continue;
            TpDoor other = Mate(door);
            if (other == null)
                continue;
            Vector2 dest = other.transform.position;
            plr.Server_TeleportCharacter(dest);
            if (body.rb != null) {
                body.rb.velocity = Vector2.zero;
                body.rb.angularVelocity = 0f;
            }
            held[body] = other;
        }
    }

    static TpDoor Spawn(string name, Vector2 pos, float rot, bool authority) {
        if (!authority && Net.IsRunning && Net.IsServer)
            return null;
        GameObject go;
        try {
            go = Utils.Create(Prefab, pos, rot);
        } catch (Exception e) {
            Plugin.log.LogError("tpdoor spawn: " + e);
            return null;
        }
        if (go == null)
            return null;
        go.name = "tpdoor_" + name;
        Collider2D col = go.GetComponent<Collider2D>();
        if (col != null)
            col.enabled = false;
        TpDoor door = go.AddComponent<TpDoor>();
        door.Name = name;
        door.authority = authority;
        if (!doors.TryGetValue(name, out List<TpDoor> list)) {
            list = new List<TpDoor>();
            doors[name] = list;
        }
        list.Add(door);
        return door;
    }

    static int Delete(string name) {
        if (!doors.TryGetValue(name, out List<TpDoor> list))
            return 0;
        int n = 0;
        for (int i = 0; i < list.Count; i++) {
            TpDoor door = list[i];
            if (door == null)
                continue;
            Release(door);
            UnityEngine.Object.Destroy(door.gameObject);
            n++;
        }
        doors.Remove(name);
        return n;
    }

    static void Release(TpDoor door) {
        List<Body> drop = null;
        foreach (KeyValuePair<Body, TpDoor> pair in held) {
            if (pair.Value == door) {
                if (drop == null)
                    drop = new List<Body>();
                drop.Add(pair.Key);
            }
        }
        if (drop == null)
            return;
        for (int i = 0; i < drop.Count; i++)
            held.Remove(drop[i]);
    }

    static TpDoor Mate(TpDoor door) {
        if (door == null || !doors.TryGetValue(door.Name, out List<TpDoor> list) || list.Count != 2)
            return null;
        return list[0] == door ? list[1] : list[0];
    }

    static TpDoor Closest(Vector2 at) {
        TpDoor best = null;
        float bestD = Radius;
        foreach (List<TpDoor> list in doors.Values) {
            for (int i = 0; i < list.Count; i++) {
                TpDoor door = list[i];
                if (door == null || !door.authority)
                    continue;
                float d = Vector2.Distance(at, door.transform.position);
                if (d <= bestD) {
                    bestD = d;
                    best = door;
                }
            }
        }
        return best;
    }

    static int Count(string name) {
        Prune();
        if (!doors.TryGetValue(name, out List<TpDoor> list))
            return 0;
        return list.Count;
    }

    static void Prune() {
        List<string> empty = null;
        foreach (KeyValuePair<string, List<TpDoor>> pair in doors) {
            pair.Value.RemoveAll(door => door == null);
            if (pair.Value.Count == 0) {
                if (empty == null)
                    empty = new List<string>();
                empty.Add(pair.Key);
            }
        }
        if (empty == null)
            return;
        for (int i = 0; i < empty.Count; i++)
            doors.Remove(empty[i]);
    }

    static void DropDead() {
        Prune();
        held.Clear();
    }

    static Vector2 SpawnPos() {
        ScavPlayer plr = Con.GetCommandCallerPlayer();
        if (plr != null && plr.body != null)
            return plr.body.transform.position;
        return Con.GetCommandCallerCursorPos();
    }

    static bool ValidName(string name) {
        if (string.IsNullOrEmpty(name) || name.Length > 24)
            return false;
        for (int i = 0; i < name.Length; i++) {
            char c = name[i];
            bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
            bool digit = c >= '0' && c <= '9';
            if (!letter && !digit && c != '_' && c != '-')
                return false;
        }
        return true;
    }

    static string Fmt(Vector2 pos) {
        return pos.x.ToString("0.0", CultureInfo.InvariantCulture) + ", " + pos.y.ToString("0.0", CultureInfo.InvariantCulture);
    }

    static void Say(string text) {
        if (ConsoleScript.instance != null)
            ConsoleScript.instance.LogToConsole(text);
        else
            Plugin.log.LogInfo(text);
    }

    static void Ask() {
        NetDataWriter writer = Multiplayer.CreateNamedWriter(AskMsg);
        Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
    }

    static void OnAsk(ScavPlayer plr, NetDataReader reader) {
        if (plr == null || !Net.IsServer)
            return;
        Net.Server_SendTo(DeliveryMethod.ReliableOrdered, Snapshot(), plr);
    }

    static void BroadcastAdd(TpDoor door) {
        if (!Net.IsRunning || !Net.IsServer || door == null)
            return;
        NetDataWriter writer = Multiplayer.CreateNamedWriter(Msg);
        writer.Put("add");
        PutDoor(writer, door);
        Net.Server_SendToClients(DeliveryMethod.ReliableOrdered, writer, ServerMain.AllClientIdsExceptHost);
    }

    static void BroadcastDel(string name) {
        if (!Net.IsRunning || !Net.IsServer)
            return;
        NetDataWriter writer = Multiplayer.CreateNamedWriter(Msg);
        writer.Put("del");
        writer.Put(name ?? "");
        Net.Server_SendToClients(DeliveryMethod.ReliableOrdered, writer, ServerMain.AllClientIdsExceptHost);
    }

    static void BroadcastAll() {
        if (!Net.IsRunning || !Net.IsServer)
            return;
        Net.Server_SendToClients(DeliveryMethod.ReliableOrdered, Snapshot(), ServerMain.AllClientIdsExceptHost);
    }

    static NetDataWriter Snapshot() {
        Prune();
        NetDataWriter writer = Multiplayer.CreateNamedWriter(Msg);
        writer.Put("all");
        int n = 0;
        foreach (List<TpDoor> list in doors.Values)
            n += list.Count;
        writer.Put(n);
        foreach (List<TpDoor> list in doors.Values) {
            for (int i = 0; i < list.Count; i++) {
                if (list[i] != null)
                    PutDoor(writer, list[i]);
            }
        }
        return writer;
    }

    static void PutDoor(NetDataWriter writer, TpDoor door) {
        Vector3 p = door.transform.position;
        writer.Put(door.Name ?? "");
        writer.Put(p.x);
        writer.Put(p.y);
        writer.Put(door.transform.eulerAngles.z);
    }

    static void OnClient(NetDataReader reader) {
        if (Net.IsServer)
            return;
        string kind = reader.GetString();
        if (kind == "del") {
            Delete(reader.GetString());
            return;
        }
        if (kind == "all")
            ClearVisuals();
        int n = kind == "all" ? reader.GetInt() : 1;
        for (int i = 0; i < n; i++) {
            string name = reader.GetString();
            float x = reader.GetFloat();
            float y = reader.GetFloat();
            float rz = reader.GetFloat();
            if (ValidName(name))
                Spawn(name, new Vector2(x, y), rz, false);
        }
    }

    static void ClearVisuals() {
        List<string> names = new List<string>(doors.Keys);
        for (int i = 0; i < names.Count; i++)
            Delete(names[i]);
    }
}

[HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.Update))]
static class WorldGeneration_Update_TpDoors {
    static void Postfix() => TpDoors.Tick();
}
