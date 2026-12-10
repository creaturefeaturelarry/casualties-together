using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteNetLib.Utils;
using System.Collections.Generic;
using Together;
using Unity.VisualScripting;
using UnityEngine;


namespace Together;




public partial struct ClientToServer_NetBodySyncPacket : INetSerializeByMemcpy {
    public ushort Tick;


    public bool crouching;
    public bool offHand;

    public bool standing;
    public bool is_piggyback;
    public knetid piggyback;

    public Vector2 pos;
    public Vector2 targetLookPos;

    public SByteScalarVec2 compressedmoveDir;
    public Vector2 moveDir { get { return compressedmoveDir; } set { compressedmoveDir = (SByteScalarVec2)value; } }

    public Vector2_4byte_200 velocity;

    public bool isRight;


    public void WritePiggyback(NetBody b) {
        is_piggyback = b.piggybacking_on != null;
        if (is_piggyback) {
            piggyback = b.piggybacking_on.netId;
        }
    }
    public bool IncludeRagData() {
        return !this.standing && !this.is_piggyback;
    }

    public ClientToServer_NetBodySyncPacket(NetBody pb) {

        WritePiggyback(pb);

        var body = pb.body;
        standing = body.standing && !is_piggyback;

        pos = pb.GetPosition();
        targetLookPos = body.targetLookPos;

        if (body.conscious) {
            moveDir = body.moveDir;
        } else {
            moveDir = Vector2.zero;
        }
        crouching = body.crouching;
        offHand = body.handSlot != 0;

        velocity = body.GetVelocity();
        isRight = body.isRight;

        if (body.IsBodyLocal()) {
            if (Util.IsInWoundView() && !WoundView.view.body.IsBodyLocal()) {
                targetLookPos = WoundView.view.body.transform.position;
            }
        }

        Tick = ClientMain.NextSyncSeq(); // Net.ServerTick; 
    }



    public void Apply(NetBody nb) {
        var body = nb.body;

        bool alreadyCarried = nb.piggybacking_on != null;
        // the crate hit already put them down. this packet was built while they were still standing.
        bool keepCrateRagdoll = this.standing && PlayerFallCrate.RecentlyHurt(body);
        {
            // a packet still in flight from the ground must not stand them up or clear the carry
            if (!alreadyCarried && !keepCrateRagdoll) {
                if (this.standing) {
                    is_piggyback = false;
                    body.shock = 0; // ensure that he will not get ragdolled later imidietly
                } else {
                    body.shock = 100;
                }
                if (body.standing != this.standing) {
                    RagdollProbe.Event(body, this.standing ? "sync-stand" : "sync-down",
                        " packVel=" + ((Vector2)this.velocity).x.ToString("0.00") + "," + ((Vector2)this.velocity).y.ToString("0.00"));
                    if (this.standing) {
                        body.ForceStand(); // force Stand
                    } else {
                        body.Ragdoll(); //ragdoll is guranteed to work
                    }
                }
            }
        }


        if (Net.IsClient) {
            if (is_piggyback && !FriendThrow.StaleCarry(nb)) {
                if (NetBody.TryGetNetBodyFromId(piggyback, out var target_nb) && target_nb != nb) {
                    nb.StartPiggyback(target_nb, false, true);
                }
            } else if (nb.piggybacking_on != null && Util.IsWorldGenerated()) {
#if DEBUG
                if (log.verbose) log.l($"Stopping piggybacking");
#endif
                nb.StopPiggyback();
            }
        } else {
            if (nb.piggybacking_on != null && !is_piggyback) {
                // a pickup's ground packet still says they are off. after that, being on the back is not a reason to stay.
                bool fresh = Time.unscaledTime - nb.piggybackStartedUnscaled < 2f;
                if (!fresh) {
                    nb.StopPiggyback();
                } else {
                }
            }
            // the carrier's own packet says they are down. a stack used to ignore that and keep the next person glued.
            if (!standing && !is_piggyback && nb.carrying_person != null) {
                nb.carrying_person.StopPiggyback();
            }
            WritePiggyback(nb);
        }

        Vector2 targetvel = (Vector2)this.velocity;

        if (nb.piggybacking_on == null && !keepCrateRagdoll) {
            if (Net.IsServer && nb.IsPlayer && !nb.IsBodyLocal() && body.standing && (this.pos - (Vector2)body.transform.position).sqrMagnitude <= 6.25f) {
                nb._hostTargetPos = this.pos;
                nb._hostTargetVel = targetvel;
                nb._hasHostTarget = true; // smooth in FixedUpdate instead of snapping rb.position mid-frame
            } else {
                nb.SetBodyPosition(this.pos);
            }

            if (body.IsBodyLocal() && body.alive) {
                ConsoleScript.instance.noClipPos = this.pos;
                //consoleScript.instance.freecamPos = pack.pos;
                if (Util.IsGeneratingWorld() && !Con._DEV_FREECAM) {
                    PlayerCamera.main.transform.position = body.transform.position;
                }
            }
        }

        // a player's aim comes from BasePlayer.LookPos. this packet is older and was stepping on it.
        if (nb.plr == null || nb.plr.BasePlayer == null)
            body.targetLookPos = this.targetLookPos;
        body.ApplyReplicatedFacing(isRight);
        body.crouching = this.crouching;
        // old in-flight packets still carry pre-toggle hand, wait for echo or rtt window
        if (nb.handSwitched) {
            if (offHand == (body.handSlot != 0) || Time.realtimeSinceStartupAsDouble >= nb.handSwitchUntil) {
                nb.handSwitched = false;
                body.handSlot = offHand ? 1 : 0;
            }
        } else {
            body.handSlot = offHand ? 1 : 0;
        }

        nb.moveDir = compressedmoveDir;
        if (body.conscious) {
            body.moveDir = moveDir;
        }

        // setVelocity writes every limb. doing that while carried cancels the ragdoll flop and yanks them off the chest.
        // a standing packet's velocity is ~0 and would cancel the fall that just ragdolled them.
        if (nb.piggybacking_on == null && !keepCrateRagdoll) {
            if (body.standing) {
                RemoteLean.Note(body, targetvel);
                body.rb.velocity = targetvel;
            } else {
                body.SetVelocity(targetvel);
            }
        }

        ClimbPose.MatchRemote(body, targetvel.y);

        if (!body.IsBodyLocal() && body.sleeping && body.moveDir != Vector2.zero) { // if theyre sleeping and moving, they probably woke up
            body.sleeping = false;
        }


        RagdollProbe.Pack(body, this.standing, (Vector2)this.velocity, nb.piggybacking_on != null);

        if (Net.IsServer) {
            nb.syncBody.WriteBodyData();
        }

    }

}

// pathDistance is a length along the rope, same units as totalLength. the climb clip reads climbVelocity.
static class ClimbPose {
    public static void MatchRemote(Body body, float velocityY) {
        if (body == null || body.IsBodyLocal() || body.currentClimbable == null || body.grounded)
            return;
        ClimbableGrabInfo grab = body.currentClimbable.GetGrabInfo(body.transform.position);
        if (grab.distanceToPlayer > 2f) {
            body.StopClimbing();
            return;
        }
        if (grab.distanceToPlayer >= 1f)
            return;
        float length = body.currentClimbable.totalLength;
        float along = grab.pathDistance;
        if (along >= length)
            along = length - 0.0001f;
        else if (along < 0f)
            along = 0f;
        body.climbableProgress = along;
        float follow = 1f - Mathf.Exp(-10f * Time.deltaTime);
        body.climbVelocity = Mathf.Lerp(body.climbVelocity, velocityY, follow);
    }
}

// host lean is the small per-physics-step speed change, eased by fixedDeltaTime * 5.
// a move packet is several of those steps, so the same change is spread across the gap
// and run through that same ease. using the whole packet change as the lean target
// pushed viewers to 150 degrees while the host stayed near 25.
static class RemoteLean {
    sealed class Sample {
        public float PrevX;
        public float CurrX;
        public float Shown;
        public float Dur;
        public float At;
        public bool On;
    }

    static readonly Dictionary<int, Sample> Map = new Dictionary<int, Sample>();

    internal static void Forget(Body body) {
        if (body != null)
            Map.Remove(body.GetInstanceID());
    }

    public static void Note(Body body, Vector2 packetVel) {
        if (body == null || body.IsBodyLocal() || !body.standing)
            return;
        int id = body.GetInstanceID();
        if (!Map.TryGetValue(id, out Sample s)) {
            s = new Sample {
                PrevX = packetVel.x,
                CurrX = packetVel.x,
                Shown = body.accelRot,
                Dur = 0.035f,
                At = Time.unscaledTime,
                On = true,
            };
            Map[id] = s;
            return;
        }
        if ((s.CurrX - packetVel.x) * (s.CurrX - packetVel.x) < 0.0004f)
            return;
        float gap = Time.unscaledTime - s.At;
        s.PrevX = s.CurrX;
        s.CurrX = packetVel.x;
        s.Dur = Mathf.Clamp(gap, 0.02f, 0.12f);
        s.At = Time.unscaledTime;
        s.On = true;
    }

    public static void Step(Body body) {
        if (body == null || !body.standing || body.IsBodyLocal())
            return;
        if (!Map.TryGetValue(body.GetInstanceID(), out Sample s) || !s.On)
            return;
        float leg = 6f - Mathf.Clamp01(body.legSpeedMult) * 5f;
        float elapsed = Time.unscaledTime - s.At;
        float dur = Mathf.Max(0.001f, s.Dur);
        float u1 = Mathf.Clamp01(elapsed / dur);
        float u0 = Mathf.Clamp01((elapsed - Time.fixedDeltaTime) / dur);
        float vx0 = Mathf.Lerp(s.PrevX, s.CurrX, u0);
        float vx1 = Mathf.Lerp(s.PrevX, s.CurrX, u1);
        float target = (vx0 - vx1) * 15f * leg;
        s.Shown = Mathf.Lerp(s.Shown, target, Time.fixedDeltaTime * 5f);
        body.accelRot = s.Shown;
    }
}

[HarmonyPatch(typeof(Body), "FixedUpdate")]
static class Body_FixedUpdate_RemoteLean {
    static void Postfix(Body __instance) {
        if (!Net.IsRunning)
            return;
        RemoteLean.Step(__instance);
        if (__instance.TryGetNetBody(out NetBody nb)) {
            if (!Net.IsServer && !__instance.IsBodyLocal() && __instance.standing && __instance.rb != null && nb.syncBody != null) {
                __instance.rb.gravityScale = 0f;
                __instance.rb.velocity = nb.syncBody._velocity.Value;
            }
            // currentClimbable was null and grounded was False, so on every 
            // FixedUpdate tick rb.velocity.y was increasing due to gravity.
            nb.MatchCarryRootVelocity();
        }
    }
}

// remote player on the ground. stock FixedUpdate spins the head and crawls with a 6000 shove.
// that pose is what a viewer pastes, so the limbs fly. the get-up check still runs.
[HarmonyPatch(typeof(Body), "FixedUpdate")]
public static class Body_FixedUpdate_RemoteRagdoll {
    static bool Prefix(Body __instance) {
        RagdollProbe.Tick(__instance);
        if (!Net.IsRunning || __instance.standing || !__instance.conscious || __instance.IsBodyLocal()) {
            return true;
        }
        if (!__instance.TryGetNetBody(out NetBody nb) || !nb.IsPlayer) {
            return true;
        }
        if (__instance.rb != null) {
            __instance.rb.gravityScale = 1f;
            __instance.lastTimeStepVelocity = __instance.rb.velocity;
            if ((__instance.grounded || __instance.bodyAffect.wasWater) && __instance.shock < 10f && __instance.rb.velocity.magnitude < __instance.maxSpeed * 0.1f) {
                RagdollProbe.Event(__instance, "getup",
                    " grounded=" + (__instance.grounded ? 1 : 0)
                    + " water=" + (__instance.bodyAffect.wasWater ? 1 : 0)
                    + " vel=" + __instance.rb.velocity.magnitude.ToString("0.00"));
                __instance.Stand();
            }
        }
        return false;
    }
}