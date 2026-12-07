using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using CasualtiesTogetherUtils;
using UnityEngine;
using UnityEngine.UI;

namespace Together;

// Shared 9-slot "Confirm replacement" picker used by the catalog Apply button and the
// casutogether.com/skineditor → game bridge.
internal static class SkinSlotReplaceUI {
    const string ApplyLayout = "SkinApplySlots.cclui.json";

    static readonly string[] SpeciesIds = { "expie", "milky", "dune" };
    static readonly Color SlotIdle = new Color(0.369f, 0.369f, 0.369f, 1f);
    static readonly Color SlotSelected = new Color(0.18f, 0.49f, 0.2f, 1f);

    static readonly string[][] PreviewHeadNames = {
        new[] { "experimentHead", "experimentHeadBack" },
        new[] { "milkyheadback", "experimentHeadBack" },
        new[] { "duneHeadBack", "experimentHeadBack" }
    };
    static readonly string[][] PreviewEyeNames = {
        new[] { "experimentEyeOpen" },
        new[] { "milkyeyeopen", "experimentEyeOpen" },
        new[] { "duneEyes", "experimentEyeOpen" }
    };

    static readonly SkinApplyHost Host = new SkinApplyHost();
    static object _screen;
    static Type _ui;
    static string _json;
    static string _displayName;
    static int _species;
    static string _applySlot;
    static Action<string> _onInstalled;
    static readonly List<UnityEngine.Object> _previewOwned = new List<UnityEngine.Object>();

    internal static bool IsOpen => ScreenIsOpen();

    // Opens the 9-slot picker. Does not write disk until Confirm.
    internal static bool OfferReplace(string json, int species, string displayName, Action<string> onInstalled = null) {
        if (string.IsNullOrWhiteSpace(json)) {
            Plugin.log.LogWarning("Skin replace: empty JSON");
            return false;
        }
        species = Mathf.Clamp(species, 0, 2);
        if (!SkinJson.TryParse(json, species, out SkinJsonSet set, out string parseError)
            || set == null || set.Right == null || set.Right.Count == 0) {
            Plugin.log.LogWarning("Skin replace: parse failed: " + parseError);
            return false;
        }
        if (!SkinLock.CanChangeLocal) {
            Plugin.log.LogWarning("Skin replace: locked by host / cooldown");
            return false;
        }

        _json = json;
        _species = species;
        _displayName = string.IsNullOrEmpty(displayName) ? "skin" : displayName;
        _onInstalled = onInstalled;
        _applySlot = null;

        if (IsOpen)
            Close();
        return Open();
    }

    internal static void Close() {
        if (_screen == null) {
            ClearPreviews();
            return;
        }
        object screen = _screen;
        _screen = null;
        try {
            screen.GetType().GetMethod("Close")?.Invoke(screen, null);
        } catch (Exception ex) {
            Plugin.log.LogWarning("Skin replace close: " + ex.Message);
        }
        ClearPreviews();
    }

    internal static void OnConfirm() {
        if (string.IsNullOrEmpty(_applySlot) || string.IsNullOrEmpty(_json))
            return;
        if (!SkinLock.CanChangeLocal) {
            SetText("subtitle", "Skins locked by host");
            return;
        }
        if (!CatalogSkinInstaller.InstallJson(_json, _applySlot, _species, out string error)) {
            SetText("subtitle", "Failed: " + (error ?? "unknown"));
            Plugin.log.LogWarning("Skin replace install failed: " + error);
            return;
        }

        string slot = _applySlot;
        int species = _species;
        string name = _displayName;
        Action<string> cb = _onInstalled;
        Close();

        if (species == SpriteReplacerPlugin.ActiveSpecies) {
            SpriteReplacerPlugin.SwitchToSlot(slot, forceReload: true, remember: true);
            // CUCore close / FacialExpression OnEnable can apply with an empty map for a frame
            // after LoadCharacterSprites.Clear — re-bind so the body matches the slot we wrote.
            Util.StartCoroutine(ReapplyInstalledSkin());
        } else {
            SkinSettings.Remember(species, slot);
        }

        // Keep the Skin Browser booth and the Skin Replacer slot cards in sync.
        try {
            if (SkinCatalogBrowser.IsOpen && SpriteReplacerPlugin.LoadedSprites.Count > 0) {
                SkinPreviewBooth.Show(species, name, SpriteReplacerPlugin.LoadedSprites, null, null);
            }
        } catch (Exception ex) {
            Plugin.log.LogWarning("Skin replace preview refresh: " + ex.Message);
        }
        SkinMenuUI.RefreshSlotCards();

        Plugin.log.LogInfo("Skin \"" + name + "\" installed into "
            + SpeciesIds[species] + "/" + slot);
        try {
            cb?.Invoke(slot);
        } catch (Exception ex) {
            Plugin.log.LogWarning("Skin replace callback: " + ex.Message);
        }
    }

    static System.Collections.IEnumerator ReapplyInstalledSkin() {
        yield return null;
        if (SpriteReplacerPlugin.LoadedSprites.Count > 0)
            SpriteReplacerPlugin.ApplyToAll();
        yield return null;
        if (SpriteReplacerPlugin.LoadedSprites.Count > 0)
            SpriteReplacerPlugin.ApplyToAll();
    }

    internal static void OnCancel() => Close();

    static bool Open() {
        Type ui = CoreUi();
        if (ui == null) {
            Plugin.log.LogError("CUCoreUI is not loaded. Skin replace needs CUCoreLib.");
            return false;
        }
        string layout = LoadLayout(ApplyLayout);
        if (layout == null)
            return false;
        MethodInfo open = ui.GetMethod("Open", new[] { typeof(string), typeof(object) });
        _screen = open?.Invoke(null, new object[] { layout, Host });
        if (_screen == null)
            return false;
        _screen.GetType().GetEvent("Closed")?.AddEventHandler(_screen, (Action)OnClosed);
        SetText("title", "Replace which slot?");
        SetText("subtitle", "Applying \"" + _displayName + "\" to "
            + SpeciesIds[Mathf.Clamp(_species, 0, 2)]);
        SetInteractable("confirm", false);
        ClearSpawned("slotCard");
        ClearPreviews();
        for (int i = 1; i <= SpriteReplacerPlugin.SlotCount; i++)
            SpawnSlotCard(SlotFolders.SlotId(i));
        return true;
    }

    static void OnClosed() {
        _screen = null;
        ClearPreviews();
    }

    static void SpawnSlotCard(string slot) {
        object item = Spawn("slotCard");
        if (item == null)
            return;
        SetItemText(item, "slotLabel", SlotFolders.DisplayName(slot));
        GameObject go = ItemObject(item);
        if (go == null)
            return;
        SkinApplySlotTag tag = go.GetComponent<SkinApplySlotTag>();
        if (tag == null)
            tag = go.AddComponent<SkinApplySlotTag>();
        tag.Slot = slot;
        Sprite preview = LoadSlotPreview(slot, _species);
        Image thumb = ResolveThumbImage(go, item);
        if (preview != null && thumb != null) {
            thumb.sprite = preview;
            thumb.color = Color.white;
            thumb.preserveAspect = true;
        }
        Image bg = go.GetComponent<Image>();
        if (bg != null)
            bg.color = SlotIdle;
        Button button = go.GetComponent<Button>() ?? go.GetComponentInChildren<Button>(true);
        if (button == null)
            return;
        button.onClick.RemoveAllListeners();
        string captured = slot;
        button.onClick.AddListener(() => SelectSlot(captured));
    }

    static void SelectSlot(string slot) {
        _applySlot = SlotFolders.Normalize(slot);
        SetInteractable("confirm", !string.IsNullOrEmpty(_applySlot) && SkinLock.CanChangeLocal);
        GameObject slots = GetObject("slots");
        if (slots == null)
            return;
        SkinApplySlotTag[] tags = slots.GetComponentsInChildren<SkinApplySlotTag>(true);
        for (int i = 0; i < tags.Length; i++) {
            SkinApplySlotTag tag = tags[i];
            if (tag == null)
                continue;
            Image bg = tag.GetComponent<Image>();
            if (bg != null)
                bg.color = string.Equals(tag.Slot, _applySlot, StringComparison.OrdinalIgnoreCase)
                    ? SlotSelected : SlotIdle;
        }
        SetText("subtitle", "Replace " + SlotFolders.DisplayName(_applySlot)
            + " with \"" + _displayName + "\"");
    }

    static Sprite LoadSlotPreview(string slot, int species) {
        string root = SpriteReplacerPlugin.SlotDirectory(slot, species);
        species = Mathf.Clamp(species, 0, 2);
        string[] names = PreviewHeadNames[species];
        string[] eyes = PreviewEyeNames[species];
        if (SkinJsonFile.Exists(root)) {
            Sprite fromJson = SkinJsonFile.PreviewSprite(root, species, names, eyes);
            if (fromJson != null)
                return fromJson;
        }
        string path = FindHeadFile(root, names);
        if (path == null)
            return null;
        try {
            byte[] data = File.ReadAllBytes(path);
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            if (!ImageConversion.LoadImage(tex, data)) {
                UnityEngine.Object.Destroy(tex);
                return null;
            }
            Sprite sprite = Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f), 8f);
            _previewOwned.Add(tex);
            _previewOwned.Add(sprite);
            return sprite;
        } catch {
            return null;
        }
    }

    static string FindHeadFile(string root, string[] names) {
        foreach (string name in names) {
            foreach (string folder in new[] { "Head", "Body" }) {
                string path = Path.Combine(root, folder, name + ".png");
                if (File.Exists(path))
                    return path;
            }
        }
        return null;
    }

    static void ClearPreviews() {
        for (int i = 0; i < _previewOwned.Count; i++) {
            if (_previewOwned[i] != null)
                UnityEngine.Object.Destroy(_previewOwned[i]);
        }
        _previewOwned.Clear();
    }

    static Image ResolveThumbImage(GameObject card, object spawnItem) {
        if (card == null)
            return null;
        if (spawnItem != null) {
            MethodInfo getObject = spawnItem.GetType().GetMethod("GetObject", new[] { typeof(string) });
            if (getObject != null) {
                object got = getObject.Invoke(spawnItem, new object[] { "slotThumb" });
                GameObject go = got as GameObject;
                if (go == null && got is Component c)
                    go = c.gameObject;
                Image fromId = go != null ? go.GetComponent<Image>() : null;
                if (fromId != null)
                    return fromId;
            }
        }
        Image[] images = card.GetComponentsInChildren<Image>(true);
        for (int i = 0; i < images.Length; i++) {
            Image img = images[i];
            if (img == null || img.gameObject == card)
                continue;
            string n = img.gameObject.name;
            if (n.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0)
                return img;
        }
        for (int i = 0; i < images.Length; i++) {
            if (images[i] != null && images[i].gameObject != card)
                return images[i];
        }
        return null;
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

    static object Spawn(string id) {
        return _screen?.GetType().GetMethod("Spawn")?.Invoke(_screen, new object[] { id });
    }

    static void ClearSpawned(string id) {
        _screen?.GetType().GetMethod("ClearSpawned")?.Invoke(_screen, new object[] { id });
    }

    static void SetItemText(object item, string id, string text) {
        item?.GetType().GetMethod("SetText")?.Invoke(item, new object[] { id, text ?? "" });
    }

    static void SetText(string id, string text) {
        _screen?.GetType().GetMethod("SetText")?.Invoke(_screen, new object[] { id, text ?? "" });
    }

    static void SetInteractable(string id, bool interactable) {
        _screen?.GetType().GetMethod("SetInteractable")?.Invoke(_screen, new object[] { id, interactable });
    }

    static GameObject GetObject(string id) {
        if (_screen == null)
            return null;
        return _screen.GetType().GetMethod("GetObject")?.Invoke(_screen, new object[] { id }) as GameObject;
    }

    static GameObject ItemObject(object item) {
        if (item == null)
            return null;
        if (item is GameObject direct)
            return direct;
        if (item is Component component)
            return component.gameObject;
        Type type = item.GetType();
        PropertyInfo prop = type.GetProperty("GameObject")
            ?? type.GetProperty("Root")
            ?? type.GetProperty("Object");
        if (prop != null && prop.GetValue(item) is GameObject go)
            return go;
        MethodInfo getObject = type.GetMethod("GetObject", Type.EmptyTypes)
            ?? type.GetMethod("GetRoot", Type.EmptyTypes);
        if (getObject != null)
            return getObject.Invoke(item, null) as GameObject;
        FieldInfo field = type.GetField("gameObject", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            ?? type.GetField("root", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        return field?.GetValue(item) as GameObject;
    }

    static Type CoreUi() {
        if (_ui != null)
            return _ui;
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) {
            if (assembly.GetName().Name == "CUCoreLib")
                return _ui = assembly.GetType("CUCoreLib.Helpers.CUCoreUI");
        }
        return null;
    }

    static string LoadLayout(string resource) {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)) {
            if (stream == null) {
                Plugin.log.LogError("Embedded " + resource + " was not found.");
                return null;
            }
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }
    }

    sealed class SkinApplyHost {
        public void OnConfirm() => SkinSlotReplaceUI.OnConfirm();
        public void OnCancel() => SkinSlotReplaceUI.OnCancel();
    }
}
