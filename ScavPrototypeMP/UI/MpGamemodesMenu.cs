using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Together;

public static class MpGamemodesMenu {
    public static string Selected { get; private set; }
    public static string SelectedMap { get; private set; }

    static bool _installed;
    static object _screen;
    static readonly GamemodeDialogHost _host = new GamemodeDialogHost();
    static readonly MapDialogHost _maps = new MapDialogHost();
    static bool _officialOpen = true;
    static bool _customOpen = true;
    static int _mapCount;

    public static IEnumerator Install(PreRunScript menu) {
        if (_installed || menu == null)
            yield break;
        // the two-instance launcher moves each window onto its monitor after startup.
        // measuring before that move, or in desktop coordinates, throws the row off the second screen.
        float until = Time.unscaledTime + 8f;
        while (Time.unscaledTime < until) {
            yield return null;
            if (menu == null)
                yield break;
            if (TryInstall(menu))
                yield break;
        }
        Plugin.log.LogWarning("MP Gamemodes column was not added. The Next and Resume buttons were not found.");
    }

    public static void OpenIfHost() {
        if (!Multiplayer.IsNetworkActiveAndIsServer()) {
            Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get("mmct_gamemodes_needhost"));
            return;
        }
        if (ScreenIsOpen())
            return;
        Type ui = CoreUiType();
        string json = LoadLayout("MpGamemodes.cclui.json");
        if (ui == null || json == null) {
            Plugin.log.LogError("Multiplayer gamemodes menu needs the CUCoreLib UI runtime.");
            return;
        }
        MethodInfo open = ui.GetMethod("Open", new[] { typeof(string), typeof(object) });
        _screen = open.Invoke(null, new object[] { json, _host });
        if (_screen == null) {
            Plugin.log.LogError("CUCoreUI could not open MpGamemodes.");
            return;
        }
        SetText("title", Lang.Get("mmct_gamemodes_title"));
        SetText("imposter", Lang.Get("mmct_gamemodes_imposter"));
        SetText("prophunt", Lang.Get("mmct_gamemodes_prophunt"));
        SetText("pvpteams", Lang.Get("mmct_gamemodes_pvpteams"));
        SetText("pvpffa", Lang.Get("mmct_gamemodes_pvpffa"));
        CloseRunMenu();
    }

    static bool TryInstall(PreRunScript menu) {
        try {
            return TryInstallColumn(menu);
        } catch (Exception e) {
            Plugin.log.LogError("MP Gamemodes column failed: " + e);
            _installed = true;
            return true;
        }
    }

    static bool TryInstallColumn(PreRunScript menu) {
        Button resume = menu.loadButton;
        if (resume == null)
            return false;
        Button next = FindNext(menu, resume);
        if (next == null)
            return false;
        RectTransform nextRt = next.GetComponent<RectTransform>();
        RectTransform resumeRt = resume.GetComponent<RectTransform>();
        if (nextRt.parent != resumeRt.parent)
            return false;
        if (nextRt.rect.width < 4f || resumeRt.rect.width < 4f || ((RectTransform)nextRt.parent).rect.width < 4f)
            return false;
        if (nextRt.parent.Find("MpGamemodes") != null) {
            _installed = true;
            return true;
        }

        Button column = UnityEngine.Object.Instantiate(next, nextRt.parent);
        column.name = "MpGamemodes";
        column.interactable = false;
        for (int i = 0; i < column.onClick.GetPersistentEventCount(); i++)
            column.onClick.SetPersistentListenerState(i, UnityEventCallState.Off);
        column.onClick.RemoveAllListeners();
        Relabel(column);

        LayoutThree(nextRt, resumeRt, column.GetComponent<RectTransform>());
        _installed = true;
        Plugin.log.LogInfo("MP Gamemodes column added.");
        return true;
    }

    static Button FindNext(PreRunScript menu, Button resume) {
        string title = Locale.GetOther("next");
        Button named = null;
        foreach (Button button in menu.GetComponentsInChildren<Button>(true)) {
            if (button == null || button == resume)
                continue;
            if (button.gameObject.name == "Start")
                named = button;
            foreach (TMP_Text text in button.GetComponentsInChildren<TMP_Text>(true)) {
                if (text != null && (text.text == title || text.text == "Next"))
                    return button;
            }
        }
        return named;
    }

    static void Relabel(Button column) {
        foreach (UILocalizer localizer in column.GetComponentsInChildren<UILocalizer>(true)) {
            TMP_Text text = localizer.GetComponent<TMP_Text>();
            if (text != null) {
                if (localizer.key == "next")
                    text.text = Lang.Get("mmct_gamemodes_column");
                else if (localizer.key == "nextdsc")
                    text.text = Lang.Get("mmct_gamemodes_columndsc");
            }
            localizer.enabled = false;
        }
        foreach (UITooltip tip in column.GetComponentsInChildren<UITooltip>(true)) {
            tip.skipLocale = true;
            tip.tipName = "MP Gamemodes";
            tip.tipDesc = "Under Construction";
        }
    }

    public static void ApplyHostGate(PreRunScript menu) {
        if (menu == null || !Net.IsRunning || Net.IsServer || CharacterSelectWait.Waiting)
            return;
        if (menu.loadButton != null)
            menu.loadButton.interactable = false;
        Button next = FindNext(menu, menu.loadButton);
        if (next != null && next.gameObject.name != "MpGamemodes")
            next.interactable = false;
    }

    static void LayoutThree(RectTransform next, RectTransform resume, RectTransform column) {
        Span(next, out float nx0, out float nx1, out float y0, out float y1);
        Span(resume, out float rx0, out float rx1, out _, out _);
        float left = Mathf.Min(nx0, rx0);
        float right = Mathf.Max(nx1, rx1);
        float gap = Mathf.Abs(nx0 < rx0 ? rx0 - nx1 : nx0 - rx1);
        if (gap < 4f)
            gap = 12f;
        float width = (right - left - gap * 2f) / 3f;
        Place(next, left, y0, left + width, y1);
        Place(resume, left + width + gap, y0, left + width * 2f + gap, y1);
        Place(column, left + (width + gap) * 2f, y0, left + width * 3f + gap * 2f, y1);
    }

    static void Span(RectTransform rect, out float x0, out float x1, out float y0, out float y1) {
        Rect local = rect.rect;
        Vector3 at = rect.localPosition;
        x0 = at.x + local.xMin;
        x1 = at.x + local.xMax;
        y0 = at.y + local.yMin;
        y1 = at.y + local.yMax;
    }

    static void Place(RectTransform rect, float x0, float y0, float x1, float y1) {
        var parent = (RectTransform)rect.parent;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        Vector2 center = new Vector2((x0 + x1) * 0.5f, (y0 + y1) * 0.5f);
        rect.sizeDelta = new Vector2(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0));
        rect.anchoredPosition = center + Vector2.Scale(parent.rect.size, parent.pivot - new Vector2(0.5f, 0.5f));
    }

    static void Choose(string name) {
        Selected = name;
        Plugin.log.LogInfo("Selected multiplayer gamemode: " + name);
        OpenMaps(name);
    }

    static void OpenMaps(string gamemode) {
        Type ui = CoreUiType();
        string json = LoadLayout("MpGamemodeMaps.cclui.json");
        if (ui == null || json == null) {
            Plugin.log.LogError("Map menu needs the CUCoreLib UI runtime.");
            return;
        }
        MethodInfo open = ui.GetMethod("Open", new[] { typeof(string), typeof(object) });
        _screen = open.Invoke(null, new object[] { json, _maps });
        if (_screen == null) {
            Plugin.log.LogError("CUCoreUI could not open the map menu.");
            return;
        }
        _officialOpen = true;
        _customOpen = true;
        SetText("title", gamemode);
        SetText("officialHeader", Header(true, "mmct_maps_official"));
        SetText("officialEmpty", Lang.Get("mmct_maps_official_empty"));
        SetText("customHeader", Header(true, "mmct_maps_custom"));
        SetText("customEmpty", Lang.Get("mmct_maps_custom_empty"));
        FillMaps();
        ShowSections();
    }

    static void FillMaps() {
        MethodInfo spawn = _screen.GetType().GetMethod("Spawn");
        if (spawn == null)
            return;
        List<string> names = SavedDebugMaps();
        _mapCount = names.Count;
        foreach (string name in names) {
            object item = spawn.Invoke(_screen, new object[] { "debugMap" });
            if (item == null)
                continue;
            string label = string.IsNullOrEmpty(name) ? Lang.Get("mmct_maps_default") : name;
            item.GetType().GetMethod("SetText")?.Invoke(item, new object[] { "debugMap", label });
            string picked = name;
            Action click = () => PickMap(picked);
            item.GetType().GetMethod("OnClick")?.Invoke(item, new object[] { "debugMap", click });
        }
    }

    static List<string> SavedDebugMaps() {
        var names = new List<string>();
        string root = SavesystemPatch.mpdebugfolder;
        if (!Directory.Exists(root))
            return names;
        if (File.Exists(Path.Combine(root, "world_tiles.bin")))
            names.Add("");
        foreach (string dir in Directory.GetDirectories(root)) {
            string name = Path.GetFileName(dir);
            if (!SavesystemPatch.ValidDebugMapName(name))
                continue;
            if (!File.Exists(Path.Combine(dir, "world_tiles.bin")))
                continue;
            names.Add(name);
        }
        if (names.Count > 0 && names[0] == "")
            names.Sort(1, names.Count - 1, StringComparer.OrdinalIgnoreCase);
        else
            names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    static void PickMap(string name) {
        SelectedMap = string.IsNullOrEmpty(name) ? null : name;
        string label = SelectedMap ?? Lang.Get("mmct_maps_default");
        Plugin.log.LogInfo("Selected debug map: " + label);
        CloseScreen();
        WorldMP.LoadSavedDebugWorld(SelectedMap);
    }

    static void ShowSections() {
        SetVisible("officialEmpty", _officialOpen);
        SetVisible("customScroll", _customOpen && _mapCount > 0);
        SetVisible("customEmpty", _customOpen && _mapCount == 0);
    }

    static string Header(bool open, string key) {
        return (open ? "[-]  " : "[+]  ") + Lang.Get(key);
    }

    sealed class MapDialogHost {
        public void OnOfficial() {
            _officialOpen = !_officialOpen;
            SetText("officialHeader", Header(_officialOpen, "mmct_maps_official"));
            ShowSections();
        }

        public void OnCustom() {
            _customOpen = !_customOpen;
            SetText("customHeader", Header(_customOpen, "mmct_maps_custom"));
            ShowSections();
        }
    }

    static void CloseRunMenu() {
        PreRunScript menu = PreRunScript.instance;
        if (menu != null && menu.runSettingsScreen != null)
            menu.runSettingsScreen.SetActive(false);
    }

    sealed class GamemodeDialogHost {
        public void OnImposter() => Choose(Lang.Get("mmct_gamemodes_imposter"));
        public void OnPropHunt() => Choose(Lang.Get("mmct_gamemodes_prophunt"));
        public void OnPvpTeams() => Choose(Lang.Get("mmct_gamemodes_pvpteams"));
        public void OnPvpFfa() => Choose(Lang.Get("mmct_gamemodes_pvpffa"));
    }

    static bool ScreenIsOpen() {
        if (_screen == null)
            return false;
        PropertyInfo open = _screen.GetType().GetProperty("IsOpen");
        if (open != null && open.GetValue(_screen) is bool value && value)
            return true;
        _screen = null;
        return false;
    }

    static void SetText(string id, string text) {
        if (_screen == null)
            return;
        MethodInfo set = _screen.GetType().GetMethod("SetText");
        set?.Invoke(_screen, new object[] { id, text ?? "" });
    }

    static void SetVisible(string id, bool visible) {
        if (_screen == null)
            return;
        MethodInfo set = _screen.GetType().GetMethod("SetVisible");
        set?.Invoke(_screen, new object[] { id, visible });
    }

    static void CloseScreen() {
        if (_screen == null)
            return;
        object screen = _screen;
        _screen = null;
        screen.GetType().GetMethod("Close")?.Invoke(screen, null);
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

[HarmonyPatch(typeof(PreRunScript), nameof(PreRunScript.Start))]
static class PreRunScript_Start_MpGamemodesPatch {
    static void Postfix(PreRunScript __instance) {
        if (__instance != null)
            __instance.StartCoroutine(MpGamemodesMenu.Install(__instance));
    }
}
