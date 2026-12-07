using System.Collections.Generic;
using CasualtiesTogetherUtils;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Together;

// lean-spot bigpack on the main-menu art.
// uses the same hover popup style as Experiment/SleepingBag (AdaptiveButton TMP fade), not UITooltip.
internal static class MenuBigpackHotspot {
    const string ObjectName = "TogetherMenuBigpack";
    const string Label = "Skin Browser";
    // MenuBackground prop space is center-anchored ~2100x1180 — left rock lean near radio/mp3.
    static readonly Vector2 LayerPos = Vector2.zero;
    static readonly Vector2 ClickablePos = new Vector2(-680f, 90f);
    static readonly Vector2 ClickableSize = new Vector2(240f, 320f);
    static readonly Vector2 LabelPos = new Vector2(-680f, 270f);
    static readonly Vector2 LabelSize = new Vector2(280f, 52f);

    static GameObject _go;
    static RectTransform _rt;
    static Sprite _sprite;
    static Sprite _hoverSprite;
    static Texture2D _tex;
    static Texture2D _hoverTex;

    internal static void Ensure() {
        PreRunScript pre = PreRunScript.instance;
        if (pre == null)
            return;
        Transform bg = pre.transform.Find("MenuBackground");
        if (bg == null)
            return;
        Transform settingsLayer = bg.Find("SleepingBag");
        if (settingsLayer == null)
            return;

        if (_go != null) {
            PlaceUnderPropLabels(bg);
            HookParallax(settingsLayer as RectTransform);
            return;
        }

        Sprite idle = LoadArt("textures.menu-bigpack.png", "menu-bigpack", ref _tex, ref _sprite);
        Sprite hover = LoadArt("textures.menu-bigpack-hover.png", "menu-bigpack-hover", ref _hoverTex, ref _hoverSprite);
        if (idle == null)
            return;
        if (hover == null)
            hover = idle;

        // same shell as Experiment / SleepingBag: layer + Clickable + Overlay + Text
        // idle = weak rim; overlay = strong rim (AdaptiveButton fades overlay in on hover)
        _go = new GameObject(ObjectName);
        _go.transform.SetParent(bg, false);
        _rt = _go.AddComponent<RectTransform>();
        StretchCenter(_rt, LayerPos, new Vector2(2100f, 1180f));
        // under DropCapsule (credits) / SleepingBag (settings) so their art + hover text draw on top.
        PlaceUnderPropLabels(bg);

        RectTransform clickable = CreateChild(_go.transform, "Clickable", ClickablePos, ClickableSize);
        Image art = clickable.gameObject.AddComponent<Image>();
        art.sprite = idle;
        art.preserveAspect = true;
        art.raycastTarget = false;
        art.color = Color.white;

        RectTransform overlayRt = CreateChild(_go.transform, "Overlay", ClickablePos, ClickableSize);
        Image overlay = overlayRt.gameObject.AddComponent<Image>();
        overlay.sprite = hover;
        overlay.preserveAspect = true;
        overlay.raycastTarget = false;
        overlay.color = new Color(1f, 1f, 1f, 0.025f);

        RectTransform textRt = CreateChild(_go.transform, "Text", LabelPos, LabelSize);
        TextMeshProUGUI label = textRt.gameObject.AddComponent<TextMeshProUGUI>();
        StyleLabel(label, bg.Find("Experiment/Text"));

        MenuPropHover popup = clickable.gameObject.AddComponent<MenuPropHover>();
        popup.overlay = overlay;
        popup.text = label;
        popup.onClick = OnClick;

        HookParallax(settingsLayer as RectTransform);
    }

    static void OnClick() {
        Util.PlayUISound(PlayerCamera.UISoundType.Click);
        SkinCatalogBrowser.Open();
    }

    // DropCapsule = credits, SleepingBag = settings. keep bag below those layers.
    static void PlaceUnderPropLabels(Transform bg) {
        if (_rt == null || bg == null)
            return;
        Transform credits = bg.Find("DropCapsule");
        if (credits != null) {
            _rt.SetSiblingIndex(credits.GetSiblingIndex());
            return;
        }
        Transform settings = bg.Find("SleepingBag");
        if (settings != null) {
            _rt.SetSiblingIndex(settings.GetSiblingIndex());
            return;
        }
        _rt.SetAsLastSibling();
    }

    static void StyleLabel(TextMeshProUGUI label, Transform experimentText) {
        label.text = Label;
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 36f;
        label.color = new Color(1f, 1f, 1f, 0f);
        label.raycastTarget = false;
        if (experimentText != null && experimentText.TryGetComponent(out TextMeshProUGUI sample)) {
            label.font = sample.font;
            label.fontSharedMaterial = sample.fontSharedMaterial;
            label.fontSize = sample.fontSize;
            if (sample.fontSize < 1f)
                label.fontSize = 36f;
        }
    }

    static RectTransform CreateChild(Transform parent, string name, Vector2 pos, Vector2 size) {
        GameObject go = new GameObject(name);
        go.transform.SetParent(parent, false);
        RectTransform rt = go.AddComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        rt.localScale = Vector3.one;
        return rt;
    }

    static void StretchCenter(RectTransform rt, Vector2 pos, Vector2 size) {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        rt.localScale = Vector3.one;
    }

    static void HookParallax(RectTransform settingsLayer) {
        if (_rt == null || settingsLayer == null)
            return;
        MenuParallax parallax = MenuParallax.instance;
        if (parallax == null)
            parallax = Object.FindObjectOfType<MenuParallax>();
        if (parallax == null || parallax.parallax == null || parallax.parallax.layers == null)
            return;

        for (int i = 0; i < parallax.parallax.layers.Count; i++) {
            MenuParallax.ParallaxLayerInfo existing = parallax.parallax.layers[i];
            if (existing != null && existing.reference == _rt) {
                existing.mouseMoveScale = FindLayerScale(parallax.parallax.layers, settingsLayer);
                existing.originalPos = LayerPos;
                return;
            }
        }

        parallax.parallax.layers.Add(new MenuParallax.ParallaxLayerInfo {
            reference = _rt,
            mouseMoveScale = FindLayerScale(parallax.parallax.layers, settingsLayer),
            originalPos = LayerPos,
        });
    }

    static float FindLayerScale(List<MenuParallax.ParallaxLayerInfo> layers, RectTransform settingsLayer) {
        for (int i = 0; i < layers.Count; i++) {
            MenuParallax.ParallaxLayerInfo layer = layers[i];
            if (layer == null || layer.reference == null)
                continue;
            if (layer.reference == settingsLayer || layer.reference.name == "SleepingBag")
                return layer.mouseMoveScale;
        }
        return 0.04f;
    }

    static Sprite LoadArt(string resource, string name, ref Texture2D tex, ref Sprite sprite) {
        if (sprite != null)
            return sprite;
        byte[] bytes = CoopModAssets.ReadResource(resource);
        if (bytes == null || bytes.Length == 0)
            return null;
        if (tex != null)
            Object.Destroy(tex);
        tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        tex.name = name;
        if (!ImageConversion.LoadImage(tex, bytes)) {
            Object.Destroy(tex);
            tex = null;
            return null;
        }
        tex.filterMode = FilterMode.Bilinear;
        sprite = Util.CreateSprite(tex, 100f);
        sprite.name = name;
        return sprite;
    }
}

// mirrors AdaptiveButton hover: distance-based overlay + TMP label fade, custom click.
internal sealed class MenuPropHover : MonoBehaviour {
    internal Image overlay;
    internal TextMeshProUGUI text;
    internal System.Action onClick;

    RectTransform _rect;

    void Start() {
        _rect = GetComponent<RectTransform>();
    }

    void Update() {
        if (_rect == null)
            _rect = GetComponent<RectTransform>();
        float dist = DistanceToCursor();
        if (MenuBusy())
            dist = 99999f;

        float overlayA = Mathf.Max(1f - dist * 0.005f, 0.025f);
        if (overlay != null)
            overlay.color = Color.Lerp(overlay.color, new Color(1f, 1f, 1f, overlayA), Time.unscaledDeltaTime * 3f);

        float textA = dist <= 0f ? 1f : 0f;
        if (text != null)
            text.color = Color.Lerp(text.color, new Color(1f, 1f, 1f, textA), Time.unscaledDeltaTime * 3f);

        if (Input.GetMouseButtonDown(0) && dist <= 0f)
            onClick?.Invoke();
    }

    static bool MenuBusy() {
        PreRunScript pre = PreRunScript.instance;
        if (pre == null)
            return true;
        if (pre.runSettingsScreen != null && pre.runSettingsScreen.activeSelf)
            return true;
        if (pre.contentWarning != null && pre.contentWarning.activeSelf)
            return true;
        if (pre.tutorialWarning != null && pre.tutorialWarning.activeSelf)
            return true;
        if (ScrollableText.textExists)
            return true;
        if (SettingsMenu.instance != null)
            return true;
        if (pre.creditsScreen != null && pre.creditsScreen.activeSelf)
            return true;
        if (UIMainMenu.IsOpen())
            return true;
        if (SkinCatalogBrowser.IsOpen)
            return true;
        return false;
    }

    float DistanceToCursor() {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(_rect, Input.mousePosition, null, out Vector2 local);
        Rect rect = _rect.rect;
        if (rect.Contains(local))
            return 0f;
        float x = Mathf.Clamp(local.x, rect.xMin, rect.xMax);
        float y = Mathf.Clamp(local.y, rect.yMin, rect.yMax);
        return Vector2.Distance(local, new Vector2(x, y));
    }
}
