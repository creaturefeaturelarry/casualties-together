using BepInEx.Configuration;
using CasualtiesTogetherUtils;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.Burst.Intrinsics;
using Unity.VisualScripting;
using Unity.VisualScripting.Antlr3.Runtime;
using UnityEngine;
using UnityEngine.Events;

namespace Together;



[HarmonyPatch(typeof(Locale), nameof(Locale.LoadLanguage))]
static class Locale_LoadLanguage_MultiplayerPatch {
    static void Postfix() {
        Lang.InternalLoadAllLocalePaths();

    }
}
[HarmonyPatch(typeof(Locale), nameof(Locale.ChangeLanguage))]
static class Locale_ChangeLanguage_MultiplayerPatch {
    static bool Prefix() {
        if (Util.IsInMainMenu() && !Net.IsRunning) {
            return true;
        }
        Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get("fail_ingame_or_connected"));
        return false;
    }
}






public static class Lang {
    public static readonly UnityEvent OnRecache = new();

    static bool ShouldLoadLocaleFromFile = true;

    internal static Dictionary<string, string> EN = null;

    internal static Dictionary<string, Dictionary<string, string>> dict = new();

    internal static string cachedLocaleName = "EN";
    internal static Dictionary<string, string> cachedLocale = null; // If cache was unsuccesfull it stays null

    static HashSet<string> failed = new();

    static ConfigEntry<string> languageConfig;
    static string selectedLocale = "";
    static string[] availableLocales;

    internal static void InitializeLanguageConfig(ConfigFile config) {
        languageConfig = config.Bind("Localization", "Language", "auto", new ConfigDescription(
            "Multiplayer mod language. auto follows the game's language. The in-game selector only saves when you click Save or Reset to Defaults.",
            new AcceptableValueList<string>(new[] { "auto" }.Concat(AvailableLocales).ToArray())));
        selectedLocale = languageConfig.Value == "auto" ? "" : languageConfig.Value;
    }

    // Keep the menu's live preview separate: BepInEx normally saves ConfigEntry changes immediately.
    internal static string SelectedLocale => selectedLocale;

    internal static bool IsSelectedLocaleSaved {
        get {
            if (languageConfig == null)
                return true;
            var savedLocale = String.IsNullOrEmpty(SelectedLocale) ? "auto" : SelectedLocale;
            return String.Equals(languageConfig.Value, savedLocale, StringComparison.Ordinal);
        }
    }

    internal static string CurrentLocale => String.IsNullOrEmpty(SelectedLocale) ? Locale.currentLangName ?? "EN" : SelectedLocale;

    internal static string[] AvailableLocales => availableLocales ??= dict.Keys
        .OrderBy(locale => locale == "EN" ? 0 : 1)
        .ThenBy(locale => locale, StringComparer.Ordinal)
        .ToArray();

    internal static string GetLocaleDisplayName(string locale) {
        // Read each language's own name, not its translation in the currently selected language.
        if (dict.TryGetValue(locale, out var language) && language.TryGetValue("language_name", out var name) && !String.IsNullOrEmpty(name))
            return name + " (" + locale + ")";
        return locale;
    }

    internal static void SetSelectedLocale(string locale) {
        locale ??= "";
        if (String.IsNullOrEmpty(locale) || dict.ContainsKey(locale))
            selectedLocale = locale;
        CacheLocale(selectedLocale);
    }

    internal static bool SaveSelectedLocale() {
        if (languageConfig == null)
            return false;
        try {
            languageConfig.Value = String.IsNullOrEmpty(SelectedLocale) ? "auto" : SelectedLocale;
            languageConfig.ConfigFile.Save();
            return IsSelectedLocaleSaved;
        } catch (Exception e) {
            log.error("Lang.SaveSelectedLocale: " + e.ToString());
            return false;
        }
    }

    internal static string GetEN(string key) {
        if (EN != null && EN.TryGetValue(key, out var value))
            return value;
        return null;
    }

    internal const string localePrefixTag = "casualtiestogether_";
    public static string Get(in string key, in bool allow_null_result = false) {

        string result = null;
        var locale = CurrentLocale;

        if (dict.TryGetValue(locale, out var lang))
            if (lang.TryGetValue(key, out result) && String.IsNullOrEmpty(result))
                result = null;

        var nkey = localePrefixTag + key;
        // Game-provided mod translations must not override an independently selected language.
        if ((String.IsNullOrEmpty(SelectedLocale) || locale == Locale.currentLangName) && Locale.currentLang?.other != null) {
            if (Locale.currentLang.other.TryGetValue(nkey, out var v) && !String.IsNullOrEmpty(v)) {
                return v;
            } else {
                if (result != null) {
                    return result;
                }
                if (!failed.Contains(nkey)) {
                    failed.Add(nkey);
                    var en = GetEN(key);
                    if (String.IsNullOrEmpty(en)) {
                        if (!allow_null_result)
                            log.error($"Lang: Failed to get {locale} translation for \"{nkey}\"");
                    } else {
                        log.error($"Lang: Failed to get {locale} translation for \"{nkey}\" -> OG: \"{en}\"");
                    }
                }
            }
        }


        if (result == null) {
            if (EN.TryGetValue(key, out result) && !String.IsNullOrEmpty(result))
                return result;
            if (!allow_null_result) {
                result = "ERROR_NO_LOCALE_" + locale + "_" + nkey; 
            }
        }

        return result;
    }
    public static bool TryGet(in string key, out string text) {
        text = Get(key,true);
        return text != null;
    }
    public static string GetNoError(in string key) {
        return Get(key, true) ?? key;
    }

    public const string MSG_TYPE_DEF_SEPARATOR = "$\r";
    public const string TRANSLATION_KEY_MSG_MARK = "T" + MSG_TYPE_DEF_SEPARATOR;
    const string FORMATTED_MSG_MARK = "F" + MSG_TYPE_DEF_SEPARATOR;

    public readonly struct MessageArgument {
        internal readonly string Text;
        internal readonly bool IsMessage;

        internal MessageArgument(string text, bool isMessage) {
            Text = text;
            IsMessage = isMessage;
        }

        public static implicit operator MessageArgument(string text) => new MessageArgument(text, false);
    }

    // Only explicitly marked arguments may be interpreted as nested localization messages.
    public static MessageArgument NestedMsg(string message) => new MessageArgument(message, true);

    // Ordinary string arguments always remain literal, including any protocol prefixes or tags.
    public static string FormatMsg(string key, params MessageArgument[] arguments) {
        var parts = new JArray(key);
        foreach (var argument in arguments) {
            if (argument.IsMessage)
                parts.Add(new JObject { ["message"] = argument.Text ?? "" });
            else
                parts.Add(argument.Text ?? "");
        }
        return FORMATTED_MSG_MARK + JsonConvert.SerializeObject(parts);
    }

    static string ParseFormattedMessage(string message, int depth = 0) {
        if (depth >= 8)
            throw new InvalidDataException("Localized message nesting is too deep.");
        if (message.StartsWith(TRANSLATION_KEY_MSG_MARK))
            return Get(message.Substring(TRANSLATION_KEY_MSG_MARK.Length));
        if (!message.StartsWith(FORMATTED_MSG_MARK))
            return message;

        var parts = JArray.Parse(message.Substring(FORMATTED_MSG_MARK.Length));
        if (parts.Count == 0 || parts[0].Type != JTokenType.String || String.IsNullOrEmpty((string)parts[0]))
            throw new InvalidDataException("Localized message has no translation key.");

        var arguments = new object[parts.Count - 1];
        for (int i = 1; i < parts.Count; i++) {
            if (parts[i].Type == JTokenType.String) {
                arguments[i - 1] = (string)parts[i];
            } else if (parts[i] is JObject nested && nested.Count == 1 && nested["message"]?.Type == JTokenType.String) {
                arguments[i - 1] = ParseFormattedMessage((string)nested["message"], depth + 1);
            } else {
                throw new InvalidDataException("Invalid localized message argument.");
            }
        }
        return String.Format(Get((string)parts[0]), arguments);
    }

    public static string ParseDisconnectReason(string message) {
        // These errors can reach clients too old to understand our localization messages.
        switch (message) {
            case "Version mismatch.": return Get("deny_version_mismatch");
            case "Corrupt payload.": return Get("deny_corrupt_payload");
            case "Server error.": return Get("deny_server_broke");
            default: return ParseTaggedString(message);
        }
    }
   
    public static string MarkMsgAsLocaleKey(in string message) {
        return TRANSLATION_KEY_MSG_MARK + message;
    }
    public static void MsgTryTranslateIfItsLocaleKey(ref string message) {
        if (message.StartsWith(TRANSLATION_KEY_MSG_MARK)) {
            message = Lang.Get(message.Substring(TRANSLATION_KEY_MSG_MARK.Length));
        }
    }
    public static string ParseTaggedString(string message) {
        MsgTryParse(ref message);
        return message;
    }
    static bool TryParseIndividualTag(ref string fullTag) {
        if (fullTag.TryTrimStart("key:", out var langKey)) {
            fullTag = Lang.Get(langKey, true) ?? langKey;
            return true;
        } else if (fullTag.TryTrimStart("item:", out var itemId)) {
            if (ItemSync.TryGetItem(ushort.Parse(itemId), out var si, out var item)) {
                // fullName already wraps condition in <color>. an extra unclosed <color=#FFFFFF>
                // makes the prompt print that code instead of tinting the name.
                fullTag = PlayerCamera.ItemHoverDescription(item).Item1;
            }
            return true;
        } else if (fullTag.TryTrimStart("itemfull:", out itemId)) {
            if (ItemSync.TryGetItem(ushort.Parse(itemId), out var si, out var item)) {
                fullTag = item.fullName;
            }
            return true;
        } else if (fullTag.TryTrimStart("obj:", out var syncId)) {
            if (NetObjectRegistry.TryGetSyncInfo(ushort.Parse(syncId), out var si)) {
                if (si.go == null) {
                    fullTag = si.ToString();
                } else {
                    if (si.IsBuilding()) {
                        fullTag = si.building.fullName;
                    } else if (si.IsItem()) {
                        fullTag = si.item.Stats.fullName;
                    } else {
                        fullTag = si.ToString();
                    }
                }
            }
            return true;
        } else if (fullTag.TryTrimStart("body:", out var bodyId)) {
            if (NetBody.TryGetNetBodyFromId(ushort.Parse(bodyId), out var nb)) {
                fullTag = nb.bodyName;
            }
            return true;
        } else if (fullTag.TryTrimStart("plr:", out var plrId)) {
            if (ScavPlayer.TryGetPlayerFromClientId(ushort.Parse(plrId), out var plr)) {
                fullTag = plr.playerName;
            }
            return true;
        } else if (fullTag.TryTrimStart("bodyc:", out bodyId)) {
            if (NetBody.TryGetNetBodyFromId(ushort.Parse(bodyId), out var nb)) {
                fullTag = $"<color=#{nb.color.ToHexString()}>{nb.bodyName}</color>";
            }
            return true;
        } else if (fullTag.TryTrimStart("plrc:", out plrId)) {
            if (ScavPlayer.TryGetPlayerFromClientId(ushort.Parse(plrId), out var plr)) {
                fullTag = $"<color=#{plr.playerColor.ToHexString()}>{plr.playerName}</color>";
            }
            return true;
        }
        return false;
    }
    public static void MsgTryParse(ref string message) {
        if (String.IsNullOrEmpty(message))
            return;
        if (message.StartsWith(FORMATTED_MSG_MARK)) {
            try {
                message = ParseFormattedMessage(message);
            } catch (Exception e) {
                log.error("Lang Message Formatting: " + e.ToString());
            }
            return;
        }
        if (message.StartsWith(TRANSLATION_KEY_MSG_MARK)) {
            message = Lang.Get(message.Substring(TRANSLATION_KEY_MSG_MARK.Length));
        } else {
            try {
                int bracketEnd = -1;
                bool shouldBreak = false;
                for (int i = (message.Length - 1); i >= 0; i--) {
                    var c = message[i];

                    if (shouldBreak) {
                        break;
                    }

                    if (bracketEnd == -1) {
                        if (c == '>') {
                            bracketEnd = i;
                            continue;
                        }
                    } else {
                        string fullTag = null;
                        if (c == '<') {
                            try {
                                fullTag = message.Substring(i + 1, bracketEnd - i - 1);

                                if (fullTag == "parsebreak") {
                                    fullTag = "";
                                    shouldBreak = true;
                                } else if (TryParseIndividualTag(ref fullTag)) {
                                    // It's good
                                } else {
                                    fullTag = '<' + fullTag + '>';
                                }

                                message = message.Substring(0, i) + fullTag + message.Substring(bracketEnd + 1);
                            } catch (Exception e) {
                                if (log.verbose) log.error($"Lang Applying tag: {fullTag}\n{e.ToString()}");
                            }
                            bracketEnd = -1;
                        }
                    }
                }
            } catch (Exception e) {
                log.error("Lang Tag Parsing: " + e.ToString());
            }

            try { // A tag without end breaks it for some reason
                const string colorTagStart = "<color=";
                const string colorTagEnd = "</color>";

                var startCount = message.CountOccurences(colorTagStart);
                var endCount = message.CountOccurences(colorTagEnd);

                if (startCount != endCount) {

                    if (startCount > endCount) {
                        var foundBegin = message.LastIndexOf(colorTagStart);
                        var foundEnd = message.LastIndexOf(colorTagEnd);
                        if (foundBegin > foundEnd) {
                            foundEnd = message.IndexOf(">", foundBegin) + 1;
                            message = message.Remove(foundBegin, foundEnd - foundBegin);
                        }
                    } else {

                    }

                }

            } catch (Exception e) {
                log.error("Lang Color Tag Correction: " + e.ToString());
            }
        }
    }


    #region LOADING_LOCALES

    public static string gameLocaleLocation => Path.Join(Application.dataPath, "Lang"); // OG: Locale.LoadLanguage V1.0.2
    public static string modLocaleLocation {
        get {
            var dllPath = Assembly.GetExecutingAssembly().Location;
            if (!String.IsNullOrWhiteSpace(dllPath)) {
                return Path.Join(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), "assets", "locale");
            }
            return null;
        }
    }

    const string jsonExtension = ".json";
    const string jsonGameExtension = ".json.together";
    class LocaleSource {
        public bool isFile;
        public string path;
        public string fullName;
        public Dictionary<string, string> fullNameTranslated;
        public string ReadAllText() {
            if (path == null) throw new Exception("No path to load");
            if (isFile) {
                return File.ReadAllText(path);
            }
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(path);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
    static Dictionary<string, LocaleSource> allEmbeddedLocalePaths = new(StringComparer.OrdinalIgnoreCase);
    static Dictionary<string, LocaleSource> allFileLocalePaths = new(StringComparer.OrdinalIgnoreCase);
    static LocaleSource GetLocaleSource(string locale, bool prioritizeEmbedded = false) {
        var a = allFileLocalePaths;
        var b = allEmbeddedLocalePaths;
        if (prioritizeEmbedded) {
            b = allFileLocalePaths;
            a = allEmbeddedLocalePaths;
        }
        LocaleSource result;
        if (a.TryGetValue(locale, out result)) {
        } else if (b.TryGetValue(locale, out result)) {
        }
        return result;
    }
    static Dictionary<string, LocaleSource> GetLocaleSourcePaths(bool prioritizeEmbedded = false) {
        var a = allFileLocalePaths;
        var b = allEmbeddedLocalePaths;
        if (prioritizeEmbedded) {
            b = allFileLocalePaths;
            a = allEmbeddedLocalePaths;
        }
        Dictionary<string, LocaleSource> result = new(StringComparer.OrdinalIgnoreCase);
        foreach (var item in b) {
            result[item.Key] = item.Value;
        }
        foreach (var item in a) {
            result[item.Key] = item.Value;
        }
        return result;
    }

    static Dictionary<string, string> DecodeJsonLocale(string jsonData) {
        Dictionary<string, string> dict = new(StringComparer.OrdinalIgnoreCase);
        foreach (var a in JsonConvert.DeserializeObject<Dictionary<string, string>>(jsonData)) {
            dict[a.Key.TrimStart(localePrefixTag)] = a.Value;
        }
        return dict;
    }


    public static bool TryLoadLocaleFromFile(string localeName, out Dictionary<string, string> mplocale) {
        if (ShouldLoadLocaleFromFile) {
            try {
                string path;
                if (modLocaleLocation != null) {
                    path = Path.Join(modLocaleLocation, localeName + jsonExtension);
                    if (File.Exists(path)) {
                        var jsonData = File.ReadAllText(path);
                        mplocale = DecodeJsonLocale(jsonData);
                        return true;
                    }
                }
                path = Path.Join(gameLocaleLocation, localeName + jsonGameExtension);
                if (File.Exists(path)) {
                    var jsonData = File.ReadAllText(path);
                    mplocale = DecodeJsonLocale(jsonData);
                    return true;
                }
            } catch (Exception e) {
                log.error(e);
            }
        }
        mplocale = null;
        return false;
    }
    public static bool TryLoadLocaleFromGame(out Dictionary<string, string> mplocale) {
        if (Locale.currentLang != null && Locale.currentLang.other != null) {
            mplocale = new(StringComparer.OrdinalIgnoreCase);
            foreach (var item in Locale.currentLang.other) {
                if (item.Key.TryTrimStart(localePrefixTag, out var t)) {
                    mplocale[t] = item.Value;
                }
            }
            if (mplocale.Count == 0) {
                mplocale = null;
                return false;
            }
            return true;
        }
        mplocale = null;
        return false;
    }


    public static Dictionary<string, string> CacheLocale(string localeName) {
        if (String.IsNullOrEmpty(localeName)) {
            localeName = String.IsNullOrEmpty(SelectedLocale) ? Locale.currentLangName : SelectedLocale;
            if (String.IsNullOrEmpty(localeName)) {
                throw new ArgumentNullException();
            }
        }
        cachedLocaleName = localeName;
        cachedLocale = null;
        failed.Clear();
        var printableName = $"'{localeName}{jsonExtension}'";
        try {
            var realLocaleName = localeName;
            {
                LocaleSource assetPath;
                if (!allFileLocalePaths.TryGetValue(localeName, out assetPath) && !allEmbeddedLocalePaths.TryGetValue(localeName, out assetPath)) {
                    var first = localeName;
                    if (first.Count() > 2) {
                        //Pick the prefix
                        var index = first.IndexOf('-');
                        if (index > 1) {
                            first = first.Substring(0, index);
                        }
                    }
                    bool broke = false;
                    foreach (var kv in allFileLocalePaths) {
                        if (kv.Key.StartsWith(first, StringComparison.OrdinalIgnoreCase)) {
                            assetPath = kv.Value;
                            realLocaleName = kv.Key;
                            broke = true;
                            break;
                        }
                    }
                    if (!broke) {
                        foreach (var kv in allEmbeddedLocalePaths) {
                            if (kv.Key.StartsWith(first, StringComparison.OrdinalIgnoreCase)) {
                                assetPath = kv.Value;
                                realLocaleName = kv.Key;
                                broke = true;
                                break;
                            }
                        }
                    }
                }
            }

            if (localeName != realLocaleName) {
                printableName = $"'{localeName}' -> '{realLocaleName}'";
            }
            LocaleSource assetFilePath = allFileLocalePaths.GetValueOrDefault(localeName);
            LocaleSource assetEmbeddedPath = allEmbeddedLocalePaths.GetValueOrDefault(localeName);

            {
                Dictionary<string, string> localeFile = null;
                Dictionary<string, string> localeEmbedded = null;

                if (assetFilePath != null) {
                    try {
                        var jsonData = assetFilePath.ReadAllText();

                        localeFile = DecodeJsonLocale(jsonData);
                    } catch (Exception e) {
                        log.error($"Failed to load file locale: {printableName} - {e.ToString()}");
                    }
                }
                if (assetEmbeddedPath != null) {
                    try {
                        var jsonData = assetEmbeddedPath.ReadAllText();

                        localeEmbedded = DecodeJsonLocale(jsonData);

                    } catch (Exception e) {
                        log.error($"Failed to load embedded locale: {printableName} - {e.ToString()}");
                    }
                }

                {
                    int count;
                    if (localeEmbedded != null) {
                        log.l($"Lang.CacheLocale: Loaded embedded locale: {printableName}");
                        cachedLocale = localeEmbedded;
                    } else {
                        cachedLocale = new(StringComparer.OrdinalIgnoreCase);
                    }
                    //Override from game locale file "other" section
                    if (TryLoadLocaleFromGame(out var gameLocale)) {
                        count = gameLocale.Count;
                        foreach (var item in gameLocale) {
                            cachedLocale[item.Key] = item.Value;
                        }
                        if (count > 0) {
                            log.l($"Lang.CacheLocale: Loaded locale from game: {printableName} - {count} entries overriden.");
                        }
                    }
                    //Separate file takes the most priority
                    if (localeFile != null) {
                        count = localeFile.Count;
                        foreach (var item in localeFile) {
                            cachedLocale[item.Key] = item.Value;
                        }
                        if (count > 0) {
                            log.l($"Lang.CacheLocale: Loaded file locale: {printableName} - {count} entries overriden.");
                        }
                    }
                    if (cachedLocale.Count == 0) {
                        log.warn($"Locale missing! {printableName}");
                        cachedLocale = null;
                    }
                }
            }

            LoadGamesetEntries(cachedLocale);

            Lang.OnRecache.Invoke();

        } catch (Exception e) {
            log.error($"Failed to load locale, critical: {printableName} - {e.ToString()}");
        }
        return cachedLocale;
    }

    internal static void LoadGamesetEntries(Dictionary<string, string> locale) {
        if (Locale.currentLang?.other == null) return;
        
        Process(EN); // fallback first
        Process(locale);
        
        static void Process(Dictionary<string, string> locale) {
            if (locale == null) return;
            // Make the local text for keybinds work
            foreach (var keybind_label in locale.Where(x => x.Key.StartsWith("gameset_"))) {
                var key = "gameset" + keybind_label.Key.TrimStart("gameset_");
                Locale.currentLang.other[key] = keybind_label.Value;
            }
        }
    }


    internal static void InternalLoadAllLocalePaths() {
        try {
            if (allEmbeddedLocalePaths != null) {
                allEmbeddedLocalePaths.Clear();
            } else {
                allEmbeddedLocalePaths = new(StringComparer.OrdinalIgnoreCase);
            }
            if (allFileLocalePaths != null) {
                allFileLocalePaths.Clear();
            } else {
                allFileLocalePaths = new(StringComparer.OrdinalIgnoreCase);
            }

            var prefix = CoopModAssets.AssetsPrefix + "locale.";
            var asm = Assembly.GetExecutingAssembly();
            var assetNames = asm.GetManifestResourceNames()
                                 .OrderBy(n => n)
                                 .ToList();

            foreach (var asset in assetNames) {
                if (asset.TryTrimStart(prefix, out var trimmed) && trimmed.TryTrimEnd(jsonExtension, out var localeName, true)) {
                    allEmbeddedLocalePaths[localeName] = new LocaleSource {
                        isFile = false,
                        path = asset,
                    };
                }
            }

            ScanDirectoryForLocaleFiles(modLocaleLocation, jsonExtension);
            ScanDirectoryForLocaleFiles(modLocaleLocation, jsonGameExtension);
            ScanDirectoryForLocaleFiles(gameLocaleLocation, jsonGameExtension);

            {
                string localeName = String.IsNullOrEmpty(SelectedLocale) ? Locale.currentLangName : SelectedLocale;
                
                if (!String.IsNullOrEmpty(localeName)) {
                    CacheLocale(localeName);
                }
            }
        } catch (Exception e) { log.error("Lang.InternalLoadAllLocalePaths: " + e.ToString()); }
    }

    static void ScanDirectoryForLocaleFiles(string directory, string extension) {
        if (!String.IsNullOrEmpty(directory) && Directory.Exists(directory)) {
            foreach (string path in Directory.EnumerateFiles(directory, "*" + extension)) {
                var localeName = Path.GetFileName(path).TrimEnd(extension);
                allFileLocalePaths[localeName] = new LocaleSource {
                    isFile = true,
                    path = path,
                };
            }
        }
    }

    static bool LoadedLocale = false;
    internal static void InternalLoadLocale() {
        if (LoadedLocale) return;

        try {
            InternalLoadAllLocalePaths();

            foreach (var asset in GetLocaleSourcePaths()) {
                try {
                    var localeName = asset.Key;
                    var parsed = DecodeJsonLocale(asset.Value.ReadAllText());
                    asset.Value.fullName = parsed.GetValueOrDefault("language_name");

                    Lang.dict[asset.Key] = parsed;
                    if ((EN == null || EN.Count == 0) && localeName == "EN") {
                        EN = parsed;
                    }

#if !RELEASE
                    Plugin.log.LogInfo($"Loaded locale: '{localeName}'");
#endif
                } catch (Exception e) {
                    log.error($"Failed to load embedded locale: {asset} - {e.ToString()}");
                }
            }

            availableLocales = null;
            LoadedLocale = true;
        } catch (Exception e) { log.error("Lang.InternalLoadLocale: " + e.ToString()); }
    }

#endregion // LOADING_LOCALES


        [CTPostInit]
    static void RegisterDebugCommands() {
#if DEBUG
        Con.RegisterCommandModern("testspooflang", "DEBUG MP - Spoof Locale.currentLangName", (split, comm) => {
            Locale.currentLangName = split[1];
            log.l("testspooflang", Locale.currentLangName);
        }, ("string", "Lang name", "EN", null));
#endif

        Con.RegisterCommand_LocalOnly(new Command("mpdumplocale", "MP - dump locale of multiplayer mod", (string[] splited) => {
            var con = ConsoleScript.instance;

            var text = new StringBuilder("// KROKOSHA CO-OP MOD LOCALE DUMP:\n");


            if (splited.Length > 1) {
                var lang = splited[1];

                text.AppendLine("\n// " + lang.ToSafeString());
                var lan = new Language();
                Dictionary<string, string> copy = new(Lang.dict[lang]);
                foreach (var i in copy) {
                    lan.other[(Lang.localePrefixTag + i.Key)] = i.Value;
                }

                text.Append(JsonConvert.SerializeObject(lan, Formatting.Indented));
            } else {
                foreach (var item in Lang.dict) {
                    var lan = new Language();
                    Dictionary<string, string> copy = new(item.Value);
                    foreach (var i in copy) {
                        lan.other[(Lang.localePrefixTag + i.Key)] = i.Value;
                    }
                    text.AppendLine("\n// " + item.Key);

                    text.Append(JsonConvert.SerializeObject(lan, Formatting.Indented));
                }
            }


            text.AppendLine("\n// END\n// COPY IT FROM LOG FILE INSTEAD OF CONSOLE BECAUSE IT CLEARS FORMATTING HERE");

            log.l(text.ToString());
        }, null));

    }
}




















