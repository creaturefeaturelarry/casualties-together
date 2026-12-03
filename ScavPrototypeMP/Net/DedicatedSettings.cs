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

        static string _path;
        static DateTime _seen;
        static bool _ready;

        const string LauncherBat =
            "@echo off\r\n"
            + "setlocal EnableExtensions\r\n"
            + "cd /d \"%~dp0\"\r\n"
            + "REM This folder is BepInEx\\plugins\\Together\\Dedicated. The game is four levels up.\r\n"
            + "set \"ROOT=%~dp0..\\..\\..\\..\"\r\n"
            + "set \"EXE=%ROOT%\\CasualtiesUnknown.exe\"\r\n"
            + "set \"BOOT=%ROOT%\\CasualtiesUnknown_Data\\boot.config\"\r\n"
            + "if exist \"%EXE%\" goto exe_ok\r\n"
            + "echo Full game exe not found:\r\n"
            + "echo %EXE%\r\n"
            + "pause\r\n"
            + "exit /b 1\r\n"
            + "\r\n"
            + ":exe_ok\r\n"
            + "REM Drop the single-instance lock so the normal game can stay open beside this server.\r\n"
            + "if not exist \"%BOOT%\" goto launch\r\n"
            + "findstr /v /b /c:\"single-instance=\" \"%BOOT%\" > \"%BOOT%.tmp\"\r\n"
            + "if exist \"%BOOT%.tmp\" move /y \"%BOOT%.tmp\" \"%BOOT%\" >nul\r\n"
            + "\r\n"
            + ":launch\r\n"
            + "echo Starting the dedicated server.\r\n"
            + "echo.\r\n"
            + "echo Do not use the Steam shortcut. It only focuses this server.\r\n"
            + "echo Start the game from this file instead:\r\n"
            + "echo %EXE%\r\n"
            + "echo.\r\n"
            + "start \"CU Dedicated\" /D \"%ROOT%\" \"%EXE%\" -batchmode -logFile \"%~dp0dedicated.log\" --mp-startserver --mp-hoststeam public --mp-immidiate-start\r\n"
            + "echo The server console will say what to type in the IP/port box.\r\n"
            + "pause\r\n";

        public static string Folder => Path.Combine(BepInEx.Paths.PluginPath, "Together", "Dedicated");

        // settings.json and the desktop launcher. Existing files are left alone.
        public static void EnsureFiles() {
            try {
                Directory.CreateDirectory(Folder);
                string settings = Path.Combine(Folder, "settings.json");
                if (!File.Exists(settings))
                    File.WriteAllText(settings, Dump());
                string bat = Path.Combine(Folder, "Start Dedicated.bat");
                if (!File.Exists(bat))
                    File.WriteAllText(bat, LauncherBat);
            } catch (Exception e) {
                Plugin.log?.LogWarning("Dedicated folder was not prepared: " + e.Message);
            }
        }

        public static void WriteLaunchFile() {
            EnsureFiles();
            _path = Path.Combine(Folder, "settings.json");
            Directory.CreateDirectory(Path.GetDirectoryName(_path));
            int typeNum = UIMainMenu._STEAM_CHOSEN_LOBBYTYPE;
            Plugin.cmd_start__steam_lobby_type = typeNum == 0 ? "private" : typeNum == 1 ? "friendsonly" : "public";
            File.WriteAllText(_path, Dump());
        }

        public static void Open(Action<string> write) {
            EnsureFiles();
            _path = Path.Combine(Folder, "settings.json");
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                if (!File.Exists(_path)) {
                    File.WriteAllText(_path, Dump());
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

        static string Dump() {
            string type = Plugin.cmd_start__steam_lobby_type;
            if (type != "public" && type != "friendsonly" && type != "private")
                type = "public";
            string name = Net.MyServerInfo.name;
            if (string.IsNullOrEmpty(name))
                name = "Dedicated";
            var obj = new JObject {
                [KeyName] = name,
                [KeyDescription] = Net.MyServerInfo.description ?? "",
                [KeyType] = type,
                [KeyRules] = RulesObject(Multiplayer.rules),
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
            rules = Multiplayer.rules;
            JObject obj;
            try {
                obj = JObject.Parse(text);
            } catch (Exception) {
                return false;
            }
            if (obj.Count != 4 || !obj.TryGetValue(KeyName, out JToken nameToken) || nameToken.Type != JTokenType.String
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

        static bool TryRules(JObject obj, out MultiplayerGameRules rules) {
            rules = Multiplayer.rules;
            FieldInfo[] fields = Fields();
            if (obj.Count != fields.Length)
                return false;
            object box = rules;
            foreach (FieldInfo field in fields) {
                if (!obj.TryGetValue(field.Name, out JToken token))
                    return false;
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
