using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteEntitySystem;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;

namespace Together;




[HarmonyPatch(typeof(Item), nameof(Item.OnCollisionEnter2D))]
public static class Item_OnCollisionEnter2D_MultiplayerPatch {
    // stock plays "drop" + tile step whenever relativeVelocity > 3. break-loot FreshItemDrop
    // floats with low gravity, and client pose pastes re-enter Ground every sync tick, so the
    // SFX machine-guns while the item sits near a tile. mute the float window; rate-limit the rest.
    const float CooldownSeconds = 0.35f;
    const float ItemVsItemMinSpeed = 20f;
    static readonly Dictionary<int, float> NextSound = new Dictionary<int, float>();
    static readonly List<int> Stale = new List<int>();

    public static bool Prefix(Item __instance, Collision2D collision) {
        if (!Net.IsRunning || __instance == null || collision == null)
            return true;

        // float period is decorative; sync pastes make every near-tile frame look like a hard hit.
        if (__instance.GetComponent<FreshItemDrop>() != null)
            return false;

        float speed = collision.relativeVelocity.magnitude;
        if (collision.collider != null && collision.collider.TryGetComponent(out Item _)) {
            if (speed < ItemVsItemMinSpeed)
                return false;
        }

        int id = __instance.GetInstanceID();
        float now = Time.unscaledTime;
        if (NextSound.TryGetValue(id, out float at) && now < at)
            return false;
        NextSound[id] = now + CooldownSeconds;
        if (NextSound.Count > 64)
            Prune(now);
        return true;
    }

    static void Prune(float now) {
        Stale.Clear();
        foreach (var pair in NextSound) {
            if (pair.Value <= now)
                Stale.Add(pair.Key);
        }
        for (int i = 0; i < Stale.Count; i++)
            NextSound.Remove(Stale[i]);
    }
}








[HarmonyPatch(typeof(GeigerCounterAudio), nameof(GeigerCounterAudio.Update))]
internal static class GeigerCounterAudio_Update_MultiplayerPatch {
    internal static bool Prefix(GeigerCounterAudio __instance) {
        if (Net.IsRunning) {
            var geiger = __instance;
            var item = geiger.item;
            if (!geiger.item.battery.hasCharge) {
                geiger.active = false;
            }
            if (!geiger.active) {
                geiger.audioSource.Stop();
                return false;
            }
            if (!geiger.audioSource.isPlaying) {
                geiger.audioSource.Play();
            }
            float irradiateIntensity = 0;

            var overider = geiger.GetOrAddComponent<BodyGetterOverrider>();
            if (overider.TryGetBodyFromParent(out var body) && body.TryGetNetBody(out var nb)) {
                irradiateIntensity = nb.irradiateIntensity;
            } else if (PlayerCamera.main != null) {
                // a counter in a bag or chest has no body above it. stock still clicks from the camera.
                irradiateIntensity = PlayerCamera.main.irradiateIntensity;
            }

            int clipIndex = geiger.GetClipIndex(irradiateIntensity);
            if (geiger.audioSource.clip != geiger.radiationClips[clipIndex]) {
                geiger.audioSource.clip = geiger.radiationClips[clipIndex];
                geiger.audioSource.Play();
            }

            item.nameAppend = Locale.GetOther(geiger.audioSource.isPlaying ? "itemon" : "itemoff");
            return false;
        }

        return true;
    }
}









[HarmonyPatch(typeof(AutoPump), nameof(AutoPump.Update))]
static class AutoPump_Update_MultiplayerPatch {


    static void AutoPump_Update_Rewritten(AutoPump ap) {

        ap.coolDown -= Time.deltaTime;
        ap.wearCheckTime -= Time.deltaTime;

        if (ap.transform.transform.parent == null) {
            ap.worn = false;
            return;
        }
        var bgo = ap.GetOrAddComponent<BodyGetterOverrider>();
        var body = bgo.GetBody();

        if (ap.wearCheckTime < 0f) {
            ap.wearCheckTime = 1f;
            ap.worn = bgo.TryGetBodyFromParent(out body) && body.HasWearable(ap.item);
        }

        if (ap.worn && ap.item.battery.hasCharge) {
            ap.item.battery.DrainCharge(Time.deltaTime / 1200f);
            if (body.bloodPressure < 85f && ap.coolDown <= 0f) {
                ap.coolDown = 0.3f;
                body.bloodPressure += 44f;
                ap.item.battery.DrainCharge(0.002f);
                Sound.Play("autopump", ap.item.transform.position, body.IsBodyLocal(), pitchShift: true, null, 0.6f);
            }
        }


    }


    static bool Prefix(AutoPump __instance) {
        if (!Net.IsRunning) return true;

        AutoPump_Update_Rewritten(__instance);

        return false;
    }

}




[HarmonyPatch(typeof(WatchScript), nameof(WatchScript.Update))]
static class WatchScriptUpdate_MultiplayerPatch {
    static bool Prefix(WatchScript __instance) {
        if (!Net.IsRunning) return true;
        var bovr = __instance.GetOrAddComponent<BodyGetterOverrider>();
        var b = bovr.GetBody();
        if (b != null) {
            if (!b.IsBodyLocal()) {
                return false; // make the watch not work on remote peers 
            }
        }
        return true;
    }
}


[HarmonyPatch(typeof(GrapplingHook), nameof(GrapplingHook.Use))]
internal static class GrapplingHook_Use_MultiplayerPatch {
    static void Prefix(GrapplingHook __instance, Body body, ref JumpPadScript_OnCollisionEnter2D_MultiplayerPatch.ShakerState __state) {
        __state = new JumpPadScript_OnCollisionEnter2D_MultiplayerPatch.ShakerState(PlayerCamera.main.shaker);
    }
    static void Postfix(GrapplingHook __instance, Body body, ref JumpPadScript_OnCollisionEnter2D_MultiplayerPatch.ShakerState __state) {
        if (!body.IsBodyLocal()) { // reset the camera shake
            __state.Apply(PlayerCamera.main.shaker);
        }
        // the hook is its own rigidbody. the gun staying in hand does not keep the chunk the hook flies into.
        if (__instance.hook != null)
            SimKeep.Arm(__instance.hook.gameObject);
    }
}






// rewritten
[HarmonyPatch(typeof(Item), nameof(Item.DoAmputate))]
public static class Item_DoAmputate_MultiplayerPatch {
    public static readonly HashSet<string> ItemsThatCanAmputate = new();

    // vanilla: prosthetic limbs skip AmputationMinigame and call Limb.Dismember() immediately.
    // flesh limbs use the minigame + SERVER_AmputationMinigame_success.
    public static bool IsAmputateTool(Item item) {
        if (item == null || string.IsNullOrEmpty(item.id)) {
            return false;
        }
        if (ItemsThatCanAmputate.Contains(item.id)) {
            return true;
        }
        try {
            ItemInfo.UseLimb action = item.Stats != null ? item.Stats.useLimbAction : null;
            if (action?.Method == null) {
                return false;
            }
            if (MethodCallsDoAmputate(action.Method)) {
                ItemsThatCanAmputate.Add(item.id);
                return true;
            }
        } catch {
        }
        return false;
    }

    static bool MethodCallsDoAmputate(System.Reflection.MethodInfo method) {
        if (method == null) {
            return false;
        }
        System.Reflection.MethodBody body = method.GetMethodBody();
        if (body == null) {
            return false;
        }
        byte[] il = body.GetILAsByteArray();
        if (il == null || il.Length < 5) {
            return false;
        }
        System.Reflection.Module module = method.Module;
        for (int i = 0; i < il.Length - 4; i++) {
            // call / callvirt
            if (il[i] != 0x28 && il[i] != 0x6F) {
                continue;
            }
            int token = il[i + 1] | (il[i + 2] << 8) | (il[i + 3] << 16) | (il[i + 4] << 24);
            try {
                System.Reflection.MethodBase resolved = module.ResolveMethod(token);
                if (resolved != null && resolved.Name == nameof(Item.DoAmputate) && resolved.DeclaringType == typeof(Item)) {
                    return true;
                }
            } catch {
            }
        }
        return false;
    }

    public static void SeedAmputateToolsFromGlobalItems() {
        if (Item.GlobalItems == null) {
            return;
        }
        foreach (var kv in Item.GlobalItems) {
            ItemInfo info = kv.Value;
            if (info?.useLimbAction?.Method == null) {
                continue;
            }
            if (MethodCallsDoAmputate(info.useLimbAction.Method)) {
                ItemsThatCanAmputate.Add(kv.Key);
            }
        }
    }

    static bool Prefix(Item item, Limb limb) {
        ItemsThatCanAmputate.Add(item.id);

        if (!Net.IsRunning) return true;

        // prosthetic removal is host-authoritative via ApplyWoundItem -> vanilla DoAmputate
        // (instant Dismember, no minigame). Clients must not run it or they spawn duplicate scrap.
        if (limb != null && limb.HasProsthetic()) {
            return Net.IsServer;
        }

        if (PlayerCamera_ApplyWoundItem_MultiplayerPatch.last_wounditem_user != null && PlayerCamera_ApplyWoundItem_MultiplayerPatch.last_wounditem_user.IsBodyLocal()) {

            // allow cannibalism
            if (limb.body != PlayerCamera_ApplyWoundItem_MultiplayerPatch.last_wounditem_user) {
                if (limb.CanAmputate()) {
                    //OG: Item.DoAmputate V5t5
                    MinigameBase.main.StartMinigame(new AmputationMinigame(limb), item);
                    return false;
                }
            }

            // do the default amputation checks
            return true;
        }


        return false;
    }
}










[HarmonyPatch(typeof(FreshItemDrop), nameof(FreshItemDrop.Start))]
static class FreshItemDrop_Start_MultiplayerPatch {

    //OG: BuildingEntity.Update() V5t4  where it spawns the item drops after becoming condition 0
    const float max_distance_to_keep = 8f;

    static void Postfix(FreshItemDrop __instance) {
        if (__instance != null)
            SimTrace.Fresh(__instance.gameObject, __instance.rb);
        if (Net.IsRunning) {
            var np = ScavPlayer.GetDistanceToNearestLivingPlayer(__instance.transform.position);
            if (np.Item2 > max_distance_to_keep * max_distance_to_keep) {
                UnityEngine.Object.Destroy(__instance);
            }
        } else {
            if (!KM.DistanceCheck(__instance.transform.position, PlayerCamera.main.body.transform.position, max_distance_to_keep)) {
                UnityEngine.Object.Destroy(__instance);
            }
        }
    }

}


[HarmonyPatch(typeof(FreshItemDrop), nameof(FreshItemDrop.OnDestroy))]
static class FreshItemDrop_OnDestroy_ErrorfixPatch {
    static bool Prefix(FreshItemDrop __instance) {

        __instance.rb.gravityScale = 1;

        if (__instance.part != null) {
            Component.Destroy(__instance.part.gameObject);
        }
        if (__instance.outline != null) { // cuz this part causes unecessary errors
            Component.Destroy(__instance.outline.gameObject);
        }

        return false;
    }
}