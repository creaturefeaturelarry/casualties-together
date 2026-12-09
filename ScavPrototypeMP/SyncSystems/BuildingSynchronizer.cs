using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteNetLib;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Unity.Collections;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace Together;















public class HeaterMultiplayerRewrite : MonoBehaviour {
    Heater heater;
    static readonly List<NetBody> _near = new List<NetBody>();

    void Awake() {
        heater = GetComponent<Heater>();
    }

    void Update() {
        // stock only cools the camera body, and only while the sprite is on screen.
        if (heater == null) {
            heater = GetComponent<Heater>();
        }
        Apply(heater);
    }

    // someone is standing in it, so chunk sleep leaves the object awake and Update keeps applying.
    internal static bool Occupied(GameObject go) {
        if (go == null || !go.TryGetComponent(out Heater heater)) {
            return false;
        }
        float radius = heater.maxDistance;
        if (radius <= 0.01f) {
            radius = 10f;
        }
        _near.Clear();
        NetBody.GetBodiesInRadius(heater.transform.position, radius, _near);
        for (int i = 0; i < _near.Count; i++) {
            NetBody nb = _near[i];
            if (nb != null && nb.body != null) {
                return true;
            }
        }
        return false;
    }

    internal static void Apply(Heater heater) {
        if (heater == null) {
            return;
        }
        if (Net.IsRunning && !Net.IsServer) {
            return;
        }
        if (!heater.enabled) {
            return;
        }
        // crystalTemperature / sync AddComponent can leave maxDistance at 0; vanilla never cools then.
        float radius = heater.maxDistance;
        if (radius <= 0.01f) {
            radius = 10f;
        }
        if (Time.time - heater.lastTime <= 0.5f) {
            return;
        }
        heater.lastTime = Time.time;
        _near.Clear();
        NetBody.GetBodiesInRadius(heater.transform.position, radius, _near);
        for (int i = 0; i < _near.Count; i++) {
            NetBody nb = _near[i];
            if (nb == null) {
                continue;
            }
            Body body = nb.body;
            if (body == null) {
                continue;
            }
            bool towards = (heater.isHeater && body.temperature < heater.desiredTemp) || (!heater.isHeater && body.temperature > heater.desiredTemp);
            if (!towards) {
                continue;
            }
            body.temperature = Mathf.Lerp(body.temperature, heater.desiredTemp, heater.tempLerpStrength);
            if (Net.IsRunning) {
                MedicalSync.Server_QueueSendCharacterHealth(nb, true);
            }
        }
    }

}

// this can be used on dead players
public class CorpseScriptMultiplayerRewrite : MonoBehaviour {

    public bool animalCorpse = true;
    public byte corpseSpriteIndex = 0;

    public HashSet<NetBody> people_that_seen_it = new();

    //OG: CorpseScript.OnWillRenderObject   V5t4   
    public const float SEE_RADIUS = 7f;

    void Awake() {
        if (TryGetComponent<CorpseScript>(out var corpse)) {
            animalCorpse = corpse.animalCorpse;
            corpseSpriteIndex = (byte)System.Array.IndexOf(corpse.startSprites, corpse.GetComponent<SpriteRenderer>().sprite);
        } else if (TryGetComponent<Body>(out var body)) {
            animalCorpse = false;
        }
    }

    void Start() {
        InvokeRepeating(nameof(SlowUpdate), UnityEngine.Random.value * 2, 0.1f);
    }

    void SlowUpdate() {
        //OG: CorpseScript.OnWillRenderObject   V5t4   the player seeing part

        if (!animalCorpse) {
            // if this script is on a dead player, and player got revived remove this component 
            if (TryGetComponent<NetBody>(out var npc)) {

                if (npc.body.alive) {
                    Destroy(this);
                    return;
                }

                if (npc.timeHasBeenDead < 2) {
                    return;
                }
            }

            foreach (var plr in ScavPlayer.GetPlayerBodiesInRadius(transform.position, SEE_RADIUS)) {
                if (!people_that_seen_it.Contains(plr)) {
                    people_that_seen_it.Add(plr);

#if !RELEASE
                    log.l($"{plr} has seen corpse {npc} at {((Vector2Int16)((Vector2)transform.position))}");
#endif

                    if (
                        !plr.IsLocal || // prevent double debuff because i left original method doing its thing
                        npc != null // but always do this for player corpses
                    ) {

                        // stock CorpseScript skips the mood and sickness hit for a Dune.
                        if (plr.body.charType != 2) {
                            plr.body.happiness -= 3.5f * plr.body.desensitizedMult;
                            plr.body.sicknessAmount += 6f * plr.body.desensitizedMult;
                        }
                        plr.body.desensitizedMult *= 0.9f;
                        plr.body.corpsesSeen++;
                        if (plr.body.totalHappiness < -55f) {
                            plr.body.talker.Talk(Locale.GetCharacter("seecorpsesuicidal"), null, force: true);
                        } else if (plr.body.corpsesSeen < 9) {
                            plr.body.talker.Talk(Locale.GetCharacter("seecorpse"));
                            plr.body.eyeScareTime = 4f;
                        } else {
                            plr.body.talker.Talk(Locale.GetCharacter("seecorpsedesensitized"));
                        }
                    }

                }
            }
        }


    }

    private void OnWillRenderObject() {
        //OG: CorpseScript.OnWillRenderObject  V5t4   the staring part

        foreach (var plr in ScavPlayer.GetPlayerBodiesInRadius(transform.position, SEE_RADIUS)) {

            plr.body.overrideLookTime = 0.5f;
            plr.body.overrideLookPos = transform.position;
            if (plr.body.corpsesSeen < 9 && plr.body.charType != 2) {
                plr.body.eyeScareTime = 0.5f;
            }

        }

    }


    void OnDestroy() {
        if (animalCorpse) return;
        if (gameObject && gameObject.scene.isLoaded && Util.IsWorldGenerated() && (!TryGetComponent(out BuildingEntity b) || b.GetHealth() <= 0f)) {
            var nearest = NetBody.GetNearestBody(transform.position, true, true);
            if (nearest.Item2 > 10 * 10) return;

#if TESTING
            log.l($"CORPSE BREAK APPLY MOOD DEBUFF");
#endif

            foreach (var witness in ScavPlayer.GetPlayerBodiesInRadius(transform.position, 28)) {
                if (Net.IsServer && witness.body.IsBodyLocal()) {
                    continue;
                }
                var is_attacker = witness.body.attackCooldown > 0f;
                if (witness.body.conscious && witness.body.charType != 2) {

#if TESTING
                    log.l($"CORPSE BREAK APPLY MOOD DEBUFF -> {witness}");
#endif

                    var oldhapines = witness.body.happiness;

                    //OG: CorpseScript.OnDestroy V510
                    var total_damage = 5f;

                    // check if the witness actually didnt see em
                    if (!Util.AccurateRaycastInteractionCheckObstruction(nearest.Item1.body, witness.body, false)) {
                        total_damage *= 0.5f;
                    }

                    witness.body.happiness -= total_damage * witness.body.desensitizedMult;
                    witness.body.eyeScareTime = 5f;

                    if (is_attacker) {
                        witness.body.talker.Talk(Locale.GetCharacter("breakcorpse"));
                    }
                }
            }


        }
    }


}






public class OnWillRenderObject_ForceForMPComponent : MonoBehaviour {

    public SyncInfoGameObjectTracker tracker => GetComponent<SyncInfoGameObjectTracker>();
    public Renderer renderer => GetComponent<Renderer>();
    public MonoBehaviour target;
    Renderer[] _childRenderers;
    MethodInfo _willRender;
    bool _wantSim;

    void OnEnable() {
        Camera.onPostRender += AfterCam;
    }

    void OnDisable() {
        Camera.onPostRender -= AfterCam;
    }

    // sprites sit on children, so the camera never calls the root OnWillRenderObject.
    // visible used to mean "skip", and the sim never ran for the person standing there.
    void TickTrader(TraderScript trader) {
        if (trader == null || !Net.IsRunning) {
            _wantSim = false;
            return;
        }
        if (Net.IsClient) {
            Body local = Util.GetLocalBody();
            bool close = (local != null) && (Vector2.Distance(trader.transform.position, local.transform.position) < 12f);
            _wantSim = trader.hostile || close;
            return;
        }
        // stock only raises hostility while someone is within 12, and only inside this render tick.
        Body near = TrackerTrader.ClosestLiving(trader.transform.position);
        bool hostClose = (near != null) && (Vector2.Distance(trader.transform.position, near.transform.position) < 12f);
        if (trader.hostile || hostClose) {
            if (!gameObject.activeSelf) {
                gameObject.SetActive(true);
            }
            ChunkSleep.Ignore(gameObject);
        }
        _wantSim = trader.hostile || hostClose || ((tracker != null) && tracker.isVisible);
        // the render tick is the only stock place hostility climbs, and it never sees a stall off the host camera.
        TraderScript_OnWillRender_PinLog.EnsureClimb(trader);
    }

    // after the camera. if it never called the root script, run the stand and the swing once.
    void AfterCam(Camera cam) {
        if (cam != Camera.main || !_wantSim || !(target is TraderScript trader)) {
            return;
        }
        if (TraderScript_OnWillRender_PinLog.RanThisFrame(trader)) {
            return;
        }
        InvokeWillRender();
    }

    void InvokeWillRender() {
        if (_willRender == null) {
            _willRender = target.GetType().GetMethod("OnWillRenderObject", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
        }
        if (_willRender == null) {
            return;
        }
        try {
            _willRender.Invoke(target, null);
        } catch (System.Exception e) {
            Plugin.log.LogError($"Failed force OnWillRenderObject for {target?.name}\n{e}");
        }
    }

    void CacheRenderers() {
        if ((target == null) || ((_childRenderers != null) && (_childRenderers.Length > 0))) {
            return;
        }
        // traders put sprites on children. root-only lookup never forced combat.
        _childRenderers = target.GetComponentsInChildren<Renderer>(true);
    }

    bool AnyRendererVisible() {
        CacheRenderers();
        if ((_childRenderers == null) || (_childRenderers.Length == 0)) {
            return false;
        }
        for (int i = 0; i < _childRenderers.Length; i++) {
            Renderer r = _childRenderers[i];
            if ((r != null) && r.isVisible) {
                return true;
            }
        }
        return false;
    }

    void Update() {
        if (target is TraderScript trader) {
            TickTrader(trader);
            return;
        }
        if (target is StalactiteDropper drop) {
            StalactiteDropMp.Tick(drop);
            return;
        }
        if (Net.IsClient) {
            if (target is GunmineScript gun) {
                TrapClaim.TickClientGun(gun);
            }
#if FULLGAME
            if (target is BloodSuckerScript bloodSucker) {
                BloodSuckerClientVisual.Tick(bloodSucker);
            }
#endif
            return;
        }
        try {
            if ((tracker == null) || (target == null) || !tracker.isVisible) {
                return;
            }
            // host camera already driving OnWillRender. don't double-tick ramp/swing.
            if (AnyRendererVisible()) {
                return;
            }
            if (_willRender == null) {
                _willRender = target.GetType().GetMethod("OnWillRenderObject", BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
            }
            if (_willRender == null) {
                throw new System.Exception($"OnWillRenderObject wasnt found wtf {target.GetType()}");
            }
            _willRender.Invoke(target, null);
        } catch (System.Exception e) {
            Plugin.log.LogError($"Failed force OnWillRenderObject for {target?.name}\n{e}");
        }
    }
}




public class TrackerBuildingEntityBackgroundified : UnityEngine.MonoBehaviour {

    public static readonly List<TrackerBuildingEntityBackgroundified> all_instances = new();
    void OnEnable() => all_instances.Add(this);
    void OnDisable() => all_instances.Remove(this);

    public bool is_backgroundified = false;
    public bool is_a_background_tilemap = false;

}



public class BaseSpecialStaticEntityTracker : UnityEngine.MonoBehaviour {
    protected byte REQ = (byte)NetmsgId.IsThereASandvine__;

    Vector2 pos => transform.position;
    public bool was_synced = false;

    float checktimer = 1;

    void Start() {
        checktimer = UnityEngine.Random.value;
    }


    void FixedUpdate() {

        if (!Net.IsRunning) {
            GameObject.Destroy(this);
            return;
        }
        if (was_synced && !WantsAnotherPass()) {
            return;
        } else {

            checktimer -= Time.fixedDeltaTime;

            if (checktimer < 0) {
                checktimer = UnityEngine.Random.value * 0.4f;

                if (!SharedMain.LocalWorldIsGenerated) { return; }

                if (SharedMain.LastWorldgenFinishTime < 5) { return; }

                if (Net.IsClient) {
                    if (ClientMain.ServerIsGeneratingWorld) {
                        return;
                    }

                    if (!CheckDist(PlayerCamera.main.transform.position)) { // if i cant see it ignore it
                        return;
                    }
                } else {
                    ScavPlayer closest_plr = null;
                    foreach (var plr in ScavPlayer.BodyToPlayerDict.Values) {
                        if (plr.ServerPlayerState.is_loaded_in && CheckDist(plr.pos)) { // if someone sees it log it
                            closest_plr = plr;
                            break;
                        }
                    }
                    if (closest_plr == null) { // so if no one sees it, ignore it 
                        return;
                    }
                }

            } else {
                return;
            }







            if (Net.IsClient) {

                var writer = Net.CreateWriter(REQ);

                writer.Put((Vector2)transform.position);

                Net.Client_Send(DeliveryMethod.ReliableUnordered, writer);

                // WRITER END;

            } else {
                Server_Announce();
            }
            was_synced = !WantsAnotherPass();
        }
    }

    // climbables stay awake until every loaded client has the rope. one announce
    // used to set was_synced and a late joiner never got it unless someone climbed.
    protected virtual bool WantsAnotherPass() => false;


    virtual public bool CheckDist(Vector2 pos) {
        return KM.DistanceCheck_PreSqr(pos, this.transform.position, 64 * 64);
    }

    virtual public void Server_Announce() {
        if (!was_synced) {
            was_synced = true;
        }
    }

    public static T GetAtPos<T>(Vector2 pos) where T : BaseSpecialStaticEntityTracker {
        // networked transforms are not bit-identical; exact Vector2 match misses vines/ropes
        const float tolSqr = 0.1f * 0.1f;
        if (typeof(T) == typeof(TrackerStaticCaveTicks)) {
            for (int i = 0; i < TrackerStaticCaveTicks.Alive.Count; i++) {
                TrackerStaticCaveTicks item = TrackerStaticCaveTicks.Alive[i];
                if (item != null && KM.DistanceCheck_PreSqr(item.transform.position, pos, tolSqr)) {
                    return item as T;
                }
            }
            return null;
        }
        for (int i = 0; i < TrackerClimbableEntity.Alive.Count; i++) {
            TrackerClimbableEntity item = TrackerClimbableEntity.Alive[i];
            if (item is T match && KM.DistanceCheck_PreSqr(item.transform.position, pos, tolSqr)) {
                return match;
            }
        }
        return null;
    }

}




public class TrackerClimbableEntity : BaseSpecialStaticEntityTracker {
    internal static readonly List<TrackerClimbableEntity> Alive = new List<TrackerClimbableEntity>();

    void OnEnable() {
        NoteAlive();
        ApplyWidth();
        CullWorld.NoteClimbable(gameObject);
        // cull parks with SetActive(false); keep Climbable out of allClimbables while inactive.
        Climbable climb = GetComponent<Climbable>();
        if (climb == null)
            return;
        if (Climbable.allClimbables == null)
            Climbable.allClimbables = new List<Climbable>();
        if (!Climbable.allClimbables.Contains(climb))
            Climbable.allClimbables.Add(climb);
    }

    void OnDisable() {
        Climbable climb = GetComponent<Climbable>();
        if (climb != null && Climbable.allClimbables != null)
            Climbable.allClimbables.Remove(climb);
    }

    void NoteAlive() {
        if (!Alive.Contains(this))
            Alive.Add(this);
    }

    // no proximity ask/announce. ClimbableStream / LadderStream push once after worldgen / join.
    // destruction (OnDestroy) and climb force-resync still use Server_Announce.
    void FixedUpdate() {
        if (!Net.IsRunning) {
            GameObject.Destroy(this);
        }
    }
    public const string sandvine_new_id = "Special/sandvinerope";// originally "sandvine";
    public const string climbingropeextended_id = "climbingropeextended";
    public const string mushroomrope_new_id = "Special/mushroomrope";
    public const string veinloop_new_id = "Special/veinloop"; // fullgame biome climbable
    public const string spicevine_id = "spicevine"; // fullgame biome 8 plant climbable
    public const string spicevineceiling_id = "spicevineceiling"; // same biome; prefab id was also "spicevine"

    public string og_id = null;

#if (!RELEASE) && false
    void OnGUI() {
        if (log.verbose) {

            var ogfont = GUI.skin.label.fontSize;

            var pos = (Vector2)Camera.main.WorldToScreenPoint(transform.position);
            pos = new Vector2(pos.x, Screen.height - pos.y);

            if (pos.x > 0 && pos.y > 0 && pos.x < Screen.width && pos.y < Screen.width) {

                const float bsize = 17;
                const float elsize = 13;

                float y = 0;

                GUI.skin.label.normal.textColor = UnityEngine.Color.white;

                GUI.skin.label.fontSize = 10;
                GUI.Label(new Rect(pos.x, pos.y + y, 400, bsize), "pos: " + pos);
                y += elsize;
                GUI.Label(new Rect(pos.x, pos.y + y, 400, bsize), "was_synced: " + was_synced);
                y += elsize;

                var climbable = GetComponent<Climbable>();
                if (climbable.points.Count > 0) {
                    GUI.Label(new Rect(pos.x, pos.y + y, 400, bsize), "downwardsVelocity: " + climbable.downwardsVelocity);
                    y += elsize;
                    GUI.Label(new Rect(pos.x, pos.y + y, 400, bsize), "point[0]: " + climbable.points[0]);
                    y += elsize;
                    GUI.Label(new Rect(pos.x, pos.y + y, 400, bsize), "point[1]: " + climbable.points[1]);
                    y += elsize;
                } else {
                }

                GUI.Label(new Rect(pos.x, pos.y + y, 400, bsize), "point.Count: " + climbable.points.Count);
                y += elsize;
            }

            GUI.skin.label.normal.textColor = UnityEngine.Color.white;
            GUI.skin.label.fontSize = ogfont;
        }
    }
#endif


    void Awake() {
        REQ = (byte)NetmsgId.SERVER_IsThereARope__;
        NoteAlive();
    }

    /*
        sandvinerope = sandvine  (mod patches this into "sandvinerope")
        climbingropeextended = climbingropeextended
        mushroomrope = mushroomrope
        veinloop = veinloop (fullgame; same stretchy SpriteRenderer rope layout)
        spicevine / spicevineceiling = fullgame biome plants (localScale flip only)
    */


    public bool is_ladder => GetComponent<BuildingEntity>().id == "ladder";
    public bool is_sandvine => GetComponent<BuildingEntity>().id == sandvine_new_id;
    public bool is_mushroomrope => GetComponent<BuildingEntity>().id == mushroomrope_new_id;
    public bool is_veinloop => GetComponent<BuildingEntity>().id == veinloop_new_id;
    public bool is_spicevine {
        get {
            string id = GetComponent<BuildingEntity>().id;
            return id == spicevine_id || id == spicevineceiling_id;
        }
    }
    // vines use a fixed 2.5 sprite width. ladders keep their own width (applying 2.5 made 3-tile fat/half ladders).
    public bool is_mushroomrope_or_sandvine => is_sandvine || is_mushroomrope || is_veinloop;
    public bool is_climbingropeextended => GetComponent<BuildingEntity>().id == climbingropeextended_id;
    public bool is_known_climbable => is_ladder || is_sandvine || is_mushroomrope || is_veinloop || is_climbingropeextended || is_spicevine;


    internal Vector2 spritescale {
        get {
            if (is_ladder || is_mushroomrope_or_sandvine || is_spicevine) {
                return transform.localScale;
            }
            if (is_climbingropeextended) {
                return transform.GetChild(0).localScale;
            }
            return Vector2.one;
        }
        set {
            if (is_ladder || is_mushroomrope_or_sandvine || is_spicevine) {
                transform.localScale = value;
            }
            if (is_climbingropeextended) {
                transform.GetChild(0).localScale = value;
            }
        }
    }
    internal float spritey {
        get {
            if (is_ladder || is_mushroomrope_or_sandvine) {
                SpriteRenderer spr = GetComponent<SpriteRenderer>();
                return spr != null ? spr.size.y : 100f;
            }
            if (is_climbingropeextended || is_spicevine) {
                return 100;
            }
            return 100;
        }

        set {
            if (is_ladder) {
                SpriteRenderer spr = GetComponent<SpriteRenderer>();
                if (spr != null) {
                    float w = spr.size.x;
                    if (w < 0.05f)
                        w = 1f;
                    spr.size = new Vector2(w, value);
                }
                return;
            }
            if (is_mushroomrope_or_sandvine) {
                SpriteRenderer spr = GetComponent<SpriteRenderer>();
                if (spr == null)
                    return;
                float w = !float.IsNaN(_pinSizeX) ? _pinSizeX : spr.size.x;
                if (w < 0.05f)
                    w = 2.5f;
                spr.size = new Vector2(w, value);
            }
            if (is_climbingropeextended || is_spicevine) {
                // spicevine is a fixed plant mesh - flip via localScale only
            }
        }
    }

    bool isPointless = false;
    float _pinScaleX = float.NaN;
    float _pinSizeX = float.NaN;

    // width is the host's first scale and sprite width. later wakes and resyncs were putting the prefab width back.
    internal void CaptureWidth() {
        if (!float.IsNaN(_pinScaleX))
            return;
        float sizeX = 0f;
        SpriteRenderer spr = GetComponent<SpriteRenderer>();
        if (spr != null)
            sizeX = spr.size.x;
        PinWidth(spritescale.x, sizeX);
    }

    internal void PinWidth(float scaleX, float sizeX) {
        if (float.IsNaN(_pinScaleX) && Mathf.Abs(scaleX) > 0.01f)
            _pinScaleX = scaleX;
        if (float.IsNaN(_pinSizeX) && sizeX > 0.05f)
            _pinSizeX = sizeX;
        ApplyWidth();
    }

    internal float PinnedScaleX => float.IsNaN(_pinScaleX) ? spritescale.x : _pinScaleX;
    internal float PinnedSizeX => float.IsNaN(_pinSizeX) ? 0f : _pinSizeX;

    internal void ApplyWidth() {
        if (float.IsNaN(_pinScaleX))
            return;
        if (is_climbingropeextended) {
            if (transform.childCount > 0) {
                Transform child = transform.GetChild(0);
                Vector3 childScale = child.localScale;
                childScale.x = _pinScaleX;
                child.localScale = childScale;
            }
        } else {
            Vector3 scale = transform.localScale;
            scale.x = _pinScaleX;
            transform.localScale = scale;
        }
        if (float.IsNaN(_pinSizeX))
            return;
        SpriteRenderer spr = GetComponent<SpriteRenderer>();
        if (spr == null)
            return;
        spr.size = new Vector2(_pinSizeX, spr.size.y);
    }

    public bool announce_reliable = true;
    internal readonly HashSet<ScavPlayer> _told = new();
    GameObject _capTop;
    GameObject _capBot;
    internal static readonly List<BuildingEntity> Caps = new List<BuildingEntity>();

    internal static void NoteCap(BuildingEntity build) {
        if (build == null || !IsDecoration(build.gameObject)) {
            return;
        }
        if (!Caps.Contains(build)) {
            Caps.Add(build);
        }
    }

    // worldgen builds these beside the climbable. they are not part of the rope object.
    internal static bool IsDecoration(GameObject go) {
        if (go == null || !go.TryGetComponent(out BuildingEntity build))
            return false;
        if (go.GetComponent<Climbable>() != null)
            return false;
        string id = build.id;
        if (id == "veintop" || id == "veinbottom" || id == "sandvine" || id == "sandvinehook" || id == "mushroomropeend")
            return true;
        string name = go.name;
        return name != null && (name.StartsWith("veintop") || name.StartsWith("veinbottom") || name.StartsWith("sandvinehook") || name.StartsWith("mushroomropeend"));
    }

    // a client cap that is not hanging off a confirmed rope is a leftover from local worldgen.
    internal static void SweepOrphanDecorations(bool force) {
        if (!Net.IsClient || Net.IsServer)
            return;
        for (int i = Caps.Count - 1; i >= 0; i--) {
            BuildingEntity build = Caps[i];
            if (build == null) {
                Caps.RemoveAt(i);
                continue;
            }
            if (build.GetComponentInParent<TrackerClimbableEntity>() != null)
                continue;
            Caps.RemoveAt(i);
            UnityEngine.Object.Destroy(build.gameObject);
        }
    }

    // worldgen positions are not bit-identical. an exact match told the client a real vine was missing.
    internal static TrackerClimbableEntity FindNear(Vector2 pos, string wantId = null) {
        TrackerClimbableEntity best = null;
        float bestSqr = 1f;
        for (int i = 0; i < Alive.Count; i++) {
            TrackerClimbableEntity item = Alive[i];
            if (item == null)
                continue;
            if (!string.IsNullOrEmpty(wantId)) {
                BuildingEntity build = item.GetComponent<BuildingEntity>();
                if (build == null || build.id != wantId)
                    continue;
            }
            float sqr = ((Vector2)item.transform.position - pos).sqrMagnitude;
            if (sqr < bestSqr) {
                bestSqr = sqr;
                best = item;
            }
        }
        return best;
    }

    // host-streamed vines/ropes. ladders use LadderStream (position only). spicevine stays on SyncInfo.
    internal static bool IsRopeSynced(TrackerClimbableEntity rope) {
        if (rope == null || rope.is_spicevine || rope.is_ladder)
            return false;
        return rope.is_sandvine || rope.is_mushroomrope || rope.is_veinloop || rope.is_climbingropeextended;
    }

    internal static bool IsLadderSynced(TrackerClimbableEntity rope) {
        return rope != null && rope.is_ladder;
    }

    internal static bool WantsRopePacket(TrackerClimbableEntity rope) {
        if (!IsRopeSynced(rope))
            return false;
        EnsureClimbPoints(rope);
        Climbable climbable = rope.GetComponent<Climbable>();
        return climbable != null && climbable.points != null && climbable.points.Count >= 2;
    }

    // culled ladders never Start(), so autoSet points stay empty and the stream skips them.
    internal static void EnsureClimbPoints(TrackerClimbableEntity rope) {
        if (rope == null)
            return;
        Climbable climbable = rope.GetComponent<Climbable>();
        if (climbable == null)
            return;
        if (climbable.points != null && climbable.points.Count >= 2) {
            if (climbable.totalLength <= 0.01f)
                climbable.CalculateTotalLength();
            return;
        }
        if (climbable.autoSet) {
            SpriteRenderer spr = rope.GetComponent<SpriteRenderer>();
            if (spr == null)
                return;
            climbable.points = new List<Vector2>(2);
            climbable.points.Add((Vector2)rope.transform.position + 0.5f * spr.size.y * Vector2.down);
            climbable.points.Add((Vector2)rope.transform.position + 0.5f * spr.size.y * Vector2.up);
            climbable.CalculateTotalLength();
            return;
        }
        if (climbable.points == null || climbable.points.Count < 2)
            return;
        if (climbable.localPoints) {
            for (int i = 0; i < climbable.points.Count; i++)
                climbable.points[i] = rope.transform.TransformPoint(climbable.points[i]);
            climbable.localPoints = false;
        }
        climbable.CalculateTotalLength();
    }

    protected override bool WantsAnotherPass() => false;

    public override void Server_Announce() {
        // climbing forces a refresh to everyone already in. baseline uses ClimbableStream / LadderStream.
        bool refresh = !announce_reliable;
        announce_reliable = true;

        var clients = ServerMain.AllClientIdsExceptHost;
        var targets = new List<knetid>(clients.Count);
        for (int i = 0; i < clients.Count; i++) {
            if (!ScavPlayer.TryGetPlayerFromClientId(clients[i], out var plr) || plr == null)
                continue;
            if (plr.ServerPlayerState == null || !plr.ServerPlayerState.is_loaded_in)
                continue;
            if (!refresh && _told.Contains(plr))
                continue;
            targets.Add(clients[i]);
            _told.Add(plr);
        }
        if (targets.Count == 0)
            return;

        if (IsLadderSynced(this)) {
            LadderStream.SendPlace(this, targets);
            was_synced = true;
            return;
        }

        if (!IsRopeSynced(this))
            return;
        EnsureClimbPoints(this);
        var climbable = GetComponent<Climbable>();
        if (climbable == null || climbable.points == null || climbable.points.Count < 2) {
            if (climbable != null && !isPointless && (climbable.points == null || climbable.points.Count == 0)) {
                log.error($"Rope is pointless {NetObjectRegistry.DebugStringGameObject(gameObject)}  {(Vector2)climbable.transform.position}");
                isPointless = true;
            }
            return;
        }

        SendRope(this, targets, !refresh);
        was_synced = true;
    }

    internal static void SendRope(TrackerClimbableEntity rope, IReadOnlyList<knetid> targets, bool reliable) {
        if (rope == null || targets == null || targets.Count == 0)
            return;
        Climbable climbable = rope.GetComponent<Climbable>();
        BuildingEntity build = rope.GetComponent<BuildingEntity>();
        if (climbable == null || build == null || climbable.points == null || climbable.points.Count < 2)
            return;

        var writer = Net.CreateWriter(NetmsgId.CLIENT_ThereIsARope____);
        writer.Put((Vector2)climbable.transform.position);
        writer.Put(build.id, true);
        writer.Put(climbable.points.ToArray());
        writer.Put((float)climbable.downwardsVelocity);
        rope.CaptureWidth();
        Vector2 scale = rope.spritescale;
        scale.x = rope.PinnedScaleX;
        writer.Put(scale);
        writer.Put(rope.spritey);
        writer.Put(rope.PinnedSizeX);
        Net.Server_SendToClients(
            reliable ? DeliveryMethod.ReliableUnordered : DeliveryMethod.Unreliable,
            writer,
            clientIds: targets);
    }

    public override bool CheckDist(Vector2 pos) {
        if (Net.IsClient)
            SweepOrphanDecorations(false);
        var climbable = GetComponent<Climbable>();
        if (climbable == null) {
            Object.Destroy(this);
            return false;
        }
        return true;
    }

    // ropes are not normal buildings, so a host explode never reaches the client copy.
    // the client explosion is visual only and leaves the vine standing.
    void OnDestroy() {
        // stay in Alive across cull (OnDisable); only real destroy drops us.
        Alive.Remove(this);
        try {
            if (!Net.IsServer || !Net.IsRunning || !Util.IsWorldGenerated())
                return;
            var world = WorldGeneration.world;
            if (world == null || world.generatingWorld)
                return;
            var build = GetComponent<BuildingEntity>();
            if (build != null) {
                float hp;
                try {
                    hp = build.GetHealth();
                } catch {
                    return;
                }
                if (hp > 0.5f)
                    return;
            }
            if (IsLadderSynced(this)) {
                LadderStream.SendRemove((Vector2)transform.position, ServerMain.AllClientIdsExceptHost);
                return;
            }
            if (!IsRopeSynced(this))
                return;
            var writer = Net.CreateWriter(NetmsgId.CLIENT_NoTheresNoRopeFuckOff);
            writer.Put((Vector2)transform.position);
            writer.Put(build != null ? build.id : "", true);
            Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: ServerMain.AllClientIdsExceptHost);
        } catch (System.Exception e) {
#if !RELEASE
            log.warn($"TrackerClimbableEntity.OnDestroy: {e.Message}");
#endif
        }
    }



    [ClientReceiver((byte)NetmsgId.CLIENT_NoTheresNoRopeFuckOff)]
    static void Client_NoTheresNoRopeFuckOff(knetid _, LiteNetLib.Utils.NetDataReader reader) {

        // read the data
        reader.Get(out Vector2 pos);
        string wantId = null;
        if (!reader.EndOfData)
            reader.Get(out wantId, true);

#if !RELEASE
        log.warn($"Client_NoTheresNoRopeFuckOff {pos} id={wantId}");
#endif

        var sv = FindNear(pos, wantId);
        if (sv != null)
            GameObject.Destroy(sv.gameObject);
        SweepOrphanDecorations(true);
    }



    [ClientReceiver((byte)NetmsgId.CLIENT_ThereIsARope____)]
    static void Client_ThereIsARope(knetid _, LiteNetLib.Utils.NetDataReader reader) {
#if !RELEASE
        log.l($"ROPEEEEEEEEEEEEEEEEEE ThereIsARope!!!! actually works   ");
#endif

        // read the data   so the mod only syncs the already translated dialogues
        reader.Get(out Vector2 rope_pos);
        reader.Get(out string rope_resourceid, true);

        reader.Get(out Vector2[] newpoints);
        reader.Get(out float downwardsVelocity);
        reader.Get(out Vector2 scale);
        reader.Get(out float spritey);
        float sizeX = 0f;
        if (!reader.EndOfData)
            reader.Get(out sizeX);

        var rope = FindNear(rope_pos, rope_resourceid);
        if (rope == null) {
            GameObject prefab = Resources.Load<GameObject>(rope_resourceid);
            if (prefab == null) {
#if !RELEASE
                log.warn($"Client_ThereIsARope: missing prefab {rope_resourceid}");
#endif
                return;
            }
            rope = UnityEngine.Object.Instantiate(prefab, rope_pos, Quaternion.identity).GetOrAddComponent<TrackerClimbableEntity>();
        }
        rope.transform.position = rope_pos;
        rope.was_synced = true;

        //OG: WorldGeneration.GenerateWorld  V5t4 , theres only two places where Ropes get created and they are the same
        var climbable = rope.GetComponent<Climbable>();
        if (climbable == null)
            return;

        // size before points: vine spritey/scale drive height; ladders do not use this path.
        if (!rope.gameObject.activeSelf)
            rope.gameObject.SetActive(true);
        rope.spritescale = scale;
        rope.spritey = spritey;
        rope.PinWidth(scale.x, sizeX);
        climbable.points = new List<Vector2>(newpoints);
        climbable.downwardsVelocity = downwardsVelocity;

        var spr = rope.GetComponent<SpriteRenderer>();
        if (spr != null)
            spr.enabled = true;
        if (spr != null && (rope.is_sandvine || rope.is_veinloop)) {
            //OG: WorldGeneration.WorldPlaceEntities V5t5 / fullgame veinloop
            spr.color = Color.Lerp(Color.gray, Color.white, UnityEngine.Random.value);
            if (rope.is_sandvine) {
                spr.flipX = UnityEngine.Random.value > 0.5f;
            }
        }

        climbable.CalculateTotalLength();
        CullWorld.NoteClimbable(rope.gameObject);
        rope.EnsureCaps();
        SweepOrphanDecorations(false);
    }

    // the host already has the caps from worldgen. a client hangs new ones on the confirmed rope so they die with it.
    void EnsureCaps() {
        if (!Net.IsClient || Net.IsServer)
            return;
        Climbable climb = GetComponent<Climbable>();
        if (climb == null || climb.points == null || climb.points.Count < 2)
            return;
        Vector2 first = climb.points[0];
        Vector2 last = climb.points[climb.points.Count - 1];
        Vector2 floor = first.y <= last.y ? first : last;
        Vector2 ceil = first.y <= last.y ? last : first;
        if (is_veinloop) {
            PlaceCap(ref _capTop, "Special/veintop", ceil + Vector2.down * 0.5f, false);
            PlaceCap(ref _capBot, "Special/veinbottom", floor + Vector2.up * 0.5f, false);
        } else if (is_sandvine) {
            WorldGeneration world = WorldGeneration.world;
            if (world == null)
                return;
            Vector2 hook = world.BlockToWorldPos(world.WorldToBlockPos(ceil - Vector2.up * 0.5f));
            PlaceCap(ref _capTop, "Special/sandvinehook", hook, true);
        } else if (is_mushroomrope) {
            PlaceCap(ref _capBot, "Special/mushroomropeend", floor + Vector2.down * 0.5f, true);
        }
    }

    void PlaceCap(ref GameObject cap, string resource, Vector2 worldPos, bool flip) {
        if (cap == null) {
            GameObject prefab = Resources.Load<GameObject>(resource);
            if (prefab == null)
                return;
            cap = UnityEngine.Object.Instantiate(prefab, worldPos, Quaternion.identity, transform);
            cap.transform.localScale = Vector3.one;
            SpriteRenderer created = cap.GetComponent<SpriteRenderer>();
            if (created != null && flip)
                created.flipX = UnityEngine.Random.value > 0.5f;
        }
        cap.transform.position = worldPos;
        SpriteRenderer ropeSprite = GetComponent<SpriteRenderer>();
        SpriteRenderer capSprite = cap.GetComponent<SpriteRenderer>();
        if (ropeSprite != null && capSprite != null)
            capSprite.color = ropeSprite.color;
    }




    [ServerReceiver((byte)NetmsgId.SERVER_IsThereARope__)]
    static void Server_IsThereARope(knetid clientId, LiteNetLib.Utils.NetDataReader reader) {
#if !RELEASE
        log.l($"ROPEEEEEEEEEEEEEEEEEE IsThereARope?? actually works  {DebugHelp.GetPlayerFullDebugString(clientId)} ");
#endif

        reader.Get(out Vector2 pos);


        var thing = FindNear(pos);
        if (thing == null || !WantsRopePacket(thing)) {
            var writer = Net.CreateWriter(NetmsgId.CLIENT_NoTheresNoRopeFuckOff);

            writer.Put((Vector2)pos);
            writer.Put("", true);

            Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: clientId);

            // WRITER END;
        } else {
            SendRope(thing, new List<knetid> { clientId }, true);
            if (ScavPlayer.TryGetPlayerFromClientId(clientId, out var plr) && plr != null)
                thing._told.Add(plr);
            thing.was_synced = true;
        }

        // ghost em
        // they already triggered the bool so they wont ask again 
    }


}

// one baseline per client after worldgen / join. chunk order, then quiet except destroy + climb refresh.
internal static class ClimbableStream {
    const int MaxRopesPerTick = 8;

    sealed class Job {
        public knetid Client;
        public readonly List<Vector2Int> ChunkOrder = new List<Vector2Int>();
        public readonly Dictionary<Vector2Int, List<TrackerClimbableEntity>> ByChunk =
            new Dictionary<Vector2Int, List<TrackerClimbableEntity>>();
        public int ChunkIndex;
        public int RopeIndex;
    }

    static readonly Queue<Job> Jobs = new Queue<Job>();
    static readonly HashSet<ushort> Queued = new HashSet<ushort>();
    static readonly List<knetid> One = new List<knetid>(1);

    internal static void Clear() {
        Jobs.Clear();
        Queued.Clear();
    }

    internal static void QueueFor(knetid clientId) {
        if (!Net.IsServer || !Util.IsWorldGenerated())
            return;
        if (!ScavPlayer.TryGetPlayerFromClientId(clientId, out var plr) || plr == null)
            return;
        // FinishedWorldgen can beat is_loaded_in. the client is ready for ropes either way.
        if (plr.ServerPlayerState == null)
            return;
        if (!Queued.Add(clientId.id))
            return;

        WorldGeneration world = WorldGeneration.world;
        if (world == null || !world.worldExists)
            return;

        var job = new Job { Client = clientId };
        // Alive survives cull; still scrub nulls left by destroy.
        for (int i = TrackerClimbableEntity.Alive.Count - 1; i >= 0; i--) {
            TrackerClimbableEntity rope = TrackerClimbableEntity.Alive[i];
            if (rope == null) {
                TrackerClimbableEntity.Alive.RemoveAt(i);
                continue;
            }
            if (!TrackerClimbableEntity.WantsRopePacket(rope))
                continue;
            Vector2Int chunk = world.BlockToChunkPos(world.WorldToBlockPos(rope.transform.position));
            if (!job.ByChunk.TryGetValue(chunk, out List<TrackerClimbableEntity> list)) {
                list = new List<TrackerClimbableEntity>(4);
                job.ByChunk[chunk] = list;
                job.ChunkOrder.Add(chunk);
            }
            list.Add(rope);
        }
        job.ChunkOrder.Sort(CompareChunk);
        Jobs.Enqueue(job);
    }

    static int CompareChunk(Vector2Int a, Vector2Int b) {
        int dy = a.y.CompareTo(b.y);
        return dy != 0 ? dy : a.x.CompareTo(b.x);
    }

    internal static void Tick() {
        if (!Net.IsServer || Jobs.Count == 0)
            return;
        Job job = Jobs.Peek();
        if (!ScavPlayer.TryGetPlayerFromClientId(job.Client, out var plr) || plr == null
            || plr.ServerPlayerState == null) {
            Finish(job);
            return;
        }

        int sent = 0;
        One.Clear();
        One.Add(job.Client);
        while (sent < MaxRopesPerTick && job.ChunkIndex < job.ChunkOrder.Count) {
            Vector2Int chunk = job.ChunkOrder[job.ChunkIndex];
            if (!job.ByChunk.TryGetValue(chunk, out List<TrackerClimbableEntity> list) || list == null) {
                job.ChunkIndex++;
                job.RopeIndex = 0;
                continue;
            }
            while (sent < MaxRopesPerTick && job.RopeIndex < list.Count) {
                TrackerClimbableEntity rope = list[job.RopeIndex++];
                if (!TrackerClimbableEntity.WantsRopePacket(rope))
                    continue;
                TrackerClimbableEntity.SendRope(rope, One, true);
                rope._told.Add(plr);
                rope.was_synced = true;
                sent++;
            }
            if (job.RopeIndex >= list.Count) {
                job.ChunkIndex++;
                job.RopeIndex = 0;
                // one chunk finished this tick when budget remains - still stop so next chunk waits a frame.
                if (sent > 0)
                    break;
            }
        }

        if (job.ChunkIndex >= job.ChunkOrder.Count)
            Finish(job);
    }

    static void Finish(Job job) {
        if (Jobs.Count > 0 && Jobs.Peek() == job)
            Jobs.Dequeue();
        Queued.Remove(job.Client.id);
    }
}

// position + height/scale/points. height varies per placed ladder; width stays local.
internal static class LadderStream {
    const string Msg = "together.ladder";
    const byte Place = 0;
    const byte Remove = 1;
    const int MaxPerTick = 12;

    sealed class Job {
        public knetid Client;
        public readonly List<Vector2Int> ChunkOrder = new List<Vector2Int>();
        public readonly Dictionary<Vector2Int, List<TrackerClimbableEntity>> ByChunk =
            new Dictionary<Vector2Int, List<TrackerClimbableEntity>>();
        public int ChunkIndex;
        public int LadderIndex;
        public int Total;
        public int SentTotal;
    }

    static readonly Queue<Job> Jobs = new Queue<Job>();
    static readonly HashSet<ushort> Queued = new HashSet<ushort>();
    static readonly List<knetid> One = new List<knetid>(1);
    static bool _registered;
    static int _clientPlaceLogs;
    static int _clientRemoveLogs;
    static int _clientPlaces;
    static int _clientRemoves;
    static int _hostSendLogs;

    static void L(string msg) {
        Plugin.log.LogWarning("[ladder] " + msg);
    }

    internal static void RegisterNet() {
        if (_registered)
            return;
        _registered = true;
        Multiplayer.RegisterCustomClientReceiver(Msg, OnClient);
        L("RegisterNet client receiver ok hash=" + (uint)Msg.StableHash()
            + " isClient=" + Net.IsClient + " isServer=" + Net.IsServer);
    }

    internal static void Clear() {
        Jobs.Clear();
        Queued.Clear();
        _clientPlaceLogs = 0;
        _clientRemoveLogs = 0;
        _clientPlaces = 0;
        _clientRemoves = 0;
        _hostSendLogs = 0;
        L("Clear stream jobs");
    }

    // pull inactive/culled ladders into Alive if the tracker was never enabled.
    static int HarvestHostLadders() {
        int added = 0;
        BuildingEntity[] builds = UnityEngine.Object.FindObjectsOfType<BuildingEntity>(true);
        for (int i = 0; i < builds.Length; i++) {
            BuildingEntity build = builds[i];
            if (build == null || build.id != "ladder")
                continue;
            TrackerClimbableEntity ladder = build.GetOrAddComponent<TrackerClimbableEntity>();
            if (ladder == null)
                continue;
            if (!TrackerClimbableEntity.Alive.Contains(ladder)) {
                TrackerClimbableEntity.Alive.Add(ladder);
                added++;
            }
            TrackerClimbableEntity.EnsureClimbPoints(ladder);
        }
        return added;
    }

    internal static void QueueFor(knetid clientId) {
        if (!Net.IsServer || !Util.IsWorldGenerated()) {
            L("QueueFor skip client=" + clientId.id + " server=" + Net.IsServer
                + " worldgen=" + Util.IsWorldGenerated());
            return;
        }
        if (!ScavPlayer.TryGetPlayerFromClientId(clientId, out var plr) || plr == null) {
            L("QueueFor no player client=" + clientId.id);
            return;
        }
        if (plr.ServerPlayerState == null) {
            L("QueueFor no ServerPlayerState client=" + clientId.id);
            return;
        }
        if (!Queued.Add(clientId.id)) {
            L("QueueFor already queued client=" + clientId.id);
            return;
        }

        WorldGeneration world = WorldGeneration.world;
        if (world == null || !world.worldExists) {
            Queued.Remove(clientId.id);
            L("QueueFor no world client=" + clientId.id);
            return;
        }

        int harvested = HarvestHostLadders();
        int aliveTotal = 0;
        int aliveLadders = 0;
        for (int i = TrackerClimbableEntity.Alive.Count - 1; i >= 0; i--) {
            TrackerClimbableEntity rope = TrackerClimbableEntity.Alive[i];
            if (rope == null) {
                TrackerClimbableEntity.Alive.RemoveAt(i);
                continue;
            }
            aliveTotal++;
            if (TrackerClimbableEntity.IsLadderSynced(rope))
                aliveLadders++;
        }

        var job = new Job { Client = clientId };
        for (int i = TrackerClimbableEntity.Alive.Count - 1; i >= 0; i--) {
            TrackerClimbableEntity ladder = TrackerClimbableEntity.Alive[i];
            if (ladder == null)
                continue;
            if (!TrackerClimbableEntity.IsLadderSynced(ladder))
                continue;
            TrackerClimbableEntity.EnsureClimbPoints(ladder);
            Vector2Int chunk = world.BlockToChunkPos(world.WorldToBlockPos(ladder.transform.position));
            if (!job.ByChunk.TryGetValue(chunk, out List<TrackerClimbableEntity> list)) {
                list = new List<TrackerClimbableEntity>(4);
                job.ByChunk[chunk] = list;
                job.ChunkOrder.Add(chunk);
            }
            list.Add(ladder);
            job.Total++;
        }
        job.ChunkOrder.Sort(CompareChunk);
        Jobs.Enqueue(job);
        L("QueueFor client=" + clientId.id
            + " harvested=" + harvested
            + " aliveTotal=" + aliveTotal
            + " aliveLadders=" + aliveLadders
            + " queued=" + job.Total
            + " chunks=" + job.ChunkOrder.Count
            + " loadedIn=" + (plr.ServerPlayerState != null && plr.ServerPlayerState.is_loaded_in));
    }

    static int CompareChunk(Vector2Int a, Vector2Int b) {
        int dy = a.y.CompareTo(b.y);
        return dy != 0 ? dy : a.x.CompareTo(b.x);
    }

    internal static void Tick() {
        if (!Net.IsServer || Jobs.Count == 0)
            return;
        Job job = Jobs.Peek();
        if (!ScavPlayer.TryGetPlayerFromClientId(job.Client, out var plr) || plr == null
            || plr.ServerPlayerState == null) {
            L("Tick drop job client=" + job.Client.id + " sent=" + job.SentTotal + "/" + job.Total);
            Finish(job);
            return;
        }

        int sent = 0;
        One.Clear();
        One.Add(job.Client);
        while (sent < MaxPerTick && job.ChunkIndex < job.ChunkOrder.Count) {
            Vector2Int chunk = job.ChunkOrder[job.ChunkIndex];
            if (!job.ByChunk.TryGetValue(chunk, out List<TrackerClimbableEntity> list) || list == null) {
                job.ChunkIndex++;
                job.LadderIndex = 0;
                continue;
            }
            while (sent < MaxPerTick && job.LadderIndex < list.Count) {
                TrackerClimbableEntity ladder = list[job.LadderIndex++];
                if (!TrackerClimbableEntity.IsLadderSynced(ladder))
                    continue;
                SendPlace(ladder, One);
                ladder._told.Add(plr);
                ladder.was_synced = true;
                sent++;
                job.SentTotal++;
            }
            if (job.LadderIndex >= list.Count) {
                job.ChunkIndex++;
                job.LadderIndex = 0;
                if (sent > 0)
                    break;
            }
        }

        if (job.ChunkIndex >= job.ChunkOrder.Count) {
            L("Tick done client=" + job.Client.id + " sent=" + job.SentTotal + "/" + job.Total);
            Finish(job);
        }
    }

    static void Finish(Job job) {
        if (Jobs.Count > 0 && Jobs.Peek() == job)
            Jobs.Dequeue();
        Queued.Remove(job.Client.id);
    }

    internal static void SendPlace(TrackerClimbableEntity ladder, IReadOnlyList<knetid> targets) {
        if (ladder == null || targets == null || targets.Count == 0)
            return;
        TrackerClimbableEntity.EnsureClimbPoints(ladder);
        Climbable climb = ladder.GetComponent<Climbable>();
        Vector2[] points = climb != null && climb.points != null && climb.points.Count >= 2
            ? climb.points.ToArray()
            : System.Array.Empty<Vector2>();
        Vector2 pos = (Vector2)ladder.transform.position;
        Vector2 scale = ladder.spritescale;
        float height = ladder.spritey;
        var writer = Multiplayer.CreateNamedWriter(Msg);
        writer.Put(Place);
        writer.Put(pos);
        writer.Put(scale);
        writer.Put(height);
        writer.Put(points);
        Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: targets);
        if (_hostSendLogs < 40) {
            _hostSendLogs++;
            L("host send place pos=" + pos.ToString("F1")
                + " h=" + height.ToString("F2")
                + " scale=" + scale.ToString("F2")
                + " pts=" + points.Length
                + " active=" + ladder.gameObject.activeInHierarchy
                + " targets=" + targets.Count
                + " bytes~=" + writer.Length);
        }
    }

    internal static void SendRemove(Vector2 pos, IReadOnlyList<knetid> targets) {
        if (targets == null || targets.Count == 0)
            return;
        var writer = Multiplayer.CreateNamedWriter(Msg);
        writer.Put(Remove);
        writer.Put(pos);
        Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: targets);
        L("host send remove pos=" + pos.ToString("F1") + " targets=" + targets.Count);
    }

    static void OnClient(LiteNetLib.Utils.NetDataReader reader) {
        int avail = reader.AvailableBytes;
        byte op = reader.GetByte();
        reader.Get(out Vector2 pos);

        if (op == Remove) {
            _clientRemoves++;
            TrackerClimbableEntity existing = TrackerClimbableEntity.FindNear(pos, "ladder");
            if (_clientRemoveLogs < 40) {
                _clientRemoveLogs++;
                L("client remove #" + _clientRemoves
                    + " pos=" + pos.ToString("F1")
                    + " found=" + (existing != null)
                    + " availWas=" + avail
                    + " alive=" + CountClientLadders());
            }
            if (existing != null)
                UnityEngine.Object.Destroy(existing.gameObject);
            return;
        }
        if (op != Place) {
            L("client bad op=" + op + " pos=" + pos.ToString("F1") + " availWas=" + avail);
            return;
        }

        reader.Get(out Vector2 scale);
        reader.Get(out float height);
        reader.Get(out Vector2[] points);
        if (points == null)
            points = System.Array.Empty<Vector2>();

        _clientPlaces++;
        int aliveBefore = CountClientLadders();
        TrackerClimbableEntity ladder = TrackerClimbableEntity.FindNear(pos, "ladder");
        bool reused = ladder != null;
        string stage = reused ? "reuse" : "new";

        if (ladder == null) {
            GameObject prefab = Resources.Load<GameObject>("ladder");
            if (prefab == null) {
                L("client place FAIL missing prefab pos=" + pos.ToString("F1")
                    + " h=" + height.ToString("F2") + " #" + _clientPlaces);
                return;
            }
            try {
                ladder = UnityEngine.Object.Instantiate(prefab, pos, Quaternion.identity)
                    .GetOrAddComponent<TrackerClimbableEntity>();
                stage = "instantiate";
            } catch (System.Exception e) {
                L("client place FAIL instantiate pos=" + pos.ToString("F1") + " " + e.Message);
                return;
            }
        }

        bool wasActive = ladder.gameObject.activeSelf;
        ladder.transform.position = pos;
        ladder.was_synced = true;
        if (!ladder.gameObject.activeSelf)
            ladder.gameObject.SetActive(true);

        // height before points — autoSet / EnsureClimbPoints read spr.size.y
        ladder.spritescale = scale;
        ladder.spritey = height;

        Climbable climb = ladder.GetComponent<Climbable>();
        SpriteRenderer spr = ladder.GetComponent<SpriteRenderer>();
        if (spr != null)
            spr.enabled = true;

        int ptsBefore = climb != null && climb.points != null ? climb.points.Count : -1;
        if (climb != null && points.Length >= 2) {
            climb.points = new List<Vector2>(points);
            climb.CalculateTotalLength();
        } else {
            TrackerClimbableEntity.EnsureClimbPoints(ladder);
        }
        int ptsAfter = climb != null && climb.points != null ? climb.points.Count : -1;
        float len = climb != null ? climb.totalLength : -1f;
        bool inAll = climb != null && Climbable.allClimbables != null && Climbable.allClimbables.Contains(climb);

        if (_clientPlaceLogs < 60) {
            _clientPlaceLogs++;
            L("client place #" + _clientPlaces
                + " " + stage
                + " pos=" + pos.ToString("F1")
                + " h=" + height.ToString("F2")
                + " scale=" + scale.ToString("F2")
                + " pktPts=" + points.Length
                + " pts " + ptsBefore + "->" + ptsAfter
                + " len=" + len.ToString("F2")
                + " sprY=" + (spr != null ? spr.size.y.ToString("F2") : "null")
                + " sprX=" + (spr != null ? spr.size.x.ToString("F2") : "null")
                + " wasActive=" + wasActive
                + " nowActive=" + ladder.gameObject.activeInHierarchy
                + " sprOn=" + (spr != null && spr.enabled)
                + " inAllClimb=" + inAll
                + " alive " + aliveBefore + "->" + CountClientLadders()
                + " availWas=" + avail);
        }

        // stream baseline is chunk-ordered; wipe leftover local-worldgen ladders as host copies land.
        if (_clientPlaces == 1 || (_clientPlaces % 12) == 0)
            SweepGhostLadders("after-place-" + _clientPlaces);
    }

    // client-only: ladders the host never confirmed. sync ids are the wrong model here (like vines).
    internal static void SweepGhostLadders(string reason) {
        if (!Net.IsClient || Net.IsServer)
            return;
        int removed = 0;
        for (int i = TrackerClimbableEntity.Alive.Count - 1; i >= 0; i--) {
            TrackerClimbableEntity t = TrackerClimbableEntity.Alive[i];
            if (t == null) {
                TrackerClimbableEntity.Alive.RemoveAt(i);
                continue;
            }
            if (!TrackerClimbableEntity.IsLadderSynced(t))
                continue;
            if (t.was_synced)
                continue;
            removed++;
            if (removed <= 24)
                L("sweep ghost (" + reason + ") pos=" + ((Vector2)t.transform.position).ToString("F1")
                    + " active=" + t.gameObject.activeInHierarchy);
            UnityEngine.Object.Destroy(t.gameObject);
        }
        // ladders that lost their tracker (FixedUpdate strips it when !Net.IsRunning).
        BuildingEntity[] builds = UnityEngine.Object.FindObjectsOfType<BuildingEntity>(true);
        for (int i = 0; i < builds.Length; i++) {
            BuildingEntity build = builds[i];
            if (build == null || build.id != "ladder")
                continue;
            TrackerClimbableEntity t = build.GetComponent<TrackerClimbableEntity>();
            if (t != null)
                continue; // Alive pass already kept was_synced / destroyed ghosts
            removed++;
            if (removed <= 24)
                L("sweep orphan-building (" + reason + ") pos="
                    + ((Vector2)build.transform.position).ToString("F1"));
            UnityEngine.Object.Destroy(build.gameObject);
        }
        if (removed > 0)
            L("sweep done (" + reason + ") removed=" + removed + " aliveLadders=" + CountClientLadders());
    }

    static int CountClientLadders() {
        int n = 0;
        for (int i = 0; i < TrackerClimbableEntity.Alive.Count; i++) {
            TrackerClimbableEntity t = TrackerClimbableEntity.Alive[i];
            if (t != null && TrackerClimbableEntity.IsLadderSynced(t))
                n++;
        }
        return n;
    }
}






public class TrackerStaticCaveTicks : BaseSpecialStaticEntityTracker {
    internal static readonly List<TrackerStaticCaveTicks> Alive = new List<TrackerStaticCaveTicks>();

    void OnEnable() {
        if (!Alive.Contains(this)) {
            Alive.Add(this);
        }
    }

    void OnDisable() {
        Alive.Remove(this);
    }

    void Awake() {
        REQ = (byte)NetmsgId.SERVER_Krokosha_CaveTicks_Tracker_request;
    }

    public override void Server_Announce() {
        //if (!was_synced) 
        {
            was_synced = true;

            var writer = Net.CreateWriter(NetmsgId.CLIENT_Krokosha_CaveTicks_Tracker_announce);

            writer.Put((Vector2)transform.position);


#if TESTING
            log.l($"SERVER , sending  Krokosha_CaveTicks_Tracker_announce     {(Vector2)transform.position} ");
#endif

            Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: ServerMain.AllClientIdsExceptHost);

            // WRITER END;
        }
    }


    [ClientReceiver((byte)NetmsgId.CLIENT_Krokosha_CaveTicks_Tracker_deny)]
    static void Client_NoTheresNoSandvineFuckOff(knetid _, LiteNetLib.Utils.NetDataReader reader) {

        reader.Get(out Vector2 pos);

#if TESTING
        log.l($"CLIENT, Krokosha_CaveTicks_Tracker_deny actually works     {pos} ");
#endif

        var sv = GetAtPos<TrackerStaticCaveTicks>(pos);
        if (sv != null) {
            GameObject.Destroy(sv.gameObject);
        }
    }

    [ClientReceiver((byte)NetmsgId.CLIENT_Krokosha_CaveTicks_Tracker_announce)]
    static void Client_Krokosha_CaveTicks_Tracker_announce(knetid _, LiteNetLib.Utils.NetDataReader reader) {

        reader.Get(out Vector2 pos);

#if TESTING
        log.l($"CLIENT, Krokosha_CaveTicks_Tracker_announce actually works     {pos} ");
#endif

        if (GetAtPos<TrackerStaticCaveTicks>(pos) == null) {
            GameObject svRope = (GameObject)UnityEngine.Object.Instantiate(Resources.Load("CaveTicks"), pos, Quaternion.identity);

            // and force the thing to be true
            var abomination = svRope.GetOrAddComponent<TrackerStaticCaveTicks>();
            abomination.was_synced = true;
        }
    }


    [ServerReceiver((byte)NetmsgId.SERVER_Krokosha_CaveTicks_Tracker_request)]
    static void Server_Krokosha_CaveTicks_Tracker_request(knetid clientId, LiteNetLib.Utils.NetDataReader reader) {

        reader.Get(out Vector2 pos);

#if TESTING
        log.l($"Krokosha_CaveTicks_Tracker_request actually works  {DebugHelp.GetPlayerFullDebugString(clientId)}   {pos} ");
#endif

        var thing = GetAtPos<TrackerStaticCaveTicks>(pos);
        if (thing == null) {
            var writer = Net.CreateWriter(NetmsgId.CLIENT_Krokosha_CaveTicks_Tracker_deny);

            writer.Put((Vector2)pos);

            Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: clientId);

            // WRITER END;

        } else {
            thing.Server_Announce();
        }

        // ghost em
        // they already triggered the bool so they wont ask again 
    }

}






[HarmonyPatch(typeof(BuildingEntity), nameof(BuildingEntity.Backgroundify))]
public static class BuildingEntity_Backgroundify_MultiplayerPatch {
    static void Prefix(BuildingEntity __instance) {
        var tr = __instance.GetOrAddComponent<TrackerBuildingEntityBackgroundified>();
        tr.is_backgroundified = true;
    }
}


[HarmonyPatch(typeof(BuildingEntity), nameof(BuildingEntity.CheckSeating))]
internal static class BuildingEntity_CheckSeating_MultiplayerPatch {
    static bool Prefix() {
        // client instances do not have the worldgen support block or its listeners.
        return !(Net.IsRunning && Net.IsClient);
    }
}

// stock subscribes CheckSeating to ChunkUpdated while placing the trap. that listener
// does not survive onto the objects that stay in a multiplayer world, and a fan
// only lets go inside OnWillRenderObject, which the host then pins static again.
internal static class TrapSupport {
    static readonly FieldInfo FanDislodged = AccessTools.Field(typeof(FanTrap), "dislodged");
    static readonly Collider2D[] Hits = new Collider2D[96];
    static readonly HashSet<int> Seen = new HashSet<int>();

    static readonly List<BuildingEntity> Pending = new List<BuildingEntity>();

    internal static void OnBlockCleared(WorldGeneration world, Vector2Int pos) {
        if (!Net.IsRunning || !Net.IsServer || world == null || world.generatingWorld || !world.worldExists)
            return;
        Vector2 center = world.BlockToWorldPos(pos);
        Seen.Clear();
        Pending.Clear();
        // a fence sits several units above its cell. a ceiling trap hangs just below it.
        int n = Physics2D.OverlapBoxNonAlloc(center + Vector2.up * 2f, new Vector2(6f, 16f), 0f, Hits);
        for (int i = 0; i < n; i++) {
            Collider2D hit = Hits[i];
            Hits[i] = null;
            if (hit == null)
                continue;
            Note(hit.GetComponentInParent<BuildingEntity>());
        }
        // chunk sleep turns the collider off. the registry still has the pad.
        Dictionary<GameObject, SyncInfo> registry = NetObjectRegistry.SyncRegistry;
        if (registry != null) {
            foreach (KeyValuePair<GameObject, SyncInfo> pair in registry) {
                GameObject go = pair.Key;
                if (go == null)
                    continue;
                Vector3 at = go.transform.position;
                float dx = at.x - center.x;
                float dy = at.y - center.y;
                if (dx * dx + dy * dy > 81f)
                    continue;
                if (!go.TryGetComponent(out BuildingEntity building))
                    continue;
                Note(building);
            }
        }
        for (int i = 0; i < Pending.Count; i++) {
            BuildingEntity building = Pending[i];
            if (building == null || building.GetHealth() < 0.5f)
                continue;
            if (!Supports(world, building, pos))
                continue;
            Release(building, pos);
        }
        Pending.Clear();
    }

    static void Note(BuildingEntity building) {
        if (building == null || !Seen.Add(building.GetInstanceID()))
            return;
        if (!building.requireGround && building.GetComponent<FanTrap>() == null && building.GetComponent<StalactiteDropper>() == null)
            return;
        Pending.Add(building);
    }

    // worldgen stores the cell half a unit along the placement ray. the tile you mine
    // is often the one under the sprite, one step off that stored cell.
    static bool Supports(WorldGeneration world, BuildingEntity building, Vector2Int pos) {
        if (building.blockPlacedOn == pos)
            return true;
        Vector2 at = building.transform.position;
        if (world.WorldToBlockPos(at) == pos)
            return true;
        if (world.WorldToBlockPos(at + Vector2.down * 0.51f) == pos)
            return true;
        if (world.WorldToBlockPos(at + Vector2.down * 1.01f) == pos)
            return true;
        if (world.WorldToBlockPos(at + Vector2.up * 0.51f) == pos)
            return true;
        if (world.WorldToBlockPos(at + Vector2.up * 1.01f) == pos)
            return true;
        if (building.blockPlacedOn == default)
            return false;
        int dx = building.blockPlacedOn.x - pos.x;
        int dy = building.blockPlacedOn.y - pos.y;
        return dx == 0 && dy >= -1 && dy <= 1;
    }

    static void Release(BuildingEntity building, Vector2Int pos) {
        building.blockPlacedOn = pos;
        if (building.TryGetComponent(out FanTrap fan)) {
            DislodgeFan(fan);
            return;
        }
        if (building.TryGetComponent(out StalactiteDropper stalactite)) {
            stalactite.CheckSeating();
            return;
        }
        if (!building.requireGround)
            return;
        building.CheckSeating();
        if (building != null && building.GetHealth() >= 0.5f)
            building.SetHealth(0f, true);
    }

    internal static void DislodgeFan(FanTrap fan) {
        if (fan == null)
            return;
        if (FanDislodged != null)
            FanDislodged.SetValue(fan, true);
        Rigidbody2D rb = fan.GetComponent<Rigidbody2D>();
        if (rb != null) {
            rb.bodyType = RigidbodyType2D.Dynamic;
            rb.mass = 20f;
            rb.gravityScale = 1f;
            rb.simulated = true;
        }
        if (fan.TryGetComponent(out BuildingEntity building))
            building.ignoreBodyOptimize = false;
    }

    internal static bool FanIsLoose(BuildingEntity building) {
        if (building == null || FanDislodged == null || !building.TryGetComponent(out FanTrap fan))
            return false;
        return (bool)FanDislodged.GetValue(fan);
    }
}

[HarmonyPatch(typeof(BuildingEntity), nameof(BuildingEntity.Update))]
public static class BuildingEntity_Update_MultiplayerPatch {

    static bool Prefix(BuildingEntity __instance) {
        // body mode is applied once when CullWorld turns the object on.
        if (Net.IsRunning && Net.IsClient && __instance != null && __instance.GetHealth() < 0.5f)
            PlayDeathOnce(__instance);
        return false;
    }

    // true when the mode is settled. false when the hold flag is set, so the next wake tries again.
    internal static bool ApplyBodyMode(GameObject go) {
        if (go == null)
            return true;
        BuildingEntity building = go.GetComponent<BuildingEntity>();
        if (building == null)
            return true;
        if (building.ignoreBodyOptimize)
            return false;
        Rigidbody2D rb = BuildingRb(building);
        if (rb == null)
            return true;
        WorldGeneration world = WorldGeneration.world;
        // a fast-forward tick is not a settled mode. locking Static here left shade crawlers
        // as platforms after the load, because the cull never asked again.
        if (world == null || !world.worldExists || Time.timeScale > 5f) {
            if (rb.bodyType != RigidbodyType2D.Static)
                rb.bodyType = RigidbodyType2D.Static;
            SimTrace.Body(go, rb, "hold", false);
            return false;
        }
        // a static body keeps the position from when it froze. the sprite can already be in the window.
        Vector2 drawn = go.transform.position;
        bool inRange = SharedMain.WorldInSimRange(drawn) || SharedMain.WorldInSimRange(rb.position);
        if (inRange) {
            bool wasStatic = rb.bodyType != RigidbodyType2D.Dynamic;
            if (wasStatic)
                rb.position = drawn;
            if (rb.bodyType != RigidbodyType2D.Dynamic)
                rb.bodyType = RigidbodyType2D.Dynamic;
            if (!rb.simulated)
                rb.simulated = true;
            SimTrace.Body(go, rb, "in", true);
            return true;
        }
        if (rb.bodyType != RigidbodyType2D.Static)
            rb.bodyType = RigidbodyType2D.Static;
        SimTrace.Body(go, rb, "out", true);
        return true;
    }

    // the throw has landed. an awake building takes its mode now. a parked one takes it on the next wake.
    internal static void ReleaseThrown(GameObject go) {
        if (go == null)
            return;
        if (!go.activeInHierarchy) {
            CullWorld.ForgetBody(go);
            return;
        }
        if (ApplyBodyMode(go)) {
            CullWorld.NoteBody(go);
            return;
        }
        CullWorld.ForgetBody(go);
    }

    // the hold flag stays, so the cull stops asking.
    internal static void KeepBodyExempt(GameObject go) {
        CullWorld.NoteBody(go);
    }

    // one shot. health stays under 0.5 until the destroy packet, and Update would fire every frame.
    internal static void PlayDeathOnce(BuildingEntity be) {
        if (be == null || be.GetComponent<ClientDeathFxPlayed>() != null)
            return;
        be.gameObject.AddComponent<ClientDeathFxPlayed>();

        if (be.TryGetComponent(out SpriteRenderer sprite) && sprite.sprite != null) {
            var broken = Object.Instantiate(Resources.Load("BuildingBreakParticle"), be.transform.position, be.transform.rotation) as GameObject;
            if (broken != null && broken.TryGetComponent(out ParticleSystem ps)) {
                var shape = ps.shape;
                shape.texture = sprite.sprite.texture;
                shape.sprite = sprite.sprite;
                ps.Play();
            }
        }
        Object.Instantiate(Resources.Load<GameObject>("DustBig"), be.transform.position, Quaternion.identity);
        PlayAnimalDeathFx(be);
        Sound.Play("footstep/Rock/11", be.transform.position);
    }

    // stock AnimalDeath also grants xp. the host already did that. this is only the sound and the burst.
    static void PlayAnimalDeathFx(BuildingEntity be) {
        if (be.TryGetComponent(out CrystalEnemy _)) {
            Sound.Play("crystalenemydeath", be.transform.position, false, false);
            var distort = Utils.Create("Special/CrystalDistort", be.transform.position, 0f);
            if (distort != null)
                distort.AddComponent<CrystalDeathAnimation>();
            return;
        }
        if (be.TryGetComponent(out SpiderHandler spider)) {
            Sound.Play("gore", be.transform.position);
            if (spider.doDeathExplode)
                Object.Instantiate(Resources.Load("BloodExplosion"), be.transform.position, Quaternion.identity);
            return;
        }
        if (be.TryGetComponent(out TraderScript trader)) {
            Vector3 pos = trader.torso != null ? trader.torso.position : be.transform.position;
            Sound.Play("gore", pos);
            Object.Instantiate(Resources.Load("BloodExplosion"), pos, Quaternion.identity);
        }
    }
    static int _windowGen;
    static AccessTools.FieldRef<BuildingEntity, Rigidbody2D> _buildingRb;

    static Rigidbody2D BuildingRb(BuildingEntity building) {
        if (_buildingRb == null)
            _buildingRb = AccessTools.FieldRefAccess<BuildingEntity, Rigidbody2D>("rb");
        return _buildingRb(building);
    }

    internal static int WindowGeneration => _windowGen;

    internal static void NoteWindowMoved() {
        _windowGen++;
    }


    // fullgame moved death/loot out of Update into CheckDamage. this rewrite no-ops when the
    // footstep marker is missing (Update), and force-enables FreshItemDrop distance on CheckDamage.
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
        return FullgameBodyOptimizeSkipPatch.Rewrite(instructions);
    }

}

#if FULLGAME
// stock health setter now calls CheckDamage immediately. clients must not roll loot or Destroy.
// only play the break/kill burst when actually dead - any non-lethal hit used to fire PlayDeathOnce.
[HarmonyPatch(typeof(BuildingEntity), "CheckDamage")]
public static class BuildingEntity_CheckDamage_MultiplayerPatch {
    static bool Prefix(BuildingEntity __instance) {
        if (Net.IsRunning && Net.IsClient) {
            if (__instance.GetHealth() < 0.5f) {
                BuildingEntity_Update_MultiplayerPatch.PlayDeathOnce(__instance);
            }
            return false;
        }
        return true;
    }

    // stock arms didDestroyRoutine then can NRE on PlayerCamera.main.body (AnimalDeath / loot range)
    // before Destroy. without this the building stays alive and host HP free-falls on every hit.
    static System.Exception Finalizer(BuildingEntity __instance, System.Exception __exception) {
        if (!Net.IsRunning || Net.IsClient || __instance == null)
            return __exception;
        if (__instance.GetHealth() >= 0.5f || __instance.indestructible)
            return __exception;
        if (__instance.gameObject != null)
            UnityEngine.Object.Destroy(__instance.gameObject);
        return null;
    }

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
        return FullgameBodyOptimizeSkipPatch.Rewrite(instructions);
    }
}

// stock AnimalDeath XP reads PlayerCamera.main.body with no null check.
[HarmonyPatch(typeof(SpiderHandler), nameof(SpiderHandler.AnimalDeath))]
static class SpiderHandler_AnimalDeath_NullBody_MultiplayerPatch {
    static AccessTools.FieldRef<SpiderHandler, float> _maxHealth;

    static bool Prefix(SpiderHandler __instance) {
        if (!Net.IsRunning || __instance == null)
            return true;
        Sound.Play("gore", __instance.transform.position);
        if (__instance.doDeathExplode)
            UnityEngine.Object.Instantiate(Resources.Load("BloodExplosion"), __instance.transform.position, Quaternion.identity);
        Body local = PlayerCamera.main != null ? PlayerCamera.main.body : null;
        if (local != null && Vector2.Distance(__instance.transform.position, local.transform.position) < 32f) {
            if (_maxHealth == null)
                _maxHealth = AccessTools.FieldRefAccess<SpiderHandler, float>("maxHealth");
            local.skills.AddExp(1, _maxHealth(__instance) / 100f);
        }
        return false;
    }
}
#endif

internal static class FullgameBodyOptimizeSkipPatch {
    internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions) {
        List<CodeInstruction> codes = new List<CodeInstruction>(instructions);

        int ldstr = -1;
        for (int k = 0; k < codes.Count; k++) {
            if (codes[k].opcode == OpCodes.Ldstr && codes[k].operand as string == "footstep/Rock/11") {
                ldstr = k;
                break;
            }
        }
        if (ldstr < 0) {
            // update on fullgame has no death block. leave body-optimize alone; Postfix handles it.
            return codes;
        }

        int stloc = -1;
        for (int k = ldstr; k < codes.Count; k++) {
            if (codes[k].opcode == OpCodes.Stloc_1) {
                stloc = k;
                break;
            }
        }
        if (stloc < 0) {
            return codes;
        }

        int beginning = stloc;
        while (beginning >= 0 && codes[beginning].opcode != OpCodes.Ldarg_0) {
            beginning--;
        }
        if (beginning < 0) {
            return codes;
        }

        int bodyCheck = -1;
        for (int k = 0; k < codes.Count; k++) {
            if (codes[k].opcode == OpCodes.Ldfld && codes[k].operand != null && codes[k].operand.ToString().Contains("ignoreBodyOptimize")) {
                bodyCheck = k;
                break;
            }
        }

        codes[beginning].opcode = OpCodes.Ldc_I4_1;
        codes.RemoveRange(beginning + 1, stloc - 1 - beginning);

        if (bodyCheck >= 0 && bodyCheck + 1 < codes.Count &&
            (codes[bodyCheck + 1].opcode == OpCodes.Brtrue || codes[bodyCheck + 1].opcode == OpCodes.Brtrue_S)) {
            int brtrue = bodyCheck + 1;
            Label endLabel = (Label)codes[brtrue].operand;
            int scopeEnd = -1;
            for (int k = brtrue + 1; k < codes.Count; k++) {
                if (codes[k].labels.Contains(endLabel)) {
                    scopeEnd = k;
                    break;
                }
            }
            if (scopeEnd > brtrue) {
                codes.RemoveRange(brtrue + 1, scopeEnd - brtrue - 1);
            }
        }

        return codes;
    }
}

// marks a client building that already played its death burst. the health byte stays dead until the destroy arrives.
sealed class ClientDeathFxPlayed : MonoBehaviour {
}





[HarmonyPatch(typeof(BuildingEntity), nameof(BuildingEntity.Start))]
public static class BuildingEntity_Start_MultiplayerPatch {
    public const string identified_bg_prefix = "KMPSR_"; // special resource tag prefix for the id

    static void Prefix(BuildingEntity __instance) {
        __instance.GetOrAddComponent<TrackerBuildingEntityBackgroundified>();
    }

    static void Postfix(BuildingEntity __instance) {
        if (SavesystemPatch.InDebugMap)
            MapPoses.Capture(__instance);
        TrackerClimbableEntity.NoteCap(__instance);
        ChunkSleep.Watch(__instance);
        if (!Net.IsRunning) return;

        // the AC is a child of the structure, not a heater on the building root
        if (!AttachHeaterRewrites(__instance)) {
            // plants / AC may AddComponent<Heater> in their own Start after this postfix
            __instance.StartCoroutine(AttachHeaterRewriteNextFrame(__instance));
        }

        if (__instance.TryGetComponent(out TrackerClimbableEntity ropetracker) && !string.IsNullOrEmpty(ropetracker.og_id)) {
            //OG: BuildingEntity.Start V510
            __instance.fullName = Locale.GetBuilding(ropetracker.og_id);
            if (!__instance.skipDescriptionSet) {
                __instance.description = Locale.GetBuilding(ropetracker.og_id + "dsc");
            }
        } else if (__instance.TryGetComponent(out TraderScript traderrrr)) {
            // traders all have same id (not representing resource name), but their "character" value is consistently pointing to the correct id
            __instance.id = "trader" + (traderrrr.character + 1).ToString();
        } else if (__instance.TryGetComponent(out SoundCannon sndcannon)) {
            __instance.GetOrAddComponent<TrackerSoundCannon>();
        } else if (__instance.TryGetComponent(out TurretScript turret)) {
            __instance.GetOrAddComponent<TrackerTurret>();
        } else if (__instance.TryGetComponent(out CorpseScript corpse)) {
            __instance.GetOrAddComponent<CorpseScriptMultiplayerRewrite>();
        } else if (__instance.TryGetComponent(out GunmineScript _gunminescripppptptttt)) {
            var owro = __instance.GetOrAddComponent<OnWillRenderObject_ForceForMPComponent>();
            owro.target = _gunminescripppptptttt;
        } else if (__instance.TryGetComponent(out StalactiteDropper _gffdgfdfdgStalactiteDropper)) {
            var owro = __instance.GetOrAddComponent<OnWillRenderObject_ForceForMPComponent>();
            owro.target = _gffdgfdfdgStalactiteDropper;
#if FULLGAME
        } else if (__instance.TryGetComponent(out LaserDroneScript _cryodrone)) {
            var owro = __instance.GetOrAddComponent<OnWillRenderObject_ForceForMPComponent>();
            owro.target = _cryodrone;
        } else if (__instance.TryGetComponent(out BloodSuckerScript _bloodsucker)) {
            // suck drain lives in OnWillRenderObject - without ForceForMP, dens only work in the host camera frustum
            var owro = __instance.GetOrAddComponent<OnWillRenderObject_ForceForMPComponent>();
            owro.target = _bloodsucker;
        } else if (__instance.TryGetComponent(out FanTrap _fan)) {
            // hit ray lives in OnWillRenderObject. host still has to swing it when they are not looking
            var owro = __instance.GetOrAddComponent<OnWillRenderObject_ForceForMPComponent>();
            owro.target = _fan;
        } else if (__instance.id == "macrofleshrebuilder" && __instance.GetComponent<SurgicalDeviceBehavior>() == null) {
            // runtime component from EndLabScript.Start; a synced copy of the building does not have it, so OnUse never fired
            __instance.gameObject.AddComponent<SurgicalDeviceBehavior>();
#endif
        } else if (__instance.TryGetComponent(out SpiderHandler SPIDAR)) {
            var spoodertracker = SPIDAR.GetOrAddComponent<TrackerSpiderHandler>();
        } else if (__instance.id == "background") {
            log.error($"DEV: Error, unknown background: {__instance} - id:({__instance.id}) at {(Vector2)__instance.transform.position} ");
        } else if (__instance.id == "shuttledoor" && __instance.transform.parent?.TryGetComponent(out ShuttleStartOpen ssoooooooooooooooooooo) == true) {
            __instance.GetOrAddComponent<KrokoshaScavMultiGameObjectNetworkTracker_FORCEIGNORE>();
            return;
        }

        if (WorldGeneration.world && !WorldGeneration.world.generatingWorld && __instance.gameObject.activeInHierarchy && NetObjectRegistry.ObjectShouldBeSynced(__instance.gameObject)) {
            // same 3x3 the far pass uses. the 64-unit gate registered a floor the next slow pass then deleted.
            if (SharedMain.WorldInSimRange(__instance.transform.position))
                NetObjectRegistry.NewGO(__instance.gameObject);
        }

#if FULLGAME
        // worldgen copies are collected once when the layer finishes. this is a host spawn after that.
        LayerBuildingStream.NoteSpawned(__instance);
#endif
    }

    static bool AttachHeaterRewrites(BuildingEntity building) {
        if (building == null) {
            return false;
        }
        Heater[] heaters = building.GetComponentsInChildren<Heater>(true);
        bool any = false;
        for (int i = 0; i < heaters.Length; i++) {
            Heater heater = heaters[i];
            if (heater == null) {
                continue;
            }
            any = true;
            heater.GetOrAddComponent<HeaterMultiplayerRewrite>();
        }
        return any;
    }

    static IEnumerator AttachHeaterRewriteNextFrame(BuildingEntity building) {
        yield return null;
        AttachHeaterRewrites(building);
    }
}


static class ClientSpiderBite {
    const float Gap = 0.1f;
    const float Reach = 1.5f;
    static readonly Collider2D[] Hits = new Collider2D[8];
    static readonly Dictionary<int, float> Sent = new Dictionary<int, float>();
    static float _next;

    internal static void Tick() {
        if (!Net.IsRunning || Net.IsServer) {
            return;
        }
        float now = Time.unscaledTime;
        if (now < _next) {
            return;
        }
        _next = now + Gap;
        Body body = PlayerCamera.main != null ? PlayerCamera.main.body : null;
        if (body == null || !body.alive || !body.conscious) {
            return;
        }
        int n = Physics2D.OverlapCircleNonAlloc(body.transform.position, Reach, Hits);
        for (int i = 0; i < n; i++) {
            Collider2D hit = Hits[i];
            Hits[i] = null;
            if (hit == null) {
                continue;
            }
            SpiderHandler spider = hit.GetComponentInParent<SpiderHandler>();
            if (spider == null || spider is SpiderHandlerTBE || spider.GetComponent<ElderThornbackBehaviour>() != null) {
                continue;
            }
            // stock only bites once biteCooldown has run out. this probe used to send every half second
            // while the client spider Update was skipped, so the cooldown never moved.
            if (spider.biteCooldown > 0f || spider.stunTime > 0f) {
                continue;
            }
            int id = spider.GetInstanceID();
            if (Sent.TryGetValue(id, out float at) && now < at) {
                continue;
            }
            if (!spider.TryGetComponent(out SyncInfoGameObjectTracker tracker) || tracker.syncId == 0) {
                continue;
            }
            Limb limb = Closest(body, spider.transform.position);
            if (limb == null) {
                continue;
            }
            float cool = spider.biteCoolToSet;
            if (cool <= 0f)
                cool = 5f;
            spider.biteCooldown = cool;
            Sent[id] = now + cool;
            Multiplayer.Client_SendSimpleMessageToServer((byte)NetmsgId.SERVER_SpiderJustBitMeFuck, tracker.syncId, Util.GetLimbIndex(limb), false);
        }
    }

    static Limb Closest(Body body, Vector3 at) {
        Limb[] limbs = body.limbs;
        if (limbs == null) {
            return null;
        }
        Limb best = null;
        float bestSqr = Reach * Reach;
        for (int i = 0; i < limbs.Length; i++) {
            Limb limb = limbs[i];
            if (limb == null) {
                continue;
            }
            float sqr = ((Vector2)limb.transform.position - (Vector2)at).sqrMagnitude;
            if (sqr < bestSqr) {
                bestSqr = sqr;
                best = limb;
            }
        }
        return best;
    }
}

// join clear / stream destroy climbables that never Start()'d — stock OnDestroy NREs on null allClimbables.
[HarmonyPatch(typeof(Climbable), nameof(Climbable.OnDestroy))]
static class Climbable_OnDestroy_NullSafe {
    static bool Prefix(Climbable __instance) {
        if (Climbable.allClimbables == null)
            return false;
        Climbable.allClimbables.Remove(__instance);
        return false;
    }
}

// inactive climbables stay in allClimbables; skip them so parked sprites are not silent grab targets.
[HarmonyPatch(typeof(Climbable), nameof(Climbable.GetClosestClimbable))]
static class Climbable_GetClosest_ActiveOnly {
    static void Postfix(Vector2 playerPos, ref Climbable __result) {
        if (__result == null || __result.gameObject.activeInHierarchy)
            return;
        Climbable best = null;
        float bestSqr = float.MaxValue;
        List<Climbable> all = Climbable.allClimbables;
        if (all == null) {
            __result = null;
            return;
        }
        for (int i = 0; i < all.Count; i++) {
            Climbable c = all[i];
            if (c == null || !c.gameObject.activeInHierarchy)
                continue;
            float sqr = (playerPos - (Vector2)c.bounds.ClosestPoint(playerPos)).sqrMagnitude;
            if (sqr < bestSqr) {
                bestSqr = sqr;
                best = c;
            }
        }
        __result = best;
    }
}

// host picks the elder's player. each time it commits a new move, a circle the size of
// that move is checked for a closer player. last person it bit is harder to peel back onto.
static class ElderAim {
    static readonly Collider2D[] Hits = new Collider2D[48];
    static readonly Dictionary<int, knetid> LastBite = new Dictionary<int, knetid>();
    static int Mask = int.MinValue;

    public static void NoteBite(SpiderHandler spider, Limb limb) {
        if (spider == null || limb == null || limb.body == null)
            return;
        if (spider.GetComponent<ElderThornbackBehaviour>() == null)
            return;
        if (!limb.TryGetNetBody(out NetBody nb) || !nb.IsPlayer)
            return;
        LastBite[spider.GetInstanceID()] = nb.netId;
    }

    public static void Forget(SpiderHandler spider) {
        if (spider != null)
            LastBite.Remove(spider.GetInstanceID());
    }

    public static void AfterDecision(SpiderHandler spider, float moveBefore) {
        if (spider == null || spider.GetComponent<ElderThornbackBehaviour>() == null)
            return;
        if (Net.IsRunning && !Net.IsServer)
            return;
        // stock refills moveTime only on the step it chooses a new point.
        if (moveBefore > Time.deltaTime || spider.moveTime <= moveBefore)
            return;
        Vector2 origin = spider.transform.position;
        float radius = Vector2.Distance(origin, spider.target);
        if (radius < 0.25f)
            return;
        if (Mask == int.MinValue)
            Mask = LayerMask.GetMask("Body", "Limb");
        int n = Physics2D.OverlapCircleNonAlloc(origin, radius, Hits, Mask);
        NetBody best = null;
        float bestSqr = radius * radius;
        for (int i = 0; i < n; i++) {
            Collider2D hit = Hits[i];
            Hits[i] = null;
            if (hit == null)
                continue;
            Limb limb = hit.GetComponent<Limb>();
            Body body = limb != null ? limb.body : hit.GetComponent<Body>();
            if (body == null || !body.alive)
                continue;
            if (!body.TryGetNetBody(out NetBody nb) || !nb.IsPlayer)
                continue;
            float sqr = ((Vector2)body.transform.position - origin).sqrMagnitude;
            if (sqr < bestSqr) {
                bestSqr = sqr;
                best = nb;
            }
        }
        if (best == null)
            return;
        bool recent = LastBite.TryGetValue(spider.GetInstanceID(), out knetid bitten) && bitten.Equals(best.netId);
        float chance = recent ? 0.25f : 0.75f;
        if (UnityEngine.Random.value < chance)
            spider.target = best.body.transform.position;
    }
}

[HarmonyPatch(typeof(SpiderHandler), nameof(SpiderHandler.Update))]
static class SpiderHandler_Update_ClientOff {
    static readonly Dictionary<int, float> _threatAt = new Dictionary<int, float>();

    static float _moveBefore;

    static bool Prefix(SpiderHandler __instance) {
        _moveBefore = __instance != null ? __instance.moveTime : 0f;
        if (!Net.IsRunning || Net.IsServer) {
            return true;
        }
        // young thornbacks still pick a target on each machine. the elder's target is the host's.
        if (__instance is SpiderHandlerTBE) {
            return true;
        }
        if (__instance.GetComponent<ElderThornbackBehaviour>() != null) {
            __instance.biteCooldown -= Time.deltaTime;
            __instance.stunTime = Mathf.Max(__instance.stunTime - Time.deltaTime, 0f);
            StepLegs(__instance);
            if (__instance.TryGetComponent(out SyncInfoGameObjectTracker tracker) && tracker.syncInfo != null)
                __instance.target = tracker.syncInfo.spider_target.Value;
            return false;
        }
        // the rest of Update is the legs and the aggro. the cooldown still has to run
        // or OnCollisionStay and the overlap bite both fire on every touch.
        // the leg step has to run too. the body pose still arrives, and without this
        // the feet stay where they were and drag behind the body.
        __instance.biteCooldown -= Time.deltaTime;
        __instance.stunTime = Mathf.Max(__instance.stunTime - Time.deltaTime, 0f);
        StepLegs(__instance);
        // host AI plays attackSounds locally. clients never heard small thornbacks.
        TryClientThreatSound(__instance);
        return false;
    }

    static void TryClientThreatSound(SpiderHandler spider) {
        if (spider == null || spider.attackSounds == null || spider.attackSounds.Count == 0)
            return;
        Body local = Util.GetLocalBodyNullable();

        if (local == null || !local.alive)
            return;
        if (!spider.TryGetComponent(out SyncInfoGameObjectTracker aim) || aim.syncInfo == null
            || !KM.DistanceCheck(local.GetPosition(), aim.syncInfo.spider_target.Value, 64))
            return;
        float see = spider.seeDistance > 0.1f ? spider.seeDistance : 8f;
        if (!KM.DistanceCheck(local, spider, see))
            return;

        int id = spider.GetInstanceID();
        float now = Time.unscaledTime;
        if (_threatAt.TryGetValue(id, out float next) && now < next)
            return;
        _threatAt[id] = now + UnityEngine.Random.Range(1.2f, 2.4f);
        Sound.Play(spider.attackSounds.PickRandom(), spider.transform.position);
    }

    static void Postfix(SpiderHandler __instance) {
        ElderAim.AfterDecision(__instance, _moveBefore);
    }

    static void StepLegs(SpiderHandler spider) {
        var legs = spider.legs;
        var targets = spider.targets;
        if (legs == null || targets == null || legs.Length == 0)
            return;
        BuildingEntity build = spider.GetComponent<BuildingEntity>();
        if ((build == null || !build.ignoreBodyOptimize) && !SharedMain.WorldInSimRange(spider.transform.position))
            return;
        spider.timeOffset -= Time.deltaTime;
        int count = legs.Length < targets.Length ? legs.Length : targets.Length;
        for (int i = 0; i < count; i++) {
            IKHandle leg = legs[i];
            if (leg == null)
                continue;
            float dist = Vector2.Distance(leg.transform.position, targets[i]);
            float reach = leg.maxLength;
            if ((spider.timeOffset <= 0f && dist > reach) || dist > reach * 1.4f) {
                targets[i] = ((Vector2)leg.transform.position - targets[i]).normalized * reach + (Vector2)leg.transform.position;
                spider.timeOffset = 0.17f;
            }
            leg.rootPos = leg.transform.position;
            leg.targetPos = Vector2.Lerp(leg.targetPos, targets[i], Time.deltaTime * spider.legSpeed);
        }
    }
}

[HarmonyPatch(typeof(SpiderHandler), nameof(SpiderHandler.PlayThreatMusic))]
static class SpiderHandler_PlayThreatMusic_MultiplayerPatch {
    static bool Prefix(SpiderHandler __instance) { // make it play the music if its actually within radius of local player.  cuz it gets triggered for any body 
        return KM.DistanceCheck(Camera.main.transform.position, __instance.transform.position, __instance.seeDistance);
    }
}




// fuck it, make the spider damage client-authoritative
[HarmonyPatch(typeof(SpiderHandler), nameof(SpiderHandler.CheckForLimbDamage))]
public static class SpiderHandler_CheckForLimbDamage_MultiplayerPatch {
    static bool Prefix(SpiderHandler __instance, ref Collision2D collision) {
        _stockRan = false;
        if (NetObjectRegistry.TryGetSyncInfo(__instance.gameObject, out var si)) {

            Limb limb = Body.LimbFromObject(collision.gameObject, __instance.transform.position);
            if (limb != null && limb.TryGetNetBody(out var pb)) {
                if (!pb.IsBodyLocal()) { // wait for the players confirmation that they have been actually bit
                    if (pb.body.conscious) {// if theyre unconscious, server will handle the damage
                        return false;
                    }
                } else if (Net.IsClient && pb.body.conscious && __instance.TryGetComponent<SyncInfoGameObjectTracker>(out var tracker)) {
                    // report the touch. the bite, and its sound, wait until the host agrees.
                    if (__instance.biteCooldown <= 0f && __instance.stunTime <= 0f
                        && Vector2.Dot(((Vector2)collision.transform.position - collision.GetContact(0).point).normalized, __instance.transform.up) > __instance.minVectorDotToBite) {
                        if (log.verbose) Plugin.log.LogInfo($"DEV: SpiderJustBitMe {si} ");
                        Multiplayer.Client_SendSimpleMessageToServer((byte)NetmsgId.SERVER_SpiderJustBitMeFuck, tracker.syncId, Util.GetLimbIndex(limb), false);
                        float cool = __instance.biteCoolToSet;
                        if (cool <= 0f)
                            cool = 5f;
                        __instance.biteCooldown = cool;
                    }
                    return false;
                }

                pb.RollDamageRandom();

                pb.OnDamageEvent(new BodyDamageEvent(__instance.bld, pb, __instance.biteMuscleDamage));
            }
        }

        _stockRan = true;
        return true;
    }

    static bool _stockRan;

    static void Postfix(SpiderHandler __instance, Collision2D collision) {
        if (!_stockRan || __instance == null || collision == null)
            return;
        Limb limb = Body.LimbFromObject(collision.gameObject, __instance.transform.position);
        if (!limb || !(Vector2.Dot(((Vector2)collision.transform.position - collision.GetContact(0).point).normalized, __instance.transform.up) > __instance.minVectorDotToBite))
            return;
        ElderAim.NoteBite(__instance, limb);
    }

    //OG: SpiderHandler.CheckForLimbDamage V5t4
    public static void Spider_BiteDamage(SpiderHandler spider, Limb limb) {
        var spoodertracker = spider.GetOrAddComponent<TrackerSpiderHandler>();

        // the overlap probe and the collision each send a message. the second one in the same
        // touch used to apply another full venom dose because this never read the cooldown.
        if (spider.biteCooldown > 0f)
            return;

        NetBody nb = null;
        if (limb.TryGetNetBody(out nb)) {
            nb.RollDamageRandom();
            nb.OnDamageEvent(new BodyDamageEvent(spider.bld, nb, spider.biteMuscleDamage));
        }

        float cool = spider.biteCoolToSet;
        if (spider is SpiderHandlerTBE || cool <= 0f)
            cool = 5f; // elders ship with biteCoolToSet at 0
        spider.biteCooldown = cool;

        limb.body.happiness -= spider.happinessLoss;
        ElderAim.NoteBite(spider, limb);
        spider.target = (spider.transform.position - limb.transform.position).normalized * 15f + spider.transform.position;
        spider.moveTime = spider.retreatMoveTime;
        spider.DamageLimb(limb);
        if (spider.hitConnected) {
            Limb[] connectedLimbs = limb.connectedLimbs;
            foreach (Limb limb2 in connectedLimbs) {
                spider.DamageLimb(limb2);
            }
        }

        if (Net.IsServer && nb != null && spoodertracker.tracker) {
            Vector2 at = spider.transform.position;
            Sound.Play(spider.biteSound, at);
            var writer = Net.CreateWriter(NetmsgId.CLIENT_SpiderAttackEffect);
            writer.Put(nb.netId);
            writer.Put(spoodertracker.tracker.syncId);
            writer.Put(at);
            writer.Put(spider.transform.eulerAngles.z);
            Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: ServerMain.AllClientIdsExceptHost);
        }

    }


    [ServerReceiver((byte)NetmsgId.SERVER_SpiderJustBitMeFuck)]
    static void Server_SpiderJustBitMeFuck(knetid clientId, LiteNetLib.Utils.NetDataReader reader) {
#if DEBUG
        log.l($"SpiderJustBitMeFuck actually works lol {DebugHelp.GetPlayerFullDebugString(clientId)} ");
#endif

        reader.Get(out knetid spider_syncid);
        reader.Get(out byte limbid);

        if (ScavPlayer.TryGetPlayerAndBodyFromClientId(clientId, out var plr, out var body) &&
            body.conscious && // assuming that theyre fighting the creature, else server will do the damage on their own
            limbid < body.limbs.Count() &&
            NetObjectRegistry.TryGetSyncInfo(spider_syncid, out var si) && si.IsSpider()
            && ((Vector2)body.limbs[limbid].transform.position - (Vector2)si.spider.transform.position).sqrMagnitude < 6f * 6f
        ) {

            if (DebugHelp._DEV_VISUALISE_NET_EVENTS) DebugHelp.OnNetEvent(plr.body.transform.position, $"S: SpiderJustBitMeFuck");

            Spider_BiteDamage(si.spider, body.limbs[limbid]);


        }
    }


    // elder bite ignores the limb that was hit and rolls a random one.
    // the bitten client was rolling too, so a leg could come off and drop the pouch,
    // then the host snapshot put that leg back and tore the arm off instead.
    [HarmonyPatch(typeof(SpiderHandlerTBE), nameof(SpiderHandlerTBE.DamageLimb))]
    static class SpiderHandlerTBE_DamageLimb_MultiplayerPatch {
        static bool Prefix() {
            return Net.IsServer;
        }
    }

    [ClientReceiver((byte)NetmsgId.CLIENT_SpiderAttackEffect, false)]
    static void Client_SpiderAttackEffect(knetid _, LiteNetLib.Utils.NetDataReader reader) {
#if DEBUG
        log.l($"SpiderAttackEffect actually works lol  ");
#endif

        reader.Get(out knetid target_clientid);
        reader.Get(out knetid spider_syncid);
        reader.Get(out Vector2 pos);
        reader.Get(out float angle);

        if (ScavPlayer.TryGetPlayerAndBodyFromClientId(target_clientid, out var plr, out var body) &&
            NetObjectRegistry.TryGetSyncInfo(spider_syncid, out var si) && si.IsSpider()
        ) {
            var spider = si.spider;

            if (DebugHelp._DEV_VISUALISE_NET_EVENTS) DebugHelp.OnNetEvent(plr.body.transform.position, $"C: SpiderAttackEffect");

            // the spot the host confirmed, not wherever the salad has walked since.
            Sound.Play(spider.biteSound, pos);
            body.eyeScareTime = 5f;
            spider.PlayThreatMusic();
            if (spider.clawAnim) {
                GameObject obj = UnityEngine.Object.Instantiate(Resources.Load<GameObject>("ClawAnim"));
                obj.transform.eulerAngles = new Vector3(0f, 0f, angle); // i changed this cuz fuck it
                obj.transform.position = spider.transform.position;
                obj.transform.SetParent(spider.transform);
                UnityEngine.Object.Destroy(obj, 5f);
            }

        }
    }

}


public class TrackerSpiderHandler : BaseComponentTracker<SpiderHandler> {

    protected override void TrackerAwake() { // called in Awake()
    }

    void LateUpdate() {
        if (SharedMain.WorldInSimRange(transform.position)) {
            if (!TryGetComponent(out SyncInfoGameObjectTracker tracker) && gameObject != null) {
                NetObjectRegistry.NewGO(gameObject);
            }
        }
    }

    // animalDeath gets triggered only by SendMessage from the BuildingEntity
    public void AnimalDeath() {
        //OG: SpiderHandler.AnimalDeath V5t4

        // make the exp thing apply to all players
        foreach (var item in NetBody.GetBodiesInRadius(og.transform.position, 32f)) {
            if (!Util.IsBodyLocal(item.body)) {// playerCamera.main.body already gets the exp
                SkillSync.HostGrant(item.body, 1, og.maxHealth / 100f);
            }
        }
    }
}







internal class ScavMPBuildingSynchronizer : CasualtiesTogetherSingleton {

    void Update() {
        if (Net.IsServer)
            ClimbableStream.Tick();
            LadderStream.Tick();
    }

    public static bool BuildingHasActivePhysics(BuildingEntity building) {
        // btw dont check if its sleeping , i dont need it to affect this
        if (building.TryGetComponent(out Rigidbody2D rb) && rb.bodyType == RigidbodyType2D.Dynamic) {
            return true;
        }
        if (building.TryGetComponent(out GrabberPlant gp)) {
            return true;
        }

        return false;
    }
    public static bool BuildingHasActivePhysics(SyncInfo si) {
        return BuildingHasActivePhysics(si.building);
    }


    public static Dictionary<string, GameObject> known_entities_with_nonunique_id = new();
    public static Dictionary<string, string> TEMP_known_entities_with_nonunique_id_to_og = new();


    internal static int cur_buildings_check_index = 0;
    internal static List<BuildingEntity> cur_buildings_check = new List<BuildingEntity>();


    public static void RegisterNonUniqueIdBg(Transform ch, bool report_fail) {
        if (ch.TryGetComponent(out BuildingEntity build)) {
            if ((bool)ch.TryGetComponent(out Tilemap tilemmeep)) { // this is most likely a background yay!
                // fullgame structure floors often ship with empty id (demo used "background")
                bool needsRename = string.IsNullOrEmpty(build.id) || build.id == "background";
                if (needsRename) {
                    if (ch.parent == null) {
                        log.error($"RegisterNonUniqueIdBg: tilemap building has no parent (id='{build.id}' name={ch.name})");
                        return;
                    }

                    var og_res_name = ch.parent.name;
                    var newName = BuildingEntity_Start_MultiplayerPatch.identified_bg_prefix + og_res_name;
                    if (log.verbose)
#if !RELEASE
                        log.l($"Found BG: id:{build.id},\tparent:{ch.parent},\tRENAMED: {newName}\t{new StackTrace()}");
#else
                        log.l($"Found BG: id:{build.id},\tparent:{ch.parent},\tRENAMED: {newName}");
#endif


                    build.id = newName;

                    ScavMPBuildingSynchronizer.known_entities_with_nonunique_id[build.id] = build.gameObject;
                    ScavMPBuildingSynchronizer.TEMP_known_entities_with_nonunique_id_to_og[build.id] = og_res_name;

                    var shittracker = build.GetOrAddComponent<TrackerBuildingEntityBackgroundified>();
                    shittracker.is_a_background_tilemap = true;

                    build.name = build.id;

                    return;
                } else if (!build.id.StartsWith(BuildingEntity_Start_MultiplayerPatch.identified_bg_prefix)) { // if doesnt start witrh prefix
                    log.error($"wtf is this building tilemap id? (its the part where i check backgrounds type shit): id='{build.id}' name={ch.name} parent={ch.parent?.name}");
                    return;
                }
            }
        }
        if (report_fail) {
            log.warn($"RegisterNonUniqueIdBg -> \"{ch?.name}\" wtf is this");
        }
    }


}

// keeps a building in the snapshot after everyone walks away. joiners still receive it.
internal sealed class KeepForJoiners : MonoBehaviour {
}

// layer turrets, dens, and the cargo heart. the far pass leaves these registered.
internal sealed class LayerPlaced : MonoBehaviour {
}

#if FULLGAME
// one pass when the layer finishes generating. a later host spawn comes through NoteSpawned.
internal static class LayerBuildingStream {
    internal static void HostRegister() {
        if (!Net.IsServer)
            return;
        WorldGeneration world = WorldGeneration.world;
        if (world == null || !world.worldExists)
            return;

        CeilingTurret[] guns = UnityEngine.Object.FindObjectsOfType<CeilingTurret>(true);
        for (int i = 0; i < guns.Length; i++) {
            if (guns[i] == null)
                continue;
            BuildingEntity gunBuild = guns[i].GetComponent<BuildingEntity>();
            if (gunBuild == null)
                gunBuild = guns[i].GetComponentInParent<BuildingEntity>();
            StampTurret(guns[i], gunBuild);
            Try(gunBuild, false);
        }

        BloodSuckerScript[] dens = UnityEngine.Object.FindObjectsOfType<BloodSuckerScript>(true);
        for (int i = 0; i < dens.Length; i++) {
            BuildingEntity den = BuildingOf(dens[i]);
            if (den != null && string.IsNullOrEmpty(den.id))
                den.id = "bloodsuckerden";
            Try(den, false);
        }

        BlueHeart[] hearts = UnityEngine.Object.FindObjectsOfType<BlueHeart>(true);
        for (int i = 0; i < hearts.Length; i++) {
            // the placed heart, once. the drill pod appears the same way: worldgen, then this register.
            // spawning a replacement after the cutscene destroy is what made the stab repeat.
            WakePlaced(hearts[i]);
            Try(BuildingOf(hearts[i]), true);
        }
    }

    internal static void NoteSpawned(BuildingEntity build) {
        if (!Net.IsServer || build == null)
            return;
        WorldGeneration world = WorldGeneration.world;
        if (world == null || !world.worldExists || world.generatingWorld)
            return;
        CeilingTurret gun = build.GetComponent<CeilingTurret>();
        if (gun == null)
            gun = build.GetComponentInChildren<CeilingTurret>(true);
        if (gun != null) {
            StampTurret(gun, build);
            Try(build, false);
            return;
        }
        if (build.GetComponent<BloodSuckerScript>() != null || build.GetComponentInChildren<BloodSuckerScript>(true) != null) {
            if (string.IsNullOrEmpty(build.id))
                build.id = "bloodsuckerden";
            Try(build, false);
            return;
        }
        if (build.GetComponent<BlueHeart>() != null || build.GetComponentInChildren<BlueHeart>(true) != null) {
            WakePlaced(build.GetComponentInChildren<BlueHeart>(true));
            Try(build, true);
        }
    }

    // the lab gun is a slim mesh nested in the structure. its building id is empty.
    // stamping the normal id makes the client Resources.Load the wide turret.
    static void StampTurret(CeilingTurret gun, BuildingEntity build) {
        if (build == null)
            return;
        // the lab gun's object name is ceilingturretslim until registration renames it.
        // alwaysSee stays on after that rename, and it is what the wide turret does not have.
        string name = gun != null ? gun.gameObject.name : null;
        bool slim = gun != null && gun.alwaysSee;
        if (!slim && name != null && name.StartsWith("ceilingturretslim"))
            slim = true;
        if (slim)
            build.id = "ceilingturretslim";
        else if (string.IsNullOrEmpty(build.id))
            build.id = "ceilingturret";
    }

    static void WakePlaced(BlueHeart heart) {
        if (heart == null)
            return;
        Transform node = heart.transform;
        while (node != null) {
            if (!node.gameObject.activeSelf)
                node.gameObject.SetActive(true);
            node = node.parent;
        }
    }

    static BuildingEntity BuildingOf(Component part) {
        if (part == null)
            return null;
        BuildingEntity build = part.GetComponent<BuildingEntity>();
        if (build == null)
            build = part.GetComponentInParent<BuildingEntity>();
        return build;
    }

    static void Try(BuildingEntity build, bool keepForJoiners) {
        if (build == null || build.gameObject == null)
            return;
        if (string.IsNullOrEmpty(build.id))
            return;
        if (NetObjectRegistry.ObjectShouldNotBeSynced(build.gameObject))
            return;
        build.gameObject.GetOrAddComponent<LayerPlaced>();
        if (keepForJoiners)
            build.gameObject.GetOrAddComponent<KeepForJoiners>();
        if (NetObjectRegistry.IsRegistered(build.gameObject))
            return;
        NetObjectRegistry.NewGO(build.gameObject);
    }
}
#endif