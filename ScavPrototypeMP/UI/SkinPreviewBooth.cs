#if FULLGAME
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace Together;

// Offscreen character booth → RenderTexture in the Skin Browser.
// Spawns without CharacterSpawn (menu has no WorldGeneration.world / runSettings).
// Run/Jump is the website jumpTrack baked to AnimationClips (assets/anim/SkinPreviewJump_*.anim).
internal static class SkinPreviewBooth {
    const float PreviewScale = 0.5f;
    const float CamLocalY = 0.45f;
    // Ortho was 1.15 with scale 0.5 — canceled the shrink. Zoom out so half-scale actually looks small.
    const float CamOrtho = 2.35f;
    const int BoothLayer = 31;
    static readonly Vector3 BoothPos = new Vector3(24000f, 0f, 0f);
    static readonly string[] PrefabPaths = {
        "Special/Characters/Experiment",
        "Special/Characters/Milky",
        "Special/Characters/Dune",
    };

    static GameObject _root;
    static GameObject _holder;
    static readonly GameObject[] _chars = new GameObject[3];
    static readonly Body[] _bodies = new Body[3];
    static int _species = -1;
    static GameObject _character;
    static Body _body;
    static Camera _cam;
    static RenderTexture _rt;
    static RawImage _raw;
    static SkinPreviewDriver _driver;
    static readonly List<Sprite> _linkedRights = new List<Sprite>();
    static readonly List<Object> _owned = new List<Object>();
    static Sprite _staticPreview;
    static Texture2D _staticTex;
    static int _boothMask = -1;

    // Body.Awake touches WorldGeneration.world — skip that path while we first-activate a preview.
    internal static bool SuppressBodyAwake;

    internal static void Ensure() {
        if (_root != null)
            return;
        _root = new GameObject("TogetherSkinPreviewBooth");
        Object.DontDestroyOnLoad(_root);
        _root.transform.position = BoothPos;
        SetLayer(_root, BoothLayer);

        _holder = new GameObject("Holder");
        _holder.transform.SetParent(_root.transform, false);
        _holder.transform.localPosition = Vector3.zero;
        SetLayer(_holder, BoothLayer);

        GameObject camGo = new GameObject("PreviewCam");
        camGo.transform.SetParent(_root.transform, false);
        camGo.transform.localPosition = new Vector3(0f, CamLocalY, -10f);
        camGo.transform.localRotation = Quaternion.identity;
        _cam = camGo.AddComponent<Camera>();
        _cam.orthographic = true;
        _cam.orthographicSize = CamOrtho;
        _cam.nearClipPlane = 0.05f;
        _cam.farClipPlane = 50f;
        _cam.clearFlags = CameraClearFlags.SolidColor;
        _cam.backgroundColor = new Color(0.08f, 0.08f, 0.09f, 1f);
        if (_boothMask < 0)
            _boothMask = 1 << BoothLayer;
        _cam.cullingMask = _boothMask;
        _cam.depth = 100f;
        _cam.allowHDR = false;
        _cam.allowMSAA = false;
        _cam.enabled = false;
        SetLayer(camGo, BoothLayer);

        _rt = new RenderTexture(640, 640, 0, RenderTextureFormat.ARGB32) {
            filterMode = FilterMode.Point,
            name = "SkinPreviewRT",
            antiAliasing = 1
        };
        _cam.targetTexture = _rt;
    }

    internal static void Show(int species, string name, Dictionary<string, Sprite> sprites,
        List<Sprite> linkedRights, List<Object> owned) {
        Ensure();
        ClearOwnedOnly();
        if (linkedRights != null)
            _linkedRights.AddRange(linkedRights);
        if (owned != null)
            _owned.AddRange(owned);

        if (!HookRawImage()) {
            Plugin.log.LogWarning("Skin preview: previewImage host missing.");
            return;
        }

        if (!EnsureCharacter(species)) {
            Plugin.log.LogWarning("Skin preview could not spawn character for species " + species);
            ShowStaticOnRaw();
            return;
        }

        BodySkinBinding binding = _body.GetComponent<BodySkinBinding>();
        if (binding == null)
            binding = _body.gameObject.AddComponent<BodySkinBinding>();
        binding.Bind(_body, sprites, name ?? "catalog");
        FacialExpression face = FindFace(_body);
        if (face != null)
            SkinFace.ApplyReplacementToFace(face, sprites);

        PinCharacter();
        if (_driver == null)
            _driver = _root.AddComponent<SkinPreviewDriver>();
        _driver.Arm(_body, _character != null ? _character.transform : _body.transform,
            _species, PreviewScale);
        if (_cam != null) {
            _cam.transform.localPosition = new Vector3(0f, CamLocalY, -10f);
            _cam.orthographicSize = CamOrtho;
            _cam.enabled = true;
            _cam.Render();
        }
        if (_raw != null)
            _raw.texture = _rt;
    }

    internal static void SetStaticPreview(byte[] png) {
        Ensure();
        ClearStatic();
        if (png == null || png.Length == 0)
            return;
        _staticTex = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "SkinCatalogPreview"
        };
        if (!ImageConversion.LoadImage(_staticTex, png)) {
            Object.Destroy(_staticTex);
            _staticTex = null;
            return;
        }
        _staticPreview = Sprite.Create(_staticTex,
            new Rect(0f, 0f, _staticTex.width, _staticTex.height),
            new Vector2(0.5f, 0.5f), 8f);
        _staticPreview.name = "SkinCatalogPreviewSprite";
        if (_character == null || !_character.activeInHierarchy)
            ShowStaticOnRaw();
    }

    internal static void Clear() {
        if (_driver != null)
            _driver.Disarm();
        HideAllCharacters();
        ClearOwnedOnly();
        ClearStatic();
        _character = null;
        _body = null;
        _species = -1;
        if (_cam != null)
            _cam.enabled = false;
        if (_raw != null)
            _raw.texture = null;
    }

    internal static void Teardown() {
        Clear();
        for (int i = 0; i < _chars.Length; i++) {
            if (_chars[i] != null)
                Object.Destroy(_chars[i]);
            _chars[i] = null;
            _bodies[i] = null;
        }
        if (_driver != null) {
            Object.Destroy(_driver);
            _driver = null;
        }
        if (_cam != null) {
            _cam.targetTexture = null;
            Object.Destroy(_cam.gameObject);
            _cam = null;
        }
        if (_rt != null) {
            _rt.Release();
            Object.Destroy(_rt);
            _rt = null;
        }
        _raw = null;
        if (_root != null) {
            Object.Destroy(_root);
            _root = null;
            _holder = null;
        }
    }

    static void ClearOwnedOnly() {
        for (int i = 0; i < _linkedRights.Count; i++)
            SkinFacing.Unlink(_linkedRights[i]);
        _linkedRights.Clear();
        for (int i = 0; i < _owned.Count; i++) {
            Object obj = _owned[i];
            if (obj == null)
                continue;
            if (obj is Sprite sprite && sprite.texture != null)
                Object.Destroy(sprite.texture);
            Object.Destroy(obj);
        }
        _owned.Clear();
    }

    static void ClearStatic() {
        if (_staticPreview != null) {
            Object.Destroy(_staticPreview);
            _staticPreview = null;
        }
        if (_staticTex != null) {
            Object.Destroy(_staticTex);
            _staticTex = null;
        }
    }

    static void ShowStaticOnRaw() {
        if (!HookRawImage() || _staticPreview == null)
            return;
        if (_cam != null)
            _cam.enabled = false;
        _raw.texture = _staticPreview.texture;
        _raw.uvRect = new Rect(0f, 0f, 1f, 1f);
        _raw.color = Color.white;
    }

    static bool EnsureCharacter(int species) {
        species = Mathf.Clamp(species, 0, 2);
        HideAllCharacters();
        if (_chars[species] == null && !CreateCharacter(species))
            return false;

        _species = species;
        _character = _chars[species];
        _body = _bodies[species];
        if (_character == null || _body == null)
            return false;
        _character.SetActive(true);
        PinCharacter();
        QuietCharacter(_character, _body);
        FaceRight(_body, _character.transform);
        return true;
    }

    static bool CreateCharacter(int species) {
        GameObject prefab = Resources.Load<GameObject>(PrefabPaths[species]);
        if (prefab == null) {
            Plugin.log.LogWarning("Skin preview missing prefab " + PrefabPaths[species]);
            return false;
        }

        // Instantiate under an inactive parent so Awake waits until we opt in.
        bool holderWasActive = _holder.activeSelf;
        _holder.SetActive(false);
        GameObject character;
        try {
            character = Object.Instantiate(prefab, _holder.transform, false);
        } catch (System.Exception ex) {
            _holder.SetActive(holderWasActive);
            Plugin.log.LogWarning("Skin preview instantiate failed: " + ex.Message);
            return false;
        }
        character.name = "Preview_" + species;
        character.transform.localPosition = Vector3.zero;
        character.transform.localRotation = Quaternion.identity;
        character.transform.localScale = Vector3.one;
        SetLayer(character, BoothLayer);

        // Disable noisy behaviours before first activation (Animator is Behaviour, not MonoBehaviour).
        Behaviour[] behaviours = character.GetComponentsInChildren<Behaviour>(true);
        for (int i = 0; i < behaviours.Length; i++) {
            Behaviour mb = behaviours[i];
            if (mb == null || mb is Animator || mb is Camera)
                continue;
            mb.enabled = false;
        }

        SuppressBodyAwake = true;
        try {
            _holder.SetActive(true);
            character.SetActive(true);
        } finally {
            SuppressBodyAwake = false;
        }

        Body body = character.GetComponentInChildren<Body>(true);
        if (body == null) {
            Object.Destroy(character);
            return false;
        }

        try {
            DefaultSpriteExport.CaptureClean(character);
        } catch (System.Exception ex) {
            Plugin.log.LogWarning("Skin preview CaptureClean: " + ex.Message);
        }
        MpBody.ResetBodyToStock(body);
        QuietCharacter(character, body);
        FaceRight(body, character.transform);

        _chars[species] = character;
        _bodies[species] = body;
        return true;
    }

    static void HideAllCharacters() {
        for (int i = 0; i < _chars.Length; i++) {
            if (_chars[i] != null)
                _chars[i].SetActive(false);
        }
    }

    static void PinCharacter() {
        if (_character == null)
            return;
        _character.transform.SetParent(_holder.transform, false);
        _character.transform.localPosition = Vector3.zero;
        _character.transform.localRotation = Quaternion.identity;
        // Size lives on the character root; facing lives on Body.localScale.x (SwitchDir).
        _character.transform.localScale = new Vector3(PreviewScale, PreviewScale, PreviewScale);
        if (_body != null) {
            Vector3 bodyScale = _body.transform.localScale;
            float by = Mathf.Abs(bodyScale.y) < 0.01f ? 1f : Mathf.Abs(bodyScale.y);
            float bx = Mathf.Abs(bodyScale.x) < 0.01f ? 1f : Mathf.Abs(bodyScale.x);
            _body.transform.localScale = new Vector3(_body.isRight ? bx : -bx, by, 1f);
            if (_body.rb != null) {
                _body.rb.simulated = false;
                _body.rb.velocity = Vector2.zero;
                _body.rb.angularVelocity = 0f;
                _body.rb.bodyType = RigidbodyType2D.Kinematic;
                _body.rb.position = _holder.transform.position;
            }
        }
    }

    static void QuietCharacter(GameObject root, Body body) {
        Rigidbody2D[] rbs = root.GetComponentsInChildren<Rigidbody2D>(true);
        for (int i = 0; i < rbs.Length; i++) {
            Rigidbody2D rb = rbs[i];
            if (rb == null)
                continue;
            rb.velocity = Vector2.zero;
            rb.angularVelocity = 0f;
            rb.simulated = false;
            rb.bodyType = RigidbodyType2D.Kinematic;
        }
        Collider2D[] cols = root.GetComponentsInChildren<Collider2D>(true);
        for (int i = 0; i < cols.Length; i++) {
            if (cols[i] != null)
                cols[i].enabled = false;
        }

        body.enabled = false;
        body.moveDir = Vector2.zero;
        body.standing = true;
        body.grounded = true;

        Behaviour[] behaviours = root.GetComponentsInChildren<Behaviour>(true);
        for (int i = 0; i < behaviours.Length; i++) {
            Behaviour mb = behaviours[i];
            if (mb == null || mb is Animator || mb is SkinSpriteReplacer
                || mb is BodySkinBinding || mb is SkinPreviewDriver || mb is Camera)
                continue;
            // FacialExpression can keep rewriting head sprites — leave off in the booth.
            mb.enabled = false;
        }
        // Baked website clip drives limbs — leave stock locomotion animators off.
        if (body.bodyAnimator != null)
            body.bodyAnimator.enabled = false;
        if (body.armsAnimator != null)
            body.armsAnimator.enabled = false;
    }

    static void FaceRight(Body body, Transform root) {
        if (body == null)
            return;
        body.isRight = true;
        // Match Body.SwitchDir: flip the Body, not the outer character root.
        if (root != null) {
            Vector3 rootScale = root.localScale;
            rootScale.x = Mathf.Abs(rootScale.x) < 0.01f ? PreviewScale : Mathf.Abs(rootScale.x);
            rootScale.y = Mathf.Abs(rootScale.y) < 0.01f ? PreviewScale : Mathf.Abs(rootScale.y);
            rootScale.z = Mathf.Abs(rootScale.z) < 0.01f ? PreviewScale : Mathf.Abs(rootScale.z);
            root.localScale = rootScale;
        }
        Vector3 bodyScale = body.transform.localScale;
        float bx = Mathf.Abs(bodyScale.x) < 0.01f ? 1f : Mathf.Abs(bodyScale.x);
        float by = Mathf.Abs(bodyScale.y) < 0.01f ? 1f : Mathf.Abs(bodyScale.y);
        body.transform.localScale = new Vector3(bx, by, 1f);
        try {
            SkinFacing.Refresh(body);
        } catch {
            // no left twins yet
        }
    }

    static bool HookRawImage() {
        GameObject host = SkinCatalogBrowser.PreviewHostObject();
        if (host == null)
            return false;
        if (_raw != null && _raw.gameObject == host)
            return true;

        Image image = host.GetComponent<Image>();
        if (image != null)
            Object.DestroyImmediate(image);
        _raw = host.GetComponent<RawImage>();
        if (_raw == null)
            _raw = host.AddComponent<RawImage>();
        _raw.color = Color.white;
        _raw.raycastTarget = false;
        _raw.texture = _rt;
        return true;
    }

    static void SetLayer(GameObject go, int layer) {
        if (go == null)
            return;
        go.layer = layer;
        Transform t = go.transform;
        for (int i = 0; i < t.childCount; i++)
            SetLayer(t.GetChild(i).gameObject, layer);
    }

    static FacialExpression FindFace(Body body) {
        if (body == null || body.limbs == null)
            return null;
        int headIdx = (int)Body.LimbNum.Head;
        if (headIdx < 0 || headIdx >= body.limbs.Length || body.limbs[headIdx] == null)
            return null;
        return body.limbs[headIdx].GetComponent<FacialExpression>();
    }
}

internal sealed class SkinPreviewDriver : MonoBehaviour {
    Body _body;
    Transform _root;
    int _species;
    float _scale = 0.5f;
    float _phase;
    bool _facingRight = true;
    bool _armed;
    AnimationClip _clip;

    internal void Arm(Body body, Transform root, int species, float scale) {
        _body = body;
        _root = root;
        _species = Mathf.Clamp(species, 0, 2);
        _scale = scale > 0.01f ? scale : 0.5f;
        _phase = 0f;
        _facingRight = true;
        _armed = body != null && root != null;
        _clip = SkinPreviewJumpClip.GetClip(_species);
        if (_body != null) {
            if (_body.bodyAnimator != null)
                _body.bodyAnimator.enabled = false;
            if (_body.armsAnimator != null)
                _body.armsAnimator.enabled = false;
        }
        ApplyFacing(true);
        // Pose frame 0 immediately so the first camera render isn't a T-pose.
        if (_armed)
            SkinPreviewJumpClip.Sample(_species, 0f, _body.limbs, 1f);
    }

    internal void Disarm() {
        _armed = false;
        _body = null;
        _root = null;
        _clip = null;
    }

    void Update() {
        if (!_armed || _body == null || _root == null)
            return;

        float oneWay = SkinPreviewJumpClip.Duration;
        if (oneWay < 0.1f)
            oneWay = 3.02f;
        float full = oneWay * 2f;
        _phase += Time.unscaledDeltaTime;
        if (_phase >= full)
            _phase -= full;

        bool wantRight = _phase < oneWay;
        if (wantRight != _facingRight) {
            _facingRight = wantRight;
            ApplyFacing(wantRight);
        }

        float local = wantRight ? _phase : _phase - oneWay;
        _root.localPosition = Vector3.zero;
        _root.localRotation = Quaternion.identity;
        _root.localScale = new Vector3(_scale, _scale, _scale);
        ApplyFacing(_facingRight);

        if (_body.rb != null) {
            _body.rb.simulated = false;
            _body.rb.velocity = Vector2.zero;
            _body.rb.angularVelocity = 0f;
            _body.rb.position = _root.position;
        }

        _body.standing = true;
        _body.grounded = true;
        _body.standLerpTime = 1f;
        _body.moveDir = Vector2.zero;

        float facing = _facingRight ? 1f : -1f;
        // Prefer direct track sample (same keys as the baked .anim / runtime AnimationClip).
        if (!SkinPreviewJumpClip.Sample(_species, local, _body.limbs, facing) && _clip != null) {
            // Fallback: nothing else to drive — keep last pose.
        }
    }

    void ApplyFacing(bool right) {
        if (_body == null)
            return;
        _body.isRight = right;
        // Body.SwitchDir: negate Body.localScale.x, leave sorting / character root alone.
        Vector3 bodyScale = _body.transform.localScale;
        float bx = Mathf.Abs(bodyScale.x) < 0.01f ? 1f : Mathf.Abs(bodyScale.x);
        float by = Mathf.Abs(bodyScale.y) < 0.01f ? 1f : Mathf.Abs(bodyScale.y);
        _body.transform.localScale = new Vector3(right ? bx : -bx, by, 1f);
        if (_root != null)
            _root.localScale = new Vector3(_scale, _scale, _scale);
        try {
            SkinFacing.Refresh(_body);
        } catch {
            // ignore
        }
    }
}

// Body.Awake assigns WorldGeneration.world.soundMixerGroup — null on the main menu.
[HarmonyPatch(typeof(Body), "Awake")]
static class SkinPreviewBodyAwakePatch {
    static bool Prefix(Body __instance) {
        if (!SkinPreviewBooth.SuppressBodyAwake)
            return true;
        try {
            __instance.isRight = true;
            __instance.rb = __instance.GetComponent<Rigidbody2D>();
            __instance.col = __instance.GetComponent<BoxCollider2D>();
            float mass = 0f;
            if (__instance.limbs != null) {
                for (int i = 0; i < __instance.limbs.Length; i++) {
                    Limb limb = __instance.limbs[i];
                    if (limb == null)
                        continue;
                    mass += limb.baseMass;
                    Collider2D a = limb.GetComponent<Collider2D>();
                    if (a == null)
                        continue;
                    for (int j = 0; j < __instance.limbs.Length; j++) {
                        Limb other = __instance.limbs[j];
                        if (other == null)
                            continue;
                        Collider2D b = other.GetComponent<Collider2D>();
                        if (b != null)
                            Physics2D.IgnoreCollision(a, b, true);
                    }
                }
            }
            __instance.baseMass = mass;
            if (__instance.col != null)
                __instance.origColSize = __instance.col.size;
            __instance.talker = __instance.GetComponent<Talker>();
            __instance.skills = new Skills();
            __instance.skills.Setup(__instance.charType);
            __instance.vomiter = __instance.GetComponent<Vomiter>();
            __instance.currentWeightMovementMult = 1f;
            __instance.temperature = 37f;
            __instance.harmer = __instance.GetComponent<SelfHarmer>();
            __instance.liquidRagdollBar = 1f;
        } catch (System.Exception ex) {
            Plugin.log.LogWarning("Skin preview Body.Awake soft-init: " + ex.Message);
        }
        return false;
    }
}
#else
namespace Together {
    internal static class SkinPreviewBooth {
        internal static bool SuppressBodyAwake;
        internal static void Ensure() { }
        internal static void Show(int species, string name, System.Collections.Generic.Dictionary<string, UnityEngine.Sprite> sprites,
            System.Collections.Generic.List<UnityEngine.Sprite> linkedRights, System.Collections.Generic.List<UnityEngine.Object> owned) {
            if (linkedRights != null) {
                for (int i = 0; i < linkedRights.Count; i++)
                    SkinFacing.Unlink(linkedRights[i]);
            }
            if (owned == null)
                return;
            for (int i = 0; i < owned.Count; i++) {
                UnityEngine.Object obj = owned[i];
                if (obj == null)
                    continue;
                if (obj is UnityEngine.Sprite sprite && sprite.texture != null)
                    UnityEngine.Object.Destroy(sprite.texture);
                UnityEngine.Object.Destroy(obj);
            }
        }
        internal static void SetStaticPreview(byte[] png) { }
        internal static void Clear() { }
        internal static void Teardown() { }
    }
}
#endif
