using CasualtiesTogetherUtils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using LiteNetLib;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Together;

// Local consent for what other players may do to you. Synced to the host for enforcement.
public static class ProfileConsent {
    public enum Allow {
        Always,
        UnconsciousOnly,
        InfectedOnly,
        Never,
        Prompt,
    }

    public struct Choice {
        public Allow Strangers;
        public Allow Trusted;

        public static Choice AllowAll => new Choice { Strangers = Allow.Always, Trusted = Allow.Always };
        public static Choice Ask => new Choice { Strangers = Allow.Prompt, Trusted = Allow.Prompt };
        public static Choice AmputateDefault => new Choice { Strangers = Allow.InfectedOnly, Trusted = Allow.Always };
    }

    const string PrefKey = "KrokoshaMultiplayer_ProfileConsent";
    const string NetMsg = "together.consent";

    static readonly Allow[] Standard = { Allow.Always, Allow.UnconsciousOnly, Allow.Never };
    static readonly Allow[] Touch = { Allow.Always, Allow.Never };
    static readonly Allow[] Ask = { Allow.Prompt, Allow.Always, Allow.UnconsciousOnly, Allow.Never };
    static readonly Allow[] AskTouch = { Allow.Prompt, Allow.Always, Allow.Never };
    static readonly Allow[] AmputateOptions = { Allow.Always, Allow.UnconsciousOnly, Allow.InfectedOnly, Allow.Never };

    static bool _loaded;
    static bool _netRegistered;
    static Data _data = Data.AllowAll();

    public static Choice Pickup => Get(ref _data.Pickup);
    public static Choice FeedBlood => Get(ref _data.FeedBlood);
    public static Choice Inject => Get(ref _data.Inject);
    public static Choice Topical => Get(ref _data.Topical);
    public static Choice Push => Get(ref _data.Push);
    public static Choice Throw => Get(ref _data.Throw);
    public static Choice DuneBite => Get(ref _data.DuneBite);
    public static Choice Hug => Get(ref _data.Hug);
    public static Choice Pat => Get(ref _data.Pat);
    public static Choice Amputate => Get(ref _data.Amputate);

    public sealed class RemoteConsent {
        public Data Data = Data.AllowAll();
        public readonly HashSet<ulong> TrustedSteam = new HashSet<ulong>();
        public readonly HashSet<string> TrustedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    public delegate Choice ChoicePick(Data data);

    // actor wants to do something to victim. victim's prefs + trust list decide.
    public static bool May(ScavPlayer actor, ScavPlayer victim, ChoicePick pick, bool alert = true) {
        if (actor == null || victim == null || actor == victim || pick == null)
            return true;
        if (!Net.IsRunning)
            return true;
        Data data = DataFor(victim);
        bool trusted = VictimTrusts(victim, actor);
        Choice choice = pick(data);
        Allow allow = trusted ? choice.Trusted : choice.Strangers;
        if (Matches(allow, victim.body))
            return true;
        if (alert)
            Deny(actor);
        return false;
    }

    public static bool IsAlways(ScavPlayer actor, ScavPlayer victim, ChoicePick pick) {
        if (actor == null || victim == null || actor == victim || pick == null)
            return true;
        Data data = DataFor(victim);
        bool trusted = VictimTrusts(victim, actor);
        Allow allow = trusted ? pick(data).Trusted : pick(data).Strangers;
        return allow == Allow.Always;
    }

    public static bool WantsPrompt(ScavPlayer actor, ScavPlayer victim, ChoicePick pick) {
        if (actor == null || victim == null || actor == victim || pick == null)
            return false;
        Data data = DataFor(victim);
        bool trusted = VictimTrusts(victim, actor);
        Allow allow = trusted ? pick(data).Trusted : pick(data).Strangers;
        return allow == Allow.Prompt;
    }

    // Disabled sits out of together-sleep. Enabled opts in even if the host disabled sleep.
    // HostDecision follows Multiplayer.rules.DisableSleep.
    public static bool SleepAllowed(ScavPlayer plr) {
        SleepChoice sleep = plr == null ? SleepChoice.HostDecision : DataFor(plr).Sleep;
        if (sleep == SleepChoice.Disabled)
            return false;
        if (sleep == SleepChoice.Enabled)
            return true;
        return !Multiplayer.rules.DisableSleep;
    }

    public static bool Matches(Allow allow, Body body) {
        switch (allow) {
            case Allow.Never:
                return false;
            case Allow.UnconsciousOnly:
                return body != null && (!body.conscious || body.sleeping || body.consciousness <= 30f);
            case Allow.InfectedOnly:
                return IsInfected(body);
            case Allow.Prompt:
                return true;
            default:
                return true;
        }
    }

    public static bool IsInjectItem(Item item) {
        if (item == null || string.IsNullOrEmpty(item.id))
            return false;
        string id = item.id;
        return id.IndexOf("syringe", StringComparison.OrdinalIgnoreCase) >= 0
            || id.IndexOf("injector", StringComparison.OrdinalIgnoreCase) >= 0
            || id.IndexOf("morphine", StringComparison.OrdinalIgnoreCase) >= 0
            || id.IndexOf("fentanyl", StringComparison.OrdinalIgnoreCase) >= 0
            || id.IndexOf("adrenaline", StringComparison.OrdinalIgnoreCase) >= 0
            || id.IndexOf("epinephrine", StringComparison.OrdinalIgnoreCase) >= 0
            || id.EndsWith("shot", StringComparison.OrdinalIgnoreCase);
    }

    public static void Deny(ScavPlayer actor) {
        if (actor == null)
            return;
        if (actor.IsLocal && PlayerCamera.main != null) {
            PlayerCamera.main.DoAlert(Lang.Get("deny_refuse"));
            PlayerCamera.main.PlayUISound(PlayerCamera.UISoundType.Deny);
            return;
        }
        if (Net.IsServer)
            actor.Server_DoAlertSingle(Lang.MarkMsgAsLocaleKey("deny_refuse"));
    }

    static Data DataFor(ScavPlayer victim) {
        Load();
        if (victim == null || victim.IsLocal)
            return _data;
        if (victim.NetConsent != null)
            return victim.NetConsent.Data;
        return Data.AllowAll();
    }

    static bool VictimTrusts(ScavPlayer victim, ScavPlayer actor) {
        if (victim == null || actor == null)
            return false;
        if (victim.IsLocal)
            return TrustList.IsTrusted(actor.SteamId, actor.playerName);
        RemoteConsent remote = victim.NetConsent;
        if (remote == null)
            return false;
        if (actor.SteamId != 0 && remote.TrustedSteam.Contains(actor.SteamId))
            return true;
        return !string.IsNullOrEmpty(actor.playerName) && remote.TrustedNames.Contains(actor.playerName);
    }

    static bool IsInfected(Body body) {
        if (body == null)
            return false;
        if (body.sicknessAmount >= 15f || body.septicShock >= 5f)
            return true;
        if (body.limbs == null)
            return false;
        for (int i = 0; i < body.limbs.Length; i++) {
            Limb limb = body.limbs[i];
            if (limb != null && !limb.dismembered && limb.infectionAmount >= 20f)
                return true;
        }
        return false;
    }

    public static void RegisterNet() {
        if (_netRegistered)
            return;
        _netRegistered = true;
        Multiplayer.RegisterCustomServerReceiver(NetMsg, OnServer);
        Multiplayer.RegisterCustomClientReceiver(NetMsg, OnClient);
    }

    public static void PublishLocal() {
        RegisterNet();
        Load();
        if (!Net.IsRunning)
            return;
        if (Net.IsServer) {
            ApplyLocalToPlayer(ScavPlayer.LocalPlayer);
            return;
        }
        if (!Net.IsClient)
            return;
        var writer = Multiplayer.CreateNamedWriter(NetMsg);
        writer.Put(SnapshotJson() ?? "");
        WriteTrust(writer);
        Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
    }

    static void ApplyLocalToPlayer(ScavPlayer plr) {
        if (plr == null)
            return;
        if (plr.NetConsent == null)
            plr.NetConsent = new RemoteConsent();
        plr.NetConsent.Data = _data;
        plr.NetConsent.TrustedSteam.Clear();
        plr.NetConsent.TrustedNames.Clear();
        if (TrustList.Instance == null)
            return;
        foreach (TrustList.TrustEntry entry in TrustList.Entries) {
            if (entry == null)
                continue;
            if (entry.steamid != 0)
                plr.NetConsent.TrustedSteam.Add(entry.steamid);
            else if (!string.IsNullOrEmpty(entry.name))
                plr.NetConsent.TrustedNames.Add(entry.name);
        }
    }

    static void WriteTrust(LiteNetLib.Utils.NetDataWriter writer) {
        var steam = new List<ulong>();
        var names = new List<string>();
        if (TrustList.Instance != null) {
            foreach (TrustList.TrustEntry entry in TrustList.Entries) {
                if (entry == null)
                    continue;
                if (entry.steamid != 0)
                    steam.Add(entry.steamid);
                else if (!string.IsNullOrEmpty(entry.name))
                    names.Add(entry.name);
            }
        }
        writer.Put(steam.Count);
        for (int i = 0; i < steam.Count; i++)
            writer.Put(steam[i]);
        writer.Put(names.Count);
        for (int i = 0; i < names.Count; i++)
            writer.Put(names[i] ?? "");
    }

    static void OnServer(ScavPlayer sender, LiteNetLib.Utils.NetDataReader reader) {
        if (sender == null)
            return;
        string json = reader.GetString();
        if (sender.NetConsent == null)
            sender.NetConsent = new RemoteConsent();
        try {
            sender.NetConsent.Data = string.IsNullOrEmpty(json) ? Data.AllowAll() : JsonConvert.DeserializeObject<Data>(json);
        } catch (Exception) {
            sender.NetConsent.Data = Data.AllowAll();
        }
        sender.NetConsent.TrustedSteam.Clear();
        sender.NetConsent.TrustedNames.Clear();
        int steamCount = reader.GetInt();
        for (int i = 0; i < steamCount; i++)
            sender.NetConsent.TrustedSteam.Add(reader.GetULong());
        int nameCount = reader.GetInt();
        for (int i = 0; i < nameCount; i++) {
            string name = reader.GetString();
            if (!string.IsNullOrEmpty(name))
                sender.NetConsent.TrustedNames.Add(name);
        }
    }

    static void OnClient(LiteNetLib.Utils.NetDataReader reader) {
        // host can ask clients to republish after join.
        if (reader.GetString() == "ask")
            PublishLocal();
    }

    public static void AskClient(ScavPlayer plr) {
        if (!Net.IsServer || plr == null || plr.IsLocal)
            return;
        RegisterNet();
        var writer = Multiplayer.CreateNamedWriter(NetMsg);
        writer.Put("ask");
        Net.Server_SendTo(DeliveryMethod.ReliableOrdered, writer, plr);
    }

    public enum SleepChoice {
        HostDecision = 0,
        Enabled = 1,
        Disabled = 2,
    }

    public static SleepChoice Sleep {
        get {
            Load();
            return _data.Sleep;
        }
    }

    static Choice Get(ref Choice choice) {
        Load();
        return choice;
    }

    public struct Data {
        public Choice Pickup;
        public Choice FeedBlood;
        public Choice Inject;
        public Choice Topical;
        public Choice Push;
        public Choice Throw;
        public Choice DuneBite;
        public Choice Hug;
        public Choice Pat;
        public Choice Amputate;
        public SleepChoice Sleep;
        public int Version;

        public static Data AllowAll() {
            return new Data {
                Pickup = Choice.AllowAll,
                FeedBlood = Choice.Ask,
                Inject = Choice.AllowAll,
                Topical = Choice.AllowAll,
                Push = Choice.AllowAll,
                Throw = Choice.AllowAll,
                DuneBite = Choice.Ask,
                Hug = Choice.Ask,
                Pat = Choice.AllowAll,
                Amputate = Choice.AmputateDefault,
                Sleep = SleepChoice.HostDecision,
                Version = 2,
            };
        }
    }

    static void Load() {
        if (_loaded)
            return;
        _loaded = true;
        _data = Data.AllowAll();
        var raw = PlayerPrefs.GetString(PrefKey, "");
        if (String.IsNullOrEmpty(raw))
            return;
        try {
            _data = JsonConvert.DeserializeObject<Data>(raw);
            if (Upgrade(ref _data))
                Save();
        } catch (Exception) {
            _data = Data.AllowAll();
        }
    }

    // Older profiles stored "Always" for these, and Always skips the question.
    static bool Upgrade(ref Data data) {
        if (data.Version >= 2)
            return false;
        if (data.FeedBlood.Strangers == Allow.Always && data.FeedBlood.Trusted == Allow.Always)
            data.FeedBlood = Choice.Ask;
        if (data.DuneBite.Strangers == Allow.Always && data.DuneBite.Trusted == Allow.Always)
            data.DuneBite = Choice.Ask;
        if (data.Hug.Strangers == Allow.Always && data.Hug.Trusted == Allow.Always)
            data.Hug = Choice.Ask;
        if (data.Amputate.Strangers == Allow.Always)
            data.Amputate.Strangers = Allow.InfectedOnly;
        data.Version = 2;
        return true;
    }

    static void Save() {
        PlayerPrefs.SetString(PrefKey, JsonConvert.SerializeObject(_data));
        PlayerPrefs.Save();
        PublishLocal();
    }

    static Vector2 _scroll;
    static float areaWidth;
    static bool _whitelistOpen = true;
    static bool _playstyleOpen = true;
    static bool _bannedOpen = true;
    static bool _trustedOpen = true;

    static readonly SleepChoice[] SleepOptions = { SleepChoice.Enabled, SleepChoice.Disabled, SleepChoice.HostDecision };

    static bool _banOpen;
    static EventType _heldEvent;
    static bool _holdingEvent;
    static object _screen;
    static bool _confirmed;
    static bool _replacing;
    static readonly BanReasonDialogHost _host = new BanReasonDialogHost();
    static bool _banIp;
    static string _banId = "";
    static string _banName = "";
    static string _banReason = "";
    static BanList.BanEntry _editEntry;
    static bool _trusting;
    static ulong _trustSteamId;
    static TrustList.TrustEntry _editTrust;

    internal static void BeginBan(ScavPlayer player, bool ipBan) {
        if (player == null)
            return;
        _banOpen = true;
        _banIp = ipBan;
        _banId = player.playerId.ToString();
        _banName = player.playerName;
        _banReason = "";
        _editEntry = null;
        _trusting = false;
        _editTrust = null;
        OpenDialog();
    }

    internal static void BeginTrust(ScavPlayer player) {
        if (player == null)
            return;
        _banOpen = true;
        _trusting = true;
        _editEntry = null;
        _editTrust = null;
        _banName = player.playerName;
        _trustSteamId = player.SteamId;
        TrustList.TrustEntry existing = TrustList.Get(player.SteamId, player.playerName);
        _banReason = existing == null ? "" : existing.notes ?? "";
        OpenDialog();
    }

    internal static bool DialogOpen => ScreenIsOpen();

    internal static void HoldMenuInput() {
        _holdingEvent = false;
        if (!DialogOpen || Event.current == null)
            return;
        var type = Event.current.type;
        if (type == EventType.Layout || type == EventType.Repaint || type == EventType.Used)
            return;
        _heldEvent = type;
        Event.current.type = EventType.Ignore;
        _holdingEvent = true;
    }

    internal static void Draw(Rect area) {
        Load();
        areaWidth = area.width;
        _scroll = GUILayout.BeginScrollView(_scroll);
        if (Category("mmct_profile_whitelist", ref _whitelistOpen)) {
            DrawRow("mmct_profile_pickup", ref _data.Pickup, Standard);
            DrawRow("mmct_profile_feed", ref _data.FeedBlood, Ask);
            DrawRow("mmct_profile_inject", ref _data.Inject, Standard);
            DrawRow("mmct_profile_topical", ref _data.Topical, Standard);
            DrawRow("mmct_profile_push", ref _data.Push, Touch);
            DrawRow("mmct_profile_throw", ref _data.Throw, Standard);
            DrawRow("mmct_profile_dunebite", ref _data.DuneBite, Ask);
            DrawRow("mmct_profile_hug", ref _data.Hug, AskTouch);
            DrawRow("mmct_profile_pat", ref _data.Pat, Standard);
            DrawRow("mmct_profile_amputate", ref _data.Amputate, AmputateOptions);
        }
        GUILayout.Space(6f * UIMainMenu.GetMenuUIScale());
        if (Category("mmct_profile_playstyle", ref _playstyleOpen))
            DrawSleep();
        GUILayout.Space(6f * UIMainMenu.GetMenuUIScale());
        int banned = BanList.Instance == null ? 0 : BanList.Entries.Count;
        if (Category("mmct_profile_banned", ref _bannedOpen, " (" + banned + ")"))
            DrawBanned();
        GUILayout.Space(6f * UIMainMenu.GetMenuUIScale());
        int trusted = TrustList.Instance == null ? 0 : TrustList.Entries.Count;
        if (Category("mmct_trusted_players", ref _trustedOpen, " (" + trusted + ")"))
            DrawTrustedList();
        GUILayout.EndScrollView();
    }

    static bool Category(string key, ref bool open, string suffix = "") {
        string title = (open ? "[-]  " : "[+]  ") + Lang.Get(key) + suffix;
        if (GUILayout.Button(title, HeaderStyle())) {
            open = !open;
            Util.PlayUISound(PlayerCamera.UISoundType.MiniClick);
        }
        return open;
    }

    static void DrawRow(string titleKey, ref Choice choice, Allow[] options) {
        GUILayout.Space(8f * UIMainMenu.GetMenuUIScale());
        GUILayout.Label(Lang.Get(titleKey), TitleStyle());
        var width = GUILayout.Width(Mathf.Max(140f, areaWidth * 0.42f));
        if (DrawSide("mmct_profile_strangers", ref choice.Strangers, options, width))
            Save();
        if (DrawSide("mmct_profile_trusted", ref choice.Trusted, options, width))
            Save();
    }

    static bool DrawSide(string labelKey, ref Allow value, Allow[] options, GUILayoutOption width) {
        int index = Array.IndexOf(options, value);
        if (index < 0)
            index = 0;
        var labels = new string[options.Length];
        for (int i = 0; i < options.Length; i++)
            labels[i] = Lang.Get(LabelKey(options[i]));
        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        GUILayout.Label(Lang.Get(labelKey), GUILayout.Width(120f * UIMainMenu.GetMenuUIScale()));
        int next = GUILayout_DropdownMenu.Dropdown(index, labels, width);
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (next == index)
            return false;
        value = options[next];
        return true;
    }

    static void DrawSleep() {
        int index = Array.IndexOf(SleepOptions, _data.Sleep);
        if (index < 0)
            index = Array.IndexOf(SleepOptions, SleepChoice.HostDecision);
        var labels = new string[SleepOptions.Length];
        for (int i = 0; i < SleepOptions.Length; i++)
            labels[i] = Lang.Get(SleepKey(SleepOptions[i]));
        GUILayout.Space(8f * UIMainMenu.GetMenuUIScale());
        GUILayout.Label(Lang.Get("mmct_profile_sleep"), TitleStyle());
        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        int next = GUILayout_DropdownMenu.Dropdown(index, labels, GUILayout.Width(Mathf.Max(140f, areaWidth * 0.42f)));
        GUILayout.FlexibleSpace();
        GUILayout.EndHorizontal();
        if (next == index)
            return;
        _data.Sleep = SleepOptions[next];
        Save();
    }

    internal static string SnapshotJson() {
        Load();
        return JsonConvert.SerializeObject(_data);
    }

    internal static void FillView(string json, Action<string, string> setLine) {
        Data data;
        try {
            data = string.IsNullOrEmpty(json) ? Data.AllowAll() : JsonConvert.DeserializeObject<Data>(json);
        } catch (Exception) {
            data = Data.AllowAll();
        }
        void Row(string id, string titleKey, Choice choice) {
            string text = Lang.Get(titleKey) + "\n"
                + Lang.Get("mmct_profile_strangers") + " " + Lang.Get(LabelKey(choice.Strangers))
                + "    "
                + Lang.Get("mmct_profile_trusted") + " " + Lang.Get(LabelKey(choice.Trusted));
            setLine(id, text);
        }
        Row("pickup", "mmct_profile_pickup", data.Pickup);
        Row("feed", "mmct_profile_feed", data.FeedBlood);
        Row("inject", "mmct_profile_inject", data.Inject);
        Row("topical", "mmct_profile_topical", data.Topical);
        Row("push", "mmct_profile_push", data.Push);
        Row("throw", "mmct_profile_throw", data.Throw);
        Row("dune", "mmct_profile_dunebite", data.DuneBite);
        Row("hug", "mmct_profile_hug", data.Hug);
        Row("pat", "mmct_profile_pat", data.Pat);
        Row("amputate", "mmct_profile_amputate", data.Amputate);
        setLine("sleep", Lang.Get("mmct_profile_sleep") + "\n" + Lang.Get(SleepKey(data.Sleep)));
    }

    static string SleepKey(SleepChoice choice) {
        switch (choice) {
            case SleepChoice.Enabled: return "mmct_sleep_enabled";
            case SleepChoice.Disabled: return "mmct_sleep_disabled";
            default: return "mmct_sleep_host";
        }
    }

    static void DrawBanned() {
        if (BanList.Instance == null || BanList.Entries.Count == 0) {
            GUILayout.Label(Lang.Get("mmct_profile_nobodybanned"), TitleStyle());
            return;
        }
        foreach (BanList.BanEntry entry in BanList.Entries.ToList()) {
            string who = !string.IsNullOrEmpty(entry.name) ? entry.name
                : entry.steamid != 0 ? entry.steamid.ToString()
                : entry.ip;
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.BeginVertical();
            GUILayout.Label(who ?? "");
            if (!string.IsNullOrEmpty(entry.reason))
                GUILayout.Label(entry.reason);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            float scale = UIMainMenu.GetMenuUIScale();
            string editLabel = Lang.Get("mmct_profile_editreason");
            string unbanLabel = Lang.Get("mmct_profile_unban");
            float unbanWidth = 90f * scale;
            float unbanText = GUI.skin.button.CalcSize(new GUIContent(unbanLabel)).x;
            float editWidth = GUI.skin.button.CalcSize(new GUIContent(editLabel)).x + Mathf.Max(0f, unbanWidth - unbanText);
            if (GUILayout.Button(editLabel, GUILayout.Width(editWidth)))
                BeginEditReason(entry, who);
            if (GUILayout.Button(unbanLabel, GUILayout.Width(unbanWidth)))
                BanList.Remove(entry);
            GUILayout.EndHorizontal();
        }
    }

    static void DrawTrustedList() {
        if (TrustList.Instance == null || TrustList.Entries.Count == 0) {
            GUILayout.Label(Lang.Get("mmct_trusted_nobody"), TitleStyle());
            return;
        }
        foreach (TrustList.TrustEntry entry in TrustList.Entries.ToList()) {
            string who = !string.IsNullOrEmpty(entry.name) ? entry.name
                : entry.steamid != 0 ? entry.steamid.ToString()
                : "";
            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.BeginVertical();
            GUILayout.Label(who ?? "");
            if (!string.IsNullOrEmpty(entry.notes))
                GUILayout.Label(entry.notes);
            GUILayout.EndVertical();
            GUILayout.FlexibleSpace();
            float scale = UIMainMenu.GetMenuUIScale();
            string editLabel = Lang.Get("mmct_trusted_editnotes");
            string removeLabel = Lang.Get("mmct_trusted_remove");
            float removeWidth = 90f * scale;
            float removeText = GUI.skin.button.CalcSize(new GUIContent(removeLabel)).x;
            float editWidth = GUI.skin.button.CalcSize(new GUIContent(editLabel)).x + Mathf.Max(0f, removeWidth - removeText);
            if (GUILayout.Button(editLabel, GUILayout.Width(editWidth)))
                BeginEditNotes(entry, who);
            if (GUILayout.Button(removeLabel, GUILayout.Width(removeWidth)))
                TrustList.Remove(entry);
            GUILayout.EndHorizontal();
        }
    }

    static void BeginEditNotes(TrustList.TrustEntry entry, string who) {
        _banOpen = true;
        _trusting = true;
        _editEntry = null;
        _editTrust = entry;
        _banName = who ?? "";
        _trustSteamId = entry.steamid;
        _banReason = entry.notes ?? "";
        OpenDialog();
    }

    static void BeginEditReason(BanList.BanEntry entry, string who) {
        _banOpen = true;
        _trusting = false;
        _editTrust = null;
        _editEntry = entry;
        _banName = who ?? "";
        _banReason = entry.reason ?? "";
        OpenDialog();
    }

    static void OpenDialog() {
        CloseScreen();
        Type ui = CoreUiType();
        string json = LoadLayout();
        if (ui == null || json == null) {
            Plugin.log.LogError("Ban reason dialog needs the CUCoreLib UI runtime.");
            _banOpen = false;
            return;
        }
        MethodInfo open = ui.GetMethod("Open", new[] { typeof(string), typeof(object) });
        _confirmed = false;
        _screen = open.Invoke(null, new object[] { json, _host });
        if (_screen == null) {
            Plugin.log.LogError("CUCoreUI could not open BanReasonDialog.");
            _banOpen = false;
            return;
        }
        EventInfo closed = _screen.GetType().GetEvent("Closed");
        closed?.AddEventHandler(_screen, (Action)OnDialogClosed);
        string heading = _trusting
            ? (_editTrust != null ? Lang.Get("mmct_trusted_editnotes") : Lang.Get("mmct_trusted_title"))
            : (_editEntry != null ? Lang.Get("mmct_profile_editreason") : Lang.Get("mmct_profile_bantitle"));
        SetScreenText("title", heading + " \"" + _banName + "\"");
        SetScreenText("reason", _banReason ?? "");
        SetScreenText("confirm", Lang.Get("mmct_profile_banconfirm"));
        SetScreenText("cancel", Lang.Get("mmct_profile_bancancel"));
        TMP_InputField field = GetReasonField();
        if (field != null && field.placeholder is TMP_Text placeholder)
            placeholder.text = Lang.Get(_trusting ? "mmct_trusted_notes" : "mmct_profile_banreason");
        Util.DelayCallLambda(0.02f, FocusReason);
    }

    static void FocusReason() {
        TMP_InputField field = GetReasonField();
        if (field == null)
            return;
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(field.gameObject);
        field.ActivateInputField();
    }

    static void OnDialogClosed() {
        _screen = null;
        if (_replacing || _confirmed) {
            _confirmed = false;
            return;
        }
        _banOpen = false;
        _editEntry = null;
        _trusting = false;
        _editTrust = null;
    }

    sealed class BanReasonDialogHost {
        public void OnConfirm() {
            TMP_InputField field = GetReasonField();
            if (field != null)
                _banReason = field.text;
            _confirmed = true;
            ConfirmBan();
        }

        public void OnCancel() {
            _banOpen = false;
            _editEntry = null;
            _trusting = false;
            _editTrust = null;
        }
    }

    static void ConfirmBan() {
        string reason = (_banReason ?? "").Trim();
        if (_trusting) {
            if (_editTrust != null)
                TrustList.SetNotes(_editTrust, reason);
            else
                TrustList.AddOrUpdate(_banName, _trustSteamId, reason);
            _banOpen = false;
            _trusting = false;
            _editTrust = null;
            return;
        }
        if (_editEntry != null) {
            BanList.SetReason(_editEntry, reason);
            _banOpen = false;
            _editEntry = null;
            return;
        }
        string command = (_banIp ? "ipban id:" : "ban id:") + _banId;
        if (reason.Length > 0)
            command += " " + reason;
        _banOpen = false;
        Util.DelayCallLambda(0.001f, () => Con.ExecuteCommandAdminNoLog(command));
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

    static void CloseScreen() {
        if (_screen == null)
            return;
        MethodInfo close = _screen.GetType().GetMethod("Close");
        object screen = _screen;
        _screen = null;
        _replacing = true;
        try {
            close?.Invoke(screen, null);
        } finally {
            _replacing = false;
        }
    }

    static void SetScreenText(string id, string text) {
        if (_screen == null)
            return;
        MethodInfo set = _screen.GetType().GetMethod("SetText");
        set?.Invoke(_screen, new object[] { id, text ?? "" });
    }

    static TMP_InputField GetReasonField() {
        if (_screen == null)
            return null;
        MethodInfo get = _screen.GetType().GetMethod("Get");
        if (get == null)
            return null;
        return get.MakeGenericMethod(typeof(TMP_InputField)).Invoke(_screen, new object[] { "reason" }) as TMP_InputField;
    }

    static Type CoreUiType() {
        foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) {
            if (assembly.GetName().Name != "CUCoreLib")
                continue;
            return assembly.GetType("CUCoreLib.Helpers.CUCoreUI");
        }
        return null;
    }

    static string LoadLayout() {
        Assembly assembly = Assembly.GetExecutingAssembly();
        using (Stream stream = assembly.GetManifestResourceStream("BanReasonDialog.cclui.json")) {
            if (stream == null) {
                Plugin.log.LogError("Embedded BanReasonDialog.cclui.json was not found.");
                return null;
            }
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }
    }

    static GUIStyle TitleStyle() {
        var style = new GUIStyle(GUI.skin.label);
        style.alignment = TextAnchor.MiddleCenter;
        style.fontSize = Bumped(style.fontSize);
        style.wordWrap = true;
        return style;
    }

    static GUIStyle HeaderStyle() {
        var style = new GUIStyle(GUI.skin.button);
        style.alignment = TextAnchor.MiddleCenter;
        style.fontSize = Bumped(style.fontSize);
        return style;
    }

    static int Bumped(int size) {
        if (size < 8)
            size = 14;
        return size + 2;
    }

    static string LabelKey(Allow allow) {
        switch (allow) {
            case Allow.UnconsciousOnly: return "mmct_allow_unconscious";
            case Allow.InfectedOnly: return "mmct_allow_infected";
            case Allow.Never: return "mmct_allow_never";
            case Allow.Prompt: return "mmct_allow_prompt";
            default: return "mmct_allow_always";
        }
    }
}
