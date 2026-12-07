using CasualtiesTogetherUtils;
using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Together;

// Wedge ring that replaced the player interaction grid. Slices keep the old action rules.
public class PlayerRadial {
    const string Layout = "PlayerRadial.cclui.json";
    const float ScreenMargin = 210f;

    static readonly string[] Slices = {
        "wounds", "inventory", "feed", "hug", "carry", "piggyback", "push", "pat", "profile", "trust"
    };

    static readonly PlayerRadial Host = new PlayerRadial();
    static object _screen;
    static Type _ui;
    internal const float PopSeconds = 0.12f;
    static Sprite _hover;
    static int _actedFrame = -1;
    static bool _closing;
    // freeze menu at the body spot from Open; don't chase net jitter afterward
    static Vector3 _pinWorld;
    static bool _pinned;

    public static bool PointerOver => !string.IsNullOrEmpty(WedgeSlice.Hovered);

    public static void Open() {
        NetBody target = UIInGame.interaction_menu_target_body;
        if (target == null || target.body == null || Net.IsDedicatedServer)
            return;
        FinishClose();
        _closing = false;
        Type ui = CoreUi();
        if (ui == null) {
            Plugin.log.LogError("CUCoreUI is not loaded. The player menu needs CUCoreLib.");
            return;
        }
        string json = LoadLayout();
        if (json == null)
            return;
        MethodInfo open = ui.GetMethod("Open", new[] { typeof(string), typeof(object) });
        _screen = open?.Invoke(null, new object[] { json, Host });
        if (_screen == null)
            return;
        _screen.GetType().GetEvent("Closed")?.AddEventHandler(_screen, (Action)OnClosed);
        EnsureHover();
        foreach (string id in Slices)
            Arm(id);
        Place(target, capture: true);
        Refresh();
        GameObject radial = GetObject("radial");
        if (radial == null)
            return;
        radial.transform.localScale = Vector3.zero;
        if (radial.GetComponent<RadialPop>() == null)
            radial.AddComponent<RadialPop>();
    }

    public static void Close() {
        if (_screen == null || _closing)
            return;
        GameObject radial = GetObject("radial");
        RadialPop pop = radial != null ? radial.GetComponent<RadialPop>() : null;
        if (pop == null) {
            FinishClose();
            return;
        }
        _closing = true;
        pop.Closing = true;
        WedgeSlice.Hovered = null;
        WedgeSlice.Queued = null;
        CanvasGroup group = radial.GetComponent<CanvasGroup>();
        if (group == null)
            group = radial.AddComponent<CanvasGroup>();
        group.blocksRaycasts = false;
        group.interactable = false;
        RadialPop.Ready = false;
    }

    internal static void FinishClose() {
        _pinned = false;
        UIInGame.interaction_menu_target_pos = Vector2.zero;
        if (_screen == null)
            return;
        object screen = _screen;
        _screen = null;
        _closing = false;
        WedgeSlice.Hovered = null;
        WedgeSlice.Queued = null;
        screen.GetType().GetMethod("Close")?.Invoke(screen, null);
    }

    internal static void ConsumeEscape() {
        Type ui = CoreUi();
        FieldInfo frame = ui?.GetField("lastEscapeFrame", BindingFlags.NonPublic | BindingFlags.Static);
        frame?.SetValue(null, Time.frameCount);
    }

    public static void Tick() {
        UIInGame.interaction_menu_focused = PointerOver;
        if (_screen == null)
            return;
        NetBody target = UIInGame.interaction_menu_target_body;
        if (target != null && target.body != null)
            Place(target);
        Refresh();
        if (WedgeSlice.Queued == "wounds") {
            WedgeSlice.Queued = null;
            Host.OnWounds();
            return;
        }
        DragRelease();
    }

    static void OnClosed() {
        _screen = null;
        _pinned = false;
        WedgeSlice.Hovered = null;
        WedgeSlice.Queued = null;
        if (UIInGame.interaction_menu_target_body != null)
            UIInGame.StopPlayerInteractionMenu();
    }

    static void Place(NetBody target, bool capture = false) {
        GameObject radial = GetObject("radial");
        if (radial == null || Camera.main == null)
            return;
        if (capture || !_pinned) {
            Vector3 world = target.body.transform.position;
            Collider2D col = target.body.GetComponent<Collider2D>();
            if (col != null)
                world = col.bounds.center;
            _pinWorld = world;
            _pinned = true;
            UIInGame.interaction_menu_target_pos = world;
        }
        Vector2 screen = Camera.main.WorldToScreenPoint(_pinWorld);
        RectTransform rect = radial.GetComponent<RectTransform>();
        RectTransform parent = rect.parent as RectTransform;
        if (parent == null)
            return;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, null, out Vector2 local))
            return;
        Rect area = parent.rect;
        float x = Mathf.Max(0f, area.width * 0.5f - ScreenMargin);
        float y = Mathf.Max(0f, area.height * 0.5f - ScreenMargin);
        rect.anchoredPosition = new Vector2(Mathf.Clamp(local.x, -x, x), Mathf.Clamp(local.y, -y, y));
    }

    static void Refresh() {
        NetBody target = UIInGame.interaction_menu_target_body;
        ScavPlayer me = ScavPlayer.LocalPlayer;
        if (target == null || target.body == null || me == null)
            return;
        if (target.IsPlayer && target.plr != null) {
            SetText("name", target.playerName ?? "");
            SetText("idline", "ID: " + target.plr.playerId.ToString());
        } else {
            SetText("name", target.bodyName ?? "");
            SetText("idline", "ID: " + target.netId);
        }

        Item drag = PlayerCamera.main != null ? PlayerCamera.main.dragItem : null;
        bool carried = target.piggybacking_on == me.netBody || target.carrying_person == me.netBody;
        bool alive = target.body.alive;
        bool conscious = target.body.conscious;
        bool player = target.IsPlayer && target.body != null;

        bool canGive = drag != null;
        bool canInventory = Multiplayer.rules.NoInventoryLock || !conscious || canGive;
        bool duneFeed = me.body != null && me.body.charType == 2 && drag == null;
        bool canBite = duneFeed && player && alive && target != me.netBody;
        bool canFeed = !duneFeed && drag != null && (drag.Stats.usable || drag.Stats.wearable) && alive && ClientMain.ItemCanBeUsedOnThisBody(drag, target.body);
        bool canHug = !carried && player && alive && conscious && me.netBody != null;
        bool canPat = canHug;
        bool canCarry = Multiplayer.rules.AllowPiggyback && target.CanBeCarriedBySomeone() && !carried && (me.netBody == null || !MacroFleshRebuilderMp.BlocksCarry(me.netBody));
        bool canPiggy = Multiplayer.rules.AllowPiggyback && target.IsPiggybackable() && target.body.overEncumberance < 0.5f && !carried;
        bool canPush = Multiplayer.rules.AllowPush && !carried;
        bool showProfile = target.IsPlayer && target.plr != null;
        bool showTrust = showProfile && !target.plr.IsLocal;
        bool trusted = showTrust && TrustList.IsTrusted(target.plr.SteamId, target.plr.playerName);

        Slice("wounds", true, Lang.Get("plrint_woundview"), Lang.Get("plrint_woundview_tooltip"));
        Slice("inventory", canInventory, canGive ? Lang.Get("plrint_give") : Lang.Get("plrint_inventory"), canGive ? "" : Lang.Get(canInventory ? "plrint_inv_allowed" : "plrint_inv_no"));
        if (duneFeed)
            Slice("feed", canBite, Lang.Get("plrint_feed_on"), Lang.Get(canBite ? "plrint_feed_on_tooltip" : "plr_dead"));
        else
            Slice("feed", canFeed, FeedLabel(drag, canFeed), Lang.Get(!alive ? "plr_dead" : (canFeed ? "plrint_feed_item" : "plrint_drag_item_here")));
        Slice("hug", canHug, Lang.Get("plrint_hug"), Lang.Get("plrint_hug_tooltip"));
        Slice("carry", canCarry, Lang.Get("plrint_carry"), Lang.Get(canCarry ? "plrint_carry_allow" : "plrint_carry_no"));
        Slice("piggyback", canPiggy, Lang.Get("plrint_piggyback"), Lang.Get(canPiggy ? "plrint_piggyback_allow" : "plrint_piggyback_no"));
        Slice("push", canPush, Lang.Get("plrint_push"), Lang.Get("plrint_push_tooltip"));
        Slice("pat", canPat, Lang.Get("plrint_pat"), Lang.Get("plrint_pat_tooltip"));
        Show("profile", showProfile);
        Show("profileLabel", showProfile);
        if (showProfile)
            Slice("profile", true, Lang.Get("plrint_profile"), "");
        Show("trust", showTrust);
        Show("trustLabel", showTrust);
        if (showTrust)
            Slice("trust", true, Lang.Get(trusted ? "plrint_untrust" : "plrint_trust"), "");
    }

    static string FeedLabel(Item drag, bool canFeed) {
        if (!canFeed || drag == null)
            return Lang.Get("plrint_useitem");
        if (drag.Stats.wearable)
            return Lang.Get("plrint_useitem_wearable");
        if (drag.IsEdible())
            return Lang.Get("plrint_useitem_food");
        if (drag.Stats.category == "water")
            return Lang.Get("plrint_useitem_water");
        return Lang.Get("plrint_useitem");
    }

    static void Slice(string id, bool enabled, string label, string tip) {
        SetInteractable(id, enabled);
        SetText(id + "Label", (label ?? "").Replace('\n', ' '));
        GameObject go = GetObject(id);
        UITooltip tooltip = go != null ? go.GetComponent<UITooltip>() : null;
        if (tooltip == null)
            return;
        tooltip.skipLocale = true;
        tooltip.tipName = (label ?? "").Replace('\n', ' ');
        tooltip.tipDesc = tip ?? "";
    }

    static void DragRelease() {
        if (PlayerCamera.main == null || PlayerCamera.main.dragItem == null)
            return;
        if (!Input.GetKeyUp(KeyBinds.GetBind("iteminteract")))
            return;
        if (WedgeSlice.Hovered == "inventory")
            Host.OnInventory();
        else if (WedgeSlice.Hovered == "feed")
            Host.OnFeed();
    }

    static bool Claim() {
        if (_actedFrame == Time.frameCount)
            return false;
        _actedFrame = Time.frameCount;
        return true;
    }

    public void OnWounds() {
        NetBody target = UIInGame.interaction_menu_target_body;
        ScavPlayer me = ScavPlayer.LocalPlayer;
        if (target == null || target.body == null || me == null || me.body == null || !Claim())
            return;
        if (Util.QuickRaycastInteractionCheck(me.body.transform.position, target.body.transform.position, true))
            PlayerCamera_ToggleWoundView_MultiplayerPatch.OpenSpecificBody(target.body);
        else if (PlayerCamera.main != null)
            PlayerCamera.main.DoAlert(Lang.Get("interact_obstructed"));
        UIInGame.StopPlayerInteractionMenu();
    }

    public void OnInventory() {
        NetBody target = UIInGame.interaction_menu_target_body;
        if (target == null || target.body == null || PlayerCamera.main == null)
            return;
        Item drag = PlayerCamera.main.dragItem;
        bool canGive = drag != null;
        if (!(Multiplayer.rules.NoInventoryLock || !target.body.conscious || canGive) || !Claim())
            return;
        if (canGive) {
            ClientMain._PLRINT_GiveItem(target, drag);
            PlayerCamera.main.dragItem = null;
        } else {
            ClientMain._PLRINT_Inventory(target);
        }
        UIInGame.StopPlayerInteractionMenu();
    }

    public void OnFeed() {
        NetBody target = UIInGame.interaction_menu_target_body;
        ScavPlayer me = ScavPlayer.LocalPlayer;
        if (target == null || target.body == null || me == null || PlayerCamera.main == null)
            return;
        Item drag = PlayerCamera.main.dragItem;
        bool duneFeed = me.body != null && me.body.charType == 2 && drag == null;
        if (duneFeed) {
            bool canBite = target.IsPlayer && target.body.alive && target != me.netBody && me.netBody != null;
            if (!canBite || !Claim())
                return;
            me.netBody.Bite(target);
            UIInGame.StopPlayerInteractionMenu();
            return;
        }
        bool canFeed = drag != null && (drag.Stats.usable || drag.Stats.wearable) && target.body.alive && ClientMain.ItemCanBeUsedOnThisBody(drag, target.body);
        if (!canFeed || !Claim())
            return;
        if (me != null && target.plr != null && !ProfileConsent.May(me, target.plr, d => d.FeedBlood)) {
            UIInGame.StopPlayerInteractionMenu();
            return;
        }
        if (!MedicalSync.IsRefusingHelp(target.body) || drag.Stats.ignoreDepression) {
            if (ItemSync.TryGetSyncInfo(drag, out SyncInfo si)) {
                si.SetIgnoreTimeForRoundTrip();
                Multiplayer.Client_SendSimpleMessageToServer((byte)NetmsgId.SERVER_RequestUseItem, si.syncId, target.netId, true);
            }
            if (Multiplayer.rules.ConsentForFeeding && target.body.conscious)
                PlayerCamera.main.DoAlert(string.Format(Lang.Get("plrint_feeditem_offered"), target.bodyName, PlayerCamera.ItemHoverDescription(drag).Item1));
            else if (Net.IsClient)
                ItemSync.BetterUseItem(target.body, drag);
        } else {
            PlayerCamera.main.DoAlert(Lang.Get("deny_refuse"));
        }
        PlayerCamera.main.dragItem = null;
        UIInGame.StopPlayerInteractionMenu();
    }

    public void OnHug() {
        NetBody target = UIInGame.interaction_menu_target_body;
        ScavPlayer me = ScavPlayer.LocalPlayer;
        if (!CanComfort(target, me) || !Claim())
            return;
        me.netBody.Hug(target);
        UIInGame.StopPlayerInteractionMenu();
    }

    public void OnPat() {
        NetBody target = UIInGame.interaction_menu_target_body;
        ScavPlayer me = ScavPlayer.LocalPlayer;
        if (!CanComfort(target, me) || !Claim())
            return;
        me.netBody.Pat(target);
        UIInGame.StopPlayerInteractionMenu();
    }

    public void OnCarry() {
        NetBody target = UIInGame.interaction_menu_target_body;
        ScavPlayer me = ScavPlayer.LocalPlayer;
        if (target == null || me == null || !Multiplayer.rules.AllowPiggyback)
            return;
        bool carried = target.piggybacking_on == me.netBody || target.carrying_person == me.netBody;
        if (!target.CanBeCarriedBySomeone() || carried || (me.netBody != null && MacroFleshRebuilderMp.BlocksCarry(me.netBody)) || !Claim())
            return;
        ClientMain._PLRINT_Carry(target);
        UIInGame.StopPlayerInteractionMenu();
    }

    public void OnPiggyback() {
        NetBody target = UIInGame.interaction_menu_target_body;
        ScavPlayer me = ScavPlayer.LocalPlayer;
        if (target == null || target.body == null || me == null || !Multiplayer.rules.AllowPiggyback)
            return;
        bool carried = target.piggybacking_on == me.netBody || target.carrying_person == me.netBody;
        if (!target.IsPiggybackable() || target.body.overEncumberance >= 0.5f || carried || !Claim())
            return;
        ClientMain._PLRINT_Piggyback(target);
        UIInGame.StopPlayerInteractionMenu();
    }

    public void OnPush() {
        NetBody target = UIInGame.interaction_menu_target_body;
        ScavPlayer me = ScavPlayer.LocalPlayer;
        if (target == null || me == null || me.netBody == null || !Multiplayer.rules.AllowPush)
            return;
        if (target.piggybacking_on == me.netBody || target.carrying_person == me.netBody || !Claim())
            return;
        me.netBody.Push(target);
        UIInGame.StopPlayerInteractionMenu();
    }

    public void OnProfile() {
        NetBody target = UIInGame.interaction_menu_target_body;
        if (target == null || target.plr == null || !Claim())
            return;
        PlayerProfile.Open(target.plr);
        UIInGame.StopPlayerInteractionMenu();
    }

    public void OnTrust() {
        NetBody target = UIInGame.interaction_menu_target_body;
        ScavPlayer who = target != null ? target.plr : null;
        if (who == null || who.IsLocal || !Claim())
            return;
        if (TrustList.IsTrusted(who.SteamId, who.playerName))
            TrustList.Remove(TrustList.Get(who.SteamId, who.playerName));
        else
            TrustList.AddOrUpdate(who.playerName, who.SteamId, null);
        UIInGame.StopPlayerInteractionMenu();
    }

    static bool CanComfort(NetBody target, ScavPlayer me) {
        if (target == null || target.body == null || me == null || me.netBody == null)
            return false;
        bool carried = target.piggybacking_on == me.netBody || target.carrying_person == me.netBody;
        return !carried && target.IsPlayer && target.body.alive && target.body.conscious;
    }

    static void Arm(string id) {
        GameObject go = GetObject(id);
        if (go == null)
            return;
        Image image = go.GetComponent<Image>();
        WedgeSlice slice = go.GetComponent<WedgeSlice>();
        if (slice == null)
            slice = go.AddComponent<WedgeSlice>();
        slice.Setup(id, image, image != null ? image.sprite : null, _hover);
    }

    static void EnsureHover() {
        if (_hover != null)
            return;
        _hover = LoadSprite("radialWedgeHover.png");
    }

    static Sprite LoadSprite(string resource) {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource)) {
            if (stream == null) {
                Plugin.log.LogError("Embedded " + resource + " was not found.");
                return null;
            }
            byte[] bytes;
            using (var copy = new MemoryStream()) {
                stream.CopyTo(copy);
                bytes = copy.ToArray();
            }
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            if (!ImageConversion.LoadImage(tex, bytes))
                return null;
            return Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }
    }

    static string LoadLayout() {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Layout)) {
            if (stream == null) {
                Plugin.log.LogError("Embedded " + Layout + " was not found.");
                return null;
            }
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }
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

    static GameObject GetObject(string id) {
        if (_screen == null)
            return null;
        return _screen.GetType().GetMethod("GetObject")?.Invoke(_screen, new object[] { id }) as GameObject;
    }

    static void SetText(string id, string text) {
        _screen?.GetType().GetMethod("SetText")?.Invoke(_screen, new object[] { id, text ?? "" });
    }

    static void SetVisible(string id, bool visible) {
        _screen?.GetType().GetMethod("SetVisible")?.Invoke(_screen, new object[] { id, visible });
    }

    static void SetInteractable(string id, bool interactable) {
        _screen?.GetType().GetMethod("SetInteractable")?.Invoke(_screen, new object[] { id, interactable });
    }

    static void Show(string id, bool visible) {
        SetVisible(id, visible);
    }
}

public class WedgeSlice : MonoBehaviour, ICanvasRaycastFilter, IPointerEnterHandler, IPointerExitHandler {
    public static string Hovered;
    public static string Queued;

    string _id;
    Image _image;
    Sprite _normal;
    Sprite _hover;

    public void Setup(string id, Image image, Sprite normal, Sprite hover) {
        _id = id;
        _image = image;
        _normal = normal;
        _hover = hover;
    }

    public bool IsRaycastLocationValid(Vector2 sp, Camera eventCamera) {
        RectTransform rect = transform as RectTransform;
        if (rect == null)
            return false;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, sp, eventCamera, out Vector2 local))
            return false;
        float scale = rect.rect.width / PlayerRadialTex.Size;
        float radius = local.magnitude;
        if (radius < PlayerRadialTex.Inner * scale || radius > PlayerRadialTex.Outer * scale)
            return false;
        float angle = Mathf.Atan2(local.y, local.x) * Mathf.Rad2Deg;
        return Mathf.Abs(Mathf.DeltaAngle(90f, angle)) <= PlayerRadialTex.HalfAngle;
    }

    public void OnPointerEnter(PointerEventData eventData) {
        // scale-up sweeps the pointer across wedges; wait until fully open.
        if (!RadialPop.Ready)
            return;
        Hovered = _id;
        if (_image != null && _hover != null)
            _image.sprite = _hover;
        if (_id == "wounds" && PlayerCamera.main != null && PlayerCamera.main.dragItem != null)
            Queued = "wounds";
    }

    public void OnPointerExit(PointerEventData eventData) {
        if (Hovered == _id)
            Hovered = null;
        if (_image != null && _normal != null)
            _image.sprite = _normal;
    }

    void OnDisable() {
        if (Hovered == _id)
            Hovered = null;
        if (_image != null && _normal != null)
            _image.sprite = _normal;
    }
}

static class PlayerRadialTex {
    public const float Size = 480f;
    public const float Inner = 132f;
    public const float Outer = 214f;
    public const float HalfAngle = 15.6f;
}

[DefaultExecutionOrder(-10000)]
sealed class RadialPop : MonoBehaviour {
    public bool Closing;
    // expand can sweep the cursor across wedges and force a hover/open.
    public static bool Ready;
    float _t;

    void OnEnable() {
        Ready = false;
        _t = 0f;
    }

    void OnDisable() {
        Ready = false;
    }

    void Update() {
        if (!Closing && Input.GetKeyDown(KeyCode.Escape)) {
            PlayerRadial.ConsumeEscape();
            UIInGame.StopPlayerInteractionMenu();
        }
        float goal = Closing ? 0f : 1f;
        _t = Mathf.MoveTowards(_t, goal, Time.unscaledDeltaTime / PlayerRadial.PopSeconds);
        float s = _t * _t * (3f - 2f * _t);
        transform.localScale = new Vector3(s, s, 1f);
        Ready = !Closing && _t >= 1f;
        if (Closing && _t <= 0f)
            PlayerRadial.FinishClose();
    }
}
