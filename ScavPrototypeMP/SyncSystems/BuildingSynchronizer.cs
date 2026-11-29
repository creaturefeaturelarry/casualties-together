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

                        plr.body.happiness -= 3.5f * plr.body.desensitizedMult;
                        plr.body.sicknessAmount += 6f * plr.body.desensitizedMult;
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
            if (plr.body.corpsesSeen < 9) {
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
                if (witness.body.conscious) {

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
        if (typeof(T) == typeof(TrackerStaticCaveTicks)) {
            for (int i = 0; i < TrackerStaticCaveTicks.Alive.Count; i++) {
                TrackerStaticCaveTicks item = TrackerStaticCaveTicks.Alive[i];
                if (item != null && (Vector2)item.transform.position == pos) {
                    return item as T;
                }
            }
            return null;
        }
        for (int i = 0; i < TrackerClimbableEntity.Alive.Count; i++) {
            TrackerClimbableEntity item = TrackerClimbableEntity.Alive[i];
            if (item is T match && (Vector2)item.transform.position == pos) {
                return match;
            }
        }
        return null;
    }

}




public class TrackerClimbableEntity : BaseSpecialStaticEntityTracker {
    internal static readonly List<TrackerClimbableEntity> Alive = new List<TrackerClimbableEntity>();

    void OnEnable() {
        if (!Alive.Contains(this)) {
            Alive.Add(this);
        }
    }

    void OnDisable() {
        Alive.Remove(this);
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
    // stretchy SpriteRenderer.size ropes (+ ladder) share the same scale/size apply path
    public bool is_mushroomrope_or_sandvine => is_sandvine || is_mushroomrope || is_veinloop || is_ladder;
    public bool is_climbingropeextended => GetComponent<BuildingEntity>().id == climbingropeextended_id;
    public bool is_known_climbable => is_ladder || is_sandvine || is_mushroomrope || is_veinloop || is_climbingropeextended || is_spicevine;


    Vector2 spritescale {
        get {
            if (is_mushroomrope_or_sandvine || is_spicevine) {
                return transform.localScale;
            }
            if (is_climbingropeextended) {
                return transform.GetChild(0).localScale;
            }
            return Vector2.one;
        }
        set {
            if (is_mushroomrope_or_sandvine || is_spicevine) {
                transform.localScale = value;
            }
            if (is_climbingropeextended) {
                transform.GetChild(0).localScale = value;
            }
        }
    }
    float spritey {
        get {
            if (is_mushroomrope_or_sandvine) {
                return GetComponent<SpriteRenderer>().size.y;
            }
            if (is_climbingropeextended || is_spicevine) {
                return 100;
            }
            return 100;
        }

        set {
            if (is_mushroomrope_or_sandvine) {
                GetComponent<SpriteRenderer>().size = new Vector2(2.5f, value);
            }
            if (is_climbingropeextended || is_spicevine) {
                // spicevine is a fixed plant mesh - flip via localScale only
            }
        }
    }

    bool isPointless = false;
    public bool announce_reliable = true;
    readonly HashSet<ScavPlayer> _told = new();
    SpriteRenderer[] _sprites;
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

    // one chunk used to be the whole check, so a vine near a far player never left the host.
    // the sim window is four chunks around every loaded player.
    static float SeeDistSqr() {
        int chunk = WorldGeneration.CHUNKSIZE;
        if (chunk < 1)
            chunk = 64;
        float dist = chunk * KrokV5Optimization.FixSimRange.WindowRadius;
        return dist * dist;
    }

    // worldgen positions are not bit-identical. an exact match told the client a real vine was missing.
    internal static TrackerClimbableEntity FindNear(Vector2 pos) {
        TrackerClimbableEntity best = null;
        float bestSqr = 1f;
        for (int i = 0; i < Alive.Count; i++) {
            TrackerClimbableEntity item = Alive[i];
            if (item == null)
                continue;
            float sqr = ((Vector2)item.transform.position - pos).sqrMagnitude;
            if (sqr < bestSqr) {
                bestSqr = sqr;
                best = item;
            }
        }
        return best;
    }

    protected override bool WantsAnotherPass() {
        if (!Net.IsServer)
            return false;
        var climbable = GetComponent<Climbable>();
        if (climbable == null || climbable.points == null || climbable.points.Count < 2)
            return true;
        return HasUntoldClient();
    }

    bool HasUntoldClient() {
        var clients = ServerMain.AllClientIdsExceptHost;
        for (int i = 0; i < clients.Count; i++) {
            if (!ScavPlayer.TryGetPlayerFromClientId(clients[i], out var plr) || plr == null)
                continue;
            if (plr.ServerPlayerState == null || !plr.ServerPlayerState.is_loaded_in)
                continue;
            if (!_told.Contains(plr))
                return true;
        }
        return false;
    }

    public override void Server_Announce() {
        var climbable = GetComponent<Climbable>();
        if (climbable == null || climbable.points == null || climbable.points.Count < 2) {
            if (climbable != null && !isPointless && climbable.points != null && climbable.points.Count == 0) {
                log.error($"Rope is pointless {NetObjectRegistry.DebugStringGameObject(gameObject)}  {(Vector2)climbable.transform.position}");
                isPointless = true;
            }
            was_synced = false;
            return;
        }

        // climbing forces a refresh. standing nearby only tells clients who missed the earlier pass.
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
        if (targets.Count == 0) {
            was_synced = !HasUntoldClient();
            return;
        }

        var writer = Net.CreateWriter(NetmsgId.CLIENT_ThereIsARope____);

        writer.Put((Vector2)climbable.transform.position);
        writer.Put(climbable.GetComponent<BuildingEntity>().id, true);
        writer.Put(climbable.points.ToArray());
        writer.Put((float)climbable.downwardsVelocity);

        writer.Put(spritescale);
        writer.Put(spritey);

        Net.Server_SendToClients(refresh ? DeliveryMethod.Unreliable : DeliveryMethod.ReliableUnordered, writer, clientIds: targets);

        was_synced = !HasUntoldClient();
    }

    // ropes are not normal buildings, so a host explode never reaches the client copy.
    // the client explosion is visual only and leaves the vine standing.
    void OnDestroy() {
        if (!Net.IsServer || !Util.IsWorldGenerated())
            return;
        var world = WorldGeneration.world;
        if (world == null || world.generatingWorld)
            return;
        var build = GetComponent<BuildingEntity>();
        if (build != null && build.GetHealth() > 0.5f)
            return;
        var writer = Net.CreateWriter(NetmsgId.CLIENT_NoTheresNoRopeFuckOff);
        writer.Put((Vector2)transform.position);
        Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: ServerMain.AllClientIdsExceptHost);
    }



    public override bool CheckDist(Vector2 pos) {
        if (Net.IsClient)
            SweepOrphanDecorations(false);

        var climbable = GetComponent<Climbable>();
        if (climbable == null) { // it may be sandvine begining and end decorations, i dont need to sync those
            Object.Destroy(this);
            return false;
        }
        if (NearSprite(pos))
            return true;
        if (climbable.points == null || climbable.points.Count == 0) {
            if (Net.IsClient) { // to force it to request syncinfo
                return true;
            }
            return false;
        }
        int last = climbable.points.Count - 1;
        for (int i = 0; i < last; i++) {
            var closest = KM.v2getClosestPointOnLine(climbable.points[i], climbable.points[i + 1], pos);
            if ((closest - pos).sqrMagnitude < SeeDistSqr())
                return true;
        }
        return false;
    }

    bool NearSprite(Vector2 pos) {
        if (_sprites == null)
            _sprites = GetComponentsInChildren<SpriteRenderer>(true);
        for (int i = 0; i < _sprites.Length; i++) {
            var sprite = _sprites[i];
            if (sprite != null && sprite.bounds.SqrDistance(pos) <= SeeDistSqr())
                return true;
        }
        return ((Vector2)transform.position - pos).sqrMagnitude < SeeDistSqr();
    }



    [ClientReceiver((byte)NetmsgId.CLIENT_NoTheresNoRopeFuckOff)]
    static void Client_NoTheresNoRopeFuckOff(knetid _, LiteNetLib.Utils.NetDataReader reader) {

        // read the data
        reader.Get(out Vector2 pos);

#if !RELEASE
        log.warn($"Client_NoTheresNoRopeFuckOff {pos}");
#endif

        var sv = FindNear(pos);
        if (sv != null) {
            GameObject.Destroy(sv.gameObject);
        }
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

        var rope = FindNear(rope_pos);
        if (rope == null) {
            rope = UnityEngine.Object.Instantiate(Resources.Load(rope_resourceid), rope_pos, Quaternion.identity).GetOrAddComponent<TrackerClimbableEntity>();
        }// repeat 100 0 explode_player
        rope.transform.position = rope_pos;
        rope.was_synced = true;


        //OG: WorldGeneration.GenerateWorld  V5t4 , theres only two places where Ropes get created and they are the same
        var climbable = rope.GetComponent<Climbable>();


        reader.Get(out Vector2[] newpoints);
        reader.Get(out float downwardsVelocity);

        reader.Get(out Vector2 scale);
        reader.Get(out float spritey);

        climbable.points = new List<Vector2>(newpoints);


        climbable.downwardsVelocity = downwardsVelocity;

        rope.spritescale = scale;
        rope.spritey = spritey;

        var spr = rope.GetComponent<SpriteRenderer>();
        if (rope.is_sandvine || rope.is_veinloop) {
            //OG: WorldGeneration.WorldPlaceEntities V5t5 / fullgame veinloop
            spr.color = Color.Lerp(Color.gray, Color.white, UnityEngine.Random.value);
            if (rope.is_sandvine) {
                spr.flipX = UnityEngine.Random.value > 0.5f;
            }
        } else if (rope.is_ladder) {
            spr.size = new Vector2(1.5f, spr.size.y);
        }

        climbable.CalculateTotalLength();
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
        if (thing == null) {
            var writer = Net.CreateWriter(NetmsgId.CLIENT_NoTheresNoRopeFuckOff);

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

    static bool Prefix(BuildingEntity __instance, ref Vector3 __state) {
        __state = default;
        if (__instance == null)
            return true;
        Rigidbody2D rb = null;
        if (!__instance.ignoreBodyOptimize) {
            rb = BuildingRb(__instance);
            if (rb != null && StaticCached(rb))
                return false;
        }
        // the server sends the destruction and loot; clients must not roll their own drops.
        // the skip used to drop the break particle, the dust, and AnimalDeath with them.
        if (Net.IsRunning && Net.IsClient && __instance.GetHealth() < 0.5f) {
            PlayDeathOnce(__instance);
            return false;
        }
        // a loose fan used to stay on the stock path, which forces Static whenever
        // the host chunk renderer is off and wipes the fall on the next step.
        if (Net.IsRunning && LooseFan(__instance, rb))
            __instance.ignoreBodyOptimize = false;
        // stock sets Static when the host chunk renderer is off. putting Dynamic
        // back in the same update zeros velocity, so a fall far from the host
        // never gets past one physics step.
        if (!__instance.ignoreBodyOptimize) {
            if (rb == null)
                rb = BuildingRb(__instance);
            if (rb != null) {
                BuildingOptimization(rb);
                return false;
            }
        }
        return true;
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
    sealed class SimSlot {
        internal int Cx;
        internal int Cy = int.MinValue;
        internal int Gen = int.MinValue;
        internal bool Dynamic;
        internal bool Have;
        internal bool FanKnown;
        internal bool IsFan;
    }

    static readonly Dictionary<int, SimSlot> _sim = new Dictionary<int, SimSlot>();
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

    static bool StaticCached(Rigidbody2D rb) {
        if (WorldGeneration.world == null || !WorldGeneration.world.worldExists || Time.timeScale > 5f)
            return false;
        if (!_sim.TryGetValue(rb.GetInstanceID(), out SimSlot slot) || !slot.Have || slot.Dynamic || !slot.FanKnown || slot.IsFan)
            return false;
        // a static building does not move. the chunk stored with this window is still its chunk.
        return slot.Gen == _windowGen;
    }

    static bool LooseFan(BuildingEntity building, Rigidbody2D rb) {
        if (rb != null && _sim.TryGetValue(rb.GetInstanceID(), out SimSlot slot) && slot.FanKnown && !slot.IsFan)
            return false;
        return TrapSupport.FanIsLoose(building);
    }

    static void LearnFan(SimSlot slot, Rigidbody2D rb) {
        if (slot.FanKnown)
            return;
        slot.FanKnown = true;
        slot.IsFan = rb.TryGetComponent<FanTrap>(out _);
    }

    static void BuildingOptimization(Rigidbody2D rb) {

        //OG: BuildingEntity.Update V6.0-pre5 , that one liner but extended and just upgraded for multiplayer

        if (!WorldGeneration.world.worldExists || !(Time.timeScale <= 5f)) {
            if (rb.bodyType != RigidbodyType2D.Static)
                rb.bodyType = RigidbodyType2D.Static;
            return;
        }

        int id = rb.GetInstanceID();
        Vector2Int chunk = ChunkStamp.ChunkOf(rb.position);
        if (!_sim.TryGetValue(id, out SimSlot slot)) {
            slot = new SimSlot();
            _sim[id] = slot;
        }
        LearnFan(slot, rb);
        if (slot.Have && slot.Cx == chunk.x && slot.Cy == chunk.y && slot.Gen == _windowGen) {
            if (!slot.Dynamic)
                return;
            if (rb.bodyType != RigidbodyType2D.Dynamic)
                rb.bodyType = RigidbodyType2D.Dynamic;
            if (!rb.simulated)
                rb.simulated = true;
            return;
        }
        bool inSimRange = SharedMain.WorldInSimRange(rb.position);
        slot.Have = true;
        slot.Cx = chunk.x;
        slot.Cy = chunk.y;
        slot.Gen = _windowGen;
        slot.Dynamic = inSimRange;
        RigidbodyType2D want = inSimRange ? RigidbodyType2D.Dynamic : RigidbodyType2D.Static;
        if (rb.bodyType != want)
            rb.bodyType = want;
        // a static frame used to leave simulated off, and the next dynamic frame never got a real fall.
        if (inSimRange && !rb.simulated)
            rb.simulated = true;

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

    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) {
        return FullgameBodyOptimizeSkipPatch.Rewrite(instructions);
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
            Sent[id] = now + 0.5f;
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

[HarmonyPatch(typeof(SpiderHandler), "Update")]
static class SpiderHandler_Update_ClientOff {
    static bool Prefix(SpiderHandler __instance) {
        if (!Net.IsRunning || Net.IsServer) {
            return true;
        }
        if (__instance is SpiderHandlerTBE || __instance.GetComponent<ElderThornbackBehaviour>() != null) {
            return true;
        }
        return false;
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
        if (NetObjectRegistry.TryGetSyncInfo(__instance.gameObject, out var si)) {

            Limb limb = Body.LimbFromObject(collision.gameObject, __instance.transform.position);
            if (limb != null && limb.TryGetNetBody(out var pb)) {
                if (!pb.IsBodyLocal()) { // wait for the players confirmation that they have been actually bit
                    if (pb.body.conscious) {// if theyre unconscious, server will handle the damage
                        return false;
                    }
                } else {
                    if (Net.IsClient && pb.body.conscious && __instance.TryGetComponent<SyncInfoGameObjectTracker>(out var tracker)) { // client must tell the server if theyve been hit
                        //OG: SpiderHandler.CheckForLimbDamage V5t4 
                        if ((Vector2.Dot(((Vector2)collision.transform.position - collision.GetContact(0).point).normalized, __instance.transform.up) > __instance.minVectorDotToBite)) {

                            if (log.verbose) Plugin.log.LogInfo($"DEV: SpiderJustBitMe {si} ");

                            // so its guranteed that the body gets hit, tell the server about it
                            Multiplayer.Client_SendSimpleMessageToServer((byte)NetmsgId.SERVER_SpiderJustBitMeFuck, tracker.syncId, Util.GetLimbIndex(limb), false);

                            pb.SetNetHealthSyncIgnoreTime();

                            // and allow it to go through to bite his ass
                        }
                    }
                }

                pb.RollDamageRandom();

                pb.OnDamageEvent(new BodyDamageEvent(__instance.bld, pb, __instance.biteMuscleDamage));
            }
        }

        return true;
    }

    //OG: SpiderHandler.CheckForLimbDamage V5t4
    public static void Spider_BiteDamage(SpiderHandler spider, Limb limb) {
        var spoodertracker = spider.GetOrAddComponent<TrackerSpiderHandler>();

        if (limb.TryGetNetBody(out var nb)) {
            nb.RollDamageRandom();
            nb.OnDamageEvent(new BodyDamageEvent(spider.bld, nb, spider.biteMuscleDamage));
        }

        if (spider is SpiderHandlerTBE) {
            spider.biteCooldown = 5; // cuz biteCoolToSet is set to 0 on elders brah
        } else {
            spider.biteCooldown = spider.biteCoolToSet;
        }

        limb.body.happiness -= spider.happinessLoss;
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

            var writer = Net.CreateWriter(NetmsgId.CLIENT_SpiderAttackEffect);
            writer.Put(nb.netId);
            writer.Put(spoodertracker.tracker.syncId);
            writer.Put(spider.transform.position);
            writer.Put(spider.transform.eulerAngles.z);
            Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: ServerMain.GetListOfClientIdsExceptThis(nb.netId));
            // WRITER END;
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

            //OG: SpiderHandler.CheckForLimbDamage V5t4
            Sound.Play(spider.biteSound, spider.transform.position);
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
        for (int i = 0; i < hearts.Length; i++)
            Try(BuildingOf(hearts[i]), true);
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
        if (build.GetComponent<BlueHeart>() != null || build.GetComponentInChildren<BlueHeart>(true) != null)
            Try(build, true);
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