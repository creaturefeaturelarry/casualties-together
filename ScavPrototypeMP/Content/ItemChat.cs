using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Unity.VisualScripting;
using UnityEngine;

namespace Together;

// Item links in chat. 

// We set items to bytes, mimicking FixItemTooltip.Stamp (plus id/name/description)
// 12 bits/char, via U+E000..U+EFFF between Open/Close. 
// The token is plain text! Go wild, minigame modders.

// This was heavily inspired by Wynntils. See https://github.com/Wynntils/Wynntils/blob/main/common/src/main/java/com/wynntils/models/items/encoding/ 
internal static class ItemChat {
    const char Open = '', Close = '';
    const byte Version = 1;
    const int MaxBytes = 4096; // Cap
    static readonly Regex TokenRe = new Regex("[-]*", RegexOptions.Compiled);

    internal sealed class Payload { 
        public string id, label, name, desc, category, batteryType;
        public bool favourited, wet, hasBattery, hasWater, hasContainer, hasMag, bought;
        public int recMin, cond, weight, preset, waterTotal, waterCap, holding, maxWeight, perItem, encumber, rounds, maxRounds, boughtTime, value, decaySec, decayInfo;
        public List<(string id, int amount)> liquids = new();
    }

    sealed class W : BinaryWriter { public W(Stream s) : base(s, Encoding.UTF8) { } public void V(int v) => Write7BitEncodedInt(Math.Max(0, v)); }
    sealed class R : BinaryReader { public R(Stream s) : base(s, Encoding.UTF8) { } public int V() => Read7BitEncodedInt(); }

    // Encode v

    internal static string Encode(Item item) {
        var s = item.Stats;
        var ms = new MemoryStream();
        var w = new W(ms);
        item.TryGetComponent(out BatteryItem bat);
        item.TryGetComponent(out WaterContainerItem water);
        item.TryGetComponent(out Container box);
        item.TryGetComponent(out AmmoScript ammo);
        bool mag = ammo != null && ammo.itemType == AmmoScript.AmmoItemType.Magazine;
        item.TryGetComponent(out BoughtItem bought);

        int flags = (item.favourited ? 1 : 0) | (item.isWet ? 2 : 0) | (bat ? 4 : 0) | (water ? 8 : 0) | (box ? 16 : 0) | (mag ? 32 : 0) | (bought ? 64 : 0);
        w.Write((byte)flags);
        w.Write(item.id ?? "");
        w.Write(item.label ?? "");
        w.Write(s.fullName ?? "");
        w.Write(s.description ?? "");
        w.Write(s.category ?? "");
        w.V(s.rec.min);
        w.V(Mathf.RoundToInt(item.condition * 10000f));
        w.V(Mathf.RoundToInt(item.totalWeight * 100f));
        if (bat) { w.Write(bat.batteryType ?? ""); w.V((int)bat.preset); }
        if (water) {
            w.V(Mathf.RoundToInt(water.CurrentTotal)); w.V(Mathf.RoundToInt(water.Capacity));
            w.V(water.stack.Count);
            foreach (var l in water.stack) { w.Write(l.liquidId ?? ""); w.V(Mathf.RoundToInt(l.amount * 10f)); }
        }
        if (box) { w.V(Mathf.RoundToInt(box.GetHoldingWeight() * 100f)); w.V(Mathf.RoundToInt(box.maxWeight * 100f)); w.V(Mathf.RoundToInt(box.maxWeightPerItem * 100f)); w.V(Mathf.RoundToInt((1f - box.encumberanceMult) * 100f)); }
        if (mag) { w.V(ammo.rounds); w.V(ammo.maxRounds); }
        if (bought) w.V(Mathf.RoundToInt(bought.time));
        w.V(s.GetValue(item));
        w.V(s.rotSpeed > 0f ? (int)Math.Min(int.MaxValue, item.TimeUntilDecayed().TotalSeconds) : 0);
        w.Write(s.decayInfo);
        w.Flush();
        return Pack(ms.ToArray());
    }

    static string Pack(byte[] body) {
        var z = new MemoryStream();
        using (var d = new DeflateStream(z, System.IO.Compression.CompressionLevel.Optimal, true)) d.Write(body, 0, body.Length);
        bool deflated = z.Length < body.Length;
        var bytes = new List<byte>(body.Length + 1) { (byte)(Version | (deflated ? 0x80 : 0)) };
        bytes.AddRange(deflated ? z.ToArray() : body);

        // 8-bit bytes -> 12-bit chars. a trailing zero byte may come back on decode; the reader never reaches it.
        var sb = new StringBuilder(bytes.Count * 2 / 3 + 3).Append(Open);
        int acc = 0, bits = 0;
        foreach (var b in bytes) {
            acc = (acc << 8) | b; bits += 8;
            while (bits >= 12) { bits -= 12; sb.Append((char)(0xE000 + ((acc >> bits) & 0xFFF))); }
            acc &= (1 << bits) - 1;
        }
        if (bits > 0) sb.Append((char)(0xE000 + ((acc << (12 - bits)) & 0xFFF)));
        return sb.Append(Close).ToString();
    }

    // Decode v

    static byte[] Unpack(string token) {
        var bytes = new MemoryStream();
        int acc = 0, bits = 0;
        for (int i = 1; i < token.Length - 1; i++) {
            acc = (acc << 12) | (token[i] - 0xE000); bits += 12;
            while (bits >= 8) { bits -= 8; bytes.WriteByte((byte)(acc >> bits)); }
            acc &= (1 << bits) - 1;
        }
        var all = bytes.ToArray();
        if (all.Length == 0 || (all[0] & 0x7F) != Version)
            throw new InvalidDataException("item token version");
        var body = new MemoryStream(all, 1, all.Length - 1);
        if ((all[0] & 0x80) == 0)
            return body.ToArray();
        var outp = new MemoryStream();
        var buf = new byte[512];
        using var d = new DeflateStream(body, CompressionMode.Decompress);
        int n;
        while ((n = d.Read(buf, 0, buf.Length)) > 0) {
            outp.Write(buf, 0, n);
            if (outp.Length > MaxBytes) throw new InvalidDataException("item token too big");
        }
        return outp.ToArray();
    }

    internal static Payload Decode(string token) {
        var r = new R(new MemoryStream(Unpack(token)));
        var p = new Payload();
        int f = r.ReadByte();
        p.favourited = (f & 1) != 0; p.wet = (f & 2) != 0; p.hasBattery = (f & 4) != 0; p.hasWater = (f & 8) != 0;
        p.hasContainer = (f & 16) != 0; p.hasMag = (f & 32) != 0; p.bought = (f & 64) != 0;
        p.id = r.ReadString(); p.label = r.ReadString(); p.name = r.ReadString(); p.desc = r.ReadString(); p.category = r.ReadString();
        p.recMin = r.V(); p.cond = r.V(); p.weight = r.V();
        if (p.hasBattery) { p.batteryType = r.ReadString(); p.preset = r.V(); }
        if (p.hasWater) {
            p.waterTotal = r.V(); p.waterCap = r.V();
            int n = Math.Min(r.V(), 64);
            for (int i = 0; i < n; i++) p.liquids.Add((r.ReadString(), r.V()));
        }
        if (p.hasContainer) { p.holding = r.V(); p.maxWeight = r.V(); p.perItem = r.V(); p.encumber = r.V(); }
        if (p.hasMag) { p.rounds = r.V(); p.maxRounds = r.V(); }
        if (p.bought) p.boughtTime = r.V();
        p.value = r.V(); p.decaySec = r.V(); p.decayInfo = r.ReadByte();
        return p;
    }

    // Custom tooltip. Want to expand on this later :)

    static string Other(string key) => Locale.GetOther(key);

    internal static (string, string) Tooltip(Payload p) {
        // Localized text, for clients
        Item.GlobalItems.TryGetValue(p.id, out ItemInfo local);
        string baseName = local?.fullName ?? p.name;
        string description = (local?.description ?? p.desc) + "\n\n";
        float cond = p.cond / 10000f;

        // Use viewer INT. 
        // Maybe? change this to highest of host and client as QoL if needed
        var body = PlayerCamera.main ? PlayerCamera.main.body : null;
        if (body != null && p.recMin > body.skills.INT) {
            switch (p.category) {
                case "medical": case "drug": case "tool": case "container": case "utility": case "water": case "food":
                    baseName = Other("unknown" + p.category); break;
                default: baseName = Other("unknownobject"); break;
            }
            return (baseName, Other("unknownobjectdsc") + "\n\n<color=#fc037b>" + Other("unknownobjectwarning").Replace("<>", p.recMin.ToString()));
        }

        string fullName = (p.favourited ? "<sprite index=22>" : "") + (p.wet ? "<color=#7d9ed1>" + Other("wet") + " " : "")
            + (string.IsNullOrEmpty(p.label) ? baseName : p.label) + (p.wet ? "</color>" : "")
            + " (" + PlayerCamera.ConditionToColorCode(cond) + (cond < 0.01f && cond > 0f ? "<1" : Mathf.FloorToInt(cond * 100f).ToString()) + "%" + PlayerCamera.EndColor() + ")";

        bool expand = PlayerCamera.alwaysExpandDescriptions || Input.GetKey(KeyBinds.GetBind("expanddesc"));

        if (p.hasBattery) {
            description += "<color=#5eff00>" + (!string.IsNullOrEmpty(p.batteryType)
                ? "<sprite index=15 tint=1>" + Other("hasbattery").Replace("<>", Item.GlobalItems.TryGetValue(p.batteryType, out var bi) ? bi.fullName : p.batteryType)
                : "<sprite index=16 tint=1>" + Other("nobattery").Replace("<>", Other(((BatteryItem.BatteryPreset)p.preset).ToString().ToLower()))) + "\n";
        }
        if (p.hasWater) {
            // TODO display water component details on shift, might be a bit too much clutter and/or hit cap.
            Color head = p.liquids.Count > 0 && Liquids.Registry.TryGetValue(p.liquids[0].id, out var l0) ? l0.color : Color.white;
            description += "<color=#" + ColorUtility.ToHtmlStringRGB(head) + "><sprite index=21 tint=1>" + p.waterTotal + "/" + p.waterCap + "mL\n";
            if (p.liquids.Count > 0) {
                var parts = new List<string>();
                foreach (var (id, amount) in p.liquids) {
                    if (Liquids.Registry.TryGetValue(id, out var lt)) {
                        string ln = lt.localeFromItem ? Locale.GetItem(id) : Other(lt.localeName);
                        parts.Add("<color=#" + ColorUtility.ToHtmlStringRGB(lt.color) + ">" + ln + " (" + Mathf.FloorToInt(amount / 10f) + "mL)<color=#" + ColorUtility.ToHtmlStringRGB(Color.Lerp(lt.color, Color.white, 0.5f)) + ">");
                    } else {
                        parts.Add(id + " " + Mathf.RoundToInt(amount / 10f) + "mL");
                    }
                }
                description += string.Join(expand ? "\n" : ", ", parts) + "\n";
            }
        }
        description += "<color=#ffffff><sprite index=0 tint=1>" + Other("weight") + ": " + (p.weight / 100f).ToString("0.##") + "u\n";

        if (expand) {
            if (p.decaySec > 0)
                description += "<color=#a2dec2><sprite index=5 tint=1>" + Other("decaysin").Replace("<>", PlayerCamera.TimeToString(TimeSpan.FromSeconds(p.decaySec))) + "\n";
            // Per-item info only exists if this client has the item, so...
            if (local != null && local.onlyHoldInHands)
                description += "<color=#ff8787><sprite index=6 tint=1>" + Other("itemonlyinhands") + "\n";
            if (p.hasContainer)
                description += "<color=#cf99bf><sprite index=4 tint=1>" + Other("containermaxweight") + " - " + (p.holding / 100f).ToString("0.##") + "/" + (p.maxWeight / 100f).ToString("0.##")
                    + "u\n<sprite index=10 tint=1>" + Other("containermaxweightperitem") + " - " + (p.perItem / 100f).ToString("0.##") + "u\n<sprite index=0 tint=1>" + Other("containerencumberance") + ": " + p.encumber + "%\n";
            if (local != null && local.wearable) {
                description += "<color=#91d1ff><sprite index=7 tint=1>" + Other("itemwearable") + " \"" + local.wearSlotId + "\"\n";
                if (local.wearableArmor > 0f) description += "<color=#91d1ff><sprite index=13 tint=1>" + Other("itemwearableprotection") + " " + Mathf.RoundToInt(local.wearableArmor * 100f) + "%\n";
                if (local.wearableIsolation > 0f) description += "<color=#91d1ff><sprite index=14 tint=1>" + Other("itemwearableisolation") + " " + local.wearableIsolation * 100f + "%\n";
            }
            if (p.hasMag)
                description += "<color=#ff8fb0><sprite index=8 tint=1>" + p.rounds + "/" + p.maxRounds + " " + Other("magazinerounds") + "\n";
            if (local != null && local.qualities.Count > 0) {
                var q = new List<string>();
                foreach (var c in local.qualities) q.Add(c.LocaleName + $" ({c.amount:0.#})");
                description += "<color=#ffc814><sprite index=26 tint=1>" + Other("itemqualities") + string.Join(", ", q) + "\n";
            }
            if (p.value > 0)
                description += p.bought
                    ? "<color=#ff2b2b><sprite index=19 tint=1>" + Other("tradingblocked") + $" ({TimeSpan.FromSeconds(p.boughtTime):m\\:ss})\n"
                    : "<color=#f6ff73><sprite index=9 tint=1>" + Other("itemvalue") + p.value + "\n";
        } else {
            if (p.hasContainer)
                description += "<color=#cf99bf><sprite index=4 tint=1>" + (p.holding / 100f).ToString("0.##") + "/" + (p.maxWeight / 100f).ToString("0.##") + "u\n";
            description += "<color=#a2e8af><sprite index=2 tint=1><i>" + Other("shifttoexpand") + "</i>";
        }
        if (p.favourited)
            description += "\n\n<sprite index=22><color=#EFE27F>" + Other("favouriteditem");
        return (fullName, description);
    }


    internal readonly struct Link {
        public readonly int start, length; public readonly Payload item; public readonly Sprite icon;
        public Link(int start, int length, Payload item, Sprite icon) { this.start = start; this.length = length; this.item = item; this.icon = icon; }
    }

    // Evil space hack (adds space for the icon), then we remove the spaces so it doesn't affect the message
    internal const string IconRun = "    ";

    static readonly Dictionary<string, Sprite> icons = new();
    static Sprite IconFor(string id) {
        if (string.IsNullOrEmpty(id)) return null;
        if (!icons.TryGetValue(id, out var s)) {
            var go = Resources.Load<GameObject>(id);
            s = go != null && go.TryGetComponent(out SpriteRenderer sr) ? sr.sprite : CoreLibIcon(id);
            icons[id] = s;
        }
        return s;
    }

    static System.Reflection.MethodInfo coreTryGetIcon;
    static bool coreLooked;
    static Sprite CoreLibIcon(string id) {
        if (!coreLooked) {
            coreLooked = true;
            coreTryGetIcon = CoreLib.Type("CUCoreLib.Registries.ItemRegistry")?.GetMethod("TryGetIcon", new[] { typeof(string), typeof(Sprite).MakeByRefType() });
        }
        if (coreTryGetIcon == null) return null;
        var args = new object[] { id, null };
        try {
            return coreTryGetIcon.Invoke(null, args) is true ? args[1] as Sprite : null;
        } catch (Exception e) {
            if (log.verbose) log.error("ItemChat CUCoreLib icon: " + e);
            return null;
        }
    }

    // `[Name (xx%)]` for chat history
    internal static string Render(string msg, List<Link> links = null) {
        if (!msg.Contains(Open)) return msg;
        var sb = new StringBuilder();
        int last = 0;
        foreach (Match m in TokenRe.Matches(msg)) {
            sb.Append(msg, last, m.Index - last);
            last = m.Index + m.Length;
            string label;
            Payload p = null;
            Sprite icon = null;
            try {
                p = Decode(m.Value);
                // links == null is the speech bubble: text only
                icon = links != null ? IconFor(p.id) : null;
                label = icon != null ? IconRun : "[" + Multiplayer.SanitizeRichText(Tooltip(p).Item1) + "]";
            } catch (Exception e) {
                if (log.verbose) log.error("ItemChat decode: " + e);
                label = "[?]";
            }
            if (p != null) links?.Add(new Link(sb.Length, label.Length, p, icon));
            sb.Append(label);
        }
        return sb.Append(msg, last, msg.Length - last).ToString();
    }

    internal static int VisibleLength(string msg) => !msg.Contains(Open) ? msg.Length : TokenRe.Replace(msg, "#").Length;

    // Would be really funny to have distortion also affect items tbh
    internal static string DistortAround(string msg, Func<string, string> distort) {
        if (!msg.Contains(Open)) return distort(msg);
        var sb = new StringBuilder();
        int last = 0;
        foreach (Match m in TokenRe.Matches(msg)) {
            if (m.Index > last) sb.Append(distort(msg.Substring(last, m.Index - last)));
            sb.Append(m.Value);
            last = m.Index + m.Length;
        }
        if (last < msg.Length) sb.Append(distort(msg.Substring(last)));
        return sb.ToString();
    }

    internal static string Restore(string original, string distorted) {
        if (distorted.Length != original.Length || !original.Contains(Open)) return distorted;
        var sb = new StringBuilder(distorted);
        foreach (Match m in TokenRe.Matches(original))
            for (int i = m.Index; i < m.Index + m.Length; i++) sb[i] = original[i];
        return sb.ToString();
    }

    // Input v

    static bool guiCtrl;
    internal static void TrackGuiCtrl(Event e) { if (e.isKey || e.isMouse) guiCtrl = e.control; }
    internal static bool CtrlHeld {
        get {
            KeyCode key = KeyBinds.GetBind(CoopKeybinds.itemlink);
            return Input.GetKey(key)
                || (Chat.CHAT_textbox_input_focused && guiCtrl && (key == KeyCode.LeftControl || key == KeyCode.RightControl));
        }
    }

    internal static Item HoveredItem() {
        var hits = UIUtil.GetEventSystemRaycastResults();
        foreach (var hit in hits) {
            if (!hit.gameObject.TryGetComponent(out UITooltip _)) continue;
            var slot = hit.gameObject.GetComponentInParent<InvButton>();
            if (slot != null) return slot.GetItem();
            var label = hit.gameObject.GetComponentInParent<ItemLabel>();
            return label != null ? label.refItem : null;
        }
        var cam = Camera.main;
        if (cam == null) return null;
        var hit2d = Physics2D.OverlapPoint(cam.ScreenToWorldPoint(Input.mousePosition), LayerMask.GetMask("Item", "Ground", "Descriptor", "Limb"));
        return hit2d != null && hit2d.TryGetComponent(out Item item) ? item : null;
    }

    // Change cursor 
    internal static void ApplyLinkCursor() {
        if (CtrlHeld && HoveredItem() != null)
            Cursor.SetCursor(LinkCursor, Vector2.zero, CursorMode.Auto);
    }

    internal static bool LinkClickThisFrame => CtrlHeld && Input.GetKeyDown(KeyCode.Mouse0) && HoveredItem() != null;

    sealed class InputLink { public string token, placeholder; public Sprite icon; }
    static readonly List<InputLink> inputLinks = new();

    // Placeholder text visual
    internal static bool TryTakeHovered(int room, out string placeholder) {
        placeholder = null;
        var item = HoveredItem();
        if (item == null) return false;
        var icon = item.TryGetComponent(out SpriteRenderer sr) ? sr.sprite : null;
        var link = new InputLink { token = Encode(item), icon = icon, placeholder = icon != null ? IconRun : "[" + Multiplayer.SanitizeRichText(item.fullName) + "]" };
        if (link.placeholder.Length > room) return false;
        inputLinks.Add(link);
        placeholder = link.placeholder;
        return true;
    }

    static List<(int pos, InputLink link)> Locate(string text) {
        var found = new List<(int, InputLink)>();
        if (string.IsNullOrEmpty(text)) { inputLinks.Clear(); return found; }
        int from = 0;
        foreach (var l in inputLinks) {
            int at = text.IndexOf(l.placeholder, from, StringComparison.Ordinal);
            if (at < 0) continue;
            found.Add((at, l));
            from = at + l.placeholder.Length;
        }
        return found;
    }

    internal static bool TryDeleteLinkBefore(ref string text, ref int caret) {
        foreach (var (pos, link) in Locate(text)) {
            if (pos + link.placeholder.Length != caret) continue;
            text = text.Remove(pos, link.placeholder.Length);
            caret = pos;
            inputLinks.Remove(link);
            return true;
        }
        return false;
    }

    internal static string Expand(string msg) {
        var found = Locate(msg);
        for (int i = found.Count - 1; i >= 0; i--) {
            var (pos, link) = found[i];
            msg = msg.Remove(pos, link.placeholder.Length).Insert(pos, link.token);
        }
        inputLinks.Clear();
        return msg;
    }


    // Tbh I have no clue how mp handles its images, and I don't want to use CCL's methods in the case the user doesn't have it
    // Feel free to optimize/integrate this and PR it
    static Texture2D cursor;
    internal static Texture2D LinkCursor {
        get {
            if (cursor == null) {
                cursor = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                ImageConversion.LoadImage(cursor, CoopModAssets.ReadResource("textures.linkcursor.png"));
            }
            return cursor;
        }
    }

    static Rect SpanRect(GUIStyle style, Rect area, GUIContent content, int start, int end) {
        var a = style.GetCursorPixelPosition(area, content, start);
        var b = style.GetCursorPixelPosition(area, content, end);
        float w = Mathf.Approximately(a.y, b.y) ? b.x - a.x : area.xMax - a.x;
        return new Rect(a.x, a.y, w, style.lineHeight);
    }

    static void DrawIcon(Rect r, Sprite s) => DrawIcon(r, s.texture, s.textureRect);

    static void DrawIcon(Rect r, Texture tex, Rect tr) {
        float k = Mathf.Min(r.width / tr.width, r.height / tr.height);
        var size = new Vector2(tr.width * k, tr.height * k);
        GUI.DrawTextureWithTexCoords(new Rect(r.center - size / 2f, size), tex, new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height));
    }

    static Payload tip;

    internal static void DrawLinks(GUIStyle style, Rect area, GUIContent content, int offset, List<Link> links) {
        if (links == null || Event.current.type != EventType.Repaint) return;
        var mp = Event.current.mousePosition;
        foreach (var l in links) {
            var r = SpanRect(style, area, content, offset + l.start, offset + l.start + l.length);
            if (l.icon != null) DrawIcon(r, l.icon);
            if (r.Contains(mp)) tip = l.item;
        }
    }

    internal static void DrawInputIcons(GUIStyle style, Rect area, string text, Vector2 scroll) {
        if (inputLinks.Count == 0 || Event.current.type != EventType.Repaint) return;
        var content = new GUIContent(text);
        foreach (var (pos, link) in Locate(text)) {
            if (link.icon == null) continue;
            var r = SpanRect(style, area, content, pos, pos + link.placeholder.Length);
            r.x -= scroll.x;
            if (r.xMin >= area.xMin && r.xMax <= area.xMax) DrawIcon(r, link.icon);
        }
    }

    static readonly Regex TagRe = new Regex(@"<(/?)([a-zA-Z]+)[^<>]*>", RegexOptions.Compiled);
    // TMP -> IMGUI
    // See you in v7~
    static string ToImgui(string tmp, List<(int pos, int index, Color tint)> sprites = null) {
        var sb = new StringBuilder();
        int last = 0;
        bool color = false, italic = false;
        var cur = Color.white;
        foreach (Match m in TagRe.Matches(tmp)) {
            sb.Append(tmp, last, m.Index - last);
            last = m.Index + m.Length;
            bool close = m.Groups[1].Value == "/";
            string name = m.Groups[2].Value.ToLowerInvariant();
            if (name == "color") {
                if (color) sb.Append("</color>");
                color = !close && Regex.IsMatch(m.Value, "^<color=#[0-9a-fA-F]{6}([0-9a-fA-F]{2})?>$");
                if (color) sb.Append(m.Value);
                if (!color || !ColorUtility.TryParseHtmlString(m.Value.Substring(7, m.Value.Length - 8), out cur)) cur = Color.white;
            } else if (name == "sprite" && sprites != null && !close) {
                var idx = Regex.Match(m.Value, @"index=(\d+)");
                if (!idx.Success) continue;
                sprites.Add((sb.Length, int.Parse(idx.Groups[1].Value), m.Value.Contains("tint=1") ? cur : Color.white));
                sb.Append(IconRun);
            } else if (name == "i" && close == italic) {
                sb.Append(close ? "</i>" : "<i>");
                italic = !close;
            }
        }
        sb.Append(tmp, last, tmp.Length - last);
        if (italic) sb.Append("</i>");
        if (color) sb.Append("</color>");
        return sb.ToString();
    }

    internal static void DrawTooltip() {
        if (Event.current.type != EventType.Repaint || tip == null) return;
        var (rawName, rawDesc) = Tooltip(tip);
        tip = null;
        var sprites = new List<(int pos, int index, Color tint)>();
        string name = ToImgui(rawName), desc = ToImgui(rawDesc, sprites).TrimEnd();

        var style = GUI.skin.label;
        bool ogRich = style.richText, ogWrap = style.wordWrap;
        style.richText = true;
        style.wordWrap = false;
        float pad = UIBullshit.uiBlockNanoBorderSize;
        var nameSize = style.CalcSize(new GUIContent(name));
        var descContent = new GUIContent(desc);
        float width = Mathf.Clamp(Mathf.Max(nameSize.x, style.CalcSize(descContent).x), 0f, Screen.width * 0.3f);
        style.wordWrap = true;
        float descH = style.CalcHeight(descContent, width);
        var mp = Event.current.mousePosition;
        var box = new Rect(mp.x + 16f, mp.y - nameSize.y - descH - pad * 2f, width + pad * 2f, nameSize.y + descH + pad * 2f);
        box.x = Mathf.Clamp(box.x, 0f, Screen.width - box.width);
        box.y = Mathf.Clamp(box.y, 0f, Screen.height - box.height);

        UIBullshit._GUI_9SlicePanel(box, 1, 0.9f, false, UIBullshit.unscaled_uiBlockNano);
        style.wordWrap = false;
        GUI.Label(new Rect(box.x + pad, box.y + pad, width, nameSize.y), name);
        style.wordWrap = true;
        var descRect = new Rect(box.x + pad, box.y + pad + nameSize.y, width, descH);
        GUI.Label(descRect, descContent);
        var asset = GlobalDark.main != null ? GlobalDark.main.tooltipDescObj.spriteAsset : null;
        if (asset == null) asset = TMPro.TMP_Settings.defaultSpriteAsset;
        if (asset != null && asset.spriteSheet != null) {
            var ogColor = GUI.color;
            foreach (var (pos, index, tint) in sprites) {
                if (index >= asset.spriteCharacterTable.Count || pos + IconRun.Length > desc.Length) continue;
                var g = asset.spriteCharacterTable[index].glyph.glyphRect;
                GUI.color = ogColor * tint;
                DrawIcon(SpanRect(style, descRect, descContent, pos, pos + IconRun.Length), asset.spriteSheet, new Rect(g.x, g.y, g.width, g.height));
            }
            GUI.color = ogColor;
        }
        style.richText = ogRich;
        style.wordWrap = ogWrap;
    }
}

[HarmonyLib.HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.HandleCursorIcon))]
static class PlayerCamera_HandleCursorIcon_ItemChatPatch {
    static void Postfix() => ItemChat.ApplyLinkCursor();
}

[HarmonyLib.HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.HandleStartDragging))]
static class PlayerCamera_HandleStartDragging_ItemChatPatch {
    static bool Prefix() => !ItemChat.LinkClickThisFrame;
}
