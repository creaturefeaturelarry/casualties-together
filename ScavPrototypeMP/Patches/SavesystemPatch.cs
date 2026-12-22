using CasualtiesTogetherUtils;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using TMPro;
using Unity.VisualScripting;
using UnityEngine;
using static Unity.VisualScripting.Member;

namespace Together;






[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.HasSave))]
public static class SaveSystem_HasSave_MultiplayerPatch {
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => SavesystemPatch.TranspilerToReplaceTheApplicationPath(instructions);

}









[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.SaveGame))]
public static class SaveSystem_SaveGame_MultiplayerPatch {
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) => SavesystemPatch.TranspilerToReplaceTheApplicationPath(SavesystemPatch.TranspileSaveFileName(instructions));

    public static WorldGeneration world => WorldGeneration.world;
    static bool force = false;
    static bool wrote;

    internal static void SaveForced() {
        force = true;
        try {
            SaveSystem.SaveGame();
        } finally {
            force = false;
        }
    }

    static bool Prefix() {
        wrote = false;
        bool wrotePlayers = false;
        // a practice world must not overwrite the real mp_save.
        // debug map with the host setting off still keeps saveandquit as a map-only write.
        if (SavesystemPatch.PreserveSave && !force) {
            if (SavesystemPatch.InDebugMap)
                SavesystemPatch.WriteDebugWorld();
            return false;
        }
        if (!force && SavesystemPatch.UsesSlotLayout && !SavesystemPatch.SlotArmed)
            return false;
        if (!force) {
            var OG_LOCAL_BODY = Util.GetLocalBodyNullable();

            try {

                if (Multiplayer.IsNetworkActiveAndIsServer()) {
                    // the loop writes every body. do not also let vanilla drop a guid file beside them.
                    wrotePlayers = true;

                    if (!Directory.Exists(SavesystemPatch.SessionSaveFolder)) {
                        Directory.CreateDirectory(SavesystemPatch.SessionSaveFolder);
                    }

                    var midlevel = !ServerMain.CheckIfEnoughPeopleAreAtLayerFinish();

                    try {

                        // because force is false it has to be user clicking on the save button
                        // make folders for each player name
                        // and rerun SaveGame function for every player (set the PlayerCamera.main.body or override the body getter)
                        // and last do the local character but for default  SavesystemPatch.GetPersistentDataPath()  so that the game knows that there is a save 


                        foreach (var bodyplr in ScavPlayer.BodyToPlayerDict) {
                            string dest = SavesystemPatch.PlayerSavePath(bodyplr.Value);
                            try {
                                try {
                                    if (!midlevel) { // saved on finish, must respawn characters
                                        if (!bodyplr.Key.alive) {

                                            if (Multiplayer.rules.CanReviveOnNextLevel() && OG_LOCAL_BODY != null) {
                                                //bodyplr.Value.Server_RespawnCharacter(PlayerCamera.main.body.transform.position, !Multiplayer.rules.RespawnKeepInventory);
                                                bodyplr.Value.Server_RespawnCharacter(OG_LOCAL_BODY.transform.position, !midlevel);
                                            }

                                            
                                        }

                                    }
                                    bodyplr.Value.ResetEntropy();
                                } catch (Exception e) {
                                    log.error($"SaveGame_MultiplayerPatch: PREPARING TO SAVE {bodyplr.Value.ToString()}:\n{e.ToString()}");
                                }

                                // the local host lands in slot1.sv. everyone else is slot1/{steamId}.sv.
                                SavesystemPatch.WriteSaveForBody(dest, bodyplr.Key);
                                // stock SaveGame replaces the file and drops ggUnchipped. put it back.
                                PlayerCheckpoint.RememberChip(bodyplr.Value.GetPersistentId(), bodyplr.Value.unchipped);
                            } catch (Exception e) {
                                log.error($"SaveGame_MultiplayerPatch: SAVING {bodyplr.Value.ToString()}:\n{e.ToString()}");
                            }
                        }

                        if (PlayerCamera.main != null)
                            PlayerCamera.main.body = OG_LOCAL_BODY;
                        force = false;
                        if (SavesystemPatch.InDebugMap)
                            SavesystemPatch.WriteDebugWorld();


                    }   catch (Exception e) {
                        log.error($"SaveGame_MultiplayerPatch: SAVING PLAYERS\n{e.ToString()}");
                    }

                    

                    // save rules
                    {
                        var dict = new Dictionary<string, object>();

                        dict["hello"] = "Multiplayer Mod created by Krokosha666";
                        dict["MPVERSION"] = Plugin.MOD_VERSION;
                        dict["GAMEVERSION"] = Application.version;
                        dict["SAVEID"] = (WoundView.view != null && WoundView.view.cInfo != null && WoundView.view.cInfo.Length > 2) ? WoundView.view.cInfo[2] : 0;
                        dict["LEVEL"] = midlevel;
                        dict["RULES"] = Multiplayer.rules;
                        dict["MODIFIER"] = midlevel ? (WorldMP.GetLayerModifier()?.modifierIndex ?? -1) : -1;
                        dict["HOST"] = SavesystemPatch.HostSteamId();
                        dict["PLRPOS"] = ScavPlayer.BodyToPlayerDict.ToDictionary(x => x.Value.GetPersistentId(), x => (x.Key.transform.position.x, x.Key.transform.position.y));
                        PlayerCheckpoint.WriteBlueprintList(dict);
#if FULLGAME
                        dict[AchievementBreakSync.SaveHeaderKey] = SteamManager.disableAchievements;
                        dict["PLRCHARS"] = ScavPlayer.BodyToPlayerDict.ToDictionary(
                            x => x.Value.GetPersistentId(),
                            x => x.Key != null ? x.Key.charType : (int)x.Value.selectedCharacter);
#endif

                        string serialized = JsonConvert.SerializeObject(dict, Formatting.Indented);
#if !RELEASE 
                        log.l($"SHIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIIII:\n{serialized}");
#endif
                        var rulespath = Path.Combine(SavesystemPatch.SessionSaveFolder, SavesystemPatch.HeaderName);

                        File.WriteAllText(rulespath, serialized);
                    }


#if !RELEASE
                    // saving world data
                    if (midlevel) {
                        try {
                            // tiles
                            {
                                var worldtilesfile = Path.Combine(SavesystemPatch.SessionSaveFolder, "world_tiles.bin");

                                File.WriteAllBytes(worldtilesfile, SavesystemPatch.SerializeWorldBlocks());
                            }
                            // fluids
                            {
                                var worldtilesfile = Path.Combine(SavesystemPatch.SessionSaveFolder, "world_fluid.bin");

                                File.WriteAllBytes(worldtilesfile, SavesystemPatch.SerializeWorldFluids());
                            }

                            

                            // TODO all objects lol?
                            log.warn("TODO SAVESYSTEM OBJECTS");

                        } catch (Exception e) {
                            log.error($"SaveGame_MultiplayerPatch: SAVING WORLD\n{e.ToString()}");
                        }
                    }
#endif

                }

            }  catch (Exception e) {
                log.error($"SaveGame_MultiplayerPatch\n{e.ToString()}");
            }
            force = false;
            if (PlayerCamera.main != null)
                PlayerCamera.main.body = OG_LOCAL_BODY;

        }
        if (wrotePlayers) {
            log.l($"SAVING TO FILE: {SavesystemPatch.SessionSaveFolder}");
            wrote = true;
            return false;
        }
        wrote = true;
        return true;
    }

    // stock save writes the shared recipe table. the payout list is per player, so it rides along after.
    static void Postfix() {
#if DEBUG
        if (!force) {
            TestScenarios.PrintTree(Path.Combine(Application.persistentDataPath, "mp_saves"));
        }
#endif
        // the vanilla write just replaced save.sv. merge the level spawn back in.
        if (!force && wrote)
            WorldSpawn.Stamp();
        if (!wrote || PlayerCamera.main == null || PlayerCamera.main.body == null)
            return;
        if (!PlayerCamera.main.body.TryGetNetBody(out NetBody nb) || nb == null || !nb.IsPlayer)
            return;
        PlayerCheckpoint.StampCraftedFile(SaveSystem.runToLoad, nb.RecipesHasCrafterBefore);
    }
}

[HarmonyPatch(typeof(SaveSystem), nameof(SaveSystem.TryLoadGame))]
public static class SaveSystem_LoadGame_MultiplayerPatch {
    public static WorldGeneration world => WorldGeneration.world;
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        SavesystemPatch.TranspileNullableSaveCasts(SavesystemPatch.StripSaveDelete(SavesystemPatch.TranspilerToReplaceTheApplicationPath(instructions)));


    static bool force = false;

    // Run it without triggering the patch
    internal static void LoadForced() {
        force = true;
        try {
            SaveSystem.TryLoadGame();
        } finally {
            force = false;
        }
    }

    static bool Prefix(ref bool __state) {
        // spawn was saved before any character. keep the point and do not parse this file as a body.
        if (!force && SavesystemPatch.InDebugMap && WorldSpawn.SpawnOnlyFile()) {
            WorldSpawn.Read();
            if (SavesystemPatch.PendingLoadMpSave)
                SavesystemPatch.ReadDebugWorld();
            __state = false;
            SaveSystem.loadedRun = false;
            return false;
        }
        // tutorial, and debug map with the host setting off, do not load player bodies.
        // a debug load still restores the map files into the generation buffers.
        if (SavesystemPatch.PreserveSave && !force) {
            if (SavesystemPatch.InDebugMap && SavesystemPatch.PendingLoadMpSave)
                SavesystemPatch.ReadDebugWorld();
            __state = false;
            SaveSystem.loadedRun = false;
            return false;
        }
        // continue may lose loadedRun across WaitLoad; sticky flag keeps the lobby walk alive.
        if (!force && SavesystemPatch.PendingLoadMpSave && Net.IsRunning && Net.IsServer) {
            SaveSystem.loadedRun = true;
        }
        __state = SaveSystem.loadedRun;
        if (Multiplayer.IsNetworkActiveAndIsClient()) {
            return false;
        }

        if (!force) {
            var OG_LOCAL_BODY = Util.GetLocalBodyNullable();
            if (PlayerCamera.main != null)
                PlayerCamera.main.body = OG_LOCAL_BODY;

        }

        if (!SaveSystem.loadedRun) { // og wouldnt trigger
            return false;
        }

        // A lobby save transfer can choose a host who has never played this run.
        // Its root file supplies world metadata, not another player's body. The
        // postfix still restores each existing participant from their own folder.
        if (!force && TransferTransport.SkipTransferredRootBody()) {
            log.l("Host transfer: new host has no saved character; keeping their fresh character.");
            return false;
        }

        

        if (!force) {
            if (Net.IsRunning) {
                SaveSystem.loadedRun = false;
                return true;
            }
        }

        log.l($"LOADING SAVE FROM DIRECTORY: {Path.GetRelativePath(Application.persistentDataPath, SaveSystem.runToLoad)}");

        return true;
    }
    static void Postfix(ref bool __state) {
        // the per-player load. the lobby walk calls back in with force set, and this is the pass that applied the body.
        if (force && !string.IsNullOrEmpty(SavesystemPatch.ContextLoadingFile))
            PlayerCheckpoint.ReadCrafted(SavesystemPatch.ContextLoadingFile);
        if (!force ) {
            SaveSystem.loadedRun = __state;

            var OG_LOCAL_BODY = Util.GetLocalBodyNullable();
            try {

                var mpsavedir = SavesystemPatch.ActiveExpeditionFolder();
                if (Multiplayer.IsNetworkActiveAndIsServer() && SaveSystem.loadedRun && Directory.Exists(mpsavedir)) {
                    if (SavesystemPatch.InDebugMap)
                        SavesystemPatch.ReadDebugWorld();
                    Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get("savesystem_loading_mp_save"));
                    if (SavesystemPatch.TryPeekMpWorldState(out var peek) && WorldGeneration.world != null) {
                        SavesystemPatch.ApplyPeekedWorldState(WorldGeneration.world, peek);
                        log.l($"LoadGame: applied mp_save world peek depth={peek.biomeDepth} midlevel={peek.midlevel} traveled={peek.totalTraveled}");
                    }

                    try {
                        var rulespath = SavesystemPatch.HeaderPath(mpsavedir);
                        if (File.Exists(rulespath)) {

                           


                            bool MIDLEVEL = false;
                            Dictionary<string, (float, float)> PLRPOS = new Dictionary<string, (float, float)>();

                            // read rules
                            {
                                var text = File.ReadAllText(rulespath);

                                var jObject = JObject.Parse(text);
                                PlayerCheckpoint.ReadBlueprintList(jObject);
                                var MPVERSION = (string)jObject.GetValue("MPVERSION");
                                var GAMEVERSION = (string)jObject.GetValue("GAMEVERSION");

                                var SAVEID = (int)jObject.GetValue("SAVEID");
                                MIDLEVEL = (bool)jObject.GetValue("LEVEL");
                                PLRPOS = jObject.GetValue("PLRPOS").ToObject<Dictionary<string, (float, float)>>();


                                if (MIDLEVEL) {
                                    var MODIFIER = (int)jObject.GetValue("MODIFIER");
                                    if (MODIFIER != -1) {
                                        world.StartCoroutine(Util._CoroutineCallLambdaWhen(Util.IsWorldGenerated, () => {
                                            var mod = LayerModifier.availableModifiers[MODIFIER];
                                            mod.Initialize(world);
                                            mod.active = true;
                                        }));
                                    }
                                }


                                if (MIDLEVEL) {
                                    log.l($"TODO: LEVEL THING FORGOR WHAT ITS FOR");
                                }

                                if (MPVERSION != Plugin.MOD_VERSION) {
                                    log.warn($"LoadGame_MultiplayerPatch: Mismatching mod version! file:{MPVERSION} current: {Plugin.MOD_VERSION}");
                                }
                                if (GAMEVERSION != Application.version) {
                                    log.warn($"LoadGame_MultiplayerPatch: Mismatching game version! file:{GAMEVERSION} current: {Application.version}");
                                }

                                if (SAVEID != WoundView.view.cInfo[2]) {
#if !RELEASE
                                    log.warn("LoadGame_MultiplayerPatch: Save ID doesn't match the save.sv!");
#endif
                                }

                                if (jObject.TryGetValue("RULES", out var RULES)) {
                                    Multiplayer.rules = RULES.ToObject<MultiplayerGameRules>();
                                    if (SavesystemPatch.DebugWorldUsesSave) {
                                        Multiplayer.rules.DebugWorldSaveSystem = true;
                                    }
                                }
#if FULLGAME
                                if (jObject.TryGetValue(AchievementBreakSync.SaveHeaderKey, out var CHEATED)
                                    && CHEATED != null && CHEATED.Type != JTokenType.Null
                                    && CHEATED.Value<bool>()) {
                                    AchievementBreakSync.ApplyLocal(showAlert: true);
                                }
#endif
                            }

#if !RELEASE
                            if (MIDLEVEL) {
                                try {
                                    {
                                        var tilespath = Path.Combine(mpsavedir, "world_tiles.bin");
                                        if (File.Exists(tilespath)) {
                                            WorldMP.aaaaaaaaaaaaaaaaaaaaaaaaaaa = File.ReadAllBytes(tilespath);
                                        }
                                    }
                                    {
                                        var fluidspath = Path.Combine(mpsavedir, "world_fluid.bin");
                                        if (File.Exists(fluidspath)) {
                                            WorldMP.ccccccccccccccccccccccccccc = File.ReadAllBytes(fluidspath);
                                        }
                                    }
                                    {
                                        var objectspath = Path.Combine(mpsavedir, "world_objects.bin");
                                        if (File.Exists(objectspath)) {
                                            WorldMP.bbbbbbbbbbbbbbbbbbbbbbbbbbb = File.ReadAllBytes(objectspath);
                                        }
                                    }
                                }  catch (Exception e) {
                                    log.error($"LoadGame_MultiplayerPatch: READING WORLD\n{e.ToString()}");
                                }
                            }
#endif

                            // now read all the players

                            try {
                                SharedMain.CreatePlayerCharacters();

                                foreach (var bodyplr in ScavPlayer.BodyToPlayerDict) {
                                    var plr = bodyplr.Value;
                                    var body = bodyplr.Key;
                                    var presistentid = plr.GetPersistentId();
                                    string playerFile = SavesystemPatch.ResolvePlayerFile(plr);
                                    string playerDir = string.IsNullOrEmpty(playerFile) ? Path.Combine(mpsavedir, presistentid) : Path.GetDirectoryName(playerFile);
                                   
                                    if (!string.IsNullOrEmpty(playerFile) && File.Exists(playerFile)) {
                                        try {
                                            force = true;
                                            PlayerCamera.main.body = body;
                                            SavesystemPatch.LoadSaveForBody(playerFile, body);

                                            // immidiately register allat
                                            foreach (var item in body.GetAllItemsThorough()) {
                                                if (NetObjectRegistry.ObjectShouldBeSynced(item.gameObject)) {
                                                    var si = NetObjectRegistry.Server_EnsureItemIsNetworkRegistered(item.gameObject);
                                                }
                                            }

                                            bodyplr.Value.ServerPlayerState.loaded_save = true;
                                            PlayerCheckpoint.RestoreChip(bodyplr.Value);
                                            PlayerCheckpoint.HarvestZeroIntRecipes();
                                        } catch (Exception e) {
                                            log.error($"LoadGame_MultiplayerPatch: READING {bodyplr.Value.ToString()}:\nPATH: {Path.GetRelativePath(Application.persistentDataPath,playerFile)}\n{e.ToString()}");
                                        }
                                    } else {
                                        log.warn($"LoadGame_MultiplayerPatch: SAVE FILE NOT FOUND FOR {bodyplr.Value}");
                                    }
                                }

                                if (Con.IsConsoleOpen()) { // close it
                                    ConsoleScript.instance.ToggleActiveState();
                                }

                            } catch (Exception e) {
                                log.error($"LoadGame_MultiplayerPatch: READING PLAYERS\n{e.ToString()}");
                            }

                            SaveSystem.loadedRun = true;
                            force = false;
                            if (PlayerCamera.main != null)
                                PlayerCamera.main.body = OG_LOCAL_BODY;
                            PlayerCheckpoint.ApplyBlueprints();
                            PlayerCheckpoint.ApplyLocalCraftMarkers();


                            try {
                                foreach (var bodyplr in ScavPlayer.BodyToPlayerDict) {
                                    if (!bodyplr.Value.ServerPlayerState.loaded_save) {
                                        var msg = $"LoadGame_MultiplayerPatch: COULD NOT FIND PLAYER TO LOAD: {bodyplr.Value}";
                                        log.warn(msg);
                                    }
                                }
                            } catch (Exception e) {
                                log.error($"LoadGame_MultiplayerPatch: TEST\n{e.ToString()}");
                            }


                        } else {
                            throw new Exception("Multiplayer rules file does not exist.");
                        }
                    }
                    catch (Exception e) {
                        log.error($"LoadGame_MultiplayerPatch: READING\n{e.ToString()}");
                    }


                    SaveSystem.loadedRun = true;
                    SavesystemPatch.PendingLoadMpSave = false;
                    force = false;
                    if (PlayerCamera.main != null)
                        PlayerCamera.main.body = OG_LOCAL_BODY;
                }
            } catch (Exception e) {
                log.error($"LoadGame_MultiplayerPatch\n{e.ToString()}");
            }
            force = false;
            if (PlayerCamera.main != null)
                PlayerCamera.main.body = OG_LOCAL_BODY;
        }

#if DEBUG
        if (!force) {
            TestScenarios.PrintTree(Path.Combine(Application.persistentDataPath, "mp_saves"));
        }
#endif
    }
}


// saves from before the slot update have no character or cheatedSave. the menu casts those and paints a red error row.
[HarmonyPatch(typeof(PreRunScript), nameof(PreRunScript.RefreshSaves))]
public static class PreRunScript_RefreshSaves_MultiplayerPatch {
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        SavesystemPatch.TranspileNullableSaveCasts(SavesystemPatch.TranspilerToReplaceTheApplicationPath(instructions));

    // the distance line is the depth row. append the slot there: "1234m - Slot 2".
    static void Postfix(PreRunScript __instance) {
        if (__instance == null || __instance.saveContent == null)
            return;
        string[] files = SavesystemPatch.ContinueRunFiles()
            .OrderByDescending(File.GetLastWriteTime)
            .ToArray();
        int count = Math.Min(files.Length, __instance.saveContent.childCount);
        for (int i = 0; i < count; i++) {
            if (!SavesystemPatch.TryContinueSlot(files[i], out int slot))
                continue;
            Transform row = __instance.saveContent.GetChild(i);
            if (row.childCount < 6)
                continue;
            TextMeshProUGUI distance = row.GetChild(5).GetComponent<TextMeshProUGUI>();
            if (distance == null)
                continue;
            string suffix = " - Slot " + slot;
            if (distance.text == null || distance.text.EndsWith(suffix, StringComparison.Ordinal))
                continue;
            distance.text += suffix;
        }
    }
}





// one landing point for the current level. it lives in save.sv and replaces the generated spawn.
public static class WorldSpawn {
    public static bool Set;
    public static Vector2 Pos;
    static int biome;
    const string KeyX = "mpWorldSpawnX";
    const string KeyY = "mpWorldSpawnY";
    const string KeyBiome = "mpWorldSpawnBiome";

    public static void Clear() {
        Set = false;
    }

    public static bool Applies(WorldGeneration world) {
        if (!Set || world == null)
            return false;
        // a debug map is one level. a generated layer only keeps the point saved on that depth.
        if (world.biomeOverride == WorldGeneration.OverrideSceneType.Debug)
            return true;
        return world.biomeDepth == biome;
    }

    public static void Assign(Vector2 pos) {
        Set = true;
        Pos = pos;
        biome = WorldGeneration.world != null ? WorldGeneration.world.biomeDepth : 0;
        Stamp();
    }

    // slot layout keeps the landing point on the host file. debug and a transferred host save still use save.sv.
    public static string SpawnFile() {
        if (SavesystemPatch.UsesSlotLayout) {
            if (File.Exists(SavesystemPatch.SlotFilePath))
                return SavesystemPatch.SlotFilePath;
            if (Directory.Exists(SavesystemPatch.SessionSaveFolder)) {
                string[] files = Directory.GetFiles(SavesystemPatch.SessionSaveFolder, "*.sv");
                if (files.Length > 0)
                    return files[0];
            }
            string legacy = Path.Combine(Application.persistentDataPath, "mp_save", "save.sv");
            if (File.Exists(legacy))
                return legacy;
            return SavesystemPatch.SlotFilePath;
        }
        return Path.Combine(SavesystemPatch.SessionSaveFolder, "save.sv");
    }

    public static void Read() {
        Set = false;
        string path = SpawnFile();
        if (!File.Exists(path))
            return;
        try {
            JObject root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
            if (root[KeyX] == null || root[KeyY] == null)
                return;
            Pos = new Vector2(root[KeyX].Value<float>(), root[KeyY].Value<float>());
            biome = root[KeyBiome] != null ? root[KeyBiome].Value<int>() : 0;
            Set = true;
            log.l($"World spawn loaded {Pos} biome {biome}");
        } catch (Exception e) {
            log.warn($"WorldSpawn.Read: {e.Message}");
        }
    }

    // a debug folder can hold just the spawn before anyone has a character save.
    public static bool SpawnOnlyFile() {
        string path = SpawnFile();
        if (!File.Exists(path))
            return false;
        try {
            JObject root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
            return root["body"] == null && root[KeyX] != null;
        } catch {
            return false;
        }
    }

    public static void Stamp() {
        if (!Set)
            return;
        try {
            string path = SpawnFile();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            JObject root;
            if (File.Exists(path))
                root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
            else if (SavesystemPatch.InDebugMap)
                root = new JObject();
            else
                return;
            root[KeyX] = Pos.x;
            root[KeyY] = Pos.y;
            root[KeyBiome] = biome;
            File.WriteAllBytes(path, SaveSystem.Zip(root.ToString(Formatting.None)));
        } catch (Exception e) {
            log.error($"WorldSpawn.Stamp\n{e}");
        }
    }
}

public static class SavesystemPatch {

    // set for map debug and the tutorial. those sessions neither read nor write mp_save.
    internal static bool PreserveSave;
    // debug map started with DebugWorldSaveSystem. the save file's rules must not turn it back off.
    internal static bool DebugWorldUsesSave;
    // continue/LoadRun: sticky across WaitLoad→scene load so Start still treats this as a loaded run
    // even if something clears SaveSystem.loadedRun before TryLoadGame.
    internal static bool PendingLoadMpSave;
    const string _mpsavefolder_name = "mp_saves";
    const string _mpdebugfolder_name = "mp_debug_save";
    // expeditions are slot1 .. slotN. saveandquit picks which one. a new run starts back at 1.
    internal const int MinSlot = 1;
    internal const int MaxSlot = 9;
    static int _slot = MinSlot;
    // a new run must not write until saveandquit or the layer-end list picks a slot.
    static bool _slotArmed;
    internal static string ActiveSlot => "slot" + _slot;
    internal static bool SlotArmed => _slotArmed;

    static bool WriteToLoadRunPath = false;
    internal static void ReplacementForSaveGameWriteAllBytes(string path, byte[] bytes) {
        if (WriteToLoadRunPath) {
            path = SaveSystem.runToLoad;
            WriteToLoadRunPath = false;
        }

        File.WriteAllBytes(path, bytes);
    }

    public static void LoadSaveForBody(string saveSvFilePath, Body body) {
        if (PlayerCamera.main == null)
            throw new Exception("No world");
        if (body == null)
            throw new Exception("No body");

        var ogLocalBody = PlayerCamera.main.body;
        var ogRunToLoad = SaveSystem.runToLoad;
        try {
            if (!string.IsNullOrEmpty(saveSvFilePath) && File.Exists(saveSvFilePath)) {
                SaveSystem.loadedRun = true;
                PlayerCamera.main.body = body;
#if !RELEASE
                log.l($"Loading save file: {saveSvFilePath}");
#endif
                SaveSystem.runToLoad = saveSvFilePath;
                SavesystemPatch.ContextLoadingFile = saveSvFilePath;
                SaveSystem_LoadGame_MultiplayerPatch.LoadForced();

                if (body.TryGetNetPlayer(out var plr)) {
                    plr.ServerPlayerState.loaded_save = true;
                    PlayerCheckpoint.RestoreChip(plr);
                }
                PlayerCheckpoint.HarvestZeroIntRecipes();
            } else {
                log.warn($"LoadSaveForBody: SAVE FILE NOT FOUND FOR {DebugHelp.GetGameObjectFullDebugString(body)}");
            }
        } catch (Exception e) {
            log.error($"LoadSaveForBody: {DebugHelp.GetGameObjectFullDebugString(body)} {e}");
        } finally {
            SaveSystem.loadedRun = false;
            PlayerCamera.main.body = ogLocalBody;
            SaveSystem.runToLoad = ogRunToLoad;
            SavesystemPatch.ContextLoadingFile = null;
        }
    }
    public static void WriteSaveForBody(string saveSvFilePath, Body body) {
        if (PlayerCamera.main == null)
            throw new Exception("No world");
        if (body == null)
            throw new Exception("No body");


        var ogLocalBody = PlayerCamera.main.body;
        var ogRunToLoad = SaveSystem.runToLoad;
        try {
            WriteToLoadRunPath = true;
            PlayerCamera.main.body = body;
#if !RELEASE
            log.l($"WriteSaveForBody: {saveSvFilePath}");
#endif
            SaveSystem.runToLoad = saveSvFilePath;
            ContextWritingFile = saveSvFilePath;
            SaveSystem_SaveGame_MultiplayerPatch.SaveForced();
            
            if (File.Exists(saveSvFilePath) && body.TryGetNetBody(out NetBody nb) && nb != null && nb.IsPlayer)
                PlayerCheckpoint.StampCrafted(saveSvFilePath, nb.RecipesHasCrafterBefore);
            
        } catch (Exception e) {
            log.error($"WriteSaveForBody: {DebugHelp.GetGameObjectFullDebugString(body)} {e}");
        } finally {
            WriteToLoadRunPath = false;
            PlayerCamera.main.body = ogLocalBody;
            SaveSystem.runToLoad = ogRunToLoad;
            ContextWritingFile = null;
        }
    }





    internal static void ResetActiveSlot() {
        _slot = MinSlot;
        _slotArmed = false;
    }

    internal static bool TrySelectSlot(int slot) {
        if (slot < MinSlot || slot > MaxSlot)
            return false;
        _slot = slot;
        _slotArmed = true;
        return true;
    }

    // continue rows are mp_saves/slotN.sv. a dedicated save has no face file, so the folder name counts too.
    internal static void SelectSlotFromSavePath(string path) {
        if (string.IsNullOrEmpty(path))
            return;
        if (TryParseSlotName(Path.GetFileNameWithoutExtension(path), out int slot)
            || TryParseSlotName(Path.GetFileName(Path.GetDirectoryName(path)), out slot)) {
            _slot = slot;
            _slotArmed = true;
        }
    }

    internal static bool TryContinueSlot(string path, out int slot) {
        slot = 0;
        if (string.IsNullOrEmpty(path))
            return false;
        if (TryParseSlotName(Path.GetFileNameWithoutExtension(path), out slot))
            return true;
        return TryParseSlotName(Path.GetFileName(Path.GetDirectoryName(path)), out slot);
    }

    static bool TryParseSlotName(string name, out int slot) {
        slot = 0;
        if (string.IsNullOrEmpty(name) || name.Length <= 4 || !name.StartsWith("slot", StringComparison.Ordinal))
            return false;
        return int.TryParse(name.Substring(4), out slot) && slot >= MinSlot && slot <= MaxSlot;
    }
    internal const string ReservedHostSaveName = "HostTransfer";
    private const string ActiveMpSlotKey = "Together.ActiveMpSaveSlot";
    internal static string HostSaveFolder => Path.Combine(Application.persistentDataPath, "mp_host_save");
    private static bool HostSaveSelected => PlayerPrefs.GetString(ActiveMpSlotKey, "") == ReservedHostSaveName;
    // parent of the slot file and the slot folder. host transfer keeps its own tree.
    public static string mpsavefolder => HostSaveSelected && !InDebugMap ? HostSaveFolder : Path.Combine(Application.persistentDataPath, _mpsavefolder_name);
    internal static void SelectHostSave() { PlayerPrefs.SetString(ActiveMpSlotKey, ReservedHostSaveName); PlayerPrefs.Save(); UpdateLoadButton(); }
    internal static void SelectNormalSave() { PlayerPrefs.DeleteKey(ActiveMpSlotKey); PlayerPrefs.Save(); UpdateLoadButton(); }
    public static string mpdebugfolder => Path.Combine(Application.persistentDataPath, _mpdebugfolder_name);
    // true for the whole debug-map session. saves for that session stay out of mp_saves.
    internal static bool InDebugMap;
    // empty is the default slot at the root of mp_debug_save. a name is a folder under it.
    internal static string DebugMapName;
    // slot layout is the normal expedition. debug maps and a transferred host save keep their own trees.
    internal static bool UsesSlotLayout => !InDebugMap && !HostSaveSelected;
    internal static string SessionSaveFolder => UsesSlotLayout ? Path.Combine(mpsavefolder, ActiveSlot) : InDebugMap ? DebugFolder(DebugMapName) : HostSaveFolder;
    // the host's character. everyone else is a steam id file inside the slot folder.
    internal static string SlotFilePath => Path.Combine(mpsavefolder, ActiveSlot + ".sv");
    internal static string HeaderName => UsesSlotLayout ? "mp.json" : mpsaveheaderfile;
    // set around one vanilla SaveGame so the crafted-list stamp hits the file we just wrote.
    internal static string LastWrittenFile;
    // full path SaveGame should write. empty means the game's own guid name, inside the pinned folder.
    internal static string ForcedSaveFile;
    // the file TryLoadGame just applied. crafted-list reads use this, not the folder pin.
    internal static string ContextLoadingFile;
    internal static string ContextWritingFile;

    internal static bool IsSlotFace(ScavPlayer plr) {
        return UsesSlotLayout && plr != null && plr.IsLocal && !Net.IsDedicatedServer && !Plugin.cmd_start__is_dedicated_server;
    }


    internal static string PlayerSavePath(ScavPlayer plr) {
        if (plr == null)
            return null;
        if (!UsesSlotLayout)
            return Path.Combine(SessionSaveFolder, plr.GetPersistentId(), "save.sv");
        if (IsSlotFace(plr))
            return SlotFilePath;
        return Path.Combine(SessionSaveFolder, plr.GetPersistentId() + ".sv");
    }

    internal static string FileForPersistentId(string persistentId) {
        if (string.IsNullOrEmpty(persistentId))
            return null;
        foreach (var plr in ScavPlayer.BodyToPlayerDict.Values) {
            if (plr != null && plr.GetPersistentId() == persistentId)
                return PlayerSavePath(plr);
        }
        if (!UsesSlotLayout)
            return Path.Combine(SessionSaveFolder, persistentId, "save.sv");
        return Path.Combine(SessionSaveFolder, persistentId + ".sv");
    }

    internal static string HostSteamId() {
        foreach (var plr in ScavPlayer.BodyToPlayerDict.Values) {
            if (IsSlotFace(plr))
                return plr.GetPersistentId();
        }
        return "";
    }

    // the folder that holds mp.json (or the old mp_rules.json, if this run has not been saved since the move).
    internal static string ActiveExpeditionFolder() {
        if (File.Exists(Path.Combine(SessionSaveFolder, HeaderName)) || File.Exists(SlotFilePath))
            return SessionSaveFolder;
        if (Directory.Exists(SessionSaveFolder)) {
            foreach (string _ in Directory.GetFiles(SessionSaveFolder, "*.sv"))
                return SessionSaveFolder;
        }
        string legacy = Path.Combine(Application.persistentDataPath, "mp_save");
        if (File.Exists(Path.Combine(legacy, mpsaveheaderfile)) || File.Exists(Path.Combine(legacy, "save.sv")))
            return legacy;
        return SessionSaveFolder;
    }

    internal static string HeaderPath(string folder) {
        if (string.IsNullOrEmpty(folder))
            folder = SessionSaveFolder;
        string slot = Path.Combine(folder, HeaderName);
        if (File.Exists(slot))
            return slot;
        string rules = Path.Combine(folder, mpsaveheaderfile);
        if (File.Exists(rules))
            return rules;
        return slot;
    }


    // a save from before the slot layout. read it, do not write it back there.
    internal static string LegacyPlayerFile(ScavPlayer plr) {
        if (plr == null)
            return null;
        string root = Path.Combine(Application.persistentDataPath, "mp_save");
        string nested = Path.Combine(root, plr.GetPersistentId(), "save.sv");
        if (File.Exists(nested))
            return nested;
        if (plr.IsLocal) {
            string rootFile = Path.Combine(root, "save.sv");
            if (File.Exists(rootFile))
                return rootFile;
        }
        return null;
    }

    internal static string ResolvePlayerFile(ScavPlayer plr) {
        string path = PlayerSavePath(plr);
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
            return path;
        return LegacyPlayerFile(plr);
    }

    static void AdoptNewFile(string directory, HashSet<string> before, string dest) {
        string newest = null;
        DateTime newestTime = DateTime.MinValue;
        foreach (string file in Directory.GetFiles(directory, "*.sv")) {
            if (before.Contains(file) || string.Equals(file, dest, StringComparison.OrdinalIgnoreCase))
                continue;
            DateTime written = File.GetLastWriteTimeUtc(file);
            if (newest == null || written >= newestTime) {
                newest = file;
                newestTime = written;
            }
        }
        if (newest == null) {
            log.warn("Save wrote no new file in " + directory);
            return;
        }
        if (File.Exists(dest))
            File.Delete(dest);
        File.Move(newest, dest);
        foreach (string file in Directory.GetFiles(directory, "*.sv")) {
            if (!before.Contains(file) && !string.Equals(file, dest, StringComparison.OrdinalIgnoreCase))
                File.Delete(file);
        }
    }

    internal static bool ValidDebugMapName(string name) {
        if (string.IsNullOrEmpty(name) || name.Length > 32 || string.Equals(name, ReservedHostSaveName, StringComparison.OrdinalIgnoreCase))
            return false;
        for (int i = 0; i < name.Length; i++) {
            char c = name[i];
            bool letter = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
            bool digit = c >= '0' && c <= '9';
            if (!letter && !digit)
                return false;
        }
        return true;
    }

    //OG: PreRunScript.RefreshSaves V1.1.0
    public static int GetCharacter(string filePath) {
        byte[] compressed = File.ReadAllBytes(filePath);
        JObject obj = JObject.Parse(SaveSystem.Unzip(compressed));
        return SaveInt(obj["character"]);
    }

    internal static string DebugFolder(string name) {
        if (string.IsNullOrEmpty(name))
            return mpdebugfolder;
        return Path.Combine(mpdebugfolder, name);
    }

    internal static bool HasDebugSave(string name = null) {
        return File.Exists(Path.Combine(DebugFolder(name), "world_tiles.bin"));
    }

    internal static void DeleteDebugSave() {
        if (!Directory.Exists(mpdebugfolder))
            return;
        try {
            foreach (string file in Directory.GetFiles(mpdebugfolder))
                File.Delete(file);
            foreach (string dir in Directory.GetDirectories(mpdebugfolder)) {
                string folder = Path.GetFileName(dir);
                if (folder.StartsWith("STEAM_") || folder.StartsWith("NAME_"))
                    Directory.Delete(dir, true);
            }
        } catch (Exception e) {
            log.error($"DeleteDebugSave\n{e}");
        }
    }

    internal static void WriteDebugWorld() {
        if (WorldGeneration.world == null)
            return;
        string folder = SessionSaveFolder;
        try {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "world_tiles.bin"), SerializeWorldBlocks());
            if (FluidManager.main != null)
                File.WriteAllBytes(Path.Combine(folder, "world_fluid.bin"), SerializeWorldFluids());
            MapPoses.Write(folder);
            TpDoors.Write(folder);
            log.l("Debug map saved to " + folder);
        } catch (Exception e) {
            log.error($"WriteDebugWorld\n{e}");
        }
    }

    internal static void ReadDebugWorld() {
        string folder = SessionSaveFolder;
        try {
            string tiles = Path.Combine(folder, "world_tiles.bin");
            if (File.Exists(tiles))
                WorldMP.aaaaaaaaaaaaaaaaaaaaaaaaaaa = File.ReadAllBytes(tiles);
            string fluids = Path.Combine(folder, "world_fluid.bin");
            if (File.Exists(fluids))
                WorldMP.ccccccccccccccccccccccccccc = File.ReadAllBytes(fluids);
            MapPoses.Read(folder);
            TpDoors.Read(folder);
            log.l("Debug map read from " + folder);
        } catch (Exception e) {
            log.error($"ReadDebugWorld\n{e}");
        }
    }
    public static string vanillasavefolder => Application.persistentDataPath;
    public const string mpsaveheaderfile = "mp_rules.json";

    internal struct MpWorldPeek {
        public int biomeDepth;
        public int totalTraveled;
        public float lootRarity;
        public float trapRarity;
        public bool midlevel;
        public bool ok;
    }

    // mid-layer checkpoints store raw biomeDepth; layer-transition / vanilla SaveGame stores depth+1.
    internal static bool TryPeekMpWorldState(out MpWorldPeek peek) {
        peek = default;
        try {
            bool midlevel = false;
            string folder = ActiveExpeditionFolder();
            var rulespath = HeaderPath(folder);
            if (File.Exists(rulespath)) {
                var rules = JObject.Parse(File.ReadAllText(rulespath));
                if (rules.TryGetValue("LEVEL", out var lvl) && lvl != null && lvl.Type != JTokenType.Null)
                    midlevel = lvl.Value<bool>();
            }

            string savePath = UsesSlotLayout ? SlotFilePath : Path.Combine(folder, "save.sv");
            if (!File.Exists(savePath) && Directory.Exists(folder)) {
                foreach (string file in Directory.GetFiles(folder, "*.sv")) {
                    savePath = file;
                    break;
                }
            }
            if (!File.Exists(savePath) && Directory.Exists(folder)) {
                foreach (var dir in Directory.GetDirectories(folder)) {
                    var candidate = Path.Combine(dir, "save.sv");
                    if (File.Exists(candidate)) {
                        savePath = candidate;
                        break;
                    }
                }
            }
            if (!File.Exists(savePath)) {
                string legacy = Path.Combine(Application.persistentDataPath, "mp_save", "save.sv");
                if (File.Exists(legacy))
                    savePath = legacy;
            }
            if (!File.Exists(savePath))
                return false;

            var root = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(savePath)));
            if (root["biome"] == null)
                return false;

            int stored = (int)root["biome"];
            // mid-layer: raw depth. otherwise vanilla depth+1 → convert back.
            int depth = midlevel ? stored : Math.Max(0, stored - 1);
            if (WorldGeneration.world != null && WorldGeneration.world.amountOfLayers > 0)
                depth = Mathf.Clamp(depth, 0, WorldGeneration.world.amountOfLayers - 1);

            peek.biomeDepth = depth;
            peek.midlevel = midlevel;
            peek.totalTraveled = root["totalTraveled"] != null ? (int)root["totalTraveled"] : 0;
            peek.lootRarity = root["lootRarity"] != null ? (float)root["lootRarity"] : 1f;
            peek.trapRarity = root["trapRarity"] != null ? (float)root["trapRarity"] : 1f;
            peek.ok = true;
            return true;
        } catch (Exception e) {
            log.warn($"TryPeekMpWorldState: {e.Message}");
            return false;
        }
    }

    internal static void ApplyPeekedWorldState(WorldGeneration world, in MpWorldPeek peek) {
        if (world == null || !peek.ok)
            return;
        world.debugStartDepth = peek.biomeDepth;
        world.biomeDepth = peek.biomeDepth;
        if (peek.totalTraveled > 0)
            world.totalTraveled = peek.totalTraveled;
        if (peek.lootRarity > 0f)
            world.lootRarityMultiplier = peek.lootRarity;
        if (peek.trapRarity > 0f)
            world.trapRarityMultiplier = peek.trapRarity;
    }

    public static bool ShouldDoMP() {
        return Net.IsRunning || Multiplayer.instance != null;
    }

    //Only makes difference in PrerunScript.RefreshSaves
    public static string ReplacementFor_Application_persistentDataPath() {
        if (ShouldDoMP()) {
            var path = Path.Combine(Application.persistentDataPath, _mpsavefolder_name);
            Directory.CreateDirectory(path);
            return path;
        }
        return Application.persistentDataPath;
    }

    public static bool HasAnySaveFile() {
        return HasVanillaSaveFile() || HasMultiplayerSaveFile();
    }
    public static bool HasOnlyVanillaSaveFile() {
        return HasVanillaSaveFile() && !HasMultiplayerSaveFile();
    }
    public static bool HasVanillaSaveFile() {
        return File.Exists(vanillasavefolder + "\\save.sv");
    }
    public static bool HasMultiplayerSaveFile() {
        if (UsesSlotLayout) {
            if (File.Exists(SlotFilePath))
                return true;
            if (File.Exists(Path.Combine(SessionSaveFolder, "mp.json")))
                return true;
            if (Directory.Exists(SessionSaveFolder)) {
                foreach (string _ in Directory.GetFiles(SessionSaveFolder, "*.sv"))
                    return true;
            }
            string legacy = Path.Combine(Application.persistentDataPath, "mp_save");
            if (File.Exists(Path.Combine(legacy, "save.sv")))
                return true;
            if (!Directory.Exists(legacy))
                return false;
            foreach (var dir in Directory.GetDirectories(legacy)) {
                if (File.Exists(Path.Combine(dir, "save.sv")))
                    return true;
            }
            return false;
        }
        if (File.Exists(mpsavefolder + "\\save.sv"))
            return true;
        if (!Directory.Exists(mpsavefolder))
            return false;
        foreach (var dir in Directory.GetDirectories(mpsavefolder)) {
            if (File.Exists(Path.Combine(dir, "save.sv")))
                return true;
        }
        return false;
    }

    public static void UpdateLoadButton() {
        if (Util.IsInMainMenu()) {
            var prs = PreRunScript.instance;
            if (prs != null) {
                prs.loadButton.interactable = !Net.IsRunning || Net.IsServer;
            }
        }
    }

    internal static string GetTheOnePersistentDataPathWithSaveFile() {

        if (InDebugMap)
            return SessionSaveFolder;
        if (Net.IsRunning && (HostSaveSelected || HasMultiplayerSaveFile())) {
            return mpsavefolder;
        } else {
            return Application.persistentDataPath;
        }
    }
    internal static string GetPersistentDataPathToSave() {
        if (InDebugMap)
            return SessionSaveFolder;
        if (Net.IsRunning) {
            return mpsavefolder;
        } else {
            return Application.persistentDataPath;
        }
    }
    internal static void DeleteMPSave() {
        PendingLoadMpSave = false;
        PlayerCheckpoint.ClearBlueprints();
    }




    // the continue list asks the save folder for *.sv. while this mod is loaded that list is the
    // expedition slots. with the mod disabled the game lists the solo files in the root again.
    internal static string[] ContinueRunFiles() {
        var found = new List<string>();
        try {
            if (UsesSlotLayout) {
                if (Directory.Exists(mpsavefolder)) {
                    foreach (string file in Directory.GetFiles(mpsavefolder, "*.sv"))
                        found.Add(file);
                }
                if (found.Count == 0 && Directory.Exists(SessionSaveFolder)) {
                    string[] bodies = Directory.GetFiles(SessionSaveFolder, "*.sv");
                    if (bodies.Length > 0)
                        found.Add(bodies[0]);
                }
            } else {
                string shared = Path.Combine(SessionSaveFolder, "save.sv");
                if (File.Exists(shared))
                    found.Add(shared);
            }
        } catch (Exception e) {
            log.warn("ContinueRunFiles: " + e.Message);
        }
        return found.ToArray();
    }


    // a missing field is a null token. the explicit cast throws, which the continue menu draws as a corrupted row.
    public static int SaveInt(JToken token) {
        if (token == null || token.Type == JTokenType.Null)
            return 0;
        return (int)token;
    }

    public static float SaveFloat(JToken token) {
        if (token == null || token.Type == JTokenType.Null)
            return 0f;
        return (float)token;
    }

    public static double SaveDouble(JToken token) {
        if (token == null || token.Type == JTokenType.Null)
            return 0d;
        return (double)token;
    }

    public static bool SaveBool(JToken token) {
        if (token == null || token.Type == JTokenType.Null)
            return false;
        return (bool)token;
    }

    internal static IEnumerable<CodeInstruction> TranspileNullableSaveCasts(IEnumerable<CodeInstruction> instructions) {
        var codes = new List<CodeInstruction>(instructions);
        for (int i = 0; i < codes.Count; i++) {
            if (codes[i].opcode != OpCodes.Call || !(codes[i].operand is MethodInfo method))
                continue;
            if (method.DeclaringType != typeof(JToken) || method.Name != "op_Explicit")
                continue;
            MethodInfo replacement = null;
            if (method.ReturnType == typeof(int))
                replacement = AccessTools.Method(typeof(SavesystemPatch), nameof(SaveInt));
            else if (method.ReturnType == typeof(float))
                replacement = AccessTools.Method(typeof(SavesystemPatch), nameof(SaveFloat));
            else if (method.ReturnType == typeof(double))
                replacement = AccessTools.Method(typeof(SavesystemPatch), nameof(SaveDouble));
            else if (method.ReturnType == typeof(bool))
                replacement = AccessTools.Method(typeof(SavesystemPatch), nameof(SaveBool));
            if (replacement != null)
                codes[i].operand = replacement;
        }
        return codes;
    }

    // empty ForcedSaveFile keeps the game's guid name, still inside the pinned folder.
    public static string SaveFilePath() {
        return ReplacementFor_Application_persistentDataPath() + "\\" + Guid.NewGuid().ToString() + ".sv";
    }

    internal static IEnumerable<CodeInstruction> TranspilerToReplaceTheApplicationPath(IEnumerable<CodeInstruction> instructions) {

        var codes = new List<CodeInstruction>(instructions);

        for (int i = 0; i < instructions.Count(); i++) {
            var code = codes[i];
            if (code.ToString().ContainsOrdinal("get_persistentDataPath")) {
                code.operand = AccessTools.Method(typeof(SavesystemPatch), nameof(SavesystemPatch.ReplacementFor_Application_persistentDataPath));
            }
        }

        return instructions;
    }

    internal static IEnumerable<CodeInstruction> TranspileSaveFileName(IEnumerable<CodeInstruction> instructions) {
        var codes = new List<CodeInstruction>(instructions);

        var replacement = AccessTools.Method(typeof(SavesystemPatch), nameof(SavesystemPatch.ReplacementForSaveGameWriteAllBytes));

        string patchSuccess = null;

        for (int i = codes.Count / 2; i < codes.Count; i++) {
            var ci = codes[i];
            if (ci.opcode == OpCodes.Call && ci.operand is MethodInfo mi
                && mi.Name == nameof(File.WriteAllBytes)
                && mi.DeclaringType == typeof(File)
            ) {
                ci.operand = replacement;
                patchSuccess = "Success";
            }
        }
        if (patchSuccess == null) {
            Plugin.log?.LogError($"{typeof(SaveSystem_SaveGame_MultiplayerPatch).Name} Transpiler Failed!");
        }

        return instructions;
    }

    internal static IEnumerable<CodeInstruction> StripSaveDelete(IEnumerable<CodeInstruction> instructions) {
        var delete = AccessTools.Method(typeof(File), nameof(File.Delete), new Type[] { typeof(string) });
        var codes = new List<CodeInstruction>(instructions);
        for (int i = 0; i < codes.Count; i++) {
            if (delete != null && codes[i].Calls(delete))
                codes[i] = new CodeInstruction(OpCodes.Pop);
        }
        return codes;
    }



    #region SERIALIZERS

    public static WorldGeneration world => WorldGeneration.world;
    //public static Traverse worldBlocks_field => Traverse.Create(WorldGeneration.world).Field("worldBlocks");
    //public static ushort[,] worldBlocks => (ushort[,])worldBlocks_field.GetValue();
    public static ushort[,] worldBlocks => WorldGeneration.world.worldBlocks;
    public static byte[,] fluid => FluidManager.main.fluid;


    public static byte[] SerializeWorldBlocks() {
        var byteblocks = new byte[world.width * world.height];

        var blocks = worldBlocks;
        // flatten the 2d array
        // and convert to bytes cuz the block ids are far from going above 255


        for (int y = 0; y < world.height; y++) {
            for (int x = 0; x < world.width; x++) {
                byteblocks[y * world.height + x] = (byte)blocks[x, y];
            }
        }

        byteblocks = Util.Compress(byteblocks);

        //var base64 = Convert.ToBase64String(byteblocks);
        //
        //Plugin.log.LogInfo($"TEMP DEV: Compressed map data size: {base64.Length}\n#################################\n{base64}\n#################################");
        //
        //return base64;
        return byteblocks;
    }


    public static void DeserializeWorldBlocks(in byte[] mapdata) {
        try {
            var mapblocks = Util.Decompress(mapdata);

            var blocks = worldBlocks;
            for (int y = 0; y < world.height; y++) {
                for (int x = 0; x < world.width; x++) {
                    blocks[x, y] = (ushort)mapblocks[y * world.height + x];
                }
            }

            world.UpdateWorld();
        } catch (Exception e) {
            log.error($"Failed to load map blocks: {e}");
        }
    }



    public static byte[] SerializeWorldFluids() {
        var bytefluids = new byte[world.width * world.height];

        var f = fluid;
        // flatten the 2d array
        // and convert to bytes cuz the block ids are far from going above 255


        for (int y = 0; y < world.height; y++) {
            for (int x = 0; x < world.width; x++) {
                bytefluids[y * world.height + x] = (byte)f[x, y];
            }
        }

        bytefluids = Util.Compress(bytefluids);

        return bytefluids;
    }


    public static void DeserializeWorldFluids(in byte[] mapdata) {
        try {
            var mapfluidss = Util.Decompress(mapdata);

            var f = fluid;
            for (int y = 0; y < world.height; y++) {
                for (int x = 0; x < world.width; x++) {
                    f[x, y] = (byte)mapfluidss[y * world.height + x];
                }
            }

            world.UpdateWorld();
        } catch (Exception e) {
            log.error($"Failed to load map fluid: {e}");
        }
    }



#if !RELEASE
    public static byte[] SerializeWorldObjects() {

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);



        return new byte[0];
    }
#endif


    #endregion




}


