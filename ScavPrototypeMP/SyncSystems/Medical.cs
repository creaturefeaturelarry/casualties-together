using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteNetLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using TMPro;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.PlayerLoop;
using UnityEngine.UI;
using static Mono.Security.X509.X520;
using static WoundView;

namespace Together;




// the bandage graphic is a local child of the limb. health packets only carry the slowdown.
static class BandageWrap {
    const string Mark = "BandageWrap";

    internal static void Sync(Limb limb) {
        if (limb == null)
            return;
        // stock leaves the wrap up for its own timer. a health packet from before the
        // bandage often arrives after it, with a slowdown of 0, and used to delete the sprite.
        if (limb.bandageSlowAmount <= 0.5f)
            return;
        Ensure(limb, null);
    }

    internal static void Show(Limb limb, string itemId) {
        if (limb == null)
            return;
        Ensure(limb, string.IsNullOrEmpty(itemId) ? "bandage" : itemId);
    }

    static void Ensure(Limb limb, string itemId) {
        Transform existing = Find(limb);
        if (existing == null) {
            (string path, Color tint, bool scaleLimb) wrap = Look(itemId);
            Sprite sprite = Resources.Load<Sprite>(wrap.path);
            if (sprite == null)
                return;
            limb.CreateTemporarySprite(sprite, 0f, wrap.tint, scaleLimb: wrap.scaleLimb);
            existing = Find(limb);
            if (existing != null)
                existing.name = Mark;
            return;
        }
        existing.name = Mark;
        if (string.IsNullOrEmpty(itemId))
            return;
        SpriteRenderer renderer = existing.GetComponent<SpriteRenderer>();
        if (renderer == null)
            return;
        (string path, Color tint, bool scaleLimb) known = Look(itemId);
        Sprite replacement = Resources.Load<Sprite>(known.path);
        if (replacement != null)
            renderer.sprite = replacement;
        renderer.color = known.tint;
    }

    static Transform Find(Limb limb) {
        Transform root = limb.transform;
        for (int i = 0; i < root.childCount; i++) {
            Transform child = root.GetChild(i);
            if (child.name == Mark || IsWrap(child))
                return child;
        }
        return null;
    }

    static bool IsWrap(Transform child) {
        if (child.name != "TempSprite")
            return false;
        SpriteRenderer renderer = child.GetComponent<SpriteRenderer>();
        Sprite sprite = renderer != null ? renderer.sprite : null;
        if (sprite == null)
            return false;
        string name = sprite.name;
        return name == "bandageWrap" || name == "alginateWrap" || name == "musharmwrap" || name == "ashSprite";
    }

    static (string path, Color tint, bool scaleLimb) Look(string itemId) {
        return itemId switch {
            "bruisekit" => ("Special/bandageWrap", Color.green, true),
            "rag" => ("Special/bandageWrap", new Color32(143, 126, 139, 255), true),
            "sterilizedbandage" => ("Special/bandageWrap", new Color32(128, 128, 128, 255), true),
            "plasticbandage" => ("Special/bandageWrap", new Color32(97, 150, 204, 255), true),
            "analgesicgauze" => ("Special/alginateWrap", new Color32(158, 167, 194, 255), true),
            "alginate" => ("Special/alginateWrap", Color.white, true),
            "musharm" => ("Special/musharmwrap", Color.white, true),
            "bulbskin" => ("Special/musharmwrap", Color.yellow, true),
            "adhesivebandage" => ("Special/ashSprite", Color.white, false),
            _ => ("Special/bandageWrap", Color.white, true),
        };
    }
}

public struct CharacterLimbHealthState : INetSerializeByMemcpy {
    Bitset8 pb1;


    public bool dismembered {
        get => pb1[0];
        set => pb1[0] = value;
    }
#if FULLGAME
    public bool has_prosthetic {
        get => pb1[1];
        set => pb1[1] = value;
    }
    public byte prostheticKind;
#else
    // 1
#endif
    public bool infected {
        get => pb1[2];
        set => pb1[2] = value;
    }

    public bool has_splint {
        get => pb1[3];
        set => pb1[3] = value;
    }
    public bool splint_type {
        get => pb1[4];
        set => pb1[4] = value;
    }
    //private byte compressednum10;
    //public float splint_condition { get { return compressednum10 / 255f; } set { compressednum10 = (byte)(Mathf.Clamp(value, 0f, 1f) * 255f); } }

    public bool has_tourniquet {
        get => pb1[5];
        set => pb1[5] = value;
    }


    private byte shrapnel;

    private byte compressednumfurBloodAmount;
    public float furBloodAmount { get { return compressednumfurBloodAmount / 25.5f; } set { compressednumfurBloodAmount = (byte)(Mathf.Clamp(value, 0f, 10f) * 25.5f); } }

    private byte compressednum6;
    // a positive value must not pack to 0: a prosthetic below 0.39 read as 0 on clients, and the stock
    // per-frame check Dismembered it there on every push while the host kept it (prostheticBreak loop).
    public float muscleHealth { get { return compressednum6 / 2.55f; } set { float v = Mathf.Clamp(value, 0f, 100f); byte b = (byte)(v * 2.55f); if (b == 0 && v > 0f) b = 1; compressednum6 = b; } }

    private byte compressednum7;
    public float skinHealth { get { return compressednum7 / 2.55f; } set { compressednum7 = (byte)(Mathf.Clamp(value, 0f, 100f) * 2.55f); } }


    public float boneHealTimer;
    public float dislocationTimer;

    private byte compressednum9;
    public float infectionAmount { get { return compressednum9 / 2.55f; } set { compressednum9 = (byte)(Mathf.Clamp(value, 0f, 100f) * 2.55f); } }

    private byte compressednum4;
    public float bleedAmount { get { return compressednum4 / 2.55f; } set { compressednum4 = (byte)(Mathf.Clamp(value, 0f, 100f) * 2.55f); } }

    private byte compressednum5;
    public float pain { get { return compressednum5 / 2.55f; } set { compressednum5 = (byte)(Mathf.Clamp(value, 0f, 100f) * 2.55f); } }


    public ushort disinfectionTime;

    private byte bandageSlowAmount;


    public CharacterLimbHealthState(Limb limb) {
        dismembered = limb.dismembered;
#if FULLGAME
        has_prosthetic = limb.HasProsthetic();
        prostheticKind = FullgameWorldCompat.EncodeProsthetic(limb);
#endif
        shrapnel = (byte)limb.shrapnel;
        infected = limb.infected;
        muscleHealth = limb.muscleHealth;
        skinHealth = limb.skinHealth;
        furBloodAmount = limb.furBloodAmount;
        if (!limb.broken) {
            boneHealTimer = 0;
        } else {
            boneHealTimer = limb.boneHealTimer;
        }
        if (!limb.dislocated) {
            dislocationTimer = 0;
        } else {
            dislocationTimer = limb.dislocationTimer;
        }
        infectionAmount = limb.infectionAmount;
        bleedAmount = limb.bleedAmount;
        pain = limb.pain;
        disinfectionTime = (ushort)Mathf.Clamp(limb.disinfectionTime, 0, ushort.MaxValue);

        // uhh idk how much that matters 
        if (limb.bandageSlowAmount < 0.5f) {
            bandageSlowAmount = 0;
        } else {
            bandageSlowAmount = (byte)Mathf.Clamp(Mathf.Ceil(limb.bandageSlowAmount), 0, byte.MaxValue);
        }

        has_splint = limb.splinted;
        if (limb.TryGetComponent<SplintLimb>(out var splint)) {
            splint_type = splint.item == "carcasssplint";

            //splint_condition = splint.condition;
        }

        if (limb.TryGetComponent(out TourniquetScript tourniquet)) {
            has_tourniquet = true;
        } else {
            has_tourniquet = false;
        }


    }

    // the slot on this limb, or on a hand still parented under it. no move: the host drop already published the ground byte.
    static void DropHeld(Limb limb) {
        if (limb == null || limb.body == null)
            return;
        InventorySlot slot = limb.GetComponentInChildren<InventorySlot>(true);
        if (slot == null || slot.body == null)
            return;
        MoveCommit.PushApply();
        try {
            slot.body.DropItem(slot.slot);
        } finally {
            MoveCommit.PopApply();
        }
    }

    // boots are children of the foot, or a sprite copy pointing at them. stock drops every limb further from the heart in the same call.
    static void DropWorn(Limb limb) {
        if (limb == null || limb.body == null)
            return;
        List<Limb> parts = TourniquetScript.GetLowerLimbs(limb);
        MoveCommit.PushApply();
        try {
            for (int i = 0; i < parts.Count; i++) {
                Limb part = parts[i];
                if (part == null)
                    continue;
                List<Item> worn = part.GetLimbWearables();
                for (int w = 0; w < worn.Count; w++) {
                    Item item = worn[w];
                    if (item == null)
                        continue;
                    limb.body.DropWearable(item);
                    // stock no-ops when GetWearable misses, and the boot sprites stay on the leg.
                    HeldSeat.Detach(item);
                }
            }
        } finally {
            MoveCommit.PopApply();
        }
    }

    public void Apply(Limb limb) {

        //do sound
        if (dismembered && !limb.dismembered && SharedMain.LocalWorldIsGenerated) {
            limb.body.DoGoreSound();
            if (WoundView.view.body == limb.body) {
                WoundView.view.limbLookingAt = 1;
            }
            // the host already ran Dismember and dropped the held item and the boots.
            // this copy only learns the limb is gone, so the machete and the boot sprites stayed.
            DropHeld(limb);
            DropWorn(limb);
        }
        // a health snapshot is the final limb state. Limb.Dismember is an injury:
        // it damages connected limbs, drops items, and removes tourniquets.
        limb.dismembered = dismembered;
        limb.gameObject.SetActive(!dismembered);


        if (has_splint) {
            var splint = limb.GetComponent<SplintLimb>();

            if (splint == null) {
                splint = limb.AddComponent<SplintLimb>();
                if (splint_type) {
                    //OG: Item.SetupItems   carcasssplint
                    splint.conditionLossMinute = 0.036f;
                    splint.item = "carcasssplint";
                } else {
                    //OG: Item.SetupItems   splint
                    splint.conditionLossMinute = 0.015f;
                    splint.item = "splint";
                }
            }

            //splint.condition = splint_condition;
            splint.condition = 1.0f;

        } else if (limb.TryGetComponent<SplintLimb>(out var splint)) {
            UnityEngine.Object.Destroy(splint);
        }
        limb.splinted = has_splint;

        if (has_tourniquet) {
            var tourniquet = limb.GetOrAddComponent<TourniquetScript>();
        } else if (limb.TryGetComponent<TourniquetScript>(out var tourniquet)) {
            tourniquet.affectedLimbs.ForEach(delegate (Limb x) {
                x.blockedBleeding = false;
            });
            UnityEngine.Object.Destroy(tourniquet);
        }

#if FULLGAME
        FullgameWorldCompat.ApplyProstheticKind(limb, has_prosthetic ? prostheticKind : (byte)0);
#endif

        if (dislocationTimer > 0f) {
            if (!limb.dislocated) {
                limb.Dislocate();
            }
        } else {
            limb.dislocated = false;
        }
        bool bendInProgress = ProsthesisBendInProgress(limb);
        if ((boneHealTimer > 0f)) {
            if (!limb.broken) {
                // a prosthetic snap at the limb is still full-volume on every machine. far listeners just mark it broken.
                if (ProstheticBreakShouldStayQuiet(limb)) {
                    limb.broken = true;
                } else {
                    limb.BreakBone();
                }
            }
        } else if (!bendInProgress) {
            limb.MendBone();
        }



        if (Net.IsClient && MinigameBase.main != null && MinigameBase.main.currentMinigame != null) {
            Minigame mg = MinigameBase.main.currentMinigame;
            if (mg is ShrapnelMinigame && limb.shrapnel != shrapnel)
                MinigameMPManager.NoteSlow("health shrapnel by " + limb.shrapnel + " -> " + shrapnel);
            if (mg is DislocationMinigame && Mathf.Abs(limb.dislocationTimer - dislocationTimer) > 8f)
                MinigameMPManager.NoteSlow("health dislocation by " + Mathf.RoundToInt(limb.dislocationTimer) + " -> " + Mathf.RoundToInt(dislocationTimer));
            if (mg is BandageMinigame && Mathf.Abs(limb.bandageSlowAmount - bandageSlowAmount) > 0.5f)
                MinigameMPManager.NoteSlow("health bandage by " + limb.bandageSlowAmount.ToString("0.0") + " -> " + bandageSlowAmount);
        }

        limb.furBloodAmount = furBloodAmount;
        limb.shrapnel = shrapnel;
        limb.infected = infected;
        limb.muscleHealth = muscleHealth;
        limb.skinHealth = skinHealth;
        if (!bendInProgress) {
            limb.boneHealTimer = boneHealTimer;
        }
        limb.dislocationTimer = dislocationTimer;
        limb.infectionAmount = infectionAmount;
        limb.bleedAmount = bleedAmount;
        limb.pain = pain;
        limb.disinfectionTime = disinfectionTime;
        limb.bandageSlowAmount = bandageSlowAmount;
#if FULLGAME
        // the host decides when a prosthetic breaks (it pushes dismembered then). stock Limb.Update turns
        // missing skin into wear and Dismembers at <= 0, so a client must not keep one the host still has
        // at a value that check destroys, or it breaks, bleeds and drops the hand's item on every push.
        if (Net.IsClient && has_prosthetic && !dismembered && limb.HasProsthetic()) {
            limb.skinHealth = 100f;
            if (limb.muscleHealth <= 0f) {
                limb.muscleHealth = 0.01f;
            }
        }
#endif
        BandageWrap.Sync(limb);
    }

    static bool ProsthesisBendInProgress(Limb limb) {
        if (limb == null || Minigame.game == null || Minigame.game.currentMinigame is not ProsthesisRepairMinigame repair) {
            return false;
        }
        Limb active = Traverse.Create(repair).Field("limb").GetValue<Limb>();
        if (!ReferenceEquals(active, limb)) {
            return false;
        }
        return Traverse.Create(repair).Field("startedBroken").GetValue<bool>();
    }

    static bool ProstheticBreakShouldStayQuiet(Limb limb) {
        if (limb == null || !limb.HasProsthetic() || !Net.IsRunning) {
            return false;
        }
        if (limb.IsBodyLocal()) {
            return false;
        }
        if (PlayerCamera.main == null || PlayerCamera.main.body == null) {
            return true;
        }
        return Vector2.Distance(PlayerCamera.main.body.transform.position, limb.transform.position) > 18f;
    }

    public static int GetByteSize() {
        return System.Runtime.InteropServices.Marshal.SizeOf(typeof(CharacterLimbHealthState));
    }
}

public struct CharacterHealthPainkillerStateSyncPacket : INetSerializeByMemcpy {

    public float opiateAmount;
    public float opiateTolerance;
    public float opiateReception;
    public float antagonistAmount;
    public float actualOpiateReception;


    public CharacterHealthPainkillerStateSyncPacket(Body body) {
        var painkiller = body.GetComponent<Painkillers>();

        opiateAmount = painkiller.opiateAmount;
        opiateTolerance = painkiller.opiateTolerance;
        opiateReception = painkiller.opiateReception;
        antagonistAmount = painkiller.antagonistAmount;
        actualOpiateReception = painkiller.actualOpiateReception;
    }

    public void Apply(Body body) {
        var painkiller = body.GetOrAddComponent<Painkillers>();
        painkiller.opiateAmount = opiateAmount;
        painkiller.opiateTolerance = opiateTolerance;
        painkiller.opiateReception = opiateReception;
        painkiller.antagonistAmount = antagonistAmount;
        painkiller.actualOpiateReception = actualOpiateReception;
    }
}

public struct CharacterSkillsStateSyncPacket : INetSerializeByMemcpy {

    public ushort skill_exp_STR;
    public ushort skill_exp_RES;
    public ushort skill_exp_INT;
    public ushort skill_STR;
    public ushort skill_RES;
    public ushort skill_INT;


    public CharacterSkillsStateSyncPacket(Body body) {
        var s = body.skills;

        // skills
        {
            skill_exp_STR = (ushort)s.expSTR;
            skill_exp_RES = (ushort)s.expRES;
            skill_exp_INT = (ushort)s.expINT;
        }
        //levels
        {
            skill_STR = (ushort)s.STR;
            skill_RES = (ushort)s.RES;
            skill_INT = (ushort)s.INT;
        }

    }
    public void Apply(Body body) {
        var s = body.skills;
        int wasStr = s.STR;
        int wasRes = s.RES;
        int wasInt = s.INT;
        // the first packet for this body is the join snapshot. a later rise is a real level.
        bool first = FirstApply(s);
        // levels first, then the stored exp, then the caps.
        // addExp would add onto the exp already stored here and test the old cap,
        // so a full bar became one more level on the next fall.
        s.STR = skill_STR;
        s.RES = skill_RES;
        s.INT = skill_INT;
        s.expSTR = skill_exp_STR;
        s.expRES = skill_exp_RES;
        s.expINT = skill_exp_INT;
        s.UpdateExpBoundaries();
        if (first || !Util.IsBodyLocal(body))
            return;
        // the host hears this from AddExp. clients only learn the new level from this packet.
        Notice(wasStr, s.STR, "strength");
        Notice(wasRes, s.RES, "resilience");
        Notice(wasInt, s.INT, "intelligence");
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Skills, Skills> _applied = new System.Runtime.CompilerServices.ConditionalWeakTable<Skills, Skills>();

    static bool FirstApply(Skills skills) {
        if (skills == null || _applied.TryGetValue(skills, out _))
            return false;
        _applied.Add(skills, skills);
        return true;
    }

    static void Notice(int from, int to, string stat) {
        if (to <= from || PlayerCamera.main == null)
            return;
        PlayerCamera.main.DoAlert(Locale.GetOther("skillup").Replace("<>", Locale.GetOther(stat).ToLower()).Replace("<1>", from.ToString()).Replace("<2>", to.ToString()));
        Sound.Play("music/levelup", Vector2.zero, twoDimensional: true, pitchShift: false, null, 1f, 1f, noReverb: true, ignoreMixer: true);
    }
}

public struct CharacterHealthStateSyncPacket : INetSerializeByMemcpy {
    ushort Tick;

    Bitset8 pb1;
    Bitset8 pb2;

    void SetDefaults() {
        this.usedNeuralBooster = false;
        this.maxSpeed = 25;
        this.moveForce = 4000;
        this.jumpSpeed = 26;
        this.caffeinated = 0;
        this.bloodVolume = 100;
        this.bloodOxygen = 100;
        this.bloodPressure = 120;
        this.respiratoryRate = 100;
        this.heartRate = 70;
        this.bloodVesselSize = 1;
        this.bloodViscosity = 0;
        this.strokeAmount = 0;
        this.hasPulmonaryEmbolism = false;
        this.fibrillationProgress = 0;
        this.venomCurrent = 0;
        this.venomTotal = 0;
        this.hunger = 109.5938f;
        this.thirst = 92.74957f;
        this.septicShock = 0;
        this.temperature = 37;
        this.sicknessAmount = 0;
        this.consciousness = 100;
        this.stamina = 100;
        this.happiness = 0;
        this.weightOffset = 0;
        this.radiationSickness = 0;
        this.internalBleeding = 0;
        this.hemothorax = 0;
        this.traumaAmount = 0;
        this.badSleepAmount = 0;
        this.hearingLoss = 0;
        this.antidepressantHappiness = 0;
        this.opiateHappiness = 0;
        this.antibioticImmunityTime = 0;
        this.brainGrowSickness = 0;
        this.lastStandTime = -10000;
        this.adrenaline = 0;
        this.stimulantMultiplier = 0;
        this.onHardStimulants = false;
    }

    public bool bothEyesGone {
        get => pb1[0];
        set => pb1[0] = value;
    }
    public bool disfigured {
        get => pb1[1];
        set => pb1[1] = value;
    }
    public bool eyeGone {
        get => pb1[2];
        set => pb1[2] = value;
    }
    public bool triedRollingLastStand {
        get => pb1[3];
        set => pb1[3] = value;
    }
    public bool succesfullyRolledLastStand {
        get => pb1[4];
        set => pb1[4] = value;
    }
    public bool mindwiped {
        get => pb1[5];
        set => pb1[5] = value;
    }
    public bool painkilled {
        get => pb1[6];
        set => pb1[6] = value;
    }
    public bool sleeping {
        get => pb1[7];
        set => pb1[7] = value;
    }
    public bool onHardStimulants {
        get => pb2[1];
        set => pb2[1] = value;
    }


    CharacterSkillsStateSyncPacket skills;

    // health

    private byte compressedclawHealth;
    public float clawHealth { get { return compressedclawHealth / 2.55f; } set { compressedclawHealth = (byte)(Mathf.Clamp(value, 0f, 100f) * 2.55f); } }

    private byte compressednum3;
    public float brainHealth { get { return compressednum3 / 2.55f; } set { compressednum3 = (byte)(Mathf.Clamp(value, 0f, 100f) * 2.55f); } }
    //public bool alive => brainHealth > 0;

    public bool usedNeuralBooster;
    public float maxSpeed;
    public float moveForce;
    public float jumpSpeed;
    public float caffeinated;

    public float bloodVolume;
    public float bloodOxygen;
    public float bloodPressure;
    public float respiratoryRate;

    public float heartRate;
    public float bloodVesselSize;
    public float bloodViscosity;
    public float strokeAmount;
    public bool hasPulmonaryEmbolism;
    public float fibrillationProgress;

    public float venomCurrent;
    public float venomTotal;


    public float hunger;
    public float thirst;
    public float septicShock;
    public float temperature;
    public float sicknessAmount;
    public float consciousness;
    public float stamina;

    private byte compressednum4;
    public float energy { get { return compressednum4 / 2.55f; } set { compressednum4 = (byte)(Mathf.Clamp(value, 0f, 100f) * 2.55f); } }

    public float happiness;
    // the layer mood offset is written on the camera body only. horrified is a short spike the puppet never receives.
    public float layerModifierHappiness;
    public float horrifiedLevel;
    public float weightOffset;// -80 to 100
    public float radiationSickness;
    public float internalBleeding;
    public float hemothorax;
    public float traumaAmount;

    private byte compressednum2;
    public float dirtyness { get { return compressednum2 / 2.55f; } set { compressednum2 = (byte)(Mathf.Clamp(value, 0f, 100f) * 2.55f); } }

    private byte compressednum1;
    public float wetness { get { return compressednum1 / 2.55f; } set { compressednum1 = (byte)(Mathf.Clamp(value, 0f, 100f) * 2.55f); } }

    public float badSleepAmount;
    public float hearingLoss;
    public float antidepressantHappiness;
    public float opiateHappiness;
    public float antibioticImmunityTime;
    public float brainGrowSickness;
    public float lastStandTime;
    public float adrenaline;

    private byte compressednumb;
    public float burpTimer { get { return (compressednumb / 2.55f / 0.9f) - 100f; } set { compressednumb = (byte)(Mathf.Clamp((value + 100f) * 0.9f, 0, 100f) * 2.55f); } }

    public float stimulantMultiplier;

#if FULLGAME
    public bool hasCargo {
        get => pb2[0];
        set => pb2[0] = value;
    }
    public float venomFake;
    public float barotrauma;
#endif

    // 15 limbs i think
    CharacterLimbHealthState limb0;
    CharacterLimbHealthState limb1;
    CharacterLimbHealthState limb2;
    CharacterLimbHealthState limb3;
    CharacterLimbHealthState limb4;
    CharacterLimbHealthState limb5;
    CharacterLimbHealthState limb6;
    CharacterLimbHealthState limb7;
    CharacterLimbHealthState limb8;
    CharacterLimbHealthState limb9;
    CharacterLimbHealthState limb10;
    CharacterLimbHealthState limb11;
    CharacterLimbHealthState limb12;
    CharacterLimbHealthState limb13;
    CharacterLimbHealthState limb14;


    public CharacterHealthStateSyncPacket() { }

    public void Write(Body body) {

        skills = new CharacterSkillsStateSyncPacket(body);

        // main body parameters
        {
            burpTimer = body.burpTimer;

            bothEyesGone = body.bothEyesGone;
            disfigured = body.disfigured;
            eyeGone = body.eyeGone;

            triedRollingLastStand = body.triedRollingLastStand;
            succesfullyRolledLastStand = body.succesfullyRolledLastStand;

            clawHealth = body.clawHealth;

            brainHealth = body.brainHealth;

            usedNeuralBooster = body.usedNeuralBooster;
            maxSpeed = body.maxSpeed;
            moveForce = body.moveForce;
            jumpSpeed = body.jumpSpeed;
            caffeinated = body.caffeinated;

            bloodVolume = body.bloodVolume;
            bloodOxygen = body.bloodOxygen;
            bloodPressure = body.bloodPressure;
            respiratoryRate = body.respiratoryRate;
            heartRate = body.heartRate;
            bloodVesselSize = body.bloodVesselSize;
            bloodViscosity = body.bloodViscosity;
            strokeAmount = body.strokeAmount;
            hasPulmonaryEmbolism = body.hasPulmonaryEmbolism;
            fibrillationProgress = body.fibrillationProgress;

            venomCurrent = body.venomCurrent;
            venomTotal = body.venomTotal;

            hunger = body.hunger;
            thirst = body.thirst;
            septicShock = body.septicShock;
            temperature = body.temperature;
            sicknessAmount = body.sicknessAmount;
            consciousness = body.consciousness;
            stamina = body.stamina;
            energy = body.energy;
            happiness = body.happiness;
            layerModifierHappiness = body.layerModifierHappiness;
            horrifiedLevel = body.horrifiedLevel;
            weightOffset = body.weightOffset;
            radiationSickness = body.radiationSickness;
            internalBleeding = body.internalBleeding;
            hemothorax = body.hemothorax;
            traumaAmount = body.traumaAmount;
            dirtyness = body.dirtyness;
            wetness = body.wetness;
            badSleepAmount = body.badSleepAmount;
            hearingLoss = body.hearingLoss;
            antidepressantHappiness = body.antidepressantHappiness;
            opiateHappiness = body.opiateHappiness;
            antibioticImmunityTime = body.antibioticImmunityTime;
            brainGrowSickness = body.brainGrowSickness;
            lastStandTime = body.lastStandTime;
            adrenaline = body.adrenaline;

            sleeping = body.sleeping;

            mindwiped = body.IsMindwiped();

            stimulantMultiplier = body.stimulantMultiplier;
            onHardStimulants = body.onHardStimulants;

#if FULLGAME
            hasCargo = body.hasCargo;
            venomFake = body.venomFake;
            barotrauma = body.barotrauma;
#endif

            // because the component destroys itself if everything is back to normal
            if (body.TryGetComponent(out Painkillers component)) {
                painkilled = true;
            } else {
                painkilled = false;
            }
        }

        // limbs 
        {
            limb0 = new CharacterLimbHealthState(body.limbs[0]);
            limb1 = new CharacterLimbHealthState(body.limbs[1]);
            limb2 = new CharacterLimbHealthState(body.limbs[2]);
            limb3 = new CharacterLimbHealthState(body.limbs[3]);
            limb4 = new CharacterLimbHealthState(body.limbs[4]);
            limb5 = new CharacterLimbHealthState(body.limbs[5]);
            limb6 = new CharacterLimbHealthState(body.limbs[6]);
            limb7 = new CharacterLimbHealthState(body.limbs[7]);
            limb8 = new CharacterLimbHealthState(body.limbs[8]);
            limb9 = new CharacterLimbHealthState(body.limbs[9]);
            limb10 = new CharacterLimbHealthState(body.limbs[10]);
            limb11 = new CharacterLimbHealthState(body.limbs[11]);
            limb12 = new CharacterLimbHealthState(body.limbs[12]);
            limb13 = new CharacterLimbHealthState(body.limbs[13]);
            limb14 = new CharacterLimbHealthState(body.limbs[14]);
        }

        Tick = Net.ServerTick;
    }

    public void Apply(NetBody npc, bool force = false) {
        var seqDiff = LiteEntitySystem.Utils.SequenceDiff(Tick, npc._lastHealthPacketReceiveTick);
        if (
            !force &&
            seqDiff <= 0
        ) {
#if TESTING 
            if (seqDiff < 0) {
                log.warn($"Health Packet too old: Diff: {seqDiff},  {npc}");
            }
#endif 
            return;
        }
        npc._lastHealthPacketReceiveTick = Tick;

        Apply(npc.body);
    }
    public void Apply(Body body) {

        var is_local = Util.IsBodyLocal(body);

        bool[] wasOff = new bool[body.limbs.Length];
        for (int i = 0; i < body.limbs.Length; i++) {
            Limb before = body.limbs[i];
            wasOff[i] = before != null && before.dismembered;
        }

        // limbs 
        {
            limb0.Apply(body.limbs[0]);
            limb1.Apply(body.limbs[1]);
            limb2.Apply(body.limbs[2]);
            limb3.Apply(body.limbs[3]);
            limb4.Apply(body.limbs[4]);
            limb5.Apply(body.limbs[5]);
            limb6.Apply(body.limbs[6]);
            limb7.Apply(body.limbs[7]);
            limb8.Apply(body.limbs[8]);
            limb9.Apply(body.limbs[9]);
            limb10.Apply(body.limbs[10]);
            limb11.Apply(body.limbs[11]);
            limb12.Apply(body.limbs[12]);
            limb13.Apply(body.limbs[13]);
            limb14.Apply(body.limbs[14]);
        }

        bool relit = false;
        for (int i = 0; i < body.limbs.Length; i++) {
            Limb limb = body.limbs[i];
            if (limb == null || !wasOff[i] || limb.dismembered) {
                continue;
            }
            Util.RestoreDetachedLimb(limb);
            relit = true;
        }
        if (relit) {
            Util.IgnoreOwnLimbCollisions(body);
        }
        // a limb that was turned off lost its hinge. put the live ones back, including the head.
        Util.RebindLimbHinges(body);

        // main body parameters 
        {
            body.clawHealth = clawHealth;

            body.bothEyesGone = bothEyesGone;
            body.disfigured = disfigured;
            body.eyeGone = eyeGone;
            body.brainHealth = brainHealth;

            body.usedNeuralBooster = usedNeuralBooster;
            body.maxSpeed = maxSpeed;
            body.moveForce = moveForce;
            body.jumpSpeed = jumpSpeed;
            body.caffeinated = caffeinated;

            body.bloodVolume = bloodVolume;
            body.bloodOxygen = bloodOxygen;
            body.bloodPressure = bloodPressure;
            body.respiratoryRate = respiratoryRate;
            body.heartRate = heartRate;
            body.bloodVesselSize = bloodVesselSize;
            body.bloodViscosity = bloodViscosity;
            body.strokeAmount = strokeAmount;
            body.hasPulmonaryEmbolism = hasPulmonaryEmbolism;
            body.fibrillationProgress = fibrillationProgress;

            body.venomCurrent = venomCurrent;
            body.venomTotal = venomTotal;


            body.hunger = hunger;
            body.thirst = thirst;
            body.septicShock = septicShock;
            body.temperature = temperature;
            body.sicknessAmount = sicknessAmount;
            body.consciousness = consciousness;
            body.stamina = stamina;
            body.energy = energy;
            body.happiness = happiness;
            body.layerModifierHappiness = layerModifierHappiness;
            body.horrifiedLevel = horrifiedLevel;

            body.weightOffset = weightOffset;
            body.radiationSickness = radiationSickness;
            body.internalBleeding = internalBleeding;
            body.hemothorax = hemothorax;
            body.traumaAmount = traumaAmount;
            body.dirtyness = dirtyness;
            body.wetness = wetness;
            body.badSleepAmount = badSleepAmount;
            body.hearingLoss = hearingLoss;
            body.antidepressantHappiness = antidepressantHappiness;
            body.opiateHappiness = opiateHappiness;
            body.antibioticImmunityTime = antibioticImmunityTime;
            body.brainGrowSickness = brainGrowSickness;
            body.lastStandTime = lastStandTime;
            body.adrenaline = adrenaline;

            body.sleeping = sleeping;

            if (is_local) {
                if (succesfullyRolledLastStand && !body.succesfullyRolledLastStand) {
                    Plugin.log.LogInfo($"{UIMainMenu.USERINPUT_NAME}, rolled Last stand succesfully. ");

                    //OG: Body.TryLastStand V5t2 
                    PlayerCamera.main.StartCoroutine(PlayerCamera.main.LastStandSequence());
                }
            }
            body.triedRollingLastStand = triedRollingLastStand;
            body.succesfullyRolledLastStand = succesfullyRolledLastStand;

            if (mindwiped && body.mindWipe == null) {
                body.mindWipe = body.GetOrAddComponent<MindwipeScript>();
                body.mindWipe.active = true;
            } else if (!mindwiped && body.mindWipe != null) {
                UnityEngine.Object.Destroy(body.mindWipe);
            }

            if (!painkilled && body.TryGetComponent<Painkillers>(out var component)) {
                // because Painkillers deletes itself when these reach 0
                component.opiateAmount = 0f;
                component.opiateTolerance = 0f;
            }

            body.stimulantMultiplier = stimulantMultiplier;
            body.onHardStimulants = onHardStimulants;
#if FULLGAME
            // rising edge: show cargo + ragdoll locally without re-running EmbedCargo damage/SFX
            // (host already applied full effects; BlueHeart cutscene must not double-impale)
            // after local CargoMinigame removal, ignore stale host snapshots that still have cargo
            // until cargo_off clears the host copy - otherwise the heart pops back and UsableObject
            // was already consumed so peers could not retry.
            if (MacroFleshRebuilderMp.BlockCargoReembed(body) && hasCargo) {
                hasCargo = false;
            }
            if (hasCargo && !body.hasCargo) {
                body.hasCargo = true;
                if (body.cargo != null) {
                    body.cargo.SetActive(true);
                }
                body.Ragdoll();
            } else if (!hasCargo && body.hasCargo) {
                body.hasCargo = false;
                if (body.cargo != null) {
                    body.cargo.SetActive(false);
                }
            } else {
                body.hasCargo = hasCargo;
            }

            body.venomFake = venomFake;
            body.barotrauma = barotrauma;
#endif

            body.burpTimer = burpTimer;
        }

        skills.Apply(body);

        if (body.TryGetNetBody(out var npc)) {
            npc.last_mood = happiness;
        }

        // breathing and bleed speed are derived. a puppet does not run HandleBody,
        // so the distance marker would stay red until something recomputed them.
        if (MedicalSync.IsPuppet(body))
            MedicalSync.Present(body);

    }

    public override string ToString() {
        return $"HealthPacket( Tick: {Tick} )";
    }
}











[HarmonyPatch(typeof(WoundViewLimb), nameof(WoundViewLimb.OnPointerEnter))]
public static class WoundViewLimb_OnPointerEnter_MultiplayerPatch {
    static bool Prefix(WoundViewLimb __instance) {
        // bug report by uzelezz
        // replaced PlayerCamera.main.body with the body field from woundview, so it will work if i have amputated limb
        if (!__instance.woundview.body.limbs[__instance.limb].dismembered) {
            __instance.woundview.limbLookingAt = __instance.limb;
            __instance.woundview.limbImageFlash[__instance.limb] = 1f;
        }
        return false;
    }
}




[HarmonyPatch(typeof(WoundView), nameof(WoundView.LayerTimerDisplay))]
static class WoundView_HLayerTimerDisplay_MultiplayerPatch {
    static void Postfix(WoundView __instance) {
        if (!Net.IsRunning) return;

        if ((int)(Time.time * 0.5f) % 2 == 0) {
            //"XXXXXXXXXXXXXXXXX"
            //"ALL:01 L:01 V:01X"

            __instance.timeTextBar.text = $"ALL:{ScavPlayer.BodyToPlayerDict.Count:D2}";
            if (Multiplayer.rules.TrackPlayerDeaths) {
                __instance.timeTextBar.text += $" L:{ScavPlayer.AllLivingPlayers.Count:D2}";
            }
            if (Multiplayer.rules.PlayerScatterDisallowed && Multiplayer.rules.ScatterMinGroupSize > 0 && UIInGame.main != null) {
                __instance.timeTextBar.text += $" V:{UIInGame.main.antidispersion_cur_range_count:D2}";
            }

        }
    }
}


// fix infections being show on non infected bodies when viewing other players wounds 
[HarmonyPatch(typeof(WoundView), nameof(WoundView.UpdateView))]
public static class WoundView_UpdateView_MultiplayerPatch {
    internal static bool[] OG_showInfection = null;

    public static GameObject CPRButton => PlayerCamera_ToggleWoundView_MultiplayerPatch.CPRButton;

    static bool Prefix(WoundView __instance) {
        if (__instance.body == null) {
            __instance.body = Util.GetLocalBodyNullable();
            return false;
        }

        if (OG_showInfection == null) {
            OG_showInfection = PlayerCamera.main.showInfection;
        }

        if (!Net.IsRunning) return true;



        if (__instance.body.TryGetNetBody(out var npc) && !npc.IsBodyLocal()) {

            PlayerCamera.main.showInfection = npc.localoverride_showInfection;

            // just in case, double check
            for (int i = 0; i < PlayerCamera.main.showInfection.Length; i++)
                if (!__instance.body.limbs[i].infected)
                    PlayerCamera.main.showInfection[i] = false;
        }

        if (CPRButton != null) {
            CheckIfCPRButtonShouldBeClickable(__instance);
        }

        return true;
    }
    static void CheckIfCPRButtonShouldBeClickable(WoundView ww) {
        var cprimage = CPRButton.GetComponent<Image>();
        var tooltip = CPRButton.GetComponent<UITooltip>();

        if (CPRHandler.CheckIfBodyIsNotOkAndNeedCPR(ww.body)) {
            if (CPRHandler.IsCPRBeingPerformedOnThisBody_IsMeOrNobody(ww.body)) {
                cprimage.color = Color.white;
                if (ww.body.alive) {
                    tooltip.tipDesc = Lang.Get("wv_cprdesc");
                } else {
                    tooltip.tipDesc = Lang.Get("plr_dead");
                }
                return;
            } else {
                tooltip.tipDesc = Lang.Get("wv_cprdesc_occupied");
            }
        } else {
            tooltip.tipDesc = Lang.Get("wv_cprdesc_no");
        }
        cprimage.color = Color.gray;
    }



    static void Postfix(WoundView __instance) {
        if (__instance.body == null) return;

        if (OG_showInfection != null) {
            PlayerCamera.main.showInfection = OG_showInfection;
        }

        if (!__instance.body.IsBodyLocal()) {
            __instance.miseryText.gameObject.SetActive(false);
        }

        UpdateFriendlyHealers(__instance);
    }

    internal static HashSet<ScavPlayer> lastHealerList = new();
    internal static List<GameObject> healerLimbTagIcons = new();
    internal static GameObject healerListUIElement = new();
    internal static void ClearHealerUI() {
        foreach (var item in healerLimbTagIcons) {
            GameObject.Destroy(item);
        }
        healerLimbTagIcons.Clear();

        GameObject.Destroy(healerListUIElement);
        healerListUIElement = null;

        foreach (var item in playerCursorSprites) {
            if (item.Value != null) {
                GameObject.Destroy(item.Value.gameObject);
            }
        }
        playerCursorSprites.Clear();

        dragItemSprites.Clear();

    }
    static void UpdateFriendlyHealers(WoundView wv) {
        NetBody viewTarget = null;
        if (wv.checkTime == 0) {

            foreach (var item in healerLimbTagIcons) {
                GameObject.Destroy(item);
            }
            healerLimbTagIcons.Clear();


            if (wv.body.TryGetNetBody(out viewTarget)) {
                var healersList = System.Linq.Enumerable.ToHashSet(ScavPlayer.AllLivingPlayers.Where(x => x.WoundviewTargetNetBodyId == viewTarget.netId && (Multiplayer.rules.DeadTextchat || x.IsAlive())));

                // create player list on bottom right
                if (
                    !healersList.SetEquals(lastHealerList)
                ) {
                    lastHealerList = healersList;
                    GeneratePlayerList(wv, viewTarget);
                }


                if (healersList.Count() > 0
#if !RELEASE
                    || true
#endif
                ) {

                    var happyFace = wv.moodIcons[1];
                    var headSiblingIndex = wv.limbImages[0].transform.parent.GetSiblingIndex() + 1;
                    var siblingIndex = headSiblingIndex + 1 + wv.iconObj.Count;

                    try {
                        for (int k = 0; k < viewTarget.body.limbs.Length; k++) {
                            var limb = viewTarget.body.limbs[k];

                            var healersOnThisLimb = healersList.Where(x => x.IsInMinigame && x.minigame_targetobject.TryGetLimb(out var l) && l == limb).ToList();
                            if (healersOnThisLimb.Count > 0) {
                                var offCenterPos = new Vector2(17, -17) + (Vector2)wv.limbImages[k].transform.position;

                                var imgLerp = Mathf.Max(0.2f, wv.limbImageLerp[k]);
                                {
                                    // draw Individual icons
                                    var healerList = healersOnThisLimb.ToList();

                                    for (int m = 0; m < healerList.Count; m++) {
                                        var plr = healerList[m];

                                        //OG: WoundView.UpdateView V7.0.1
                                        float num3 = ((float)m * 50f - (float)(healerList.Count - 1) * 25f) * (imgLerp * 0.8f + 0.2f) * 0.5f;
                                        Vector2 vector = new Vector2(num3, num3 * 0.24f) + offCenterPos;

                                        var uiIcon = wv.GenerateIcon(vector, happyFace);
                                        {
                                            Sprite ico = plr.IconSmallSprite;
                                            if (ico != null) {
                                                uiIcon.sprite = ico;
                                            } else {
                                                uiIcon.sprite = CoopModAssets.happy;
                                                uiIcon.color = plr.playerColor;
                                            }
                                        }
                                        uiIcon.name = $"FriendHeal {limb.fullName} {plr}";
                                        uiIcon.rectTransform.SetSiblingIndex(siblingIndex);

                                        healerLimbTagIcons.Add(uiIcon.gameObject);
                                    }
                                }

                            }
                        }
                    } catch (Exception ex) {
                        log.error(ex.ToString());
                    }
                }

            } else {
                if (healerListUIElement != null) {
                    GameObject.Destroy(healerListUIElement);
                }
                lastHealerList.Clear();
            }
        }

        if (wv.body.TryGetNetBody(out viewTarget)) {
            UpdateDragItems(wv, viewTarget);
        }
    }

    static void UpdateDragItems(WoundView wv, NetBody viewTarget) {
        foreach (var pair in dragItemSprites) {
            if (pair.Value == null) return;

            Sprite dragItemSprite = null;
            Item item = null;

            var plr = pair.Key;
            if (plr != null) {
                if (plr.IsInMinigame && plr.minigame_targetobject.TryGetNetBody(out var minigameTargetNb) && minigameTargetNb == viewTarget) {
                    item = plr.minigame_currentItem;
                    if (item != null) {
                        dragItemSprite = item.GetSprite();
                    }
                } else if (dragItemSprite == null && ItemSync.TryGetItem(plr.DragItemId, out var dragSi, out item)) {
                    dragItemSprite = item.GetSprite();
                }
            }

            pair.Value.gameObject.SetActive(dragItemSprite != null);
            if (pair.Value.gameObject.activeSelf) {
                //pair.Value.preserveAspect = true;  // give @a combatpen
                pair.Value.sprite = dragItemSprite;
                pair.Value.SetNativeSize();
                pair.Value.rectTransform.sizeDelta = PlayerCamera.ImageSizeDelta(dragItemSprite.texture, dragItemSprite.pixelsPerUnit, 30);

                if (item != null) {
                    var tt = PlayerCamera.ItemHoverDescription(item);
                    var uitooltip = pair.Value.GetOrAddComponent<UITooltip>();
                    uitooltip.skipLocale = true;
                    uitooltip.tipName = tt.Item1;
                    uitooltip.tipDesc = tt.Item2;
                }
            }
        }

        if (cursorSprites == null) {
            cursorSprites = PlayerCamera.main.cursors.Select(x => Util.CreateSprite(x)).ToList();
        }

        var scaler = PlayerCamera.main.mainCanvas.GetComponent<CanvasScaler>();
        foreach (var pair in playerCursorSprites) {
            if (pair.Value == null) return;
            var plr = pair.Key;
            var dragImage = pair.Value;
            var cursorObj = dragImage.transform.GetChild(0).GetComponent<Image>();
            if (
                plr != null && !plr.IsInMinigame
            ) {
                cursorObj.gameObject.SetActive(true);

                if (dragItemSprites.TryGetValue(plr, out var dragItem) && dragItem != null && dragItem.gameObject.activeSelf && dragItem.sprite != null) {
                    dragImage.color = new Color(1, 1, 1, 0.8f);
                    dragImage.sprite = dragItem.sprite;
                    dragImage.rectTransform.sizeDelta = PlayerCamera.ImageSizeDelta(dragImage.sprite.texture, 5f, 128f);
                } else {
                    dragImage.color = new Color(0, 0, 0, 0);
                }

                var cursorId = 3;
                if (plr.DragItemId != 0) {
                    cursorId = 1 + 6;
                } else if (plr.ButtonAttack || plr.ButtonIteminteract) {
                    cursorId = 3 + 6;
                }

                cursorObj.sprite = cursorSprites[cursorId];
                cursorObj.rectTransform.offsetMin = Vector2.zero;
                cursorObj.SetNativeSize();
                cursorObj.rectTransform.sizeDelta *= 0.8f;

                var pos = plr.CursorScreenPos;
                var halfRes = scaler.referenceResolution * 0.495f;
                dragImage.rectTransform.anchoredPosition = (((pos) * 0.5f * scaler.referenceResolution.y)).Clamp(-halfRes, halfRes);

            } else {
                cursorObj.gameObject.SetActive(false);
                dragImage.color = new Color(0, 0, 0, 0);
            }
        }
    }
    static List<Sprite> cursorSprites;

    static Dictionary<ScavPlayer, Image> playerCursorSprites = new();
    static Dictionary<ScavPlayer, Image> dragItemSprites = new();
    static void GeneratePlayerList(WoundView wv, NetBody viewTarget) {

        foreach (var item in playerCursorSprites) {
            if (item.Value != null)
                GameObject.Destroy(item.Value.gameObject);
        }
        playerCursorSprites.Clear();

        if (healerListUIElement != null) {
            GameObject.Destroy(healerListUIElement);
        }
        dragItemSprites.Clear();

        var headSiblingIndex = wv.limbImages[0].transform.parent.GetSiblingIndex() + 1;

        bool haveLocal = ScavPlayer.TryGetLocalNetBody(out NetBody localNetBody);
        bool canPush = haveLocal && localNetBody.body.conscious && Multiplayer.rules.AllowPush;
        bool canHug = haveLocal && localNetBody.body.alive && localNetBody.body.conscious;

        var transparentWhite = new Color(1, 1, 1, 0.6f);

        int defHeight = 40;

        {
            UIManager.CreateBlock(wv, "healerListUIElement", out healerListUIElement, out var healerListUIElementRT, out var healerListUIElementImage);
            healerListUIElementRT.pivot = new Vector2(0, 1);
            healerListUIElementRT.offsetMax = new Vector2(0, 0);
            healerListUIElementRT.offsetMin = new Vector2(0, 0);
            healerListUIElementImage.color = transparentWhite;

            healerListUIElementRT.anchoredPosition = new Vector2(0.6f, 0.5f);
            healerListUIElementRT.anchorMin = new Vector2(0.6f, 0.5f);
            healerListUIElementRT.sizeDelta = new Vector2(600f, defHeight);
            healerListUIElement.transform.SetSiblingIndex(headSiblingIndex);
        }

        UIManager.CreateLabel(healerListUIElement.transform, "wv_viewers", null, null, out var plrListGO, out var wvViewersLabel, out var plrListRT);

        int i = 0;
        foreach (var plr in lastHealerList) {
#if !RELEASE && false
            for (int u = 0; u < 4; u++) 
#else
            if (!viewTarget.IsLocal || !plr.IsLocal)
#endif
            {
                UIManager.CreateBlock(healerListUIElement.transform, $"healerListUIElementPlayer_{plr.playerId}", out var go, out var healerListUIElementRT, out var healerListUIElementImage);
                healerListUIElementRT.pivot = new Vector2(0, 1);
                healerListUIElementRT.offsetMax = new Vector2(0, 0);
                healerListUIElementRT.offsetMin = new Vector2(0, 0);
                healerListUIElementImage.color = transparentWhite;

                healerListUIElementRT.anchorMax = new Vector2(1, -(i));
                healerListUIElementRT.anchorMin = new Vector2(0, -(i + 1));

                healerListUIElementRT.sizeDelta = new Vector2(0, 0);

                UIManager.CreateLabel(healerListUIElementRT, healerListUIElementRT.name, null, null, out var labelGo, out var plrText, out var plrRt);
                plrText.text = plr.playerName;
                plrText.color = plr.playerColor;
                plrText.richText = false;

                CharStatusVisuals.TryMakeNametagFancy(plrText, plr);
                CharStatusVisuals.FancyNametagUpdateColor(plrText, plr.playerColor);


                var icon = plr.IconMediumSprite
#if !RELEASE 
                //    ?? happyFace
                //    ?? KrokoshaCoopModAssets.aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa
#endif  
                ;

                if (icon != null) {
                    UIManager.CreateBlock(healerListUIElementRT, $"plrIcon", out var go1, out var healerListUIElementRT1, out var healerListUIElementImage1);
                    healerListUIElementImage1.sprite = icon;

                    healerListUIElementRT1.anchorMin = new Vector2(0.98f, 0.5f);
                    healerListUIElementRT1.anchorMax = healerListUIElementRT1.anchorMin;
                    healerListUIElementImage1.SetNativeSize();
                    healerListUIElementRT1.pivot = new Vector2(1, 0.5f);
                    healerListUIElementRT1.sizeDelta = new Vector2(healerListUIElementRT.rect.height, healerListUIElementRT.rect.height) * 0.8f;
                }

                {
                    UIManager.CreateBlock(healerListUIElementRT, $"dragIcon_{plr.playerId}", out var go1, out var healerListUIElementRT1, out var healerListUIElementImage1);

                    healerListUIElementImage1.sprite = null;

                    healerListUIElementRT1.anchorMin = new Vector2(0.02f, 0.5f);
                    healerListUIElementRT1.anchorMax = healerListUIElementRT1.anchorMin;
                    healerListUIElementImage1.SetNativeSize();
                    healerListUIElementRT1.pivot = new Vector2(0, 0.5f);
                    healerListUIElementRT1.sizeDelta = new Vector2(healerListUIElementRT.rect.height, healerListUIElementRT.rect.height) * 0.7f;

                    dragItemSprites[plr] = healerListUIElementImage1;
                }
                if (!plr.IsLocal) {

                    UIManager.CreateBlock(wv, $"dragItem_{plr.playerId}", out var go1, out var healerListUIElementRT1, out var healerListUIElementImage1);

                    healerListUIElementImage1.sprite = null;
                    healerListUIElementImage1.color = new Color(0, 0, 0, 0);

                    healerListUIElementImage1.raycastTarget = false;
                    healerListUIElementRT1.offsetMax = new Vector2(40, 40);
                    healerListUIElementRT1.offsetMin = -healerListUIElementRT1.offsetMax;
                    healerListUIElementRT1.anchorMin = Vector2.one * 0.5f;
                    healerListUIElementRT1.anchorMax = Vector2.one * 0.5f;
                    healerListUIElementRT1.pivot = Vector2.one * 0.5f;
                    healerListUIElementImage1.SetNativeSize();


                    {
                        UIManager.CreateBlock(healerListUIElementRT1, $"playerCursor", out var go2, out var healerListUIElementRT2, out var healerListUIElementImage2);

                        healerListUIElementImage2.sprite = null;
                        healerListUIElementImage2.color = plr.playerColor.ToColorWithAlpha(0.8f);

                        healerListUIElementImage2.raycastTarget = false;
                        healerListUIElementRT2.offsetMin = Vector2.zero;
                        healerListUIElementRT2.offsetMax = new Vector2(40, 40);
                        healerListUIElementRT2.anchorMin = new Vector2(0.5f, 0.25f);
                        healerListUIElementRT2.anchorMax = healerListUIElementRT2.anchorMin;
                        healerListUIElementRT2.pivot = new Vector2(0, 1);
                        healerListUIElementImage2.SetNativeSize();
                    }

                    playerCursorSprites[plr] = healerListUIElementImage1;
                }

                if (
                    viewTarget.IsLocal // i am looking at myself, I should be able to defend myself 
                    && canPush
                    && !plr.IsLocal
                ) {
                    UIManager.CreateButton(healerListUIElementRT, $"plrint_push", null, null, out var go1, out var text1, out var healerListUIElementRT1, out var button, out var healerListUIElementImage1);
                    healerListUIElementImage1.sprite = UIManager.uiBlockNano;
                    healerListUIElementImage1.color = transparentWhite;

                    healerListUIElementRT1.anchorMin = new Vector2(0.99f, 0.5f);
                    healerListUIElementRT1.anchorMax = healerListUIElementRT1.anchorMin;
                    healerListUIElementRT1.pivot = new Vector2(0f, 0.5f);
                    healerListUIElementRT1.sizeDelta = new Vector2(text1.preferredWidth, text1.preferredHeight) * 0.9f;
                    text1.margin *= 1.5f;

                    button.onClick.AddListener(() => {
                        localNetBody.Push(plr.netBody);
                    });
                }

                if (viewTarget.IsLocal && canHug && !plr.IsLocal && plr.netBody != null && plr.body != null && plr.body.alive && plr.body.conscious) {
                    UIManager.CreateButton(healerListUIElementRT, "plrint_hug", null, null, out GameObject hugGo, out TMPro.TextMeshProUGUI hugText, out RectTransform hugRt, out UnityEngine.UI.Button hugButton, out UnityEngine.UI.Image hugImage);
                    hugImage.sprite = UIManager.uiBlockNano;
                    hugImage.color = transparentWhite;
                    hugRt.anchorMin = new Vector2(0.99f, 0.5f);
                    hugRt.anchorMax = hugRt.anchorMin;
                    hugRt.pivot = new Vector2(1f, 0.5f);
                    hugRt.sizeDelta = new Vector2(hugText.preferredWidth, hugText.preferredHeight) * 0.9f;
                    hugText.margin *= 1.5f;
                    hugButton.onClick.AddListener(() => {
                        localNetBody.Hug(plr.netBody);
                    });

                    UIManager.CreateButton(healerListUIElementRT, "plrint_pat", null, null, out GameObject patGo, out TMPro.TextMeshProUGUI patText, out RectTransform patRt, out UnityEngine.UI.Button patButton, out UnityEngine.UI.Image patImage);
                    patImage.sprite = UIManager.uiBlockNano;
                    patImage.color = transparentWhite;
                    patRt.anchorMin = new Vector2(0.99f, 0.5f);
                    patRt.anchorMax = patRt.anchorMin;
                    patRt.pivot = new Vector2(1f, 0.5f);
                    patRt.sizeDelta = new Vector2(patText.preferredWidth, patText.preferredHeight) * 0.9f;
                    patText.margin *= 1.5f;
                    patRt.anchoredPosition = new Vector2(-(hugRt.sizeDelta.x + 8f), 0f);
                    patButton.onClick.AddListener(() => {
                        localNetBody.Pat(plr.netBody);
                    });
                }

                i++;
            }
        }
        if (i == 0) {
            GameObject.Destroy(healerListUIElement);
        }


    }

}





[HarmonyPatch(typeof(WoundView), nameof(WoundView.TakeANap))]
public static class WoundView_TakeANap_MultiplayerPatch {
    static void Prefix(WoundView __instance) {
        if (PlayerCamera.main.body.canTakeNap) {
            // og code will make the char sleep

            // so i need to tell server that im boutta eep

            var plr = ScavPlayer.LocalPlayer;
            if (plr != null && plr.TryGetNetBody(out var nb)) {

                nb.SetNetHealthSyncIgnoreTime(2); // sleep animation takes at most 1.95 secs i think


                Multiplayer.Client_SendSimpleMessageToServer((byte)NetmsgId.SERVER_PlayerTakeANap, true);
            }

        }
    }



    [ServerReceiver((byte)NetmsgId.SERVER_PlayerTakeANap)]
    static void Server_PlayerTakeANap(knetid clientId, LiteNetLib.Utils.NetDataReader reader) {
        if (ScavPlayer.TryGetPlayerAndBodyFromClientId(clientId, out var plr, out var body) && body.conscious) {
            if (!Util.IsBodyLocal(body)) {
                PlayerCamera_ToggleWoundView_MultiplayerPatch.IgnoreNext = true;
            }

            body.TakeANap();
            PlayerCamera_ToggleWoundView_MultiplayerPatch.IgnoreNext = false;

            if (DebugHelp._DEV_VISUALISE_NET_EVENTS) DebugHelp.OnNetEvent(body.transform.position, $"S: PlayerTakeANap {plr} ");

            var writer = Net.CreateWriter(NetmsgId.CLIENT_PlayerTakeANap_Relay);
            writer.Put(plr.netBody.netId);
            Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: ServerMain.GetListOfClientIdsExceptThisAndHost(clientId));
            // WRITER END;
        }
    }

    [ClientReceiver((byte)NetmsgId.CLIENT_PlayerTakeANap_Relay)]
    static void Client_PlayerTakeANap_Relay(knetid _, LiteNetLib.Utils.NetDataReader reader) {

        reader.Get(out knetid who_netid);

        if (NetBody.TryGetNetBodyFromId(who_netid, out var nb)) {

            if (!nb.body.sleeping) {
                if (!Util.IsBodyLocal(nb.body)) {
                    PlayerCamera_ToggleWoundView_MultiplayerPatch.IgnoreNext = true;
                }
                nb.body.TakeANap();
                PlayerCamera_ToggleWoundView_MultiplayerPatch.IgnoreNext = false;
            }

            if (DebugHelp._DEV_VISUALISE_NET_EVENTS) DebugHelp.OnNetEvent(nb.position, $"C: PlayerTakeANap_Relay {nb} ");

        }
    }


    [ServerReceiver((byte)NetmsgId.SERVER_PlayerWakeTheFuckUpSamurai)]
    static void Server_IWannaWakeUp(knetid clientId, LiteNetLib.Utils.NetDataReader reader) {
        if (ScavPlayer.TryGetPlayerAndBodyFromClientId(clientId, out var plr, out var body) && body.alive) {
            body.WakeUp();

            if (DebugHelp._DEV_VISUALISE_NET_EVENTS) DebugHelp.OnNetEvent(body.transform.position, $"S: Wake up {plr} ");
        }
    }

}










[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ToggleWoundView))]
public static class PlayerCamera_ToggleWoundView_MultiplayerPatch {
    public static bool IgnoreNext = false;

    public static GameObject CPRButton = null;


    public static void WoundView_SetTargetBody(Body b) {

        var wv = WoundView.view;
        // always force set it idk
        wv.body = b;


        var looking_at_someone_else = !Util.IsBodyLocal(wv.body);

        wv.napbutton.gameObject.SetActive(!looking_at_someone_else);

        var workoutbutton = wv.transform.Find("WorkoutButton");
        if (workoutbutton != null) {

            if (CPRButton == null) {
                try {
                    CPRButton = GameObject.Instantiate(workoutbutton.gameObject, workoutbutton.transform.parent, false);
                    CPRButton.SetActive(true);
                    CPRButton.name = "BUTTON_MP_CPR";

                    var rt = CPRButton.GetComponent<RectTransform>();
                    var tooltip = CPRButton.GetComponent<UITooltip>();

                    tooltip.skipLocale = true;
                    tooltip.tipName = Lang.Get("wv_cpr");
                    tooltip.tipDesc = Lang.Get("wv_cprdesc");

                    rt.SetSiblingIndex(workoutbutton.GetSiblingIndex());
                    var img = CPRButton.GetComponent<Image>();
                    img.sprite = CoopModAssets.cpr_button_icon;
                    var button = CPRButton.GetComponent<UnityEngine.UI.Button>();
                    button.onClick.RemoveAllListeners();
                    button.onClick.SetPersistentListenerState(0, UnityEngine.Events.UnityEventCallState.Off);
                    button.onClick.AddListener(() => {
                        if (CPRHandler.CheckIfBodyIsNotOkAndNeedCPR(WoundView.view.body) && CPRHandler.IsCPRBeingPerformedOnThisBody_IsMeOrNobody(WoundView.view.body)) {
#if !RELEASE
                            log.l("OPENING CPR !!!");
#endif
                            if (MinigameBase.main.currentMinigame != null && MinigameBase.main.currentMinigame is ManualDefibMinigame) {
                                MinigameBase.main.EndMinigame();
                            }
                            MinigameBase.main.StartMinigame(new CPRMinigame(WoundView.view.body), null);
                        }
                    });

                } catch (Exception e) {
                    log.error("CPRButton creation: " + e.ToString());
                }
            }


            workoutbutton.gameObject.SetActive(!looking_at_someone_else);
            workoutbutton.GetComponent<UnityEngine.UI.Button>().interactable = !looking_at_someone_else;
        } else { // thats a problem
            log.error($"Couldn't find the 'WorkoutButton' in 'WoundView' !!!!!!!! ");
        }

        if (CPRButton != null) {
            CPRButton.SetActive(looking_at_someone_else);
            CPRButton.GetComponent<UnityEngine.UI.Button>().interactable = looking_at_someone_else;
        } else { // thats a problem
            log.error($"Couldn't find the patched 'CPRButton' !!!!!!!! ");
        }




        SetWoundviewSpeciesSprite(wv, b);

        if (looking_at_someone_else) {
            if (b.TryGetNetBody(out var nb)) {
                // this line used to be "PEER ID: n". the name is more useful there.
                wv.bodyStatText.text = WoundViewName(nb);

            } else { // thats a problem
                Plugin.log.LogError($"Couldnt get NetBody of a body, what??? {wv.body} ");
                wv.nameText.text = GetSpeciesName(b);
                wv.bodyStatText.text = "ERROR";
            }

        } else { // set it back to myself
            wv.nameText.text = GetSpeciesName(b);
            wv.SetCharDetails(wv.cInfo[0], wv.cInfo[1], wv.cInfo[2], wv.cInfo[3]);
        }

        WoundView_AddImageToLimb_MultiplayerPatch.RefreshAllLimbImages();
    }

    static string WoundViewName(NetBody nb) {
        string name = nb != null ? nb.playerName : null;
        if (!string.IsNullOrEmpty(name) && name != "NO_NAME_BODY") {
            return name;
        }

        if (nb != null && nb.IsPlayer) {
            return Lang.Get("wv_peerid") + nb.plr.playerId;
        }

        return Lang.Get("wv_peerid") + (nb != null ? nb.netId.ToString() : "");
    }

    static string GetSpeciesName(Body body) {
        int chr = body != null ? Mathf.Clamp(body.charType, 0, 2) : 0;
        return chr switch {
            1 => Locale.GetOther("milky").ToUpper(),
            2 => Locale.GetOther("dune").ToUpper(),
            _ => Locale.GetOther("experiment").ToUpper(),
        };
    }

    // woundView.Start only applies local body.charType once; MP retarget must swap head sprites/text.
    static void SetWoundviewSpeciesSprite(WoundView wv, Body body) {
        if (wv == null || body == null) {
            return;
        }

        int chr = Mathf.Clamp(body.charType, 0, 2);
        if (wv.speciesText != null) {
            wv.speciesText.text = GetSpeciesName(body);
        }

        if (wv.headCharSprites == null || wv.headCharSprites.Length < 6
            || wv.limbImages == null || wv.limbImages.Length == 0 || wv.limbImages[0] == null) {
            return;
        }

        // OG WoundView.Start: experiment=prefab/[0,1], milky=[2,3], dune=[4,5]
        int outer = chr * 2;
        int inner = outer + 1;
        Image head = wv.limbImages[0];
        if (wv.headCharSprites[outer] != null) {
            head.sprite = wv.headCharSprites[outer];
            head.SetNativeSize();
        }
        if (head.transform.childCount > 0) {
            Image muscle = head.transform.GetChild(0).GetComponent<Image>();
            if (muscle != null && wv.headCharSprites[inner] != null) {
                muscle.sprite = wv.headCharSprites[inner];
                muscle.SetNativeSize();
            }
        }

        // stock head names change per species; refresh custom wound art for the viewed body.
        WoundViewIntegration.RememberStock(head);
        if (head.transform.childCount > 0) {
            Image muscle = head.transform.GetChild(0).GetComponent<Image>();
            WoundViewIntegration.RememberStock(muscle);
        }
        WoundViewIntegration.Apply(wv);
    }

    public static bool IsOpen() {
        return WoundView.view.gameObject.activeSelf;
    }

    // the panel turns the inventory hud off. stock turns it back on only after a refresh, and that refresh throws once the body is gone.
    public static bool HealthTargetGone() {
        var view = WoundView.view;
        if (view == null) return true;
        var b = view.body;
        if (b == null) return true;
        if (!Net.IsRunning) return false;
        if (!b.TryGetNetBody(out var nb)) return true;
        return nb.syncBody == null;
    }

    public static void CloseHealthPanel(PlayerCamera cam) {
        body_to_open = null;
        if (cam == null) return;
        if (cam.woundView != null)
            cam.woundView.SetActive(false);
        if (cam.mainView != null)
            cam.mainView.SetActive(true);
        if (UIInGame.interaction_menu_target_body != null && PlayerCamera.main != null)
            UIInGame.StopPlayerInteractionMenu();
    }
    public static void OpenSpecificBody(Body b, bool sound = true) {
        if (IsOpen() && b == WoundView.view.body) {
            return;
        }
        body_to_open = b;
        PlayerCamera.main.ToggleWoundView(sound);
    }
    public static Body body_to_open = null;
    public static bool Prefix(PlayerCamera __instance, bool sound) {

        WoundView_UpdateView_MultiplayerPatch.lastHealerList.Clear();
        WoundView_UpdateView_MultiplayerPatch.ClearHealerUI();


        if (IgnoreNext) {
            IgnoreNext = false;
            return false;
        }

        // already open on a body that left, or whose world just unloaded. dont let stock refresh it.
        if (IsOpen() && HealthTargetGone()) {
            CloseHealthPanel(__instance);
            return false;
        }


        if (!IsOpen()) { // woundview will get activated now

            if (Util.IsLocalBodyAlive() && CoopKeybinds.IsWoundViewSameAsOG() && UnityEngine.Input.GetKeyDown(KeyBinds.GetBind(CoopKeybinds.woundview))) {

                var b = Util.GetBodyOnPos(Util.GetCursorWorldPos());
                if (b != null && !b.IsBodyLocal()) {
                    if (KM.DistanceCheck(Util.GetLocalBody(), b, SharedMain.max_player_interaction_distance)) {
                        body_to_open = b;
                    }
                }
            }

            if (body_to_open == null && UIInGame.SpectatorModeActive && Spectator.GetCameraFollow() != null && Spectator.GetCameraFollow().TryGetComponent(out Body targetbody)) {
                WoundView_SetTargetBody(targetbody);
            } else {
                WoundView_SetTargetBody(body_to_open ?? PlayerCamera.main.body);
            }
        }
        body_to_open = null;



        // because it checks if local plr is alive 
        if (UIInGame.SpectatorModeActive && !__instance.body.alive) {
            //OG PlayerCamera.ToggleWoundView V5t4 
            var view = WoundView.view.gameObject;
            if (sound) {
                __instance.PlayUISound(view.activeSelf ? PlayerCamera.UISoundType.Close : PlayerCamera.UISoundType.HealthPanelOn);
            }
            view.SetActive(!view.activeSelf);
            WoundView.view.UpdateView();
            WoundView.view.timeOpen = 0f;
            __instance.mainView.SetActive(!__instance.mainView.activeSelf);
            return false;
        }
        return true;
    }

    static void Postfix() {
        if (IsOpen()) WoundViewOpenLog.Dump();
    }
}

















[HarmonyPatch(typeof(SplintLimb), nameof(SplintLimb.Start))]
static class SplintLimb_Start_MultiplayerPatch {
    static void Postfix(SplintLimb __instance) {
        if (Net.IsRunning) {
            // add the heal multiplier 
            __instance.conditionLossMinute += __instance.conditionLossMinute * Multiplayer.rules.AdditionalHealthDecay;
        }
    }
}







[HarmonyPatch(typeof(WoundView), nameof(WoundView.AddImageToLimb))]
public static class WoundView_AddImageToLimb_MultiplayerPatch {

    class WoundviewLimbImagePerPlayerTrackerComponent : MonoBehaviour {
        public Limb limb;
        public Body body => limb.body;
        public NetBody pb => body.GetNetBody();
        public UnityEngine.UI.Image image => GetComponent<UnityEngine.UI.Image>();

        public void RefreshLimbImage() {
            image.enabled = (body == WoundView.view.body && !limb.dismembered);
        }
    }

    public static void RefreshAllLimbImages() {
        var a = WoundView.view.GetComponentsInChildren<WoundviewLimbImagePerPlayerTrackerComponent>();
        foreach (var item in a) {
            item.RefreshLimbImage();
        }
    }

    static Body oldbody = null;
    static void Prefix(WoundView __instance, ref UnityEngine.UI.Image __result, Limb limb, Sprite sprite, bool flip, LimbCondition removeCondition) {
        oldbody = __instance.body;
        __instance.body = limb.body;
    }
    static void Postfix(WoundView __instance, ref UnityEngine.UI.Image __result, Limb limb, Sprite sprite, bool flip, LimbCondition removeCondition) {
        var compo = __result.AddComponent<WoundviewLimbImagePerPlayerTrackerComponent>();
        compo.limb = limb;
        __instance.body = oldbody;
        compo.RefreshLimbImage();
    }
}





[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.WoundSpecialAction))]
public static class PlayerCamera_WoundSpecialAction_MultiplayerPatch {



    public static void OG_TakeOffReimplemented(Body healer, TourniquetScript tourniquet) {
        //OG: TourniquetScript.TakeOff  THE ENTIRE FUNCTION I REIMPLEMENTED IT HERE
        var limb = tourniquet.GetComponent<Limb>();
        if (!Multiplayer.IsNetworkActiveAndIsClient()) {
            var gameObject = Utils.Create(("tourniquet"), tourniquet.transform.position, 0);
            gameObject.GetComponent<Item>().condition = tourniquet.condition;
            healer.AutoPickUpItem(gameObject.GetComponent<Item>());
        } else if (healer.IsBodyLocal()) {
            if (limb.TryGetNetBody(out var pacient))
                pacient.SetNetHealthSyncIgnoreTime(0.05f);
        }
        tourniquet.affectedLimbs.ForEach(delegate (Limb x) {
            x.blockedBleeding = false;
        });
        UnityEngine.Object.Destroy(tourniquet);
    }
    public static void OG_TakeOffReimplemented(Body healer, SplintLimb splint) {
        //OG: SplintLimb.TakeOff  THE ENTIRE FUNCTION I REIMPLEMENTED IT HERE
        var limb = splint.GetComponent<Limb>();
        limb.splinted = false;
        if (!Multiplayer.IsNetworkActiveAndIsClient()) {
            var gameObject = Utils.Create((splint.item), splint.transform.position, 0);
            gameObject.GetComponent<Item>().condition = splint.condition;
            healer.AutoPickUpItem(gameObject.GetComponent<Item>());
        } else if (healer.IsBodyLocal()) {
            if (limb.TryGetNetBody(out var pacient))
                pacient.SetNetHealthSyncIgnoreTime(0.05f);
        }
        UnityEngine.Object.Destroy(splint);
    }


    public static void OG_WoundSpecialAction(Body healer, Limb targetLimb) {

        var healerIsLocal = Util.IsBodyLocal(healer);

        //OG: PlayerCamera.WoundSpecialAction  THE ENTIRE FUNCTION I REIMPLEMENTED IT HERE
        if (healer.conscious) {
            if (targetLimb.TryGetComponent(out TourniquetScript component)) {
                OG_TakeOffReimplemented(healer, component);
            } else if (targetLimb.hasShrapnel && healerIsLocal) {
                MinigameBase_StartMinigame_MultiplayerPatch.ignore_next_mgstart_cuz_its_not_me = false;
                MinigameBase.main.StartMinigame(new ShrapnelMinigame(targetLimb), null);
            }
            if (targetLimb.TryGetComponent(out SplintLimb component2)) {
                OG_TakeOffReimplemented(healer, component2);
            } else if (targetLimb.dislocated && healerIsLocal) {
                MinigameBase_StartMinigame_MultiplayerPatch.ignore_next_mgstart_cuz_its_not_me = false;
                MinigameBase.main.StartMinigame(new DislocationMinigame(targetLimb), null);
            }
        }

        if (targetLimb.TryGetNetBody(out var nbPacient) && healerIsLocal) {
            nbPacient.SetNetHealthSyncIgnoreTime(0.01f);
        }

    }




    public static bool Prefix(PlayerCamera __instance) {
        if (!Net.IsRunning) {
            return true; // do default if singleplayer
        }

        if (__instance.body.allowUseItem) {

            if (!__instance.body.conscious) {
                return false;
            }

            if (!Util.DoFullInteractionCheck(__instance.body, __instance.selectedLimb.body, true)) {
                PlayerCamera.main.DoAlert(Lang.Get("plr_unreachable"));
                PlayerCamera.main.PlayUISound(PlayerCamera.UISoundType.Deny);
                return false;
            }

            if (__instance.body.allowUseItem) {
                if (__instance.selectedLimb.body.TryGetNetBody(out var pb)) {

                    if (log.verbose) log.l($"CLIENT: Sending WoundSpecialAction");


                    // send WoundSpecialAction announcement to the server

                    var writer = Net.CreateWriter(NetmsgId.SERVER_PlayerCamera_WoundSpecialAction);
                    writer.Put(new LimbNetId(__instance.selectedLimb));
                    Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
                    // WRITER END;


                    if (Net.IsClient) {
                        pb.SetNetHealthSyncIgnoreTime(0.05f);
                    }
                }
            } else {
                PlayerCamera.main.UseFailUnhappiness();
                return false;
            }

            OG_WoundSpecialAction(__instance.body, __instance.selectedLimb);


        } else {
            PlayerCamera.main.UseFailUnhappiness();
        }

        // i completely override the function
        return false;
    }
}

[HarmonyPatch(typeof(PlayerCamera), nameof(PlayerCamera.ApplyWoundItem))]
public static class PlayerCamera_ApplyWoundItem_MultiplayerPatch {

    public static Body last_wounditem_user;



    public static bool DoApplyWoundItemChecks(Body healer, Limb limb, Item item) {

        var healer_is_me = Util.IsBodyLocal(healer);
        var otherbody = limb.body;

        //OG: PlayerCamera.ApplyWoundItem V5t2
        if (limb.dismembered || !healer.conscious || !item.Stats.ActuallyUsableOnLimb(item)) {
            return false;
        }
        // full meds no-op on prosthetics inside useLimbAction. deny early so mp does not spend the item.
        // amputate tools are allowed: vanilla DoAmputate instantly Dismembers prosthetic limbs (no minigame).
        // wrench opens the prosthetic dislocation screen. the bent-prosthesis moodle tells you to use one.
        if (limb.HasProsthetic()
            && item.Stats.usableOnLimb
            && !Item_DoAmputate_MultiplayerPatch.IsAmputateTool(item)
            && item.id != "peglimb"
            && item.id != "steelprosthesis"
            && item.id != "peo"
            && item.id != "scrapmetal"
            && item.id != "scrapcube"
            && item.id != "scrappanel"
            && item.id != "scraptube"
            && item.id != "woodscraps"
            && item.id != "woodcube"
            && item.id != "woodpanel"
            && item.id != "stick"
            && item.id != "titaniumslab"
            && item.id != "titaniumsheet"
            && item.id != "titaniumrod"
            && item.id != "wrench"
            && item.id != "makeshiftwrench") {
            return false;
        }



        if (otherbody != healer) {
            var pc = PlayerCamera.main;

            if (!otherbody.alive) { // nah, allow it, for confused healing of an already dead friend or cannibalism amputation
                //if (healer_is_me) { 
                //    pc.DoAlert(Lang.Get("deny_heal_dead"));  
                //    pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                //}
                //return false;
                return true;
            } else if (healer.aboveMedicalCutoff) {

                // nah
                //if (!Util.DoFullInteractionCheck(healer, otherbody, healer_is_me, healer_is_me ? ClientMain.max_player_interaction_distance : ClientMain.max_player_interaction_distance * 1.4f)) {
                //    if (healer_is_me) {
                //        pc.DoAlert(Lang.Get("plr_unreachable"));  
                //        pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                //    }
                //    return false;
                //}

                if (healer.TryGetNetBody(out NetBody healerNb) && otherbody.TryGetNetBody(out NetBody patientNb)
                    && healerNb.plr != null && patientNb.plr != null && healerNb.plr != patientNb.plr) {
                    ProfileConsent.ChoicePick pick = d => d.Topical;
                    if (Item_DoAmputate_MultiplayerPatch.IsAmputateTool(item))
                        pick = d => d.Amputate;
                    else if (ProfileConsent.IsInjectItem(item))
                        pick = d => d.Inject;
                    if (!ProfileConsent.May(healerNb.plr, patientNb.plr, pick, alert: healer_is_me))
                        return false;
                }

                if (MedicalSync.IsRefusingHelp(otherbody) && !item.Stats.ignoreDepression) {
                    if (healer_is_me) {
                        pc.DoAlert(Lang.Get("deny_refuse"));
                        pc.PlayUISound(PlayerCamera.UISoundType.Deny);
                    }
                } else {
                    return true;
                }
            } else {
                if (healer_is_me) {
                    pc.UseFailUnhappiness();
                }
                return false;
            }
            return false;
        } else {
            //OG: PlayerCamera.ApplyWoundItem V5t2
            if (!healer.aboveMedicalCutoff && !item.Stats.ignoreDepression) {
                if (healer_is_me) {
                    PlayerCamera.main.DoAlert(Locale.GetOther("alerttoounhappy"));
                }
            } else {
                return true;
            }
            return false;
        }
    }

    public static void ForceApplyWoundItem(Body healer, Limb limb, Item item) {
        PlayerCamera_ApplyWoundItem_MultiplayerPatch.last_wounditem_user = healer;


        //OG: PlayerCamera.ApplyWoundItem V5t2

        limb.GetCoUtilsInstance().SelectForMPOverride();
        Limb previousLimb = applying_on_limb;
        Item previousItem = applying_item;
        bool healerIsHere = healer != null && Util.IsBodyLocal(healer);
        if (healerIsHere) {
            applying_on_limb = limb;
            applying_item = item;
        }
        WaterContainerItem component;
        // vanilla peglimb/steel/peo check limb.body.skills.INT (patient). when treating someone
        // else, use the better of patient/applier so a skilled medic can install for a low-INT friend.
        int savedInt = -1;
        Skills patientSkills = null;
        if (healer != null && limb != null && limb.body != null && healer != limb.body
            && healer.skills != null && limb.body.skills != null) {
            patientSkills = limb.body.skills;
            savedInt = patientSkills.INT;
            if (healer.skills.INT > patientSkills.INT) {
                patientSkills.INT = healer.skills.INT;
            }
        }
        try {
            if (item.Stats.usableOnLimb) {
                item.Stats.useLimbAction(limb, item);
            } else if (item.TryGetComponent(out component)) {
                component.ApplyToLimb(limb);
            }
        } finally {
            if (healerIsHere) {
                applying_on_limb = previousLimb;
                applying_item = previousItem;
            }
            if (patientSkills != null && savedInt >= 0) {
                patientSkills.INT = savedInt;
            }
        }
    }

    public static Limb applying_on_limb = null;
    public static Item applying_item = null;

    static bool Prefix(PlayerCamera __instance, Item item) {
        applying_on_limb = __instance.selectedLimb;
        applying_item = item;
        if (Net.IsRunning) {

            if (!ItemSync.CheckIfBodyReachThisItem(item, __instance.body, 20f, true)) {
                PlayerCamera.main.DoAlert(Lang.Get("item_unreachable"));
                PlayerCamera.main.PlayUISound(PlayerCamera.UISoundType.Deny);
                return false;
            }

            if (DoApplyWoundItemChecks(__instance.body, __instance.selectedLimb, item)) {
                if (ItemSync.TryGetItemSyncInfo(item, out var isi)) {


                    if (log.verbose) log.l($"CLIENT: Sending ApplyWoundItem {__instance.selectedLimb.body.GetNetBody()} {Util.GetLimbIndex(__instance.selectedLimb)} {isi} ");



                    if (Net.IsClient) {
                        isi.SetIgnoreTimeForRoundTrip();
                    }


                    // request useLimbAction

                    var writer = Net.CreateWriter(NetmsgId.SERVER_PlayerCamera_ApplyWoundItem);

                    writer.Put(new LimbNetId(__instance.selectedLimb));
                    writer.Put(isi.syncId);

                    Net.Client_Send(DeliveryMethod.ReliableUnordered, writer);
                    // WRITER END;


                    if (Net.IsServer) {
                        // server triggers the useLimbAction inside the receiver of this
                        return false;
                    }

                }
            } else {
                // cuz i basically reimplemented the entire function
                return false;
            }

        }
        // only network client will get here, it will call the useLimbAction
        last_wounditem_user = Util.GetLocalBody();
        // solo / non-net path still needs applier INT when treating another body via wound view
        if (__instance.selectedLimb != null && __instance.body != null
            && __instance.selectedLimb.body != __instance.body) {
            // prefix returns true -> vanilla ApplyWoundItem runs; swap INT for that call.
            Body healer = __instance.body;
            Body patient = __instance.selectedLimb.body;
            if (healer.skills != null && patient.skills != null && healer.skills.INT > patient.skills.INT) {
                _pendingPatientSkills = patient.skills;
                _pendingSavedInt = patient.skills.INT;
                patient.skills.INT = healer.skills.INT;
            }
        }
        return true;
    }

    static Skills _pendingPatientSkills;
    static int _pendingSavedInt = -1;

    static void Postfix(PlayerCamera __instance) {
        applying_on_limb = null;
        applying_item = null;
        if (_pendingPatientSkills != null && _pendingSavedInt >= 0) {
            _pendingPatientSkills.INT = _pendingSavedInt;
            _pendingPatientSkills = null;
            _pendingSavedInt = -1;
        }
    }
}






[HarmonyPatch(typeof(Limb), nameof(Limb.FurBloodUpdate))]
public static class Limb_FurBloodUpdate_MultiplayerPatch {
    static void Postfix(Limb __instance) {
        if (__instance.body.bloodVolume <= 0 || __instance.body.totalBleedSpeed <= 0) {
            var mat = __instance.GetComponent<SpriteRenderer>().sharedMaterial;

            foreach (var item in __instance.GetComponentsInChildren<ParticleSystem>()) {
                if (item.name.Contains("BleedParticle")) { // bleeding particle
                    var emission = item.emission;
                    emission.rateOverTime = 0;
                }
            }
        }
    }
}


[HarmonyPatch(typeof(Limb), nameof(Limb.Dislocate))]
public static class Limb_Dislocate_MultiplayerPatch {

    static void Prefix(Limb __instance) {
        if (!__instance.dislocated && __instance.body.TryGetNetBody(out var pb)) {
            //pb.CameraShakeOverrideFunc(50f);
        }
    }

    public static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            ILGenerator generator,
            MethodBase __originalMethod) {
        var codes = instructions;

        codes = TranspilerHelpers.PatchShakers(codes, generator, __originalMethod);

        return codes;
    }
}


[HarmonyPatch(typeof(Limb), nameof(Limb.BreakBone))]
public static class Limb_BreakBone_MultiplayerPatch {

    static bool Prefix(Limb __instance) {
        if (__instance.dismembered) {
            // this is to prevent error that happens when Head is dismembered and a random number attempts to disfigure face in BreakBone 
            return false;
        }
        return true;
    }
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase __originalMethod) {
        var codes = instructions;

        codes = TranspilerHelpers.PatchShakers(codes, generator, __originalMethod);

        return codes;
    }
}



// cavetick swarms may cause broken bones
[HarmonyPatch(typeof(Limb), nameof(Limb.OnCollisionEnter2D))]
public static class Limb_OnCollisionEnter2D_MultiplayerPatch {
    public static Collision2D CurrentCollision = null;
    static bool Prefix(Limb __instance, Collision2D col) {
        if (!Net.IsRunning) return true;
        if (col.rigidbody != null && col.rigidbody.TryGetComponent(out SpiderHandler spider)) {
            return false;
        }
        CurrentCollision = col;

        if (__instance.IsBodyLocal()) {
            var go = col.gameObject;
            if (go != null && go.TryGetTracker(out var tracker)) {
                if (tracker.syncInfo.IsContactDangerous()) {
                    tracker.syncInfo.relaxed_combat_sync = true;
                    //tracker.syncInfo.SetIgnoreTimeForRoundTrip(0);
                }
            }
        }
        return true;
    }
    static void Postfix(Limb __instance) {
        CurrentCollision = null;
    }
}



[HarmonyPatch(typeof(Limb), nameof(Limb.ImpactDamage))]
public static class Limb_ImpactDamage_MultiplayerPatch {

    // ITS ACTUALLY ALREADY OVERRIDEN WITH THE SPOOFED fallShakeCooldown
    static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator, MethodBase __originalMethod) {
        var codes = instructions;

        codes = TranspilerHelpers.PatchShakers(codes, generator, __originalMethod);

        return codes;
    }

    public static void Force(Limb __instance, float force, Vector2 dir) {
        force_run = true;
        __instance.ImpactDamage(force, dir);
        force_run = false;
    }
    static bool force_run = false;

    public static bool last_impact_is_local_body = false;

    static bool Prefix(Limb __instance, float force, Vector2 dir) {
        last_impact_is_local_body = __instance.IsBodyLocal();
        var body = __instance.body;

        if (!last_impact_is_local_body) body.fallShakeCooldown = 1f;
        if (SharedMain.LocalWorldIsGenerating) return false;
        if (!Net.IsRunning) return true;

        if (!force_run) {


            if (__instance.TryGetNetBody(out var netBody)) {
                if (netBody.piggybacking_on != null) { // disable impact damage if piggybacking
                    return false;
                } else if (!netBody.IsPlayer) {// fuck it, just make npcs take damage to prevent unsyncability issues or idk what im doing rn
                    netBody.RollDamageRandom();
                    return true;
                }
            }


            if (!last_impact_is_local_body) { // its not me i dont control their physics, override, strip only sounds and effects from the function

                if (Net.IsServer) {
                    return false; // host receives the ImpactDamage request anyway
                }

                //OG: Limb.ImpactDamage
                var l = __instance;
                if (!(force > body.jumpSpeed)) {
                    return false; // i wanna override the og anyway
                }

                if (force > body.jumpSpeed * 1.66f) {
                    if (__instance.GetOrAddComponent<AnyDataContainerComponent>().SimpleCooldown("tuft", 0.4f)) {
                        body.DoFurTuft();
                    }
                }
                if (force > UnityEngine.Random.Range(body.jumpSpeed * 1.55f, body.jumpSpeed * 4.4f) * ((l.muscleHealth < 50f) ? 0.632f : 1f)) {
                    if (force > body.jumpSpeed * 2.6f) {
                        body.DoGoreSound();
                    }
                }
                Vector2 pos = (Vector2)l.transform.position + dir;
                ushort block = WorldGeneration.world.GetBlock(pos);
                if ((float)(int)block > 0f) {
                    Sound.Play(WorldGeneration.world.RandomStepSound(WorldGeneration.world.GetBlockInfo(block).stepsound), pos);
                }
                if (force > 3f && body.soundCooldown <= 0f) {
                    body.soundCooldown = 0.25f;
                    Sound.Play($"bodyFall{UnityEngine.Random.Range(1, 6)}", l.transform.position);
                }
                return false;
            }
        }


        if (__instance.TryGetNetBody(out var nb)) {
            nb.RollDamageRandom();
        }

        return true;
    }

    static void Postfix(Limb __instance, float force, Vector2 dir) {
        if (!Net.IsRunning) return;

        if (!force_run && __instance.IsBodyLocal() && Util.IsWorldGenerated()) {
            var body = __instance.body;

            //OG: Limb.ImpactDamage
            if (!(force > body.jumpSpeed)) {
                force_run = false;
                return;
            }

            if (body.TryGetNetBody(out var nb)) {
                nb.SetNetHealthSyncIgnoreTime();
                if (nb.piggybacking_on) { // disable impact damage if piggybacking
                    force_run = false;
                    return;
                }
                // listen-server host already applied the hit locally; clients never see it without this.
                if (Net.IsServer) {
                    MedicalSync.Server_QueueSendCharacterHealth(nb, true);
                }
            }

            if (Net.IsClient && !Net.IsServer) {
                // pure client: tell server about this
                var writer = Net.CreateWriter(NetmsgId.PlayerImpactDamage);

                writer.Put((byte)Util.GetLimbIndex(__instance));
                writer.Put(force);
                writer.Put(dir);
                GameObject hitFrom = Limb_OnCollisionEnter2D_MultiplayerPatch.CurrentCollision != null ? Limb_OnCollisionEnter2D_MultiplayerPatch.CurrentCollision.gameObject : null;

                writer.Put(AnyObjectNetId.GetNetIdFromGameObject(hitFrom));


                Net.Client_Send(DeliveryMethod.ReliableOrdered, writer);
#if DEBUG
                Plugin.log.LogInfo($"Sending PlayerImpactDamage  {force} {dir}  ");
#endif

                // WRITER END;
            }

        }
        force_run = false;

    }

}





















internal class MedicalSync : CasualtiesTogetherSingleton {
    static bool stolenformp_lastHeartBeating = false;
    static readonly Dictionary<knetid, CharacterHealthStateSyncPacket> HeldHealth = new Dictionary<knetid, CharacterHealthStateSyncPacket>();
    static readonly List<knetid> HeldHealthDone = new List<knetid>();

    // latest body snapshot per id. applied once this client is in the game and that body exists. no expiry.
    static readonly HashSet<knetid> ForceHeld = new HashSet<knetid>();

    internal static void HoldHealth(knetid id, CharacterHealthStateSyncPacket health, bool force = false) {
        if (force)
            ForceHeld.Add(id);
        if (KrokV5Optimization.FixInvSync.InGame() && NetBody.TryGetNetBodyFromId(id, out NetBody nb) && nb.body != null) {
            bool confirm = force || ForceHeld.Remove(id);
            health.Apply(nb, confirm);
            return;
        }
        HeldHealth[id] = health;
    }

    internal static void FlushHeldHealth() {
        if (!Util.IsInWorld()) {
            HeldHealth.Clear();
            ForceHeld.Clear();
            return;
        }
        if (!KrokV5Optimization.FixInvSync.InGame() || HeldHealth.Count == 0)
            return;
        HeldHealthDone.Clear();
        foreach (KeyValuePair<knetid, CharacterHealthStateSyncPacket> pair in HeldHealth) {
            if (!NetBody.TryGetNetBodyFromId(pair.Key, out NetBody nb) || nb.body == null)
                continue;
            pair.Value.Apply(nb, ForceHeld.Remove(pair.Key));
            HeldHealthDone.Add(pair.Key);
        }
        for (int i = 0; i < HeldHealthDone.Count; i++)
            HeldHealth.Remove(HeldHealthDone[i]);
    }

    public static bool IsRefusingHelp(Body b) {
        return !b.aboveMedicalCutoff && b.conscious;
    }

    void UpdateCPREffects() {
        if (PlayerCamera.main != null && NetBody.TryGetLocalNetBody(out var locNb)) {

            var imPacientOfCPR = CPRHandler.IsCPRBeingPerformedOnThisBody(locNb, out var plr);

            if (imPacientOfCPR && locNb.body.IsRagdolling() && locNb.body.moveDir == Vector2.zero && !PlayerCamera.main.wantsJumpInput) {
                locNb.body.Ragdoll(); // make player stay ragdolling
            }

            //realistically this shouldn't show on ECG, but I think it's cool for visualization
            //i specifically won't want to do this for health panel ECG because of it
            var consciousnessECG = PlayerCamera.main.consciousnessECG;
            if (consciousnessECG != null && consciousnessECG.active) {

                consciousnessECG.followBody = !imPacientOfCPR;

                if (plr != null) {
                    consciousnessECG.writeHeight = KM.Clamp11(locNb.body.GetECGHeight(Mathf.Min(0.1f, Time.unscaledDeltaTime) - 0.028f) - plr.netBody.cprPress);
                }
            }
        }
    }

    internal static ECGVisualizer woundview_ecg = null;
    void LateUpdate() {

        UpdateCPREffects();

        if (!Util.IsInWoundView()) {
            stolenformp_lastHeartBeating = false;
            return;
        }

        // override woundview stuff

        var body = WoundView.view.body;

        // stop the breath sound when theyre dead 
        if (body) {
            var alert_and_breath_audio = WoundView.view.GetComponent<AudioSource>();
            bool antidispersion = false;

            try {// override ecg
                if (woundview_ecg == null) {
                    woundview_ecg = WoundView.view.gameObject.GetComponentInChildren<ECGVisualizer>(true);
                }
                var oldfollowbody = woundview_ecg.followBody;
                if (body.IsBodyLocal()) {
                    woundview_ecg.followBody = true;
                } else {
                    woundview_ecg.followBody = false;
                    Beat(body);
                    woundview_ecg.writeHeight = body.GetECGHeight(woundview_ecg.timeToUpdate - 0.028f);
                }
                if (woundview_ecg.followBody != oldfollowbody) { // reset the ecg screen
                    for (int j = 0; j < woundview_ecg.width; j++) {
                        for (int k = 0; k < woundview_ecg.height; k++) {
                            Color32 color = woundview_ecg.pixelGrid[j, k];
                            color.a = 0;
                            woundview_ecg.pixelGrid[j, k] = color;
                        }
                    }
                }
            } catch (Exception e) {
                log.error("WOUNDVIEW ECG OVERRIDE: " + e.ToString());
            }


            if (!body.alive) {
                stolenformp_lastHeartBeating = false;
                Util.WoundViewShowAlertText(Lang.Get("wv_deceased"));
            } else {
                {
                    if (stolenformp_lastHeartBeating && body.inCardiacArrest) {
                        stolenformp_lastHeartBeating = false;
                        if (!Util.IsUnchipped() && !body.IsBodyLocal()) {
                            Sound.Play("flatline", Vector2.zero, twoDimensional: true, pitchShift: false, null, 0.8f, 1f, noReverb: true, ignoreMixer: true);
                        }
                    }
                    stolenformp_lastHeartBeating = !(body.inCardiacArrest);
                }

                if (SharedMain.CheckIfDispersionPunishmentProtocolRuleIsActive()) {
                    var targetplr = ScavPlayer.LocalPlayer;
                    if (UIInGame.SpectatorModeActive && body.TryGetNetBody(out var pb)) {
                        targetplr = pb.plr;
                    }
                    if (Util.IsBodyLocal(body) && targetplr != null) {


                        if (SharedMain.CheckIfShouldActivateDispersionPunishmentProtocol(targetplr, out var max_recorded_dist, out var count_plrs_in_range, out var required_count_plrs_in_range)) {
                            var thing = (int)Time.unscaledTime % 3;

                            antidispersion = true;

                            string res;
                            switch (thing) {
                                case 0:
                                res = Lang.Get("healthchipalert_antidispersion1");
                                break;
                                case 1:
                                res = Locale.GetOther("healthchipradalert2"); // punishment protocol active 
                                break;
                                case 2:
                                res = Lang.Get("healthchipalert_antidispersion3");
                                break;
                                default:
                                res = Locale.GetOther("healthchipradalert2"); // punishment protocol active 
                                break;
                            }

                            Util.WoundViewShowAlertText(res);
                        } else {
                            if (!Util.WoundViewAlertIsShown()) {
                                if (
                                    //(NetPlayer.BodyToPlayerDict.Count > 4 && (float)count_plrs_in_range < Mathf.Max(1f, (float)required_count_plrs_in_range * 0.9f - 1f)) ||
                                    (
                                        max_recorded_dist > Util.MetersToTiles(Multiplayer.rules.ScatterPunishDistance) * 0.8f //mathf.Clamp((10 - NetPlayer.BodyToPlayerDict.Count) * 0.1f, 0.7f,0.95f)
                                    )
                                ) {
                                    var thing = (int)Time.unscaledTime % 2;

                                    string res;
                                    switch (thing) {
                                        case 0:
                                        res = Lang.Get("healthchipalert_antidispersion_warn"); // peer signal is weak 
                                        break;
                                        case 1:
                                        default:
                                        res = Lang.Get("healthchipalert_antidispersion3"); // stay together 
                                        break;
                                    }

                                    Util.WoundViewShowAlertText(res);
                                }
                            }
                        }
                    }
                }


            }

            alert_and_breath_audio.volume = (body.alive || antidispersion) ? 1 : 0;

        }

    }


    public static bool TryGetPlayerAndLimb(knetid playerId, byte limbId, out NetBody nb, out Limb limb) {
        if (ScavPlayer.TryGetPlayerAndNetBodyFromClientId(playerId, out var plr, out nb) && limbId < nb.body.limbs.Count()) {
            limb = nb.body.limbs[limbId];
            return true;
        }
        limb = null;
        return false;
    }
    public static bool TryGetNetBodyAndLimb(knetid netBodyId, byte limbId, out NetBody nb, out Limb limb) {
        if (NetBody.TryGetNetBodyFromId(netBodyId, out nb) && limbId < nb.body.limbs.Count()) {
            limb = nb.body.limbs[limbId];
            return true;
        }
        limb = null;
        return false;
    }


    public static bool Server_CheckCanHealerUseItemForLimb(knetid healer_CId, knetid target_bodyNetId, byte limb_id, knetid item_syncid, out ScavPlayer healersci, out NetBody target_nb, out SyncInfo item_si) {
        healersci = null;
        target_nb = null;
        item_si = null;

        var intrdist = SharedMain.max_player_interaction_distance * 2.5f;

        var res = ScavPlayer.TryGetPlayerAndBodyFromClientId(healer_CId, out healersci, out var healerbody) && healerbody.conscious &&
                TryGetNetBodyAndLimb(target_bodyNetId, limb_id, out target_nb, out var targetlimb) &&
                NetObjectRegistry.TryGetSyncInfo(item_syncid, out item_si) && item_si.IsItem() && (item_si.item.Stats.usableOnLimb) &&
                ItemSync.CheckIfBodyReachThisItem(item_si.item, healerbody, intrdist, false) &&
                Util.DoFullInteractionCheck(healerbody, target_nb.body, false, intrdist, false);

        return res;
    }




    // a client copy of someone else's body. the host is the sim. this machine only displays it.
    internal static bool IsPuppet(Body body) {
        if (!Net.IsRunning || Net.IsServer || body == null || Util.IsBodyLocal(body))
            return false;
        return body.TryGetNetBody(out _);
    }

    static readonly Action<Body, float> SetBleedRate = OpenFloat("bleedingSpeedMultiplier");
    static readonly Action<Body, float> SetClot = OpenFloat("bleedClottingSpeed");
    static readonly Action<Body, float> SetLimbHeal = OpenFloat("hungerLimbHealCurrent");
    static readonly Action<Body, string> SetBreathReadout = OpenString("respiratoryRateReadout");

    static Action<Body, float> OpenFloat(string property) {
        return (Action<Body, float>)Delegate.CreateDelegate(typeof(Action<Body, float>), AccessTools.PropertySetter(typeof(Body), property));
    }

    static Action<Body, string> OpenString(string property) {
        return (Action<Body, string>)Delegate.CreateDelegate(typeof(Action<Body, string>), AccessTools.PropertySetter(typeof(Body), property));
    }

    // breathing and totalBleedSpeed are not in the health packet. HandleBody derives them,
    // and the off-screen marker treats a stale false breath as dying.
    internal static void Present(Body body) {
        if (body == null)
            return;
        body.breathing = body.alive && body.respiratoryRate > 10f;
        // HandlePeriodicChecks writes these. a puppet skips it, so limb bleed liters stayed at 0
        // and the heal rate the muscle number was drifting against stayed at 0.
        float viscosity = body.bloodViscosity;
        SetClot(body, 0.025f * Mathf.Clamp01(Body.Remap(viscosity, -100f, 0f, 0f, 1f)) * Mathf.Clamp01(1f - body.venomCurrent / 20f));
        SetBleedRate(body, (0.01f + Mathf.Clamp01(Body.Remap(viscosity, -100f, 0f, 0.01f, 0f))) * WorldGeneration.GetRunSettingFloat("bleedrate"));
        if (body.hungerLimbHeal != null)
            SetLimbHeal(body, body.hungerLimbHeal.Evaluate(body.hunger));
        body.curAdrenaline = Mathf.MoveTowards(body.curAdrenaline, body.adrenaline, Time.deltaTime * 5f);
        body.bloodPressureReadout = Mathf.RoundToInt(body.bloodPressure) + "/" + Mathf.RoundToInt(body.bloodPressure * 0.66f);
        SetBreathReadout(body, Mathf.RoundToInt(body.respiratoryRate * 0.25f) + "/m");
        float bleed = 0f;
        float pain = 0f;
        Limb[] limbs = body.limbs;
        if (limbs != null) {
            float adrenaline = body.curAdrenaline * 0.5f;
            for (int i = 0; i < limbs.Length; i++) {
                Limb limb = limbs[i];
                if (limb == null || limb.dismembered)
                    continue;
                bleed += limb.bleedAmount * limb.bleedSpeedMult * (limb.blockedBleeding ? 0f : 1f);
                float p = limb.pain - adrenaline;
                if (p > pain)
                    pain = p;
            }
        }
        bleed += Mathf.Clamp(body.internalBleeding, 0f, 25f) * 0.0057f;
        bleed -= body.bloodRegenSpeed;
        if (bleed < 0f)
            bleed = 0f;
        body.totalBleedSpeed = bleed;
        if (body.skills != null)
            pain *= 1f - body.skills.RESFrom10 * 0.025f;
        if (pain < 0f)
            pain = 0f;
        body.averagePain = pain;
        // HandlePeriodicChecks derives this. a puppet never runs it, so the wound view stayed at 0.
        float immunity = 100f
            + (body.hunger - 70f) * 0.75f
            + (body.thirst - 60f) * 0.3f
            + (body.energy - 60f) * 0.2f
            + (body.temperature - 37f) * 8f
            + (body.bloodVolume - 100f) * 0.2f
            - Mathf.Max(0f, body.dirtyness - 50f)
            - body.sicknessAmount * 0.8f
            - body.radiationSickness * 0.5f;
        if (body.antibioticImmunityTime > 0f)
            immunity += 70f;
        body.immunity = Mathf.Clamp(immunity, 0f, 200f);
        if (body.immunityInfectionSpeed != null)
            body.curImmunityMult = body.immunityInfectionSpeed.Evaluate(body.immunity);
    }

    // Limb.Update heals, clots, and rewrites pain on top of the snapshot. the host already did that.
    // keep the shader and the drip, which are the only reason that update has to run here.
    internal static void PaintLimb(Limb limb) {
        if (limb == null || limb.body == null)
            return;
        Material mat = LimbMat.GetValue(limb) as Material;
        if (mat != null) {
            bool prosthetic = limb.prostheticInfo.hasProsthetic;
            mat.SetFloat("_SkinDamage", 100f - limb.skinHealth);
            mat.SetFloat("_MuscleDamage", (100f - limb.muscleHealth) * (prosthetic ? 10f : 1f));
            mat.SetFloat("_InfectionPercent", limb.infectionAmount * 0.01f);
            mat.SetFloat("_SnowAmount", Mathf.Max(limb.body.snowAmount, limb.body.dirtyness * 0.01f));
            mat.SetFloat("_Dirtyness", Mathf.Clamp01(limb.body.dirtyness * 0.02f));
            mat.SetFloat("_Pain", Mathf.Clamp01(limb.pain * 0.01f - limb.body.adrenaline * 0.005f));
        }
        float wet = limb.body.wetness * 0.01f;
        var drip = (ParticleSystem.EmissionModule)LimbDrip.GetValue(limb);
        drip.rateOverTime = wet * wet * (float)LimbDripRand.GetValue(limb);
    }

    static readonly FieldInfo LimbMat = AccessTools.Field(typeof(Limb), "mat");
    static readonly FieldInfo LimbDrip = AccessTools.Field(typeof(Limb), "dripEmmis");
    static readonly FieldInfo LimbDripRand = AccessTools.Field(typeof(Limb), "randDripMult");

    // stock advances heartProg inside HandleBody, then GetECGHeight multiplies by randomFibrillationVariation.
    // both stay at 0 on a puppet, so the monitor is a flat line at the baseline.
    internal static void Beat(Body body) {
        if (body == null)
            return;
        if (body.randomFibrillationVariation <= 0f)
            body.randomFibrillationVariation = 1f;
        if (body.heartRate <= 0f)
            return;
        body.heartProg += Time.unscaledDeltaTime * body.heartRate / 60f;
        if (body.heartProg <= 1f)
            return;
        if (body.heartProg > 1.2f)
            body.heartProg = 1.2f;
        body.heartProg -= 1f;
        if (body.fibrillationProgress > 40f) {
            float span = (body.fibrillationProgress - 40f) / 150f;
            body.randomFibrillationVariation = 1f + UnityEngine.Random.Range(0f - span, span);
        } else {
            body.randomFibrillationVariation = 1f;
        }
    }

    // clients inside this player's view circle, plus the owner. the owner always
    // needs the authoritative copy. everyone else waits for the one-a-second walk.
    static readonly List<knetid> _healthNear = new List<knetid>(8);
    static int _farHealthCursor;
    static float _farHealthWait;

    static void FillHealthNear(NetBody nb) {
        _healthNear.Clear();
        if (nb == null || nb.body == null)
            return;
        Vector2 at = nb.body.transform.position;
        knetid owner = nb.plr != null ? nb.plr.playerId : default;
        bool haveOwner = nb.plr != null;
        // lab disables CullWorld; camera/view circles are unreliable there. send near health to everyone.
        bool lab = WorldGeneration.world != null && WorldGeneration.world.biomeDepth == 11;
        IReadOnlyList<knetid> clients = ServerMain.AllClientIdsExceptHost;
        for (int i = 0; i < clients.Count; i++) {
            knetid id = clients[i];
            if (haveOwner && id.id == owner.id) {
                _healthNear.Add(id);
                continue;
            }
            if (lab) {
                _healthNear.Add(id);
                continue;
            }
            if (ScavPlayer.TryGetPlayerFromClientId(id, out ScavPlayer viewer) && viewer != null && SyncStep.Sees(viewer, at))
                _healthNear.Add(id);
        }
    }

    // one player, every client, once a second. a client asking for its own far set
    // would unicast this same snapshot once per viewer.
    static void BroadcastOnePlayerHealth() {
        int count = NetBody.all_instances.Count;
        if (count == 0)
            return;
        for (int n = 0; n < count; n++) {
            if (_farHealthCursor >= count)
                _farHealthCursor = 0;
            NetBody nb = NetBody.all_instances[_farHealthCursor];
            _farHealthCursor++;
            if (nb == null || nb.body == null || !nb.IsPlayer)
                continue;
            SendHealth(nb, false, ServerMain.AllClientIdsExceptHost, false);
            return;
        }
    }

    public static void Server_SendCharacterHealth(NetBody nb, bool force = false) {
        if (nb == null || nb.body == null)
            return;
        if (!(force || MedicalSync.CanSyncHealth())) {
            return;
        }

        // creatures stay on the full list. a player goes to the people who can see them.
        if (!nb.IsPlayer) {
            SendHealth(nb, force, ServerMain.AllClientIdsExceptHost, true);
            return;
        }
        FillHealthNear(nb);
        if (_healthNear.Count == 0) {
            return;
        }
        SendHealth(nb, force, _healthNear, true);
    }

    static void SendHealth(NetBody nb, bool force, IReadOnlyList<knetid> viewers, bool consumeConfirm) {
        if (viewers == null || viewers.Count == 0)
            return;

        var health = new CharacterHealthStateSyncPacket();
        health.Write(nb.body);

        var writer = Net.CreateWriter(NetmsgId.CLIENT_HealthSync);

        writer.Put(nb.netId);
        writer.Put(health);
        // the slow broadcast must not eat a confirm meant for the owner's fast packet.
        bool confirm = consumeConfirm && nb.healthConfirm;
        writer.Put(confirm);
        if (confirm)
            nb.healthConfirm = false;

        bool offMain = OffMain.SendServer(force ? DeliveryMethod.ReliableUnordered : DeliveryMethod.Unreliable, writer, sizeof(NetmsgId), viewers);
        if (!offMain) {
            writer.CompressWriter();
            Net.Server_SendToClients(force ? DeliveryMethod.ReliableUnordered : DeliveryMethod.Unreliable, writer, clientIds: viewers);
        }

        // WRITER END;
    }

    // where its not really important to send character health right now and doesnt even matter if it arrives

    static Queue<NetBody> server_tosend_queue = new Queue<NetBody>();
    public static void Server_QueueSendCharacterHealth(NetBody nb, bool force = false) {
        Con.ConFailIfNetworkIsRunningAndIsClient();

        if (force || (MedicalSync.CanSyncHealth() && !nb._SERVER_healthsync_skip_frame)) {
            if (force)
                nb.healthConfirm = true;
            nb._SERVER_healthsync_skip_frame = true;
            server_tosend_queue.Enqueue(nb);

        }
    }

    // push host health with confirm so owners keep trader bites / host-applied damage.
    public static void ForceHealth(NetBody nb) {
        if (nb == null || nb.body == null || !Net.IsServer) {
            return;
        }
        nb.healthConfirm = true;
        Server_SendCharacterHealth(nb, true);
    }



    public static bool CanSyncHealth() {
        if (ServerMain._DEV_ENABLE_HP_SYNC) {
            return true;
        }
        return false;
    }









    // health is server-authoritative,  this means client also listens about what it should feel,  client only does physics impacts
    static int _mischealthsync_cur_body = 0;
    static int _healthsync_cur_body = 0;
    private IEnumerator HealthUpdateSyncClients() {

        if (Util.IsWorldGenerated() && Net.IsRunning && MedicalSync.CanSyncHealth()) {

            { // shouldnt be here but whatever i needed to sync the painkiller state
                var tosync = new List<NetBody>();
                int bytecounter = 0;

                LiteNetLib.Utils.NetDataWriter writer;

                // SYNC MISC STATES LIKE PAINKILLER 
                {

                    int fullpacksize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(CharacterHealthPainkillerStateSyncPacket)) + 8 + 2;


                    writer = Net.CreateWriter(NetmsgId.CLIENT_HealthPainkillerSync);

                    while (true) {

                        var dobreak = false;
                        if (_mischealthsync_cur_body >= NetBody.all_instances.Count()) {
                            _mischealthsync_cur_body = 0;
                            dobreak = true;
                        }
                        if (bytecounter + fullpacksize >= 1000) {
                            // next packet will go beyond max udp packet size
                            dobreak = true;
                        }

                        if (dobreak) {

                            timer_HealthUpdateSyncClients = -5;
                            yield return null;
                            tosync.RemoveAll(x => x.body == null);

                            // send the packet
                            if (tosync.Count > 0) {

                                writer.SetPosition(sizeof(NetmsgId)); // set position to 0 (i am reusing same writer for multiple packets)

                                writer.Put(tosync[0].netId);
                                writer.Put(new CharacterHealthPainkillerStateSyncPacket(tosync[0].body));
                                for (int i = 1; i < tosync.Count; i++) {
                                    writer.Put(true);
                                    writer.Put(tosync[i].netId);
                                    writer.Put(new CharacterHealthPainkillerStateSyncPacket(tosync[i].body));
                                }
                                writer.Put(false);

                                Net.Server_SendToClients(DeliveryMethod.Unreliable, writer, clientIds: ServerMain.AllClientIdsExceptHost);

                                bytecounter = 0;
                                tosync.Clear();
                            }


                            break;
                        }

                        var nb = NetBody.all_instances[_mischealthsync_cur_body];
                        _mischealthsync_cur_body++;

                        if (nb._SERVER_healthsync_skip_frame || nb.body == null || !nb.body.TryGetComponent<Painkillers>(out var _)) {
                            continue;
                        }

                        tosync.Add(nb);
                        bytecounter += fullpacksize;

                        yield return null; // wait a frame
                    }

                    // WRITER END;

                }
            }


            while (true) {
                if (_healthsync_cur_body >= NetBody.all_instances.Count()) {
                    _healthsync_cur_body = 0;
                    break;
                }

                var npc = NetBody.all_instances[_healthsync_cur_body];
                _healthsync_cur_body++;

                if (npc._SERVER_healthsync_skip_frame) {
                    npc._SERVER_healthsync_skip_frame = false;
                    _healthsync_cur_body++;
                    continue;
                }
                if (!npc.body.alive) {
                    npc._SERVER_healthsync_skip_frame = !npc._SERVER_healthsync_skip_frame;
                }

                Server_SendCharacterHealth(npc);

                yield return null;
            }

        }


        yield return null;

        timer_HealthUpdateSyncClients = 0;
    }








    private void Start() {

    }

    public const float SyncFrequencyHealth = 0.9124532513f;

    public float timer_HealthUpdateSyncClients = 0;
    protected void Update() {
        if (Net.IsClient) {
            FlushHeldHealth();
            return;
        }

        if (server_tosend_queue.Count > 0) {
            var nb = server_tosend_queue.Dequeue();
            if (nb != null) {
                nb._SERVER_healthsync_skip_frame = true;
                Server_SendCharacterHealth(nb, true);
            }
        }

        // one player to every client, once a second. viewers who can see them also get the fast walk.
        if (Util.IsWorldGenerated() && CanSyncHealth()) {
            _farHealthWait += Time.unscaledDeltaTime;
            if (_farHealthWait >= 1f) {
                _farHealthWait = 0f;
                BroadcastOnePlayerHealth();
            }
        }

        timer_HealthUpdateSyncClients += Time.unscaledDeltaTime;

        if (timer_HealthUpdateSyncClients > SyncFrequencyHealth) {
            timer_HealthUpdateSyncClients = -2 * NetBody.all_instances.Count;
            StartCoroutine(HealthUpdateSyncClients());
        }
    }
































    [ClientReceiver((byte)NetmsgId.CLIENT_HealthPainkillerSync)]
    static void ClientReceiver__HealthPainkillerSync(knetid _, LiteNetLib.Utils.NetDataReader reader) {

        reader.Get(out knetid who);
        reader.Get(out CharacterHealthPainkillerStateSyncPacket health);
        if (NetBody.TryGetNetBodyFromId(who, out var nb)) {
            health.Apply(nb.body);
        }

        while (true) {
            reader.Get(out bool next);
            if (next) {
                reader.Get(out knetid who1);
                reader.Get(out CharacterHealthPainkillerStateSyncPacket health1);

                if (NetBody.TryGetNetBodyFromId(who1, out var nb1)) {
                    health1.Apply(nb1.body);
                }
            } else {
                break;
            }
        }

    }





    [ClientReceiver((byte)NetmsgId.CLIENT_HealthSync)]
    static void ClientReceiver__HealthSync(knetid _, LiteNetLib.Utils.NetDataReader reader) {

        reader = reader.DecompressReader();

        reader.Get(out knetid NPC_ID);

        reader.Get(out CharacterHealthStateSyncPacket health);
        bool confirm = false;
        if (reader.AvailableBytes >= 1)
            reader.Get(out confirm);
        HoldHealth(NPC_ID, health, confirm);

    }



    [ClientReceiver((byte)NetmsgId.CLIENT_VomiterVomit)]
    static void ClientReceiver__VomiterVomit(knetid _, LiteNetLib.Utils.NetDataReader reader) {

        reader.Get(out knetid who);
        reader.Get(out bool isblood);

        if (ScavPlayer.GetBodyFromClientId(who) is var body && body != null) {
            Vomiter_Vomit_MultiplayerPatch.ForceNoWarning(body.vomiter, isblood);
        }

    }














    [ServerReceiver((byte)NetmsgId.SERVER_PlayerCamera_WoundSpecialAction)]
    static void ServerReceiver_WoundSpecialAction(knetid clientId, LiteNetLib.Utils.NetDataReader reader) {

        if (!CanSyncHealth()) {
            return;
        }

        reader.Get(out LimbNetId target_limb);

        if (
            ScavPlayer.TryGetPlayerAndBodyFromClientId(clientId, out var healer, out var healerbody) && healer.body.conscious &&
            target_limb.TryGetNetBodyAndLimbSafe(out var target_pb, out var limb)
        ) {
            var targetbody = target_pb.body;
            if (healerbody != targetbody) {
                if (!KM.DistanceCheck(healer.body, targetbody, SharedMain.max_player_interaction_distance * 1.3f)) {
                    return;
                }
                if (!Util.AccurateRaycastInteractionCheckObstruction(healer.body, targetbody, false)) {
                    return;
                }
            }

            if (!healer.IsLocal) {
                PlayerCamera_WoundSpecialAction_MultiplayerPatch.OG_WoundSpecialAction(healer.body, limb);
            }

            log.devevent($"S: WoundSpecialAction {healer} -> {target_limb}   ", limb.transform.position);

            Server_QueueSendCharacterHealth(target_pb);

        } else {
            log.sus($"{DebugHelp.GetPlayerFullDebugString(clientId)} WoundSpecialAction on an invalid limb");
        }


    }






    [ServerReceiver((byte)NetmsgId.SERVER_PlayerCamera_ApplyWoundItem)]
    static void ServerReceiver_ApplyWoundItem(knetid clientId, LiteNetLib.Utils.NetDataReader reader) {

        if (!CanSyncHealth()) {
            return;
        }

        reader.Get(out LimbNetId targetlimb);
        reader.Get(out knetid item_syncid);

        if (
            ScavPlayer.TryGetPlayerAndNetBodyFromClientId(clientId, out var healer, out var healer_nb) && healer.body.conscious &&
            targetlimb.TryGetNetBodyAndLimbSafe(out var target_nb, out var limb) &&
            ItemSync.TryGetItemSyncInfo(item_syncid, out var isi)
        ) {

#if !RELEASE // these are for verbose output why shit gets denied
            // all of this gets checked in the DoApplyWoundItemChecks
            if (healer_nb != target_nb) {
                if (!KM.DistanceCheck(healer.body, target_nb.body, SharedMain.max_player_interaction_distance * 1.3f)) {
                    Plugin.log.LogWarning($"Server receives: PlayerCamera.ApplyWoundItem FAILED: TOO FAR {healer} -> {targetlimb} {isi}  ");
                    return;
                }
                if (!Util.AccurateRaycastInteractionCheckObstruction(healer.body, target_nb.body, false)) {
                    Plugin.log.LogWarning($"Server receives: PlayerCamera.ApplyWoundItem FAILED: OBSTRUCTED {healer} -> {targetlimb} {isi}  ");
                    return;
                }
            }
#endif 

            // but this is needed here
            if (!ItemSync.CheckIfBodyReachThisItem(isi, healer.body, 20f, true)) {
                Plugin.log.LogWarning($"Server receives: PlayerCamera.ApplyWoundItem FAILED: CANT REACH {healer} -> {targetlimb} si:{isi}  ");
                return;
            }


            if (PlayerCamera_ApplyWoundItem_MultiplayerPatch.DoApplyWoundItemChecks(healer.body, limb, isi.item)) {

                bool removingProsthetic = limb.HasProsthetic() && Item_DoAmputate_MultiplayerPatch.IsAmputateTool(isi.item);

                void FinishApply() {
                    string beforeUse = Chat.CaptureItem(isi.item);
                    // tell everyone to use this item (so that visuals and sounds apply)
                    var writer = Net.CreateWriter(NetmsgId.CLIENT_PlayerCamera_ApplyWoundItem_Relay);

                    writer.Put(clientId);
                    writer.Put(targetlimb);
                    writer.Put(item_syncid);
                    // the item can be spent before an observer reads the relay.
                    writer.Put(WoundItemVisualId(isi.item));

                    if (log.verbose) log.l($"Server receives: PlayerCamera.ApplyWoundItem {healer.playerName} -> {targetlimb} si:{isi}  ");

                    Net.Server_SendToClients(DeliveryMethod.ReliableUnordered, writer, clientIds: ServerMain.GetListOfClientIdsExceptThisAndHost(clientId));
                    // WRITER END;


                    MinigameBase_StartMinigame_MultiplayerPatch.ignore_next_mgstart_cuz_its_not_me = !Util.IsBodyLocal(healer.body);
                    //OG: PlayerCamera.ApplyWoundItem
                    PlayerCamera_ApplyWoundItem_MultiplayerPatch.ForceApplyWoundItem(healer.body, limb, isi.item);
                    MinigameBase_StartMinigame_MultiplayerPatch.ignore_next_mgstart_cuz_its_not_me = false;



                    // prosthetic removal is instant Dismember - force a confirm health push so clients drop the limb promptly
                    if (removingProsthetic) {
                        ForceHealth(target_nb);
                    } else {
                        Server_QueueSendCharacterHealth(target_nb);
                    }

                    if (healer_nb != target_nb && target_nb.plr != null && isi.item != null) {
                        if (removingProsthetic)
                            Chat.LogMedical(healer, target_nb.plr, "cut", isi.item, beforeUse);
                        else if (!Item_DoAmputate_MultiplayerPatch.IsAmputateTool(isi.item) && !Chat.IsSyringe(isi.item))
                            Chat.LogMedical(healer, target_nb.plr, Chat.CountsAsInjection(isi.item) ? "injected" : "applied", isi.item, beforeUse);
                    }
                }

                bool askConsent = removingProsthetic
                    && healer_nb != target_nb
                    && target_nb.IsPlayer
                    && target_nb.plr != null
                    && target_nb.body != null
                    && target_nb.body.conscious;
                if (askConsent) {
                    ServerMain.PromptPlayer(target_nb.plr, "PROSTHETIC_REMOVE",
                        $"<body:{healer_nb.netId}> wants to remove your prosthetic.",
                        "Allow this?",
                        (answer) => {
                            if (answer == 0) {
                                if (isi.go == null || limb == null || !limb.HasProsthetic()) {
                                    healer.Server_DoAlertSingle($"<bodyc:{target_nb.netId}> <key:giveitem_noitem>.");
                                    return;
                                }
                                FinishApply();
                                healer.Server_DoAlertSingle($"<bodyc:{target_nb.netId}> <key:accepted>.");
                            } else {
                                healer.Server_DoAlertSingle($"<bodyc:{target_nb.netId}> <key:declined>.");
                            }
                        });
                } else {
                    FinishApply();
                }


            } else {

                Plugin.log.LogWarning($"Server receives: PlayerCamera.ApplyWoundItem FAILED {healer} -> {targetlimb} {isi}  ");
            }
        }


    }

    static string WoundItemVisualId(Item item) {
        // bulbskin only wraps while a use is left.
        return item != null && item.id == "bulbskin" && item.condition <= 0f ? string.Empty : item != null ? item.id : string.Empty;
    }

    [ClientReceiver((byte)NetmsgId.CLIENT_PlayerCamera_ApplyWoundItem_Relay)]
    static void ClientReceiver__ApplyWoundItem_Relay(knetid _, LiteNetLib.Utils.NetDataReader reader) {

        reader.Get(out knetid who_clientId);
        reader.Get(out LimbNetId targetlimb);
        reader.Get(out knetid item_syncid);

        // the healer and the host already ran the treatment. observers only need the wrap.
        if (ScavPlayer.LocalPlayer != null && ScavPlayer.LocalPlayer.playerId == who_clientId)
            return;

        string itemId = null;
        if (!reader.EndOfData)
            itemId = reader.GetString();
        else if (ItemSync.TryGetItemSyncInfo(item_syncid, out var si) && si.item != null)
            itemId = WoundItemVisualId(si.item);

        if (targetlimb.TryGetNetBodyAndLimbSafe(out NetBody wrapBody, out Limb limb) && limb != null)
            BandageWrap.Show(limb, itemId);
    }




















}