using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Steamworks;
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;

namespace Together {

    // Rules plus the lobby listing. Lives next to the dedicated shortcut.
    static class DedicatedSettings {
        const string KeyName = "name";
        const string KeyDescription = "description";
        const string KeyType = "type";
        const string KeyRules = "rules";

        // Used when Dedicated/settings.json is missing. Matches the headless preset we ship with.
        const string DefaultSettingsJson = @"{
  ""name"": ""Headless Server Test"",
  ""description"": """",
  ""type"": ""public"",
  ""rules"": {
    ""sv_cheats"": true,
    ""AllowClientCheatCommands"": false,
    ""PLAYER_COUNT_LIMIT"": 50,
    ""ShowPlayerDirections"": true,
    ""EnableNametags"": true,
    ""EnableStatusIcons"": true,
    ""UnchippedHideNametags"": true,
    ""EnableChatbox"": true,
    ""OnlyProximityChat"": false,
    ""UnchippedProximityChat"": true,
    ""UnchippedIsIndividual"": true,
    ""ConsentForFeeding"": true,
    ""ScatterMinGroupSize"": 0,
    ""ScatterPunishDistance"": 0.0,
    ""LayerFinishPlrPercent"": 25,
    ""LayerFinishKeepXOffset"": true,
    ""StragglerRadlinePercent"": 100,
    ""RadlineExtraDamage"": true,
    ""NoInventoryLock"": false,
    ""EnableSleep"": true,
    ""EnableTimeManipulation"": false,
    ""SpeechImpairedChat"": true,
    ""HearingLossChat"": true,
    ""SpeechImpairedVC"": true,
    ""HearingLossVC"": true,
    ""MindwipeDisablesChat"": false,
    ""DeadTextchat"": true,
    ""DeadVoicechat"": true,
    ""SleepingMute"": false,
    ""TrackPlayerDeaths"": true,
    ""Permadeath"": false,
    ""ReviveOnNextLevel"": true,
    ""ReviveFromTrader"": true,
    ""TraderReviveAsSpecies"": false,
    ""RespawnKeepInventory"": true,
    ""RespawnKeepSkills"": false,
    ""AllowSpectatorFreecam"": true,
    ""AllowPush"": true,
    ""ThrowFriends"": true,
    ""AlwaysAllowCarry"": true,
    ""RagdollImpact"": true,
    ""PiggybackMaxStack"": 50,
    ""PiggybackWeightMultiplier"": 0.0,
    ""MinigameMaxPlayers"": 50,
    ""SpectateWhileUnconscious"": false,
    ""EnableMP3Sync"": true,
    ""VoicechatQuality"": 4,
    ""VoicechatEnabled"": true,
    ""ProximityHearDistance"": 55.0,
    ""CharacterYapPublic"": true,
    ""Teams"": false,
    ""PVP"": false,
    ""PVPCombatDismember"": true,
    ""PVPMoodDebuff"": 0.5,
    ""PVPDamageMultiplier"": 1.0,
    ""LateJoinAllowed"": true,
    ""LobbyTimeoutSeconds"": 10.0,
    ""LateJoinSpectate"": false,
    ""SpawnOnPlayer"": true,
    ""AmputateHealthyPlayers"": true,
    ""AllowGloballyBannedPlayers"": false,
    ""AdditionalBrainRegen"": 2.0,
    ""AdditionalHealthRegen"": 1.0,
    ""AdditionalHealthDecay"": 1.0,
    ""CargoClearsHollow"": true,
    ""LastStandAllowed"": true,
    ""TeammateListUsesRange"": true,
    ""TeammateListDisabled"": false,
    ""SelfharmWitnessMoodDebuff"": 3.0,
    ""SavePlayerState"": true,
    ""SavePlayerInventory"": true,
    ""SavePlayerPosition"": true,
    ""DebugWorldSaveSystem"": false,
    ""AutoContinue"": true,
    ""AutoMinPlrsToStart"": 2,
    ""AutoExitWhenAllDied"": true,
    ""AutoExitWhenAllLeft"": true
  }
}";

        static string _path;
        static DateTime _seen;
        static bool _ready;

        public static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "Together", "Dedicated");

        // settings.json. An existing file is left alone.
        public static void EnsureFiles() {
            try {
                Directory.CreateDirectory(Folder);
                string settings = Path.Combine(Folder, "settings.json");
                if (!File.Exists(settings))
                    File.WriteAllText(settings, DefaultSettingsJson);
            } catch (Exception e) {
                Plugin.log?.LogWarning("Dedicated folder was not prepared: " + e.Message);
            }
        }

        // Headless child reads this file. Keep existing rules; only sync listing fields from the launcher UI.
        public static void WriteLaunchFile() {
            EnsureFiles();
            _path = Path.Combine(Folder, "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            int typeNum = UIMainMenu._STEAM_CHOSEN_LOBBYTYPE;
            Plugin.cmd_start__steam_lobby_type = typeNum == 0 ? "private" : typeNum == 1 ? "friendsonly" : "public";
            try {
                string text = File.Exists(_path) ? File.ReadAllText(_path) : DefaultSettingsJson;
                if (!TryRead(text, out string name, out string description, out string type, out MultiplayerGameRules rules)) {
                    text = DefaultSettingsJson;
                    if (!TryRead(text, out name, out description, out type, out rules))
                        throw new InvalidDataException("Default dedicated settings are invalid.");
                }
                string launchName = Net.MyServerInfo.name;
                if (!string.IsNullOrEmpty(launchName) && ValidName(launchName))
                    name = launchName;
                string launchDesc = Net.MyServerInfo.description ?? "";
                if (ValidDescription(launchDesc))
                    description = launchDesc;
                type = Plugin.cmd_start__steam_lobby_type;
                File.WriteAllText(_path, Dump(name, description, type, rules));
            } catch (Exception e) {
                Plugin.log?.LogWarning("Dedicated launch settings were not written: " + e.Message);
                File.WriteAllText(_path, DefaultSettingsJson);
            }
        }

        public static void Open(Action<string> write) {
            EnsureFiles();
            _path = Path.Combine(Folder, "settings.json");
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                if (!File.Exists(_path)) {
                    File.WriteAllText(_path, DefaultSettingsJson);
                } else if (!TryApply(File.ReadAllText(_path), write, false)) {
                    write("New settings invalid! Save rejected.");
                }
                _seen = File.GetLastWriteTimeUtc(_path);
                _ready = true;
                Process.Start(new ProcessStartInfo(_path) { UseShellExecute = true });
                write("settings " + _path);
            } catch (Exception e) {
                write("settings file was not opened: " + e.Message);
            }
        }

        public static void Tick(Action<string> write) {
            if (!_ready || string.IsNullOrEmpty(_path) || !File.Exists(_path))
                return;
            DateTime writeTime;
            try {
                writeTime = File.GetLastWriteTimeUtc(_path);
            } catch (Exception) {
                return;
            }
            if (writeTime == _seen)
                return;
            string text;
            try {
                text = File.ReadAllText(_path);
            } catch (IOException) {
                return;
            }
            _seen = writeTime;
            if (!TryApply(text, write, true))
                write("New settings invalid! Save rejected.");
        }

        // Dedicated/headless always starts a fresh expedition, never Resume Expedition.
        public static void ForceFreshRun() {
            if (!Plugin.cmd_start__is_dedicated_server && !Net.IsDedicatedServer)
                return;
            SavesystemPatch.PendingLoadMpSave = false;
            SaveSystem.loadedRun = false;
            SavesystemPatch.DeleteMPSave();
            SavesystemPatch.TrySelectSlot(SavesystemPatch.MinSlot);
        }

        static bool TryApply(string text, Action<string> write, bool announce) {
            if (!TryRead(text, out string name, out string description, out string type, out MultiplayerGameRules rules))
                return false;
            int typeNum = type == "public" ? 2 : type == "friendsonly" ? 1 : 0;
            if (KSteam.IS_IN_LOBBY) {
                ELobbyType lobby = KSteam.NumToLobbyType(typeNum);
                if (!SteamMatchmaking.SetLobbyType(KSteam.CURRENT_LOBBY.lobby_steamID, lobby))
                    return false;
            }
            UIMainMenu._STEAM_CHOSEN_LOBBYTYPE = typeNum;
            Plugin.cmd_start__steam_lobby = true;
            Plugin.cmd_start__steam_lobby_type = type;
            Multiplayer.rules = rules;
            Multiplayer.ApplyGameRules();
            Multiplayer.SetServerName(name);
            Multiplayer.SetServerDescription(description);
            if (KSteam.IS_IN_LOBBY)
                KSteam.Server_UpdateLobbyData();
            if (announce)
                write("Settings applied.");
            return true;
        }

        static string Dump(string name, string description, string type, MultiplayerGameRules rules) {
            if (type != "public" && type != "friendsonly" && type != "private")
                type = "public";
            if (string.IsNullOrEmpty(name))
                name = "Dedicated";
            var obj = new JObject {
                [KeyName] = name,
                [KeyDescription] = description ?? "",
                [KeyType] = type,
                [KeyRules] = RulesObject(rules),
            };
            return obj.ToString(Formatting.Indented);
        }

        static JObject RulesObject(MultiplayerGameRules rules) {
            var obj = new JObject();
            foreach (FieldInfo field in Fields()) {
                object value = field.GetValue(rules);
                obj[field.Name] = value == null ? JValue.CreateNull() : JToken.FromObject(value);
            }
            return obj;
        }

        static bool TryRead(string text, out string name, out string description, out string type, out MultiplayerGameRules rules) {
            name = null;
            description = null;
            type = null;
            rules = new MultiplayerGameRules();
            JObject obj;
            try {
                obj = JObject.Parse(text);
            } catch (Exception) {
                return false;
            }
            if (!obj.TryGetValue(KeyName, out JToken nameToken) || nameToken.Type != JTokenType.String
                || !obj.TryGetValue(KeyDescription, out JToken descToken) || descToken.Type != JTokenType.String
                || !obj.TryGetValue(KeyType, out JToken typeToken) || typeToken.Type != JTokenType.String
                || !obj.TryGetValue(KeyRules, out JToken rulesToken) || rulesToken.Type != JTokenType.Object)
                return false;
            name = nameToken.Value<string>() ?? "";
            description = descToken.Value<string>() ?? "";
            if (!ValidName(name) || !ValidDescription(description) || !TryType(typeToken.Value<string>(), out type))
                return false;
            return TryRules((JObject)rulesToken, out rules);
        }

        static bool ValidName(string name) {
            return name.Length > 0
                && name.Length <= Net.MAX_SERVER_NAME_LENGTH
                && Multiplayer.SanitizeTextInputAllowSpaces(name) == name;
        }

        static bool ValidDescription(string description) {
            if (description.Length > Net.MAX_SERVER_DESC_LENGTH)
                return false;
            int lines = 0;
            for (int i = 0; i < description.Length; i++) {
                if (description[i] == '\n')
                    lines++;
            }
            return lines <= Net.MAX_SERVER_DESC_NEWLINES;
        }

        static bool TryType(string raw, out string type) {
            string s = (raw ?? "").Trim().ToLowerInvariant();
            if (s == "public") {
                type = "public";
                return true;
            }
            if (s == "friendsonly" || s == "friends" || s == "friends only") {
                type = "friendsonly";
                return true;
            }
            if (s == "private" || s == "invite" || s == "inviteonly" || s == "invite only") {
                type = "private";
                return true;
            }
            type = null;
            return false;
        }

        // Missing keys keep MultiplayerGameRules defaults so older settings.json files still load.
        static bool TryRules(JObject obj, out MultiplayerGameRules rules) {
            rules = new MultiplayerGameRules();
            FieldInfo[] fields = Fields();
            object box = rules;
            foreach (FieldInfo field in fields) {
                if (!obj.TryGetValue(field.Name, out JToken token))
                    continue;
                if (!TryConvert(field, token, out object value))
                    return false;
                try {
                    field.SetValue(box, value);
                } catch (Exception) {
                    return false;
                }
            }
            rules = (MultiplayerGameRules)box;
            return true;
        }

        static bool TryConvert(FieldInfo field, JToken token, out object value) {
            value = null;
            Type type = field.FieldType;
            try {
                if (type == typeof(bool)) {
                    if (token.Type != JTokenType.Boolean)
                        return false;
                    value = token.Value<bool>();
                    return true;
                }
                if (token.Type != JTokenType.Integer && token.Type != JTokenType.Float)
                    return false;
                double number = token.Value<double>();
                if (double.IsNaN(number) || double.IsInfinity(number))
                    return false;
                if (type == typeof(float)) {
                    var limit = field.GetCustomAttribute<MultiplayerRuleFloatAttribute>();
                    if (limit != null && (number < limit.mi || number > limit.ma))
                        return false;
                    value = (float)number;
                    return true;
                }
                if (number != Math.Truncate(number))
                    return false;
                if (type == typeof(byte)) {
                    if (number < 0 || number > 255)
                        return false;
                    var limit = field.GetCustomAttribute<MultiplayerRuleByteAttribute>();
                    if (limit != null && (number < limit.min || number > limit.limit))
                        return false;
                    value = (byte)number;
                    return true;
                }
                if (type == typeof(ushort)) {
                    if (number < 0 || number > ushort.MaxValue)
                        return false;
                    value = (ushort)number;
                    return true;
                }
                if (type == typeof(int)) {
                    if (number < int.MinValue || number > int.MaxValue)
                        return false;
                    value = (int)number;
                    return true;
                }
            } catch (Exception) {
                return false;
            }
            return false;
        }

        static FieldInfo[] Fields() {
            return typeof(MultiplayerGameRules).GetFields(BindingFlags.Instance | BindingFlags.Public);
        }
    }
}
