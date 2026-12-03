using HarmonyLib;
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Together {

    // Audio-menu mute. Defaults off, is never written to settings.json, and the headless server turns it on.
    static class AudioMute {
        internal const string Name = "mpmute";

        static float _nextRestore;
        static int _restoreTries;

        internal static void Include(List<Setting> list) {
            if (list == null)
                return;
            for (int i = 0; i < list.Count; i++) {
                if (list[i].name == Name)
                    return;
            }
            var row = new SettingBool {
                name = Name,
                value = false,
                category = Setting.SettingCategory.Audio,
                apply = Apply
            };
            int at = list.Count;
            for (int i = 0; i < list.Count; i++) {
                if (list[i].category != Setting.SettingCategory.Audio)
                    continue;
                at = i;
                break;
            }
            list.Insert(at, row);
        }

        internal static void Sync() {
            EnsureLabel();
            if (Settings.settings == null)
                Settings.EnsureLoaded();
            if (Find() == null)
                Include(Settings.settings);
            SettingBool row = Find();
            if (row == null) {
                log.l("audio mute missing from the settings list");
                return;
            }
            row.value = Headless();
            row.Apply();
            log.l("audio mute visible headless=" + (row.value ? "1" : "0"));
            HeadlessAudio.RestoreThisWindow();
        }

        internal static void Tick() {
            if (_restoreTries > 40)
                return;
            if (Time.unscaledTime < _nextRestore)
                return;
            _nextRestore = Time.unscaledTime + 0.5f;
            _restoreTries++;
            // An earlier per-process mute turned the shared Windows slider down. Put this window back.
            HeadlessAudio.RestoreThisWindow();
        }

        static void Apply() {
            SettingBool row = Find();
            bool mute = row != null && row.value;
            if (mute) {
                AudioListener.volume = 0f;
                AudioListener.pause = true;
                return;
            }
            AudioListener.pause = false;
            SettingFloat master = FindMaster();
            if (master != null)
                AudioListener.volume = master.value;
        }

        static bool Headless() {
            if (Plugin.cmd_start__is_dedicated_server)
                return true;
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++) {
                if (args[i] == "--mp-startserver")
                    return true;
            }
            return false;
        }

        static SettingBool Find() {
            List<Setting> list = Settings.settings;
            if (list == null)
                return null;
            for (int i = 0; i < list.Count; i++) {
                if (list[i].name == Name)
                    return list[i] as SettingBool;
            }
            return null;
        }

        static SettingFloat FindMaster() {
            List<Setting> list = Settings.settings;
            if (list == null)
                return null;
            for (int i = 0; i < list.Count; i++) {
                if (list[i].name == "mastervolume")
                    return list[i] as SettingFloat;
            }
            return null;
        }

        static void EnsureLabel() {
            if (Locale.currentLang?.other == null || Lang.EN == null)
                return;
            Copy("gameset_mpmute", "gamesetmpmute");
            Copy("gameset_mpmutedsc", "gamesetmpmutedsc");
        }

        static void Copy(string from, string to) {
            if (!Lang.EN.TryGetValue(from, out string text) || string.IsNullOrEmpty(text))
                return;
            Locale.currentLang.other[to] = text;
        }

        [HarmonyPatch(typeof(Settings), nameof(Settings.LoadSettings))]
        static class LoadPatch {
            static void Postfix() {
                SettingBool row = Find();
                if (row == null)
                    return;
                row.value = Headless();
                row.Apply();
                EnsureLabel();
            }
        }

        [HarmonyPatch(typeof(Settings), nameof(Settings.SaveSettings))]
        static class SavePatch {
            static Setting _held;

            static void Prefix() {
                _held = null;
                List<Setting> list = Settings.settings;
                if (list == null)
                    return;
                for (int i = 0; i < list.Count; i++) {
                    if (list[i].name != Name)
                        continue;
                    _held = list[i];
                    list.RemoveAt(i);
                    return;
                }
            }

            static void Finalizer() {
                if (_held == null || Settings.settings == null)
                    return;
                if (!Settings.settings.Contains(_held))
                    Settings.settings.Add(_held);
                _held = null;
            }
        }

        [HarmonyPatch(typeof(Setting), nameof(Setting.Apply))]
        static class MasterPatch {
            static void Postfix(Setting __instance) {
                if (__instance == null || __instance.name != "mastervolume")
                    return;
                SettingBool row = Find();
                if (row == null || !row.value)
                    return;
                AudioListener.volume = 0f;
                AudioListener.pause = true;
            }
        }

        [HarmonyPatch(typeof(SettingsMenu), nameof(SettingsMenu.ResetToDefault))]
        static class ResetPatch {
            static void Postfix() {
                Sync();
            }
        }

        [HarmonyPatch(typeof(SettingsMenu), nameof(SettingsMenu.SelectTab), new Type[] { typeof(Setting.SettingCategory) })]
        static class TabPatch {
            static void Prefix() {
                EnsureLabel();
                if (Settings.settings != null && Find() == null)
                    Include(Settings.settings);
            }
        }
    }
}
