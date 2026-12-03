using System;
using System.IO;
using System.Reflection;
using LiteNetLib;
using LiteNetLib.Utils;

namespace Together;

// Read-only view of a player's consent settings. Remote settings are asked for when the window opens.
public static class PlayerProfile {
    const string Msg = "together.profile";
    const string Layout = "PlayerProfile.cclui.json";

    static bool _registered;
    static object _screen;

    internal static void Register() {
        if (_registered)
            return;
        _registered = true;
        Multiplayer.RegisterCustomClientReceiver(Msg, OnClient);
        Multiplayer.RegisterCustomServerReceiver(Msg, OnServer);
    }

    public static void Open(ScavPlayer player) {
        if (player == null)
            return;
        Register();
        Close();
        Type ui = CoreUiType();
        if (ui == null) {
            Plugin.log.LogError("CUCoreUI is not loaded. Player profile needs CUCoreLib.");
            return;
        }
        string json = LoadLayout(Layout);
        if (json == null)
            return;
        MethodInfo open = ui.GetMethod("Open", new[] { typeof(string), typeof(object) });
        if (open == null)
            return;
        _screen = open.Invoke(null, new object[] { json, null });
        SetText("title", player.playerName ?? "");
        if (player.IsLocal || !Net.IsRunning) {
            SetText("waiting", "");
            ProfileConsent.FillView(ProfileConsent.SnapshotJson(), SetText);
            return;
        }
        SetText("waiting", Lang.Get("plrint_profile_waiting"));
        Ask(player);
    }

    static void Ask(ScavPlayer target) {
        if (Net.IsServer) {
            Request(ScavPlayer.LocalPlayer, target.playerId);
            return;
        }
        NetDataWriter writer = Multiplayer.CreateNamedWriter(Msg);
        writer.Put("ask");
        writer.Put(target.playerId.id);
        Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
    }

    static void Request(ScavPlayer asker, ushort targetId) {
        ScavPlayer target = ById(targetId);
        if (target == null)
            return;
        if (target.IsLocal) {
            Deliver(asker, ProfileConsent.SnapshotJson());
            return;
        }
        NetDataWriter writer = Multiplayer.CreateNamedWriter(Msg);
        writer.Put("ask");
        writer.Put(asker != null ? asker.playerId.id : (ushort)0);
        Net.Server_SendTo(DeliveryMethod.ReliableOrdered, writer, target);
    }

    static void Deliver(ScavPlayer asker, string json) {
        if (asker == null || asker.IsLocal) {
            Show(json);
            return;
        }
        NetDataWriter writer = Multiplayer.CreateNamedWriter(Msg);
        writer.Put("show");
        writer.Put(json ?? "");
        Net.Server_SendTo(DeliveryMethod.ReliableOrdered, writer, asker);
    }

    static void Show(string json) {
        if (_screen == null)
            return;
        SetText("waiting", "");
        ProfileConsent.FillView(json, SetText);
    }

    static void OnServer(ScavPlayer sender, NetDataReader reader) {
        string kind = reader.GetString();
        if (kind == "ask") {
            Request(sender, reader.GetUShort());
            return;
        }
        if (kind != "share")
            return;
        ushort askerId = reader.GetUShort();
        string json = reader.GetString();
        Deliver(ById(askerId), json);
    }

    static void OnClient(NetDataReader reader) {
        string kind = reader.GetString();
        if (kind == "ask") {
            ushort askerId = reader.GetUShort();
            NetDataWriter writer = Multiplayer.CreateNamedWriter(Msg);
            writer.Put("share");
            writer.Put(askerId);
            writer.Put(ProfileConsent.SnapshotJson());
            Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
            return;
        }
        if (kind == "show")
            Show(reader.GetString());
    }

    static ScavPlayer ById(ushort id) {
        foreach (ScavPlayer player in ScavPlayer.AllPlayers) {
            if (player != null && player.playerId.id == id)
                return player;
        }
        return null;
    }

    static void Close() {
        if (_screen == null)
            return;
        object screen = _screen;
        _screen = null;
        screen.GetType().GetMethod("Close")?.Invoke(screen, null);
    }

    static void SetText(string id, string text) {
        if (_screen == null)
            return;
        _screen.GetType().GetMethod("SetText")?.Invoke(_screen, new object[] { id, text ?? "" });
    }

    static Type CoreUiType() {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) {
            if (assembly.GetName().Name == "CUCoreLib")
                return assembly.GetType("CUCoreLib.Helpers.CUCoreUI");
        }
        return null;
    }

    static string LoadLayout(string name) {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) {
            if (stream == null) {
                Plugin.log.LogError("Embedded " + name + " was not found.");
                return null;
            }
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }
    }
}
