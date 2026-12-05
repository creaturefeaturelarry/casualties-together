using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

// Vanilla item art. The world sprite stays the game's. A player's Items folder
// replaces it only while that player is wearing the item.
internal static class ItemSkins {
    internal const string FolderName = "Items";

    // sprite names the editor writes. the worn renderer is swapped only when its name is here.
    internal static readonly HashSet<string> Names = new HashSet<string>(StringComparer.Ordinal) {
        "bigPack", "legpouch", "fannypack", "materialpouch", "bikeHelmet", "dustmask",
        "safetyglasses", "blindfold", "balaclava", "balaclavaMilky", "balaclavaDune",
        "latexgloves", "latexgloves2", "warmerdown", "warmerup", "warmerhand",
        "limbwrapsarm", "limbwraphandf", "limbwraphandb", "limbwrapfoot",
        "tornshirttop", "tornshirtbottom", "sneakers",
        "hoodiedown", "hoodieup", "hoodiearmup", "hoodiearmdown", "hoodiehand", "hoodiethigh",
        "bandolierup", "bandolierdown", "kneepad", "belt", "holidayhat", "holidayhatmilky"
    };

    private static readonly List<Sprite> OwnedSprites = new List<Sprite>();
    private static readonly List<Texture2D> OwnedTextures = new List<Texture2D>();
    private static readonly List<Sprite> Matched = new List<Sprite>();

    internal static bool IsName(string name) {
        return !string.IsNullOrEmpty(name) && Names.Contains(name);
    }

    internal static void LoadSlot(string slotRoot) {
        ClearOwned();
        SpriteReplacerPlugin.LoadedItemSprites.Clear();
        if (string.IsNullOrEmpty(slotRoot)) {
            return;
        }

        LoadFolder(Path.Combine(slotRoot, FolderName), SpriteReplacerPlugin.LoadedItemSprites, OwnedSprites, OwnedTextures);
    }

    internal static void ClearLoaded() {
        ClearOwned();
        SpriteReplacerPlugin.LoadedItemSprites.Clear();
    }

    internal static void LoadFolder(string folder, Dictionary<string, Sprite> into, List<Sprite> sprites, List<Texture2D> textures) {
        if (into == null || string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) {
            return;
        }

        foreach (string file in Directory.GetFiles(folder, "*.png")) {
            string name = Path.GetFileNameWithoutExtension(file);
            if (!IsName(name) || into.ContainsKey(name)) {
                continue;
            }

            Sprite sprite = ReadSprite(file, name, textures);
            if (sprite == null) {
                continue;
            }

            sprites?.Add(sprite);
            into[name] = sprite;
        }
    }

    // a received zip entry. the texture stays with the package.
    internal static Sprite SpriteFromPng(byte[] data, string name, List<Texture2D> textures) {
        if (!IsName(name) || data == null) {
            return null;
        }

        Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Point
        };
        if (!ImageConversion.LoadImage(texture, data)) {
            UnityEngine.Object.Destroy(texture);
            return null;
        }

        textures?.Add(texture);
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 8f);
        sprite.name = name;
        return sprite;
    }

    internal static void Apply(Body body, Item item) {
        if (item == null) {
            return;
        }

        if (!WornBy(body, item)) {
            // a failed wear must not strip a sprite that is still on somebody else.
            if (item.transform.parent == null || item.transform.parent.GetComponent<Limb>() == null) {
                Release(item);
            }
            return;
        }

        IReadOnlyDictionary<string, Sprite> sprites = ForBody(body);
        SpriteRenderer renderer = item.GetComponent<SpriteRenderer>();
        if (renderer != null) {
            ApplyMain(item, renderer, sprites);
        }

        if (!item.TryGetComponent<Wearable>(out Wearable wearable) || wearable.secondaryObjects == null) {
            return;
        }

        foreach (GameObject extra in wearable.secondaryObjects) {
            if (extra == null) {
                continue;
            }

            SpriteRenderer piece = extra.GetComponent<SpriteRenderer>();
            if (piece == null || piece.sprite == null) {
                continue;
            }

            Sprite custom = Find(sprites, piece.sprite.name);
            if (custom != null && piece.sprite.texture != custom.texture) {
                piece.sprite = MatchPivot(custom, piece.sprite);
            }
        }
    }

    internal static void Release(Item item) {
        if (item == null) {
            return;
        }

        WornItemSkin state = item.GetComponent<WornItemSkin>();
        if (state == null) {
            return;
        }

        SpriteRenderer renderer = item.GetComponent<SpriteRenderer>();
        if (renderer != null && state.Stock != null) {
            renderer.sprite = state.Stock;
        }

        UnityEngine.Object.Destroy(state);
    }

    internal static void ReleaseWorn(Body body) {
        if (body == null) {
            return;
        }

        try {
            foreach (Item item in body.GetAllWearables()) {
                Release(item);
            }
        } catch {
            // a body mid-spawn has no wearable list yet.
        }
    }

    internal static void Refresh(Body body) {
        if (body == null) {
            return;
        }

        try {
            foreach (Item item in body.GetAllWearables()) {
                Apply(body, item);
            }
        } catch {
            // a body mid-spawn has no wearable list yet.
        }
    }

    internal static void RefreshAll() {
        foreach (Body body in UnityEngine.Object.FindObjectsOfType<Body>()) {
            Refresh(body);
        }
    }

    // json import keeps the body in skin.json. item pngs travel beside it, in the zip or the folder.
    internal static void TakeAlongside(string jsonSource, string targetRoot) {
        if (string.IsNullOrEmpty(targetRoot)) {
            return;
        }

        string target = Path.Combine(targetRoot, FolderName);
        if (Directory.Exists(target)) {
            Directory.Delete(target, true);
        }

        if (string.IsNullOrEmpty(jsonSource)) {
            return;
        }

        if (jsonSource.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
            || jsonSource.EndsWith(".casutogether", StringComparison.OrdinalIgnoreCase)) {
            ExtractZip(jsonSource, target);
            return;
        }

        string folder = Path.GetDirectoryName(jsonSource);
        if (!string.IsNullOrEmpty(folder)) {
            CopyKnown(Path.Combine(folder, FolderName), target);
        }
    }

    private static void ApplyMain(Item item, SpriteRenderer renderer, IReadOnlyDictionary<string, Sprite> sprites) {
        WornItemSkin state = item.GetComponent<WornItemSkin>();
        bool showingCustom = state != null && state.Applied != null && renderer.sprite == state.Applied;
        Sprite basis = showingCustom ? state.Stock : renderer.sprite;
        Sprite custom = basis == null ? null : Find(sprites, basis.name);
        if (custom != null && showingCustom && state.Applied == custom) {
            return;
        }

        if (custom != null) {
            if (state == null) {
                state = item.gameObject.AddComponent<WornItemSkin>();
            }

            state.Stock = basis;
            Sprite worn = MatchPivot(custom, basis);
            state.Applied = worn;
            renderer.sprite = worn;
            return;
        }

        if (showingCustom && state.Stock != null) {
            renderer.sprite = state.Stock;
        }

        if (state != null) {
            UnityEngine.Object.Destroy(state);
        }
    }

    private static IReadOnlyDictionary<string, Sprite> ForBody(Body body) {
        if (body == null) {
            return null;
        }

        // single player, and this machine's body, read the open slot. other players read the skin they sent.
        if (!MpBody.IsActive || MpBody.CanApply(body)) {
            if (SpriteReplacerPlugin.IsDefaultSlotName(SpriteReplacerPlugin.ActiveSlot)) {
                return null;
            }

            return SpriteReplacerPlugin.LoadedItemSprites;
        }

        return MpSkinSync.ItemSpritesForBody(body);
    }

    private static bool WornBy(Body body, Item item) {
        if (body == null || item == null || item.transform.parent == null) {
            return false;
        }

        Limb limb = item.transform.parent.GetComponent<Limb>();
        return limb != null && limb.body == body;
    }

    private static Sprite Find(IReadOnlyDictionary<string, Sprite> sprites, string name) {
        if (sprites == null || !IsName(name)) {
            return null;
        }

        return sprites.TryGetValue(name, out Sprite sprite) && sprite != null ? sprite : null;
    }

    // the editor draws from the center. a vanilla sprite with another pivot keeps that anchor.
    private static Sprite MatchPivot(Sprite art, Sprite stock) {
        if (art == null || stock == null || art.texture == null) {
            return art;
        }

        float ppu = stock.pixelsPerUnit > 0f ? stock.pixelsPerUnit : 8f;
        float nx = stock.rect.width > 0f ? stock.pivot.x / stock.rect.width : 0.5f;
        float ny = stock.rect.height > 0f ? stock.pivot.y / stock.rect.height : 0.5f;
        if (Math.Abs(ppu - 8f) < 0.01f && Math.Abs(nx - 0.5f) < 0.02f && Math.Abs(ny - 0.5f) < 0.02f) {
            return art;
        }

        Sprite matched = Sprite.Create(art.texture, new Rect(0, 0, art.texture.width, art.texture.height), new Vector2(nx, ny), ppu);
        matched.name = art.name;
        Matched.Add(matched);
        return matched;
    }

    private static Sprite ReadSprite(string file, string name, List<Texture2D> textures) {
        try {
            return SpriteFromPng(File.ReadAllBytes(file), name, textures);
        } catch (Exception ex) {
            SpriteReplacerPlugin.Log.LogWarning("Could not read item sprite " + file + ": " + ex.Message);
            return null;
        }
    }

    private static void ExtractZip(string path, string target) {
        try {
            using ZipArchive zip = ZipFile.OpenRead(path);
            foreach (ZipArchiveEntry entry in zip.Entries) {
                string[] parts = entry.FullName.Replace('\\', '/').Split('/');
                if (parts.Length != 2 || !parts[0].Equals(FolderName, StringComparison.OrdinalIgnoreCase)) {
                    continue;
                }

                string name = Path.GetFileNameWithoutExtension(parts[1]);
                if (!IsName(name) || !parts[1].EndsWith(".png", StringComparison.OrdinalIgnoreCase)) {
                    continue;
                }

                Directory.CreateDirectory(target);
                entry.ExtractToFile(Path.Combine(target, name + ".png"), true);
            }
        } catch (Exception ex) {
            SpriteReplacerPlugin.Log.LogWarning("Could not read item sprites from " + path + ": " + ex.Message);
        }
    }

    private static void CopyKnown(string source, string target) {
        if (!Directory.Exists(source)) {
            return;
        }

        foreach (string file in Directory.GetFiles(source, "*.png")) {
            string name = Path.GetFileNameWithoutExtension(file);
            if (!IsName(name)) {
                continue;
            }

            Directory.CreateDirectory(target);
            File.Copy(file, Path.Combine(target, name + ".png"), true);
        }
    }

    private static void ClearOwned() {
        foreach (Sprite sprite in OwnedSprites) {
            if (sprite != null) {
                UnityEngine.Object.Destroy(sprite);
            }
        }

        OwnedSprites.Clear();
        foreach (Texture2D texture in OwnedTextures) {
            if (texture != null) {
                UnityEngine.Object.Destroy(texture);
            }
        }

        OwnedTextures.Clear();
        foreach (Sprite sprite in Matched) {
            if (sprite != null) {
                UnityEngine.Object.Destroy(sprite);
            }
        }

        Matched.Clear();
    }
}

// remembers the vanilla worn sprite so a drop, a trade, or another wearer can have it back.
internal sealed class WornItemSkin : MonoBehaviour {
    internal Sprite Stock;
    internal Sprite Applied;
}

internal static class ItemSkinWearPatch {
    static void Postfix(Wearable __instance, Body body) {
        if (__instance == null) {
            return;
        }

        ItemSkins.Apply(body, __instance.GetComponent<Item>());
    }
}

internal static class ItemSkinBodyPatch {
    static void Postfix(Body __instance, Item item) {
        ItemSkins.Apply(__instance, item);
    }
}

internal static class ItemSkinDropPatch {
    static void Postfix(Item item) {
        if (item == null || (item.transform.parent != null && item.transform.parent.GetComponent<Limb>() != null)) {
            return;
        }

        ItemSkins.Release(item);
    }
}
