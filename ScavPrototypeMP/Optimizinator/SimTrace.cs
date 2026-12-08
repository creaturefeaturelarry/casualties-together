using System.Collections.Generic;
using UnityEngine;

namespace Together;

// mpverbose only. body mode, sim range, and the pose the client pastes.
// transitions log once. a nearby body that stays static inside the window repeats on the beat.
internal static class SimTrace {
    const float NearSqr = 48f * 48f;
    const float Snap = 1.25f;

    static readonly Dictionary<int, int> State = new Dictionary<int, int>(128);
    static readonly Dictionary<int, float> Next = new Dictionary<int, float>(64);
    static readonly Dictionary<int, Vector2> SentPos = new Dictionary<int, Vector2>(64);
    static readonly HashSet<int> Seen = new HashSet<int>();
    static readonly Collider2D[] Hits = new Collider2D[64];

    static float _beatAt;
    static int _staticIn;
    static int _snaps;
    static int _left;
    static int _own;
    static int _fresh;

    internal static bool On => Multiplayer.verbose;

    internal static void Beat() {
        if (!On || !Net.IsRunning)
            return;
        float now = Time.unscaledTime;
        if (now < _beatAt)
            return;
        _beatAt = now + 2f;

        Vector2 at = Vector2.zero;
        bool have = false;
        if (PlayerCamera.main != null && PlayerCamera.main.body != null) {
            at = PlayerCamera.main.body.transform.position;
            have = true;
        }
        bool chunk = have && SharedMain.PositionIsInSimulatedChunk(at);
        bool cull = have && CullWorld.Covers(at, true);
        Write("beat " + Side()
            + " gen=" + BuildingEntity_Update_MultiplayerPatch.WindowGeneration
            + " players=" + ScavPlayer.BodyToPlayerDict.Count
            + " at=" + Fmt(at)
            + " inChunk=" + (chunk ? 1 : 0)
            + " cull=" + (cull ? 1 : 0)
            + " staticIn=" + _staticIn
            + " snaps=" + _snaps
            + " left=" + _left
            + " own=" + _own
            + " fresh=" + _fresh);
        _staticIn = 0;
        _snaps = 0;
        _left = 0;
        _own = 0;
        _fresh = 0;
        if (State.Count > 4000)
            State.Clear();

        if (!have)
            return;
        int n = Physics2D.OverlapCircleNonAlloc(at, 18f, Hits);
        Seen.Clear();
        int logged = 0;
        for (int i = 0; i < n && logged < 12; i++) {
            Collider2D col = Hits[i];
            if (col == null)
                continue;
            Rigidbody2D rb = col.attachedRigidbody;
            if (rb == null || rb.transform.parent != null)
                continue;
            int id = rb.GetInstanceID();
            if (!Seen.Add(id))
                continue;
            GameObject go = rb.gameObject;
            if (go.GetComponent<BuildingEntity>() == null && go.GetComponent<Item>() == null)
                continue;
            bool inRange = SharedMain.WorldInSimRange(go.transform.position) || SharedMain.WorldInSimRange(rb.position);
            bool live = rb.bodyType == RigidbodyType2D.Dynamic && rb.simulated;
            if (inRange == live)
                continue;
            logged++;
            Write("near " + Who(go)
                + " type=" + rb.bodyType
                + " sim=" + (rb.simulated ? 1 : 0)
                + " in=" + (inRange ? 1 : 0)
                + " vel=" + Fmt(rb.velocity)
                + " grav=" + rb.gravityScale.ToString("0.##"));
        }
    }

    internal static void Body(GameObject go, Rigidbody2D rb, string why, bool settled) {
        if (!On || go == null || rb == null)
            return;
        bool inRange = SharedMain.WorldInSimRange(go.transform.position) || SharedMain.WorldInSimRange(rb.position);
        bool stuck = inRange && rb.bodyType != RigidbodyType2D.Dynamic;
        int state = (inRange ? 1 : 0)
            | ((int)rb.bodyType << 1)
            | (rb.simulated ? 32 : 0)
            | (settled ? 64 : 0);
        int id = go.GetInstanceID();
        bool changed = Changed(id, state);
        if (!changed && !stuck)
            return;
        if (stuck && !changed && !Rare(id ^ 0x31000000, 2f))
            return;
        if (stuck)
            _staticIn++;
        Write("mode " + why
            + " " + Side()
            + " " + Who(go)
            + " type=" + rb.bodyType
            + " sim=" + (rb.simulated ? 1 : 0)
            + " in=" + (inRange ? 1 : 0)
            + " settled=" + (settled ? 1 : 0)
            + " gen=" + BuildingEntity_Update_MultiplayerPatch.WindowGeneration);
    }

    internal static void Cull(GameObject go, bool on) {
        if (!On || go == null)
            return;
        Rigidbody2D rb = go.GetComponent<Rigidbody2D>();
        bool inRange = SharedMain.WorldInSimRange(go.transform.position);
        Write("cull " + (on ? "on" : "off")
            + " " + Side()
            + " " + Who(go)
            + " type=" + (rb != null ? rb.bodyType.ToString() : "none")
            + " sim=" + (rb != null && rb.simulated ? 1 : 0)
            + " in=" + (inRange ? 1 : 0));
    }

    internal static void Fresh(GameObject go, Rigidbody2D rb) {
        if (!On || go == null)
            return;
        _fresh++;
        bool inRange = SharedMain.WorldInSimRange(go.transform.position);
        Write("fresh " + Side()
            + " " + Who(go)
            + " type=" + (rb != null ? rb.bodyType.ToString() : "none")
            + " sim=" + (rb != null && rb.simulated ? 1 : 0)
            + " grav=" + (rb != null ? rb.gravityScale.ToString("0.##") : "-")
            + " in=" + (inRange ? 1 : 0)
            + " vel=" + (rb != null ? Fmt(rb.velocity) : "0,0"));
    }

    internal static void Hit(BuildingEntity be, Rigidbody2D rb, bool local, bool pushed, float hp) {
        if (!On || be == null)
            return;
        bool inRange = SharedMain.WorldInSimRange(be.transform.position);
        if (!Rare(be.GetInstanceID() ^ 0x11110000, 0.4f))
            return;
        Write("hit " + (local ? "local" : "remote")
            + " pushed=" + (pushed ? 1 : 0)
            + " " + Who(be.gameObject)
            + " hp=" + hp.ToString("0.#")
            + " type=" + (rb != null ? rb.bodyType.ToString() : "none")
            + " sim=" + (rb != null && rb.simulated ? 1 : 0)
            + " in=" + (inRange ? 1 : 0));
    }

    internal static void Hp(BuildingEntity be, float cur, float next, bool check) {
        if (!On || be == null || !be.animal)
            return;
        if (cur >= 0.5f && next >= 0.5f)
            return;
        if (!Rare(be.GetInstanceID() ^ 0x48480000, 0.75f))
            return;
        Write("hp " + Who(be.gameObject)
            + " cur=" + cur.ToString("0.#")
            + " next=" + next.ToString("0.#")
            + " check=" + (check ? 1 : 0)
            + " " + Side());
    }

    internal static void NoteSend(SyncInfo si, Rigidbody2D rb) {
        if (!On || si == null || si.go == null || rb == null)
            return;
        if (si.go.transform.parent != null)
            return;
        Vector2 pos = si.go.transform.position;
        if (!NearAny(pos))
            return;
        bool inRange = SharedMain.WorldInSimRange(pos) || SharedMain.WorldInSimRange(rb.position);
        bool dyn = rb.bodyType == RigidbodyType2D.Dynamic;
        int id = si.syncId.id;
        int state = (dyn ? 1 : 0) | (inRange ? 2 : 0) | (rb.simulated ? 4 : 0);
        bool jumped = false;
        float jump = 0f;
        if (SentPos.TryGetValue(id, out Vector2 prev)) {
            jump = Vector2.Distance(prev, pos);
            jumped = jump > Snap;
        }
        SentPos[id] = pos;
        bool stuck = inRange && (!dyn || !rb.simulated);
        bool changed = Changed(id ^ 0x51000000, state);
        if (!changed && !jumped && !stuck)
            return;
        if (stuck && !jumped && !changed && !Rare(id ^ 0x52000000, 2f))
            return;
        if (stuck)
            _staticIn++;
        if (jumped)
            _snaps++;
        Write("send " + si.syncId
            + " " + Who(si.go)
            + " type=" + rb.bodyType
            + " sim=" + (rb.simulated ? 1 : 0)
            + " in=" + (inRange ? 1 : 0)
            + " vel=" + Fmt(rb.velocity)
            + (jumped ? " jump=" + jump.ToString("0.00") : ""));
    }

    internal static void NoteApply(SyncInfo si, Rigidbody2D rb, Vector2 before, Vector2 applied, string branch, bool pastedVel) {
        if (!On || si == null || si.go == null)
            return;
        if (si.go.transform.parent != null)
            return;
        if (!NearAny(before) && !NearAny(applied))
            return;
        if (branch == "left")
            _left++;
        else if (branch == "own")
            _own++;

        Vector2 host = si._position.Value;
        Vector2 hostVel = si._velocity.Value;
        bool hostDyn = si.rb_dynamic.Value;
        bool hereIn = SharedMain.WorldInSimRange(before);
        bool hostIn = SharedMain.WorldInSimRange(host);
        float gap = Vector2.Distance(before, applied);
        bool snap = gap > Snap;
        bool fresh = si.freshitemdrop.Value || si.go.GetComponent<FreshItemDrop>() != null;
        if (snap)
            _snaps++;
        if (fresh)
            _fresh++;
        bool staticIn = hereIn && rb != null && (rb.bodyType != RigidbodyType2D.Dynamic || !rb.simulated);
        if (staticIn)
            _staticIn++;

        int id = si.syncId.id;
        int state = (hostDyn ? 1 : 0)
            | (hereIn ? 2 : 0)
            | (hostIn ? 4 : 0)
            | (rb != null && rb.bodyType == RigidbodyType2D.Dynamic ? 8 : 0)
            | (rb != null && rb.simulated ? 16 : 0)
            | (branch == "own" ? 32 : branch == "left" ? 64 : 128);
        bool changed = Changed(id ^ 0x61000000, state);
        bool interesting = snap || staticIn || fresh || hereIn != hostIn || (hereIn && !hostDyn);
        if (!interesting && !changed)
            return;
        if (interesting && !snap && !changed && !Rare(id ^ 0x62000000, fresh ? 0.35f : 1.5f))
            return;
        Write("apply " + branch
            + " " + si.syncId
            + " " + Who(si.go)
            + " gap=" + gap.ToString("0.00")
            + " hostDyn=" + (hostDyn ? 1 : 0)
            + " hostIn=" + (hostIn ? 1 : 0)
            + " hereIn=" + (hereIn ? 1 : 0)
            + " type=" + (rb != null ? rb.bodyType.ToString() : "none")
            + " sim=" + (rb != null && rb.simulated ? 1 : 0)
            + " hostVel=" + Fmt(hostVel)
            + " rbVel=" + (rb != null ? Fmt(rb.velocity) : "0,0")
            + " paste=" + (pastedVel ? 1 : 0)
            + (fresh ? " fresh" : ""));
    }

    static bool NearAny(Vector2 pos) {
        if (!Net.IsServer) {
            if (PlayerCamera.main == null || PlayerCamera.main.body == null)
                return true;
            return ((Vector2)PlayerCamera.main.body.transform.position - pos).sqrMagnitude < NearSqr;
        }
        foreach (KeyValuePair<Body, ScavPlayer> pair in ScavPlayer.BodyToPlayerDict) {
            if (pair.Value == null)
                continue;
            if ((pair.Value.pos - pos).sqrMagnitude < NearSqr)
                return true;
        }
        if (PlayerCamera.main != null && PlayerCamera.main.body != null)
            return ((Vector2)PlayerCamera.main.body.transform.position - pos).sqrMagnitude < NearSqr;
        return false;
    }

    static bool Changed(int key, int state) {
        if (State.TryGetValue(key, out int prev) && prev == state)
            return false;
        State[key] = state;
        return true;
    }

    static bool Rare(int key, float gap) {
        float now = Time.unscaledTime;
        if (Next.TryGetValue(key, out float at) && now < at)
            return false;
        Next[key] = now + gap;
        return true;
    }

    static string Side() {
        if (!Net.IsRunning)
            return "off";
        if (Net.IsHost)
            return "host";
        if (Net.IsServer)
            return "server";
        return "client";
    }

    static string Who(GameObject go) {
        if (go == null)
            return "null";
        string name = go.name;
        if (go.TryGetComponent(out Item item) && !string.IsNullOrEmpty(item.id))
            name = item.id;
        else if (go.TryGetComponent(out BuildingEntity building) && !string.IsNullOrEmpty(building.id))
            name = building.id;
        Vector2 p = go.transform.position;
        return name + "@" + Fmt(p);
    }

    static string Fmt(Vector2 v) {
        return v.x.ToString("0.0") + "," + v.y.ToString("0.0");
    }

    static void Write(string line) {
        if (Plugin.log != null)
            Plugin.log.LogInfo("[sim] " + line);
    }
}
