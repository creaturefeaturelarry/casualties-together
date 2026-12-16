using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteNetLib;
using LiteNetLib.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Together;

// host copies of a body. live players already keep their body across a descent.
// this file is the copy that survives a process restart, and a disconnect whose suitcase was lost.
public static class PlayerCheckpoint {
    const float Interval = 30f;

    static float _wait;
    static int _cursor;
    static bool _writing;
    // mp species lock. separate from the bep config gg uses for a solo run.
    static readonly Dictionary<string, string> _species = new Dictionary<string, string>();
    static readonly Dictionary<string, int> _speciesSlot = new Dictionary<string, int>();
    static readonly Dictionary<string, bool> _chip = new Dictionary<string, bool>();
    // recipe.INT = 0 is the blueprint grant. the table is global and a rejoin builds a fresh one.
    static readonly HashSet<int> _blueprints = new HashSet<int>();

    public static void Tick() {
        if (_writing || !Net.IsServer || !Util.IsWorldGenerated())
            return;
        var world = WorldGeneration.world;
        if (world == null || world.generatingWorld)
            return;

        _wait += Time.unscaledDeltaTime;
        if (_wait < Interval)
            return;
        _wait = 0f;

        var players = new List<ScavPlayer>(ScavPlayer.BodyToPlayerDict.Values);
        if (SavesystemPatch.InDebugMap && !SavesystemPatch.PreserveSave)
            SavesystemPatch.WriteDebugWorld();
        if (players.Count == 0)
            return;
        if (SavesystemPatch.UsesSlotLayout && !SavesystemPatch.SlotArmed)
            return;
        if (_cursor >= players.Count)
            _cursor = 0;

        for (int n = 0; n < players.Count; n++) {
            int i = (_cursor + n) % players.Count;
            var plr = players[i];
            if (plr == null || plr.body == null)
                continue;
            _cursor = i + 1;
            WriteOne(plr, false);
            if (!File.Exists(SavesystemPatch.HeaderPath(SavesystemPatch.SessionSaveFolder)))
                WriteRules(true);
            return;
        }
    }

    public static bool HasPlayerFile(ScavPlayer plr) {
        if (plr == null)
            return false;
        string path = SavesystemPatch.ResolvePlayerFile(plr);
        return !string.IsNullOrEmpty(path) && File.Exists(path);
    }

    // called before RegenerateWorld, while biomeDepth is still the layer they just finished.
    public static void WriteLayerTransition() {
        if (!Net.IsServer)
            return;
        if (SavesystemPatch.UsesSlotLayout && !SavesystemPatch.SlotArmed)
            return;
        foreach (var plr in ScavPlayer.BodyToPlayerDict.Values) {
            if (plr == null || plr.body == null)
                continue;
            WriteOne(plr, true);
        }
        WriteRules(false);
    }

    public static void WriteOne(ScavPlayer plr, bool nextLayer) {
        if (SavesystemPatch.PreserveSave)
            return;
        if (_writing || plr == null || plr.body == null)
            return;
        if (!Net.IsServer)
            return;

        _writing = true;
        var previousPath = SavesystemPatch.savedatapathreplacement;
        var dest = SavesystemPatch.PlayerSavePath(plr);
        try {
            // read before WriteForced replaces the file
            TryReadSpecies(plr.GetPersistentId(), out string keepSpecies, out int keepSlot);
            SavesystemPatch.WriteBodyFile(dest, plr.body);
            if (!nextLayer && WorldGeneration.world != null)
                StoreCurrentBiome(dest, WorldGeneration.world.biomeDepth);
            if (!string.IsNullOrEmpty(keepSpecies))
                StampSpecies(dest, keepSpecies, keepSlot);
        } catch (Exception e) {
            log.error($"PlayerCheckpoint.WriteOne {plr}\n{e}");
        } finally {
            // biome and species rewrites replace the file. the chip is written after those, even if one of them threw.
            RememberChip(plr.GetPersistentId(), plr.unchipped);
            if (plr.IsLocal && !SavesystemPatch.UsesSlotLayout)
                CopyHostFlag(Path.GetDirectoryName(dest));
            else if (plr.IsLocal)
                WorldSpawn.Stamp();
            SavesystemPatch.savedatapathreplacement = previousPath;
            _writing = false;
        }
    }

    public static bool TryLoadBodyOnly(ScavPlayer plr) {
        if (SavesystemPatch.PreserveSave)
            return false;
        if (!Net.IsServer || plr == null || plr.body == null)
            return false;
        if (plr.ServerPlayerState != null && plr.ServerPlayerState.loaded_save)
            return false;
        var file = SavesystemPatch.ResolvePlayerFile(plr);
        if (string.IsNullOrEmpty(file) || !File.Exists(file))
            return false;
        if (PlayerCamera.main == null)
            return false;

        var snap = WorldRunSnapshot.Capture();
        var pos = plr.body.transform.position;
        var previousPath = SavesystemPatch.savedatapathreplacement;
        var camera = PlayerCamera.main;
        var previousBody = camera.body;
        var dir = Path.GetDirectoryName(file);
        BeginGearCapture();
        try {
            SavesystemPatch.savedatapathreplacement = dir;
            SaveSystem.loadedRun = true;
            SaveSystem.runToLoad = file;
            SavesystemPatch.LastLoadedFile = file;
            SaveSystem_HasSave_MultiplayerPatch.force = true;
            camera.body = plr.body;
            SavesystemPatch.PinFolder(dir);
            try {
                SaveSystem_LoadGame_MultiplayerPatch.LoadForced();
            } finally {
                SavesystemPatch.UnpinFolder();
                SaveSystem.runToLoad = "";
                SavesystemPatch.LastLoadedFile = null;
            }

            // stock leaves a second item for the same slot loose at this spot. the spawn move does not bring those along.
            EndGearCapture(plr);
            RegisterBody(plr.body);

            plr.body.transform.position = pos;
            MapPoses.TryApply(plr.body);
            if (TryRecallChip(plr.GetPersistentId(), out bool chip)) {
                WorldMP.RunUnchippedLock.ApplyingSynced = true;
                try {
                    plr.SetUnchipped(chip);
                } finally {
                    WorldMP.RunUnchippedLock.ApplyingSynced = false;
                }
            }
            if (plr.ServerPlayerState != null) {
                plr.ServerPlayerState.loaded_save = true;
                plr.ServerPlayerState.did_give_spawn_location_from_a_save = false;
            }
            return true;
        } catch (Exception e) {
            log.error($"PlayerCheckpoint.TryLoadBodyOnly {plr}\n{e}");
            return false;
        } finally {
            EndGearCapture(plr);
            // Restore used to paste pre-load recipe INT/hasMadeBefore over the save (merc scarf INT=18).
            snap.Restore(restoreRecipes: false);
            HarvestZeroIntRecipes();
            ApplyBlueprints();
            if (WorldGeneration.world != null && WorldGeneration.world.isMercRun)
                ApplyMercScarfRecipe();
            ApplyLocalCraftMarkers();
            SaveSystem_HasSave_MultiplayerPatch.force = false;
            SavesystemPatch.savedatapathreplacement = previousPath;
            camera.body = previousBody;
        }
    }

    public static void RegisterBody(Body body) {
        if (!Net.IsServer || body == null)
            return;
        foreach (var item in body.GetAllItemsThorough()) {
            if (item != null && NetObjectRegistry.ObjectShouldBeSynced(item.gameObject))
                NetObjectRegistry.Server_EnsureItemIsNetworkRegistered(item.gameObject);
        }
        RetieBagContents(body);
    }

    // children keep the version from before the bag's sync was recreated.
    // a rejoiner then treats the bag as the wrong generation and never builds them.
    static void RetieBagContents(Body body) {
        int bags = 0;
        int tied = 0;
        foreach (Item item in body.GetAllItemsThorough()) {
            if (item == null)
                continue;
            Transform parent = item.transform.parent;
            if (parent == null || !parent.TryGetComponent(out Container _))
                continue;
            if (!NetObjectRegistry.TryGetSyncInfo(item.gameObject, out SyncInfo si) || si == null || si.IsDestroyed)
                continue;
            if (!NetObjectRegistry.TryGetSyncInfo(parent.gameObject, out SyncInfo bag) || bag == null || bag.IsDestroyed)
                continue;
            bags++;
            try {
                ushort id = bag.syncId.id;
                byte ver = id == 0 ? (byte)0 : bag.Version;
                if (si.container_data1.Value == 1 && si.container_netId.Value.id == id && si.container_ver.Value == ver)
                    continue;
                si.container_data1.Value = 1;
                si.container_netId.Value = bag.syncId;
                si.container_ver.Value = ver;
                tied++;
            } catch {
                // a half-dead record is skipped. the mesh is already parked.
            }
        }
        if (tied > 0)
            FindTheBugReports.Say("leavegear", "retie bags=" + bags + " tied=" + tied);
    }

    public static void RememberSpecies(string persistentId, string species, int slot) {
        if (string.IsNullOrEmpty(persistentId) || string.IsNullOrEmpty(species))
            return;
        _species[persistentId] = species;
        _speciesSlot[persistentId] = slot;
        StampSpecies(FileFor(persistentId), species, slot);
    }

    // A host handoff replaces the entire checkpoint directory. Cached species
    // may belong to this machine's previous run and must be read from disk again.
    internal static void OnHostTransferInstalled() {
        _species.Clear();
        _speciesSlot.Clear();
        _chip.Clear();
    }

    public static void RememberChip(string persistentId, bool unchipped) {
        if (string.IsNullOrEmpty(persistentId))
            return;
        _chip[persistentId] = unchipped;
        StampChip(FileFor(persistentId), unchipped);
    }

    public static void RestoreChip(ScavPlayer plr) {
        if (plr == null || !TryRecallChip(plr.GetPersistentId(), out bool chip))
            return;
        WorldMP.RunUnchippedLock.ApplyingSynced = true;
        try {
            plr.SetUnchipped(chip);
        } finally {
            WorldMP.RunUnchippedLock.ApplyingSynced = false;
        }
    }

    public static bool TryRecallChip(string persistentId, out bool unchipped) {
        unchipped = false;
        if (string.IsNullOrEmpty(persistentId))
            return false;
        if (_chip.TryGetValue(persistentId, out unchipped))
            return true;
        if (!ReadChipFile(FileFor(persistentId), out unchipped))
            return false;
        _chip[persistentId] = unchipped;
        return true;
    }

    public static bool TryReadSpecies(string persistentId, out string species, out int slot) {
        species = null;
        slot = 0;
        if (string.IsNullOrEmpty(persistentId))
            return false;
        if (_species.TryGetValue(persistentId, out species) && !string.IsNullOrEmpty(species)) {
            _speciesSlot.TryGetValue(persistentId, out slot);
            return true;
        }
        if (!ReadSpeciesFile(FileFor(persistentId), out species, out slot))
            return false;
        _species[persistentId] = species;
        _speciesSlot[persistentId] = slot;
        return true;
    }

    // the first-craft payout is per player. the stock recipe flags in the file are one global table.
    internal static void StampCrafted(string folder, List<int> crafted) {
        var path = AsSaveFile(folder);
        StampCraftedFile(path, crafted);
    }
    internal static void StampCraftedFile(string filePath, List<int> crafted) {
        if (crafted == null)
            return;
        if (!File.Exists(filePath))
            return;
        try {
            var root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(filePath)));
            var arr = new JArray();
            for (int i = 0; i < crafted.Count; i++)
                arr.Add(crafted[i]);
            root["craftedBefore"] = arr;
            File.WriteAllBytes(filePath, SaveSystem.Zip(root.ToString(Newtonsoft.Json.Formatting.None)));
        } catch (Exception e) {
            log.error($"PlayerCheckpoint.StampCrafted\n{e}");
        }
    }

    internal static void ReadCrafted(string folder) {
        if (!Net.IsServer || PlayerCamera.main == null || PlayerCamera.main.body == null)
            return;
        if (!PlayerCamera.main.body.TryGetNetBody(out NetBody nb) || nb == null || !nb.IsPlayer)
            return;
        var path = AsSaveFile(folder);
        if (!File.Exists(path))
            return;
        JArray arr;
        try {
            var root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
            arr = root["craftedBefore"] as JArray;
        } catch (Exception e) {
            log.error($"PlayerCheckpoint.ReadCrafted\n{e}");
            return;
        }
        if (arr == null)
            return;
        nb.ResetMind();
        for (int i = 0; i < arr.Count; i++) {
            if (arr[i] == null || arr[i].Type != JTokenType.Integer)
                continue;
            int index = arr[i].Value<int>();
            if (!nb.RecipesHasCrafterBefore.Contains(index))
                nb.RecipesHasCrafterBefore.Add(index);
        }
        PlayerCheckpoint.SendCrafted(nb);
    }

    // the craft screen reads the global flag. the host's screen should match the host's own list.
    internal static void ApplyLocalCraftMarkers() {
        if (!Net.IsServer || Recipes.recipes == null)
            return;
        if (!Util.TryGetLocalBody(out Body body) || body == null)
            return;
        if (!body.TryGetNetBody(out NetBody nb) || nb == null || nb.RecipesHasCrafterBefore == null)
            return;
        for (int i = 0; i < Recipes.recipes.Count; i++) {
            Recipe recipe = Recipes.recipes[i];
            if (recipe != null)
                recipe.hasMadeBefore = nb.RecipesHasCrafterBefore.Contains(recipe.index);
        }
    }

    // the craft screen is local. a rejoin has a fresh table, so the owner has to be told which ones they already made.
    internal static void SendCrafted(NetBody nb) {
        if (!Net.IsServer || nb == null || !nb.IsPlayer || nb.plr == null || nb.plr.IsLocal)
            return;
        var list = nb.RecipesHasCrafterBefore;
        int n = list == null ? 0 : list.Count;
        var writer = Net.CreateWriter(NetmsgId.CLIENT_CraftedBefore);
        writer.Put((ushort)n);
        for (int i = 0; i < n; i++)
            writer.Put(list[i]);
        Net.Server_SendTo(DeliveryMethod.ReliableOrdered, writer, nb.plr.playerId);
    }

    [ClientReceiver((byte)NetmsgId.CLIENT_CraftedBefore)]
    static void Client_CraftedBefore(knetid _, NetDataReader reader) {
        reader.Get(out ushort count);
        var got = new HashSet<int>();
        for (int i = 0; i < count; i++) {
            reader.Get(out int index);
            got.Add(index);
        }
        if (Recipes.recipes == null)
            return;
        for (int i = 0; i < Recipes.recipes.Count; i++) {
            Recipe recipe = Recipes.recipes[i];
            if (recipe != null)
                recipe.hasMadeBefore = got.Contains(recipe.index);
        }
        PlayerCamera cam = PlayerCamera.main;
        if (cam != null && cam.craftingPanel != null && cam.craftingPanel.activeSelf)
            cam.RefreshRecipeList();
    }

    static void StampChip(string folder, bool unchipped) {
        var path = AsSaveFile(folder);
        if (!File.Exists(path))
            return;
        try {
            var root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
            root["ggUnchipped"] = unchipped;
            File.WriteAllBytes(path, SaveSystem.Zip(root.ToString(Newtonsoft.Json.Formatting.None)));
        } catch (Exception e) {
            log.error($"PlayerCheckpoint.StampChip\n{e}");
        }
    }

    static bool ReadChipFile(string folder, out bool unchipped) {
        unchipped = false;
        var path = AsSaveFile(folder);
        if (!File.Exists(path))
            return false;
        try {
            var root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
            if (root["ggUnchipped"] == null || root["ggUnchipped"].Type != JTokenType.Boolean)
                return false;
            unchipped = root.Value<bool>("ggUnchipped");
            return true;
        } catch {
            return false;
        }
    }

    static void StampSpecies(string folder, string species, int slot) {
        var path = AsSaveFile(folder);
        if (!File.Exists(path))
            return;
        try {
            var root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
            root["ggSpecies"] = species;
            root["ggSpeciesSlot"] = slot;
            File.WriteAllBytes(path, SaveSystem.Zip(root.ToString(Newtonsoft.Json.Formatting.None)));
        } catch (Exception e) {
            log.error($"PlayerCheckpoint.StampSpecies\n{e}");
        }
    }

    static bool ReadSpeciesFile(string folder, out string species, out int slot) {
        species = null;
        slot = 0;
        var path = AsSaveFile(folder);
        if (!File.Exists(path))
            return false;
        try {
            var root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
            species = root.Value<string>("ggSpecies");
            slot = root.Value<int?>("ggSpeciesSlot") ?? 0;
            return !string.IsNullOrEmpty(species);
        } catch {
            return false;
        }
    }

    static string AsSaveFile(string folderOrFile) {
        if (string.IsNullOrEmpty(folderOrFile))
            return folderOrFile;
        if (folderOrFile.EndsWith(".sv", StringComparison.OrdinalIgnoreCase))
            return folderOrFile;
        return Path.Combine(folderOrFile, "save.sv");
    }

    static string FileFor(string persistentId) {
        string path = SavesystemPatch.FileForPersistentId(persistentId);
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
            return path;
        if (!string.IsNullOrEmpty(persistentId)) {
            string legacy = Path.Combine(Application.persistentDataPath, "mp_save", persistentId, "save.sv");
            if (File.Exists(legacy))
                return legacy;
        }
        return path;
    }

    static void CopyHostFlag(string folder) {
        var from = Path.Combine(folder, "save.sv");
        var to = Path.Combine(SavesystemPatch.SessionSaveFolder, "save.sv");
        if (File.Exists(from))
            File.Copy(from, to, true);
        // the copy is one player's file. put the level spawn back onto the shared save.sv.
        WorldSpawn.Stamp();
    }

    // SaveGame stores biomeDepth + 1. a mid-layer tick wants the layer they are standing on.
    static void StoreCurrentBiome(string folder, int biomeDepth) {
        var path = AsSaveFile(folder);
        var root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
        root["biome"] = biomeDepth;
        File.WriteAllBytes(path, SaveSystem.Zip(root.ToString(Newtonsoft.Json.Formatting.None)));
    }

    public static void ClearBlueprints() {
        _blueprints.Clear();
    }

    public static void NoteBlueprint(int index) {
        if (index < 0 || Recipes.recipes == null || index >= Recipes.recipes.Count)
            return;
        _blueprints.Add(index);
        Recipe recipe = Recipes.recipes[index];
        if (recipe != null)
            recipe.INT = 0;
    }

    // a save from before this list still has the granted INT inside save.sv.
    public static void HarvestZeroIntRecipes() {
        if (Recipes.recipes == null)
            return;
        for (int i = 0; i < Recipes.recipes.Count; i++) {
            Recipe recipe = Recipes.recipes[i];
            if (recipe != null && recipe.INT == 0)
                _blueprints.Add(i);
        }
    }

    public static void ApplyBlueprints() {
        if (Recipes.recipes == null)
            return;
        foreach (int index in _blueprints) {
            if (index < 0 || index >= Recipes.recipes.Count)
                continue;
            Recipe recipe = Recipes.recipes[index];
            if (recipe != null)
                recipe.INT = 0;
        }
        if (WorldGeneration.world != null && WorldGeneration.world.isMercRun)
            ApplyMercScarfRecipe();
    }

    // nanotech unlock sets INT=18 + specialKnown, not INT=0. do not NoteBlueprint (that zeroes INT).
    public static void ApplyMercScarfRecipe() {
        if (Recipes.recipes == null)
            return;
        for (int i = 0; i < Recipes.recipes.Count; i++) {
            Recipe recipe = Recipes.recipes[i];
            if (recipe == null || recipe.result == null || recipe.result.id != "mercscarf")
                continue;
            recipe.specialKnown = true;
            // a reconnect rebuilds the recipe list at the stock 99. the unlock is 18, and 0 means a blueprint wipe got here first.
            recipe.INT = 18;
            return;
        }
    }

    public static void WriteBlueprintList(IDictionary<string, object> dict) {
        if (dict == null)
            return;
        var list = new List<int>(_blueprints.Count);
        foreach (int index in _blueprints)
            list.Add(index);
        dict["BLUEPRINTS"] = list;
        if (WorldGeneration.world != null && WorldGeneration.world.isMercRun)
            dict["MERC_SCARF"] = true;
    }

    public static void ReadBlueprintList(JObject root) {
        if (root == null)
            return;
        if (root["BLUEPRINTS"] is JArray arr) {
            for (int i = 0; i < arr.Count; i++) {
                if (arr[i] == null || arr[i].Type != JTokenType.Integer)
                    continue;
                _blueprints.Add(arr[i].Value<int>());
            }
        }
        ApplyBlueprints();
        if (root["MERC_SCARF"] != null && root["MERC_SCARF"].Type == JTokenType.Boolean && root["MERC_SCARF"].Value<bool>())
            ApplyMercScarfRecipe();
    }

    public static void SendBlueprints(System.Collections.Generic.IEnumerable<knetid> clients, bool alert, int alertIndex) {
        if (!Net.IsServer || clients == null)
            return;
        var targets = new List<knetid>();
        foreach (knetid id in clients) {
            if (!targets.Contains(id))
                targets.Add(id);
        }
        if (targets.Count == 0)
            return;
        var writer = Net.CreateWriter(NetmsgId.CLIENT_BlueprintThing);
        writer.Put((ushort)_blueprints.Count);
        foreach (int index in _blueprints)
            writer.Put((ushort)index);
        writer.Put(alert);
        writer.Put((ushort)(alertIndex < 0 ? 0 : alertIndex));
        Net.Server_SendToClients(DeliveryMethod.ReliableOrdered, writer, clientIds: targets);
    }

    public static void WriteRules(bool midlevel) {
        try {
            if (WoundView.view == null || WoundView.view.cInfo == null || WoundView.view.cInfo.Length < 3)
                return;
            Directory.CreateDirectory(SavesystemPatch.SessionSaveFolder);
            var dict = new Dictionary<string, object>();
            dict["hello"] = "Multiplayer Mod created by Krokosha666";
            dict["MPVERSION"] = Plugin.MOD_VERSION;
            dict["GAMEVERSION"] = Application.version;
            dict["SAVEID"] = WoundView.view.cInfo[2];
            dict["LEVEL"] = midlevel;
            dict["RULES"] = Multiplayer.rules;
            dict["MODIFIER"] = midlevel ? (WorldMP.GetLayerModifier()?.modifierIndex ?? -1) : -1;
            dict["HOST"] = SavesystemPatch.HostSteamId();
            dict["PLRPOS"] = new Dictionary<string, (float, float)>();
            WriteBlueprintList(dict);
            var text = Newtonsoft.Json.JsonConvert.SerializeObject(dict, Newtonsoft.Json.Formatting.Indented);
            File.WriteAllText(Path.Combine(SavesystemPatch.SessionSaveFolder, SavesystemPatch.HeaderName), text);
        } catch (Exception e) {
            log.error($"PlayerCheckpoint.WriteRules\n{e}");
        }
    }

    // items born while a save is being applied. stock parks the extras at the body, then the spawn move leaves them there.
    static bool _capture;
    static readonly List<Item> _born = new List<Item>();
    static readonly Dictionary<ushort, List<Item>> _gear = new Dictionary<ushort, List<Item>>();

    internal static void BeginGearCapture() {
        _capture = true;
        _born.Clear();
    }

    internal static void NoteGear(Item item) {
        if (!_capture || item == null)
            return;
        if (!_born.Contains(item))
            _born.Add(item);
    }

    // safe to call twice. the second one finds the list already stored.
    internal static void EndGearCapture(ScavPlayer plr) {
        if (!_capture && _born.Count == 0)
            return;
        _capture = false;
        if (plr == null) {
            _born.Clear();
            return;
        }
        ushort id = plr.playerId;
        if (id == 0) {
            _born.Clear();
            return;
        }
        if (!_gear.TryGetValue(id, out List<Item> list)) {
            list = new List<Item>();
            _gear[id] = list;
        }
        for (int i = 0; i < _born.Count; i++) {
            Item item = _born[i];
            if (item != null && !list.Contains(item))
                list.Add(item);
        }
        _born.Clear();
        Reclaim(plr.body, list);
    }

    internal static void ReclaimGear(ushort playerId) {
        if (playerId == 0 || !_gear.TryGetValue(playerId, out List<Item> list))
            return;
        if (!ScavPlayer.TryGetPlayerFromClientId(playerId, out ScavPlayer plr) || plr == null)
            return;
        Reclaim(plr.body, list);
    }

    internal static void ForgetGear(ushort playerId) {
        _gear.Remove(playerId);
    }

    // in a slot, on a limb, or inside a bag counts. sitting on the body root does not, the spawn pass tries again.
    static bool Seated(Item item, Body body) {
        Transform parent = item.transform.parent;
        if (parent == null)
            return false;
        if (parent.GetComponentInParent<Body>() != body)
            return false;
        if (parent.GetComponent<InventorySlot>() != null)
            return true;
        if (parent.GetComponent<Limb>() != null)
            return true;
        return parent.GetComponent<Container>() != null;
    }

    static void Reclaim(Body body, List<Item> list) {
        if (body == null || list == null)
            return;
        int moved = 0;
        for (int i = 0; i < list.Count; i++) {
            Item item = list[i];
            if (item == null || Seated(item, body))
                continue;
            try {
                Transform before = item.transform.parent;
                if (Seat(body, item) && item.transform.parent != before)
                    moved++;
            } catch (Exception e) {
                log.error($"PlayerCheckpoint.Reclaim {item}\n{e}");
            }
        }
        if (moved > 0 && log.verbose)
            log.l($"load gear back on {body} x{moved}");
    }

    // empty slot, then a bag that is already on him, then wear. last resort rides the body so the teleport cannot drop it.
    static bool Seat(Body body, Item item) {
        if (item.Stats != null && item.Stats.wearable && TryWear(body, item))
            return true;
        if (TrySlot(body, item))
            return true;
        if (TryBag(body, item))
            return true;
        if (item.rb != null)
            item.rb.simulated = false;
        item.transform.SetParent(body.transform);
        item.transform.localPosition = Vector3.zero;
        return true;
    }

    static bool TryWear(Body body, Item item) {
        Item worn = body.GetWearableBySlotID(item.Stats.wearSlotId);
        if (worn == item)
            return true;
        if (worn != null)
            return false;
        body.WearWearable(item);
        return item.transform.parent != null && item.transform.parent.GetComponent<Limb>() != null;
    }

    // a hand that is about to drop its contents is not a seat. the next frame would throw it back onto the old spot.
    static bool TrySlot(Body body, Item item) {
        if (body.slots == null)
            return false;
        bool handsOnly = item.Stats != null && item.Stats.onlyHoldInHands;
        for (int i = 0; i < body.slots.Length; i++) {
            InventorySlot slot = body.slots[i];
            if (slot == null || body.HoldingItem(i))
                continue;
            if (handsOnly && !slot.isHand)
                continue;
            if (slot.dropWhenUnconscious && slot.limb != null && !slot.canPickUp)
                continue;
            body.PickUpItem(item, i, true);
            if (item.transform.parent == slot.transform)
                return true;
            HeldSeat.Seat(body, item, i);
            if (item.transform.parent == slot.transform)
                return true;
        }
        return false;
    }

    static bool TryBag(Body body, Item item) {
        if (item.Stats != null && item.Stats.wearable && item.TryGetComponent(out Container own) && own.GetHoldingWeight() > 0f)
            return false;
        if (TryBagList(item, body.GetSurfaceInventoryItems()))
            return true;
        return TryBagList(item, body.GetAllWearables());
    }

    static bool TryBagList(Item item, IEnumerable<Item> hosts) {
        if (hosts == null)
            return false;
        foreach (Item host in hosts) {
            if (host == null || host == item || host.container == null)
                continue;
            if (!host.container.CanHoldItem(item))
                continue;
            item.transform.position = host.transform.position;
            ItemSync.Container_ForceLoadItem(item, host.container);
            if (item.transform.parent == host.container.transform)
                return true;
        }
        return false;
    }

    struct WorldRunSnapshot {
        bool hadWorld;
        int biomeDepth;
        int totalTraveled;
        float lootRarity;
        float trapRarity;
        Dictionary<string, object> runSettings;
        int caloriesConsumed;
        float savedRunTime;
        int[] woundInfo;
        (bool made, int intel)[] recipes;
        int biomeOverride;
        bool unchipped;

        internal static WorldRunSnapshot Capture() {
            var s = new WorldRunSnapshot();
            var world = WorldGeneration.world;
            if (world != null) {
                s.hadWorld = true;
                s.biomeDepth = world.biomeDepth;
                s.totalTraveled = world.totalTraveled;
                s.lootRarity = world.lootRarityMultiplier;
                s.trapRarity = world.trapRarityMultiplier;
                s.biomeOverride = (int)world.biomeOverride;
                s.unchipped = world.unchippedMode;
                s.runSettings = WorldGeneration.runSettings;
            }
            if (PlayerCamera.main != null)
                s.caloriesConsumed = PlayerCamera.main.caloriesConsumed;
            s.savedRunTime = SaveSystem.savedRunTime;
            if (WoundView.view != null && WoundView.view.cInfo != null && WoundView.view.cInfo.Length >= 4) {
                s.woundInfo = new int[4];
                Array.Copy(WoundView.view.cInfo, s.woundInfo, 4);
            }
            if (Recipes.recipes != null) {
                s.recipes = new (bool, int)[Recipes.recipes.Count];
                for (int i = 0; i < Recipes.recipes.Count; i++) {
                    var recipe = Recipes.recipes[i];
                    if (recipe != null)
                        s.recipes[i] = (recipe.hasMadeBefore, recipe.INT);
                }
            }
            return s;
        }

        internal void Restore(bool restoreRecipes = true) {
            var world = WorldGeneration.world;
            if (hadWorld && world != null) {
                world.biomeDepth = biomeDepth;
                world.totalTraveled = totalTraveled;
                world.lootRarityMultiplier = lootRarity;
                world.trapRarityMultiplier = trapRarity;
                world.biomeOverride = (WorldGeneration.OverrideSceneType)biomeOverride;
                world.unchippedMode = unchipped;
                if (runSettings != null)
                    WorldGeneration.runSettings = runSettings;
            }
            if (PlayerCamera.main != null)
                PlayerCamera.main.caloriesConsumed = caloriesConsumed;
            SaveSystem.savedRunTime = savedRunTime;
            if (woundInfo != null && WoundView.view != null && WoundView.view.cInfo != null && WoundView.view.cInfo.Length >= 4) {
                for (int i = 0; i < 4; i++)
                    WoundView.view.cInfo[i] = woundInfo[i];
            }
            if (!restoreRecipes || recipes == null || Recipes.recipes == null)
                return;
            int n = Math.Min(recipes.Length, Recipes.recipes.Count);
            for (int i = 0; i < n; i++) {
                var recipe = Recipes.recipes[i];
                if (recipe == null)
                    continue;
                recipe.hasMadeBefore = recipes[i].made;
                recipe.INT = recipes[i].intel;
            }
        }
    }
}

// stock TryLoadGame instantiates each saved item before it parents it. this is the only window that sees the ones the slot refused.
[HarmonyPatch(typeof(Item), "Awake")]
static class Item_Awake_LoadGear {
    static void Postfix(Item __instance) {
        PlayerCheckpoint.NoteGear(__instance);
    }
}
