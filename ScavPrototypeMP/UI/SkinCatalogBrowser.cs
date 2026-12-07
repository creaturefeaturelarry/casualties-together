using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using CasualtiesTogetherUtils;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Together;

// Casu Together online catalog browser (casutogether.com) — not Cat-bot.
internal static class SkinCatalogBrowser {
    const string Layout = "SkinBrowser.cclui.json";
    const string CatalogBase = "https://casutogether.com";
    const string UserAgent = "CasualtiesTogether-SkinBrowser/1.0";

    static readonly string[] SpeciesIds = { "expie", "milky", "dune" };
    static readonly string[] TabIds = { "tabExpie", "tabMilky", "tabDune" };
    static readonly Color TabOn = new Color(0f, 1f, 0.145f, 1f);
    static readonly Color TabOff = new Color(0.369f, 0.369f, 0.369f, 1f);

    static readonly SkinCatalogHost Host = new SkinCatalogHost();
    static object _screen;
    static Type _ui;
    static int _species;
    static int _page = 1;
    static int _pages = 1;
    static bool _loading;
    static int _selectedId = -1;
    static string _selectedName = "";
    static string _selectedJson;
    static int _selectedJsonSpecies = -1;
    static readonly List<CatalogEntry> _entries = new List<CatalogEntry>();
    static readonly Dictionary<int, CatalogEntry> _byId = new Dictionary<int, CatalogEntry>();
    static readonly Queue<int> _thumbQueue = new Queue<int>();
    static readonly HashSet<int> _thumbQueued = new HashSet<int>();
    static bool _thumbWorkerRunning;
    static int _fetchGen;
    static int _thumbGen;

    internal static bool IsOpen => ScreenIsOpen() || SkinSlotReplaceUI.IsOpen;

    internal static void Open() {
        if (ScreenIsOpen())
            return;
        Type ui = CoreUi();
        if (ui == null) {
            Plugin.log.LogError("CUCoreUI is not loaded. Skin Browser needs CUCoreLib.");
            return;
        }
        string json = LoadLayout(Layout);
        if (json == null)
            return;
        MethodInfo open = ui.GetMethod("Open", new[] { typeof(string), typeof(object) });
        _screen = open?.Invoke(null, new object[] { json, Host });
        if (_screen == null) {
            Plugin.log.LogError("CUCoreUI could not open SkinBrowser.");
            return;
        }
        _screen.GetType().GetEvent("Closed")?.AddEventHandler(_screen, (Action)OnClosed);
        _species = 0;
        _page = 1;
        _pages = 1;
        _entries.Clear();
        _byId.Clear();
        ClearSelection();
        PaintTabs();
        SetText("previewName", "Select a skin");
        SetText("previewHint", "https://casutogether.com/skineditor");
        SetInteractable("apply", false);
        StopThumbWorker();
        SkinPreviewBooth.Ensure();
        SkinPreviewBooth.Clear();
        FetchPage(replace: true);
    }

    internal static void Close() {
        SkinSlotReplaceUI.Close();
        SkinPreviewBooth.Teardown();
        StopThumbWorker();
        if (_screen == null)
            return;
        object screen = _screen;
        _screen = null;
        screen.GetType().GetMethod("Close")?.Invoke(screen, null);
    }

    static void OnClosed() {
        _screen = null;
        SkinSlotReplaceUI.Close();
        SkinPreviewBooth.Teardown();
        StopThumbWorker();
    }

    internal static void OnTab(int species) {
        species = Mathf.Clamp(species, 0, 2);
        if (_species == species && _entries.Count > 0)
            return;
        _species = species;
        _page = 1;
        _pages = 1;
        _entries.Clear();
        _byId.Clear();
        ClearSelection();
        StopThumbWorker();
        PaintTabs();
        ClearCards();
        SetText("previewName", "Select a skin");
        SkinPreviewBooth.Clear();
        FetchPage(replace: true);
    }

    internal static void OnLoadMore() {
        if (_loading || _page >= _pages)
            return;
        _page++;
        FetchPage(replace: false);
    }

    internal static void OnMakeSkin() {
        Application.OpenURL("https://casutogether.com/skineditor");
    }

    internal static void OnApplySkin() {
        if (_selectedId <= 0 || string.IsNullOrEmpty(_selectedJson) || _selectedJsonSpecies != _species) {
            SetText("previewHint", "Select a skin and wait for it to load");
            return;
        }
        if (!SkinLock.CanChangeLocal) {
            SetText("previewHint", "Skins locked by host");
            return;
        }
        if (!SkinSlotReplaceUI.OfferReplace(_selectedJson, _species, _selectedName,
            slot => SetText("previewHint", "Installed into " + SlotFolders.DisplayName(slot)))) {
            SetText("previewHint", "Could not open slot picker");
        }
    }

    internal static void SelectId(int id) {
        if (id <= 0 || !_byId.TryGetValue(id, out CatalogEntry entry))
            return;
        _selectedId = entry.Id;
        _selectedName = entry.Name;
        _selectedJson = null;
        _selectedJsonSpecies = -1;
        SetInteractable("apply", false);
        SetText("previewName", entry.Name);
        SetText("previewHint", "https://casutogether.com/skineditor");
        int gen = ++_fetchGen;
        Util.StartCoroutine(DownloadPreviewPng(entry, gen));
        Util.StartCoroutine(DownloadSkin(entry, gen));
    }

    static void ClearSelection() {
        _selectedId = -1;
        _selectedName = "";
        _selectedJson = null;
        _selectedJsonSpecies = -1;
        SetInteractable("apply", false);
    }

    static IEnumerator DownloadPreviewPng(CatalogEntry entry, int gen) {
        if (TryApplyCachedPreview(entry.Id))
            yield break;
        EnqueueThumb(entry.Id);
        float wait = 0f;
        while (wait < 12f && ScreenIsOpen() && gen == _fetchGen) {
            if (TryApplyCachedPreview(entry.Id))
                yield break;
            wait += Time.unscaledDeltaTime;
            yield return null;
        }
    }

    static bool TryApplyCachedPreview(int id) {
        if (!CatalogThumbCache.TryGetSprite(id, out _))
            return false;
        ApplyThumbToCards(id);
        if (CatalogThumbCache.TryReadBytes(id, out byte[] png))
            SkinPreviewBooth.SetStaticPreview(png);
        return true;
    }

    static IEnumerator DownloadSkin(CatalogEntry entry, int gen) {
        string url = CatalogBase + "/api/skins/" + entry.Id;
        string err = null;
        string body = null;
        yield return FetchText(url, t => body = t, e => err = e);
        if (gen != _fetchGen || !ScreenIsOpen())
            yield break;
        if (body == null) {
            Plugin.log.LogWarning("Skin download failed: " + (err ?? "unknown"));
            SetText("previewHint", "Could not load skin");
            yield break;
        }
        if (!SkinJson.TryParse(body, _species, out SkinJsonSet set, out string parseError)) {
            Plugin.log.LogWarning("Skin parse failed: " + parseError);
            SetText("previewHint", "Could not parse skin");
            yield break;
        }
        Dictionary<string, Sprite> rights = SkinJsonFile.RightSprites(set, null, out _);
        SpeciesAliases.Add(rights, _species);
        var leftLinks = new List<Sprite>();
        var owned = new List<UnityEngine.Object>();
        foreach (KeyValuePair<string, Sprite> pair in rights)
            owned.Add(pair.Value);
        foreach (KeyValuePair<string, SkinGrid> pair in set.Left) {
            if (!rights.TryGetValue(pair.Key, out Sprite right))
                continue;
            Sprite left = SkinJsonFile.ToSprite(pair.Key + SkinJson.LeftSuffix, pair.Value.Mirrored(), null);
            owned.Add(left);
            SkinFacing.Link(right, left);
            leftLinks.Add(right);
        }
        _selectedJson = body;
        _selectedJsonSpecies = _species;
        SetInteractable("apply", SkinLock.CanChangeLocal);
        SetText("previewHint", "https://casutogether.com/skineditor");
        SkinPreviewBooth.Show(_species, entry.Name, rights, leftLinks, owned);
    }

    static void FetchPage(bool replace) {
        _loading = true;
        int gen = ++_fetchGen;
        int species = _species;
        int page = _page;
        string url = CatalogBase + "/api/skins?species=" + SpeciesIds[species] + "&page=" + page;
        Util.StartCoroutine(FetchCatalog(url, replace, species, page, gen));
    }

    static IEnumerator FetchCatalog(string url, bool replace, int species, int page, int gen) {
        string err = null;
        string body = null;
        yield return FetchText(url, t => body = t, e => err = e);
        _loading = false;
        if (gen != _fetchGen || !ScreenIsOpen() || species != _species)
            yield break;
        if (body == null) {
            Plugin.log.LogWarning("Catalog failed: " + (err ?? "unknown"));
            yield break;
        }
        if (!TryParseCatalog(body, out int pages, out List<CatalogEntry> items, out string parseError)) {
            Plugin.log.LogWarning("Bad catalog: " + parseError);
            yield break;
        }
        _pages = Mathf.Max(1, pages);
        if (replace) {
            _entries.Clear();
            _byId.Clear();
            ClearCards();
        }
        for (int i = 0; i < items.Count; i++) {
            CatalogEntry entry = items[i];
            if (_byId.ContainsKey(entry.Id))
                continue;
            _byId[entry.Id] = entry;
            _entries.Add(entry);
            SpawnCard(entry);
            EnqueueThumb(entry.Id);
        }
        SetInteractable("more", _page < _pages);
    }

    static bool TryParseCatalog(string json, out int pages, out List<CatalogEntry> items, out string error) {
        pages = 1;
        items = new List<CatalogEntry>();
        error = null;
        try {
            JObject root = JObject.Parse(json);
            pages = root.Value<int?>("pages") ?? 1;
            JArray arr = root["items"] as JArray;
            if (arr == null) {
                error = "missing items";
                return false;
            }
            for (int i = 0; i < arr.Count; i++) {
                JObject row = arr[i] as JObject;
                if (row == null)
                    continue;
                int id = row.Value<int?>("id") ?? 0;
                string name = row.Value<string>("name") ?? ("#" + id);
                int likes = row.Value<int?>("likes") ?? 0;
                string preview = row.Value<string>("preview");
                if (id <= 0)
                    continue;
                items.Add(new CatalogEntry {
                    Id = id,
                    Name = name,
                    Likes = likes,
                    PreviewPath = string.IsNullOrEmpty(preview) ? "/api/skins/" + id + "/preview" : preview
                });
            }
            return true;
        } catch (Exception ex) {
            error = ex.Message;
            return false;
        }
    }

    static void SpawnCard(CatalogEntry entry) {
        object item = Spawn(_screen, "skinCard");
        if (item == null)
            return;
        SetItemText(item, "skinName", entry.Name);
        SetItemText(item, "skinMeta", entry.Likes + (entry.Likes == 1 ? " like" : " likes"));
        GameObject go = ItemObject(item);
        if (go == null)
            return;
        SkinCatalogRow tag = go.GetComponent<SkinCatalogRow>();
        if (tag == null)
            tag = go.AddComponent<SkinCatalogRow>();
        tag.Id = entry.Id;
        tag.Thumb = ResolveThumbImage(go, item);
        if (CatalogThumbCache.TryGetSprite(entry.Id, out Sprite thumb))
            ApplySpriteToRow(tag, thumb);
        Button button = go.GetComponent<Button>() ?? go.GetComponentInChildren<Button>(true);
        if (button == null)
            return;
        button.onClick.RemoveAllListeners();
        int id = entry.Id;
        button.onClick.AddListener(() => SelectId(id));
    }

    static void EnqueueThumb(int id) {
        if (id <= 0 || _thumbQueued.Contains(id))
            return;
        if (CatalogThumbCache.TryGetSprite(id, out _)) {
            ApplyThumbToCards(id);
            return;
        }
        _thumbQueued.Add(id);
        _thumbQueue.Enqueue(id);
        if (!_thumbWorkerRunning)
            Util.StartCoroutine(ThumbWorker());
    }

    static void StopThumbWorker() {
        _thumbGen++;
        _thumbQueue.Clear();
        _thumbQueued.Clear();
        _thumbWorkerRunning = false;
    }

    static IEnumerator ThumbWorker() {
        _thumbWorkerRunning = true;
        int gen = _thumbGen;
        while (gen == _thumbGen && ScreenIsOpen()) {
            if (_thumbQueue.Count == 0)
                break;
            int id = _thumbQueue.Dequeue();
            _thumbQueued.Remove(id);

            if (CatalogThumbCache.TryGetSprite(id, out _)) {
                ApplyThumbToCards(id);
                continue;
            }

            if (!_byId.TryGetValue(id, out CatalogEntry entry))
                continue;

            string path = string.IsNullOrEmpty(entry.PreviewPath)
                ? "/api/skins/" + id + "/preview"
                : entry.PreviewPath;
            string url = path.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? path
                : CatalogBase + path;

            byte[] bytes = null;
            string etag = null;
            string error = null;
            int status = 0;
            bool done = false;
            System.Threading.ThreadPool.QueueUserWorkItem(_ => {
                try {
                    status = CatalogThumbCache.Fetch(id, url, out bytes, out etag, out error);
                } catch (Exception ex) {
                    status = -1;
                    error = ex.Message;
                } finally {
                    done = true;
                }
            });

            float waited = 0f;
            while (!done && waited < 10.5f && gen == _thumbGen && ScreenIsOpen()) {
                waited += Time.unscaledDeltaTime;
                yield return null;
            }
            if (!done) {
                Plugin.log.LogWarning("Catalog thumb #" + id + " timed out after 10s — skipping");
                continue;
            }
            if (gen != _thumbGen || !ScreenIsOpen())
                break;

            if (status < 0) {
                Plugin.log.LogWarning("Catalog thumb #" + id + " failed: " + (error ?? "unknown"));
                continue;
            }
            if (status > 0)
                CatalogThumbCache.Put(id, bytes, etag);
            ApplyThumbToCards(id);
        }
        _thumbWorkerRunning = false;
        // More items may have been queued while we were finishing.
        if (gen == _thumbGen && ScreenIsOpen() && _thumbQueue.Count > 0)
            Util.StartCoroutine(ThumbWorker());
    }

    static void ApplyThumbToCards(int id) {
        if (!CatalogThumbCache.TryGetSprite(id, out Sprite sprite) || sprite == null)
            return;
        if (_screen == null)
            return;
        GameObject skins = GetObject(_screen, "skins");
        if (skins == null)
            return;
        SkinCatalogRow[] rows = skins.GetComponentsInChildren<SkinCatalogRow>(true);
        for (int i = 0; i < rows.Length; i++) {
            SkinCatalogRow row = rows[i];
            if (row != null && row.Id == id)
                ApplySpriteToRow(row, sprite);
        }
    }

    static void ApplySpriteToRow(SkinCatalogRow row, Sprite sprite) {
        if (row == null || sprite == null)
            return;
        if (row.Thumb == null)
            row.Thumb = ResolveThumbImage(row.gameObject, null);
        if (row.Thumb == null)
            return;
        row.Thumb.sprite = sprite;
        row.Thumb.color = Color.white;
        row.Thumb.preserveAspect = true;
        row.Thumb.enabled = true;
    }

    static Image ResolveThumbImage(GameObject card, object spawnItem) {
        if (card == null)
            return null;
        // Prefer CUCoreUI GetObject on the spawned item (id = skinThumb).
        if (spawnItem != null) {
            MethodInfo getObject = spawnItem.GetType().GetMethod("GetObject", new[] { typeof(string) });
            if (getObject != null) {
                object got = getObject.Invoke(spawnItem, new object[] { "skinThumb" });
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
            if (n.IndexOf("Thumb", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("skinThumb", StringComparison.OrdinalIgnoreCase) >= 0)
                return img;
        }
        // Fallback: first child Image that isn't the card button background.
        for (int i = 0; i < images.Length; i++) {
            Image img = images[i];
            if (img != null && img.gameObject != card)
                return img;
        }
        return null;
    }

    static void ClearCards() {
        ClearSpawned(_screen, "skinCard");
    }

    static void PaintTabs() {
        for (int i = 0; i < TabIds.Length; i++) {
            GameObject go = GetObject(_screen, TabIds[i]);
            if (go == null)
                continue;
            Image image = go.GetComponent<Image>();
            if (image != null)
                image.color = i == _species ? TabOn : TabOff;
        }
    }

    static IEnumerator FetchText(string url, Action<string> ok, Action<string> fail) {
        string result = null;
        string error = null;
        bool done = false;
        System.Threading.ThreadPool.QueueUserWorkItem(_ => {
            try {
                using (var client = new WebClient()) {
                    client.Encoding = Encoding.UTF8;
                    client.Headers[HttpRequestHeader.UserAgent] = UserAgent;
                    result = client.DownloadString(url);
                }
            } catch (Exception ex) {
                error = ex.Message;
            } finally {
                done = true;
            }
        });
        while (!done)
            yield return null;
        if (error != null)
            fail?.Invoke(error);
        else
            ok?.Invoke(result);
    }

    static IEnumerator FetchBytes(string url, Action<byte[]> ok, Action<string> fail) {
        byte[] result = null;
        string error = null;
        bool done = false;
        System.Threading.ThreadPool.QueueUserWorkItem(_ => {
            try {
                using (var client = new WebClient()) {
                    client.Headers[HttpRequestHeader.UserAgent] = UserAgent;
                    result = client.DownloadData(url);
                }
            } catch (Exception ex) {
                error = ex.Message;
            } finally {
                done = true;
            }
        });
        while (!done)
            yield return null;
        if (error != null)
            fail?.Invoke(error);
        else
            ok?.Invoke(result);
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

    static object Spawn(object screen, string id) {
        return screen?.GetType().GetMethod("Spawn")?.Invoke(screen, new object[] { id });
    }

    static void ClearSpawned(object screen, string id) {
        screen?.GetType().GetMethod("ClearSpawned")?.Invoke(screen, new object[] { id });
    }

    static void SetItemText(object item, string id, string text) {
        item?.GetType().GetMethod("SetText")?.Invoke(item, new object[] { id, text ?? "" });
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

    static void SetText(string id, string text) {
        _screen?.GetType().GetMethod("SetText")?.Invoke(_screen, new object[] { id, text ?? "" });
    }

    static void SetInteractable(string id, bool interactable) {
        _screen?.GetType().GetMethod("SetInteractable")?.Invoke(_screen, new object[] { id, interactable });
    }

    static GameObject GetObject(object screen, string id) {
        if (screen == null)
            return null;
        return screen.GetType().GetMethod("GetObject")?.Invoke(screen, new object[] { id }) as GameObject;
    }

    internal static GameObject PreviewHostObject() {
        return GetObject(_screen, "previewImage");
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

    sealed class CatalogEntry {
        internal int Id;
        internal string Name;
        internal int Likes;
        internal string PreviewPath;
    }

    sealed class SkinCatalogHost {
        public void OnTabExpie() => OnTab(0);
        public void OnTabMilky() => OnTab(1);
        public void OnTabDune() => OnTab(2);
        public void OnLoadMore() => SkinCatalogBrowser.OnLoadMore();
        public void OnApplySkin() => SkinCatalogBrowser.OnApplySkin();
        public void OnMakeSkin() => SkinCatalogBrowser.OnMakeSkin();
    }
}

internal sealed class SkinCatalogRow : MonoBehaviour {
    internal int Id;
    internal Image Thumb;
}

internal sealed class SkinApplySlotTag : MonoBehaviour {
    internal string Slot;
}
