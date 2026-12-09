using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteNetLib.Utils;
using System.Collections.Generic;
using System.IO;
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

        Tick = Net.ServerTick;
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

        Vector2 poseBefore = body.transform.position;
        Vector2 velBefore = body.rb != null ? body.rb.velocity : Vector2.zero;
        bool placedPose = false;
        if (nb.piggybacking_on == null && !keepCrateRagdoll) {
            // every packet places the body, then the velocity below carries it until the next one.
            nb.SetBodyPosition(this.pos);
            placedPose = true;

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
        // same tick or older than the hand toggle. that packet was built on the main hand.
        if (!nb.handSwitched || LiteEntitySystem.Utils.SequenceDiff(Tick, nb.handSwitchTick) > 0)
            body.handSlot = offHand ? 1 : 0;

        nb.moveDir = compressedmoveDir;
        if (body.conscious) {
            body.moveDir = moveDir;
        }

        Vector2 targetvel = (Vector2)this.velocity;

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

        if (!body.IsBodyLocal())
            PoseTrace.Applied(nb, "packet", poseBefore, this.pos, velBefore, targetvel, placedPose);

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
        float steps = Mathf.Max(1f, s.Dur / Mathf.Max(0.01f, Time.fixedDeltaTime));
        float leg = 6f - Mathf.Clamp01(body.legSpeedMult) * 5f;
        float stepTgt = ((s.PrevX - s.CurrX) / steps) * 15f * leg;
        LeanTrace.OnNote(body, (s.PrevX - s.CurrX) / steps, stepTgt, s.Shown, s.Shown, s.Dur);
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
    static void Prefix(Body __instance) {
        if (!Net.IsRunning)
            return;
        LeanTrace.Before(__instance);
    }

    static void Postfix(Body __instance) {
        if (!Net.IsRunning)
            return;
        LeanTrace.AfterFixed(__instance);
        PoseTrace.AfterPhysics(__instance);
    }
}

[HarmonyPatch(typeof(Body), "Update")]
static class Body_Update_RemoteLean {
    static void Postfix(Body __instance) {
        if (!Net.IsRunning)
            return;
        LeanTrace.AfterLate(__instance);
    }
}

// host self vs someone viewing that body. one file per process so the two instances do not share a log.
static class LeanTrace {
    sealed class Watch {
        public float LastVx;
        public bool HaveLast;
        public float PeakShown;
        public float PeakVan;
        public float PeakTgt;
        public float PeakDvx;
        public float LastVan;
        public int Notes;
        public float NoteDvx;
        public float NoteTgt;
        public float NoteFrom;
        public float NoteTo;
        public float NoteDur;
        public float Next;
    }

    static readonly Dictionary<int, Watch> Map = new Dictionary<int, Watch>();
    static StreamWriter File;
    static bool Opened;

    public static void OnNote(Body body, float dvx, float target, float from, float to, float dur) {
        Watch w = Get(body);
        if (w == null)
            return;
        w.Notes++;
        w.NoteDvx = dvx;
        w.NoteTgt = target;
        w.NoteFrom = from;
        w.NoteTo = to;
        w.NoteDur = dur;
        if (Mathf.Abs(target) > Mathf.Abs(w.PeakTgt))
            w.PeakTgt = target;
    }

    public static void Before(Body body) {
        Watch w = Get(body);
        if (w == null || body.rb == null)
            return;
        w.LastVx = body.lastTimeStepVelocity.x;
        w.HaveLast = true;
    }

    public static void AfterFixed(Body body) {
        Watch w = Get(body);
        if (w == null)
            return;
        float van = body.accelRot;
        w.LastVan = van;
        if (w.HaveLast && body.rb != null) {
            float leg = 6f - Mathf.Clamp01(body.legSpeedMult) * 5f;
            float dvx = w.LastVx - body.rb.velocity.x;
            float tgt = dvx * 15f * leg;
            if (Mathf.Abs(tgt) > Mathf.Abs(w.PeakTgt)) {
                w.PeakTgt = tgt;
                w.PeakDvx = dvx;
            }
        }
        if (Mathf.Abs(van) > Mathf.Abs(w.PeakVan))
            w.PeakVan = van;
        RemoteLean.Step(body);
        float shown = body.accelRot;
        if (Mathf.Abs(shown) > Mathf.Abs(w.PeakShown))
            w.PeakShown = shown;
    }

    public static void AfterLate(Body body) {
        Watch w = Get(body);
        if (w == null)
            return;
        float shown = body.accelRot;
        if (Mathf.Abs(shown) > Mathf.Abs(w.PeakShown))
            w.PeakShown = shown;
        if (Time.unscaledTime < w.Next)
            return;
        w.Next = Time.unscaledTime + 0.2f;
        float vx = body.rb != null ? body.rb.velocity.x : 0f;
        bool moving = Mathf.Abs(vx) > 1.5f || Mathf.Abs(body.moveDir.x) > 0.1f;
        if (!moving && Mathf.Abs(w.PeakShown) < 1f && Mathf.Abs(w.PeakVan) < 1f && w.Notes == 0) {
            w.PeakShown = w.PeakVan = w.PeakTgt = w.PeakDvx = 0f;
            return;
        }
        string who = body.IsBodyLocal() ? "self" : "view";
        string role = Net.IsServer ? "host" : "client";
        string name = "?";
        string id = "0";
        if (body.TryGetNetBody(out NetBody nb)) {
            name = nb.playerName;
            id = nb.netId.ToString();
        }
        string line = "LEAN " + role + " " + who
            + " id=" + id
            + " name=" + name
            + " accel=" + shown.ToString("0.0")
            + " peak=" + w.PeakShown.ToString("0.0")
            + " van=" + w.LastVan.ToString("0.0")
            + " vanPeak=" + w.PeakVan.ToString("0.0")
            + " tgtPeak=" + w.PeakTgt.ToString("0.0")
            + " dVx=" + w.PeakDvx.ToString("0.00")
            + " vx=" + vx.ToString("0.00")
            + " move=" + body.moveDir.x.ToString("0.00")
            + " notes=" + w.Notes
            + " pktDvx=" + w.NoteDvx.ToString("0.00")
            + " pktTgt=" + w.NoteTgt.ToString("0.0")
            + " from=" + w.NoteFrom.ToString("0.0")
            + " to=" + w.NoteTo.ToString("0.0")
            + " dur=" + w.NoteDur.ToString("0.000");
        Write(line);
        w.PeakShown = w.PeakVan = w.PeakTgt = w.PeakDvx = 0f;
        w.Notes = 0;
    }

    static Watch Get(Body body) {
        if (body == null || !body.standing)
            return null;
        if (!body.TryGetNetBody(out NetBody nb) || !nb.IsPlayer)
            return null;
        int id = body.GetInstanceID();
        if (!Map.TryGetValue(id, out Watch w)) {
            w = new Watch();
            Map[id] = w;
        }
        return w;
    }

    static void Write(string line) {
        Plugin.log.LogInfo(line);
        try {
            if (!Opened) {
                Opened = true;
                string role = Net.IsServer ? "server" : "client";
                string path = Path.Combine(BepInEx.Paths.BepInExRootPath, "LeanTrace-" + role + ".log");
                File = new StreamWriter(path, false) { AutoFlush = true };
                File.WriteLine("open " + role + " " + System.DateTime.Now.ToString("HH:mm:ss"));
            }
            File.WriteLine(line);
        } catch {
            // the main log line is enough if the side file cannot be opened
        }
    }
}

// why a remote body leaves the sample. one file per process: PoseTrace-server.log / PoseTrace-client.log.
// a normal step stays in a short ring. crossing a wild threshold dumps that ring, then every physics step until it settles.
static class PoseTrace {
    struct Step {
        public float T;
        public Vector2 Pos, Rb, Vel, Move, Remote, Sample;
        public float Grav, Age, Span;
        public bool Grounded, Standing;
        public string Branch;
    }

    sealed class Watch {
        public readonly Step[] Ring = new Step[48];
        public int Count;
        public int Head;
        public bool Wild;
        public float NextBeat;
        public float CalmAt;
        public string Branch = "-";
        public Vector2 Sample;
        public bool HaveSample;
        public float LastApply;
        public int Skips;
    }

    static readonly Dictionary<int, Watch> Map = new Dictionary<int, Watch>();
    static StreamWriter File;
    static bool Opened;

    public static void Branch(NetBody nb, string branch) {
        Watch w = Get(nb);
        if (w == null)
            return;
        string prev = w.Branch;
        w.Branch = branch;
        if (branch == "timeout" && prev != "timeout" && nb.body != null && nb.body.rb != null && nb.body.rb.velocity.sqrMagnitude > 16f)
            Line(nb, "MOVE timeout vel=" + V(nb.body.rb.velocity) + " move=" + V(nb.body.moveDir) + " remote=" + V((Vector2)nb.moveDir) + " age=" + Age(nb).ToString("0.000"));
    }

    public static void Applied(NetBody nb, string how, Vector2 before, Vector2 sample, Vector2 velBefore, Vector2 velAfter, bool placed) {
        Watch w = Get(nb);
        if (w == null)
            return;
        float jump = (before - sample).magnitude;
        float dt = w.LastApply > 0f ? Time.unscaledTime - w.LastApply : 0f;
        w.Sample = sample;
        w.HaveSample = true;
        if (placed)
            w.LastApply = Time.unscaledTime;
        string why = "";
        if (placed && jump > 2f)
            why = " snap";
        if (nb.body != null && nb.body.standing && nb.body.rb != null && ((Vector2)nb.body.transform.position - (Vector2)nb.body.rb.position).sqrMagnitude > 1f)
            why += " rb-split";
        Line(nb, "POSE " + how
            + " placed=" + (placed ? 1 : 0)
            + " dt=" + dt.ToString("0.000")
            + " jump=" + jump.ToString("0.00")
            + " before=" + V(before)
            + " sample=" + V(sample)
            + " velFrom=" + V(velBefore)
            + " velTo=" + V(velAfter)
            + " move=" + (nb.body != null ? V(nb.body.moveDir) : "-")
            + " remote=" + V((Vector2)nb.moveDir)
            + " gnd=" + (nb.body != null && nb.body.grounded ? 1 : 0)
            + " grav=" + (nb.body != null && nb.body.rb != null ? nb.body.rb.gravityScale.ToString("0.00") : "-")
            + " stand=" + (nb.body != null && nb.body.standing ? 1 : 0)
            + " age=" + Age(nb).ToString("0.000")
            + why);
        if (why.Length > 0)
            Mark(nb, w, "pose" + why);
    }

    public static void Velocity(NetBody nb, Vector2 before, Vector2 after) {
        Watch w = Get(nb);
        if (w == null)
            return;
        float d = (before - after).magnitude;
        if (d < 0.4f && after.sqrMagnitude < 18f * 18f)
            return;
        Line(nb, "VEL from=" + V(before) + " to=" + V(after) + " d=" + d.ToString("0.00") + " age=" + Age(nb).ToString("0.000") + " branch=" + w.Branch);
        if (after.sqrMagnitude > 25f * 25f)
            Mark(nb, w, "vel " + V(after));
    }

    public static void Skip(NetBody nb, string why, Vector2 at) {
        Watch w = Get(nb);
        if (w == null)
            return;
        w.Skips++;
        if (Time.unscaledTime < w.NextBeat)
            return;
        w.NextBeat = Time.unscaledTime + 0.5f;
        Line(nb, "SKIP " + why + " at=" + V(at) + " skips=" + w.Skips + " stand=" + (nb.body != null && nb.body.standing ? 1 : 0));
    }

    public static void AfterPhysics(Body body) {
        if (body == null || !body.TryGetNetBody(out NetBody nb))
            return;
        Watch w = Get(nb);
        if (w == null || body.rb == null)
            return;
        Step s = new Step {
            T = Time.unscaledTime,
            Pos = body.transform.position,
            Rb = body.rb.position,
            Vel = body.rb.velocity,
            Move = body.moveDir,
            Remote = (Vector2)nb.moveDir,
            Sample = w.HaveSample ? w.Sample : (Vector2)body.transform.position,
            Grav = body.rb.gravityScale,
            Age = Age(nb),
            Span = Span(body),
            Grounded = body.grounded,
            Standing = body.standing,
            Branch = w.Branch
        };
        w.Ring[w.Head] = s;
        w.Head = (w.Head + 1) % w.Ring.Length;
        if (w.Count < w.Ring.Length)
            w.Count++;

        string why = Why(s);
        if (why.Length > 0) {
            Mark(nb, w, why);
            Line(nb, "STEP " + Format(s) + " WHY" + why);
            w.CalmAt = 0f;
        } else if (w.Wild) {
            if (w.CalmAt <= 0f)
                w.CalmAt = Time.unscaledTime;
            Line(nb, "STEP " + Format(s));
            if (Time.unscaledTime - w.CalmAt > 0.4f) {
                w.Wild = false;
                Line(nb, "SETTLE " + Format(s));
                Plugin.log.LogInfo("POSE SETTLE " + Who(nb));
            }
        } else if (Time.unscaledTime >= w.NextBeat && (s.Vel.sqrMagnitude > 0.25f || s.Move.sqrMagnitude > 0.0001f)) {
            w.NextBeat = Time.unscaledTime + 0.25f;
            Line(nb, "BEAT " + Format(s));
        }
    }

    static void Mark(NetBody nb, Watch w, string why) {
        if (w.Wild)
            return;
        w.Wild = true;
        w.CalmAt = 0f;
        string head = "WILD " + why + " " + Who(nb);
        Line(nb, head);
        Plugin.log.LogInfo("POSE " + head);
        int n = w.Count;
        int start = (w.Head - n + w.Ring.Length) % w.Ring.Length;
        for (int i = 0; i < n; i++)
            Line(nb, "LEAD " + Format(w.Ring[(start + i) % w.Ring.Length]));
    }

    static string Why(Step s) {
        string why = "";
        float speed = s.Vel.magnitude;
        float drift = (s.Pos - s.Sample).magnitude;
        float split = (s.Pos - s.Rb).magnitude;
        if (speed > 25f)
            why += " speed=" + speed.ToString("0.0");
        if (s.Standing && drift > 2f)
            why += " drift=" + drift.ToString("0.00");
        if (s.Standing && split > 1f)
            why += " rb-split=" + split.ToString("0.00");
        if (s.Standing && s.Span > 3.5f)
            why += " stretch=" + s.Span.ToString("0.00");
        if (s.Age > 0.2f && speed > 10f && drift > 1f)
            why += " stale=" + s.Age.ToString("0.000");
        if (!s.Grounded && s.Move.sqrMagnitude > 0.04f && speed > 20f)
            why += " air-force";
        if (s.Grav > 2f && s.Vel.y > 18f)
            why += " grav=" + s.Grav.ToString("0.00");
        return why;
    }

    static string Format(Step s) {
        return "t=" + s.T.ToString("0.000")
            + " pos=" + V(s.Pos)
            + " rb=" + V(s.Rb)
            + " vel=" + V(s.Vel)
            + " spd=" + s.Vel.magnitude.ToString("0.00")
            + " move=" + V(s.Move)
            + " remote=" + V(s.Remote)
            + " branch=" + s.Branch
            + " sample=" + V(s.Sample)
            + " drift=" + (s.Pos - s.Sample).magnitude.ToString("0.00")
            + " split=" + (s.Pos - s.Rb).magnitude.ToString("0.00")
            + " span=" + s.Span.ToString("0.00")
            + " age=" + s.Age.ToString("0.000")
            + " grav=" + s.Grav.ToString("0.00")
            + " gnd=" + (s.Grounded ? 1 : 0)
            + " stand=" + (s.Standing ? 1 : 0);
    }

    static float Span(Body body) {
        if (body.limbs == null || body.limbs.Length == 0)
            return 0f;
        int torso = (int)Body.LimbNum.UpTorso;
        if (torso >= body.limbs.Length || body.limbs[torso] == null)
            return 0f;
        Vector2 origin = body.limbs[torso].transform.position;
        float max = 0f;
        for (int i = 0; i < body.limbs.Length; i++) {
            if (body.limbs[i] == null)
                continue;
            float d = ((Vector2)body.limbs[i].transform.position - origin).magnitude;
            if (d > max)
                max = d;
        }
        return max;
    }

    static float Age(NetBody nb) {
        if (nb == null)
            return -1f;
        return -1f;
    }

    static Watch Get(NetBody nb) {
        if (nb == null || nb.body == null || nb.IsBodyLocal() || !nb.IsPlayer)
            return null;
        int id = nb.body.GetInstanceID();
        if (!Map.TryGetValue(id, out Watch w)) {
            w = new Watch();
            Map[id] = w;
        }
        return w;
    }

    static string Who(NetBody nb) {
        return (Net.IsServer ? "host" : "client") + " id=" + nb.netId + " name=" + (nb.playerName ?? "?");
    }

    static string V(Vector2 v) {
        return v.x.ToString("0.00") + "," + v.y.ToString("0.00");
    }

    static void Line(NetBody nb, string text) {
        string line = System.DateTime.Now.ToString("HH:mm:ss.fff") + " " + Who(nb) + " " + text;
        try {
            if (!Opened) {
                Opened = true;
                string role = Net.IsServer ? "server" : "client";
                string path = Path.Combine(BepInEx.Paths.BepInExRootPath, "PoseTrace-" + role + ".log");
                File = new StreamWriter(path, false) { AutoFlush = true };
                File.WriteLine("open " + role + " " + System.DateTime.Now.ToString("HH:mm:ss.fff"));
            }
            File.WriteLine(line);
        } catch {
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