using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

internal static class WoundViewIntegration {
    private static readonly Dictionary<int, Sprite> Originals = new Dictionary<int, Sprite>();
    // stock sprite name, kept after a skin sprite on this image is destroyed
    private static readonly Dictionary<int, string> StockNames = new Dictionary<int, string>();
    // vanilla slot size, taken while the stock sprite is still on the image
    private static readonly Dictionary<int, Vector2> StockSizes = new Dictionary<int, Vector2>();
    private static readonly List<WoundView> Live = new List<WoundView>(4);
    private static int _prunePendingAt = StaleIds.FirstThreshold;

    // wound views are rebuilt, and their images and renderers are keyed by instance id.
    private static void PruneDestroyed() {
        if (Originals.Count < _prunePendingAt && StockSizes.Count < _prunePendingAt) {
            return;
        }

        HashSet<int> live = StaleIds.LiveIds<Image>();
        live.UnionWith(StaleIds.LiveIds<SpriteRenderer>());
        StaleIds.RemoveMissing(Originals, live);
        StaleIds.RemoveMissing(StockNames, live);
        StaleIds.RemoveMissing(StockSizes, live);
        _prunePendingAt = Math.Max(StaleIds.FirstThreshold, Originals.Count * 2);
    }

    internal static void Note(WoundView view) {
        if (view == null || Live.Contains(view)) {
            return;
        }

        Live.Add(view);
    }

    internal static void Visit(Action<WoundView> visit) {
        if (visit == null) {
            return;
        }

        for (int i = Live.Count - 1; i >= 0; i--) {
            WoundView view = Live[i];
            if (view == null) {
                Live.RemoveAt(i);
                continue;
            }

            if (!view.gameObject.scene.IsValid()) {
                continue;
            }

            visit(view);
        }
    }

    internal static void ApplyAll() {
        Visit(Apply);
    }

    // species retarget swaps stock head sprites; keep the lookup key on the live stock art.
    internal static void RememberStock(Image image) {
        if (image == null || image.sprite == null) {
            return;
        }

        int id = image.GetInstanceID();
        Originals[id] = image.sprite;
        StockNames[id] = image.sprite.name;
        StockSizes[id] = image.rectTransform.sizeDelta;
    }

    // a package dispose used to destroy the sprite still sitting on the panel and leave a blank limb.
    internal static void ReleaseOwned(IReadOnlyDictionary<string, Sprite> sprites) {
        if (sprites == null || sprites.Count == 0) {
            return;
        }

        HashSet<Sprite> owned = new HashSet<Sprite>();
        foreach (Sprite sprite in sprites.Values) {
            if (sprite != null) {
                owned.Add(sprite);
            }
        }

        if (owned.Count == 0) {
            return;
        }

        Visit(view => RestoreOwned(view, owned));
    }

    private static void RestoreOwned(WoundView view, HashSet<Sprite> owned) {
        if (view == null) {
            return;
        }

        foreach (Image image in view.GetComponentsInChildren<Image>(true)) {
            if (image == null || image.sprite == null || !owned.Contains(image.sprite)) {
                continue;
            }

            PutStock(image, image.GetInstanceID());
        }

        foreach (SpriteRenderer renderer in view.GetComponentsInChildren<SpriteRenderer>(true)) {
            if (renderer == null || renderer.sprite == null || !owned.Contains(renderer.sprite)) {
                continue;
            }

            int id = renderer.GetInstanceID();
            Sprite stock = StockSprite(id, null);
            if (stock != null && !owned.Contains(stock)) {
                renderer.sprite = stock;
            }
        }
    }

    private static void PutStock(Image image, int id) {
        Sprite stock = StockSprite(id, null);
        if (stock == null) {
            return;
        }

        image.sprite = stock;
        if (StockSizes.TryGetValue(id, out Vector2 size)) {
            image.rectTransform.sizeDelta = size;
        }
    }

    // skin pngs are created at 8 pixels per unit. the prefab wound art is not.
    private static bool IsLoadedArt(Sprite sprite) {
        return sprite != null && sprite.pixelsPerUnit > 0f && sprite.pixelsPerUnit <= 12f;
    }

    private static Sprite StockSprite(int id, Sprite current) {
        if (Originals.TryGetValue(id, out Sprite saved) && saved != null && !IsLoadedArt(saved)) {
            return saved;
        }

        string name = null;
        if (current != null) {
            name = current.name;
        } else if (!StockNames.TryGetValue(id, out name)) {
            name = null;
        }

        if (!string.IsNullOrEmpty(name) && DefaultSpriteExport.TryGetStock(name, out Sprite stock) && stock != null) {
            return stock;
        }

        return saved != null ? saved : null;
    }

    private static void KeepStock(int id, Sprite stock) {
        if (stock == null) {
            return;
        }

        Originals[id] = stock;
        if (!string.IsNullOrEmpty(stock.name)) {
            StockNames[id] = stock.name;
        }
    }

    // Replacement art loads at 8 pixels per unit, so scale the native size by the ratio to the stock sprite.
    private static void SizeLikeStock(Image image, Sprite stock, Sprite replacement) {
        image.SetNativeSize();
        if (stock != null && stock.pixelsPerUnit > 0f && replacement.pixelsPerUnit > 0f) {
            image.rectTransform.sizeDelta *= replacement.pixelsPerUnit / stock.pixelsPerUnit;
        }
    }

    internal static void Apply(WoundView view) {
        if (view == null) {
            return;
        }

        PruneDestroyed();
        IReadOnlyDictionary<string, Sprite> sprites = SpritesForView(view);
        HashSet<string> colored = ColoredForView(view);
        HashSet<string> replaced = new HashSet<string>();
        foreach (Image image in view.GetComponentsInChildren<Image>(true)) {
            if (image == null) {
                continue;
            }

            int id = image.GetInstanceID();
            Sprite current = image.sprite;
            bool missing = current == null;
            Sprite original = StockSprite(id, current);
            if (original == null) {
                if (missing || current == null) {
                    continue;
                }
                original = current;
            }
            KeepStock(id, IsLoadedArt(original) ? StockSprite(id, original) ?? original : original);
            original = Originals.TryGetValue(id, out Sprite kept) && kept != null ? kept : original;
            if (missing) {
                current = original;
                image.sprite = original;
            }
            // only sample the box while stock art is showing. a custom sprite's size is the one we just wrote.
            if (!missing && current == original) {
                StockSizes[id] = image.rectTransform.sizeDelta;
            }
            DefaultSpriteExport.Capture(original);

            Sprite replacement;
            if (sprites != null && sprites.TryGetValue(original.name, out replacement) && replacement != null) {
                if (current != replacement) {
                    image.sprite = replacement;
                    // custom wound art is often larger/square vs stock; match vanilla Start() sizing.
                    image.SetNativeSize();
                }
                // vanilla slot times how the new png compares to the stock sprite. gunsaw does this.
                // setNativeSize was ignoring that slot, and our sprites are 8 pixels per unit, so they blew up.
                FitToStock(image, id, original, replacement);
                replaced.Add(replacement.name);
            } else if (missing || current != original) {
                if (original != null) {
                    image.sprite = original;
                }
                if (StockSizes.TryGetValue(id, out Vector2 stockSize)) {
                    image.rectTransform.sizeDelta = stockSize;
                }
            }
        }

        foreach (SpriteRenderer renderer in view.GetComponentsInChildren<SpriteRenderer>(true)) {
            if (renderer == null) {
                continue;
            }

            int rendererId = renderer.GetInstanceID();
            Sprite current = renderer.sprite;
            bool missing = current == null;
            Sprite original = StockSprite(rendererId, current);
            if (original == null) {
                if (missing || current == null) {
                    continue;
                }
                original = current;
            }
            KeepStock(rendererId, IsLoadedArt(original) ? StockSprite(rendererId, original) ?? original : original);
            original = Originals.TryGetValue(rendererId, out Sprite kept) && kept != null ? kept : original;
            if (missing) {
                current = original;
                renderer.sprite = original;
            }
            DefaultSpriteExport.Capture(original);

            Sprite replacement;
            if (sprites != null && sprites.TryGetValue(original.name, out replacement) && replacement != null) {
                renderer.sprite = replacement;
                replaced.Add(replacement.name);
            } else if (missing || current != original) {
                renderer.sprite = original;
            }
        }

        ShowCustomColors(view, colored);
        DefaultSpriteExport.ExportWoundSpecies(view);
        DefaultSpriteExport.ExportNew();
    }

    // gunsaw keeps the vanilla box, then grows it only by how the new drawing compares to the stock sprite.
    private static void FitToStock(Image image, int id, Sprite stock, Sprite custom) {
        if (!StockSizes.TryGetValue(id, out Vector2 box)) {
            box = image.rectTransform.sizeDelta;
            StockSizes[id] = box;
        }

        float stockW = stock != null ? stock.rect.width : 0f;
        float stockH = stock != null ? stock.rect.height : 0f;
        float scaleX = stockW > 0.5f ? custom.rect.width / stockW : 1f;
        float scaleY = stockH > 0.5f ? custom.rect.height / stockH : 1f;
        image.rectTransform.sizeDelta = new Vector2(box.x * scaleX, box.y * scaleY);
    }

    // the game tints the inner wound near black. keep a custom color visible.
    internal static void ShowCustomColors(WoundView view) {
        ShowCustomColors(view, ColoredForView(view));
    }

    private static void ShowCustomColors(WoundView view, HashSet<string> colored) {
        if (view == null || view.limbImages == null || colored == null) {
            return;
        }

        foreach (Image image in view.limbImages) {
            if (image == null || image.transform.childCount == 0) {
                continue;
            }

            Image middle = image.transform.GetChild(0).GetComponent<Image>();
            if (middle == null || middle.sprite == null) {
                continue;
            }

            if (!colored.Contains(middle.sprite.name)) {
                continue;
            }

            Color color = middle.color;
            middle.color = new Color(1f, 1f, 1f, color.a);
        }
    }

    internal static void RefreshForBody(Body body) {
        if (body == null) {
            return;
        }

        Visit(view => {
            if (view.body == body) {
                Apply(view);
            }
        });
    }

    private static IReadOnlyDictionary<string, Sprite> SpritesForView(WoundView view) {
        Body body = view != null ? view.body : null;
        // a remote panel with no package stays stock. falling back to LoadedSprites painted the local wound set onto them.
        if (body != null && !MpBody.CanApply(body)) {
            return MpSkinSync.SpritesForBody(body);
        }
        return SpriteReplacerPlugin.LoadedSprites;
    }

    private static HashSet<string> ColoredForView(WoundView view) {
        Body body = view != null ? view.body : null;
        if (body != null && !MpBody.CanApply(body)) {
            return MpSkinSync.ColoredWoundSpritesForBody(body);
        }
        return SpriteReplacerPlugin.ColoredWoundSprites;
    }
}