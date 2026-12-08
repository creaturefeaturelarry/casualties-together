using System.Collections.Generic;
using LiteNetLib;
using LiteNetLib.Utils;
using UnityEngine;

namespace Together;

// FriendThrow 1.0.10, folded in. F while carrying drops that player 2.5 units
// ahead and ragdolls them. The old launch was (facing * 26, 12) * 4. Strength is
// a quarter of that length. Milky throws at 75% of it, Dune at 125%. Look aims
// the arc from 10 degrees down to 60 degrees up. Shock is raised to 35 so they
// stay down (stock ragdoll is 20). Cooldown 0.75s, stamina 4.
// The plugin's pose-hold patches never receive a throw, so they are not ported.
internal static class FriendThrow {
    const string Msg = "together.throw-friend";
    const float InFront = 2.5f;
    // length of (26, 12) * 4, then cut by 75%.
    const float BaseSpeed = 28.6356f;
    const float AimDown = -10f;
    const float AimUp = 60f;
    const float Cooldown = 0.75f;
    const float RagdollSeconds = 35f;
    const float StaminaCost = 4f;

    static readonly Dictionary<ushort, float> NextThrow = new Dictionary<ushort, float>();
    // host snapshots from before the throw still say the victim is on the back.
    static readonly Dictionary<ushort, float> LooseUntil = new Dictionary<ushort, float>();
    const float LooseFor = 2f;
    static bool _registered;

    internal static void Tick() {
        Register();
        if (!Multiplayer.rules.ThrowFriends)
            return;
        if (Chat.CHAT_textbox_input_focused)
            return;
        if (!Input.GetKeyDown(KeyBinds.GetBind(CoopKeybinds.throwfriend)))
            return;

        ScavPlayer local = ScavPlayer.LocalPlayer;
        if (local == null || local.body == null)
            return;
        if (!local.body.TryGetNetBody(out NetBody self))
            return;
        if (!Held(self, out NetBody victim))
            return;
        float aim = AimDegrees(self.body);

        // a remote client asks. the listen host is not a client, so it throws here.
        if (Net.IsClient && !Net.IsServer) {
            if (!Reserve(ThrowerId(self)))
                return;
            NetDataWriter writer = Multiplayer.CreateNamedWriter(Msg);
            writer.Put(victim.netId.id);
            writer.Put(aim);
            Net.Client_Send(DeliveryMethod.ReliableUnordered, writer);
            // the host is what lets go. until that arrives, this client would keep
            // pinning them to the back between every thrown pose.
            NoteLoose(victim);
            Launch(self, victim, aim);
            return;
        }
        TryApply(self, victim, aim);
    }

    // F is also push. while a carried player can be thrown, that press is the throw.
    internal static bool OwnsPushKey() {
        if (!Multiplayer.rules.ThrowFriends)
            return false;
        if (KeyBinds.GetBind(CoopKeybinds.throwfriend) != KeyBinds.GetBind(CoopKeybinds.push))
            return false;
        ScavPlayer local = ScavPlayer.LocalPlayer;
        if (local == null || local.body == null)
            return false;
        if (!local.body.TryGetNetBody(out NetBody self))
            return false;
        return Held(self, out _);
    }

    // a snapshot that still has them carried is from before the host threw.
    // the spawn teleport can land on the local body before its SyncBody is linked.
    // netId throws in that window, and that throw was aborting WorldPlacePlayer.
    static bool TryId(NetBody nb, out ushort id) {
        id = 0;
        if (nb == null || nb.syncBody == null)
            return false;
        id = nb.netId.id;
        return true;
    }

    internal static bool StaleCarry(NetBody nb) {
        if (!TryId(nb, out ushort id) || !LooseUntil.TryGetValue(id, out float until))
            return false;
        if (Time.unscaledTime > until) {
            LooseUntil.Remove(id);
            return false;
        }
        return true;
    }

    internal static void NoteServerReleased(NetBody nb) {
        if (TryId(nb, out ushort id))
            LooseUntil.Remove(id);
    }

    // a real drop. the next snapshot can still say they are on the back.
    internal static void Release(NetBody victim) {
        NoteLoose(victim);
    }

    static void NoteLoose(NetBody victim) {
        if (TryId(victim, out ushort id))
            LooseUntil[id] = Time.unscaledTime + LooseFor;
    }

    static void Register() {
        if (_registered)
            return;
        Multiplayer.RegisterCustomServerReceiver(Msg, OnRequest);
        _registered = true;
    }

    static void OnRequest(ScavPlayer sender, NetDataReader reader) {
        if (!Net.IsServer || !Multiplayer.rules.ThrowFriends)
            return;
        if (sender == null || sender.body == null)
            return;
        if (!NetBody.TryGetNetBodyFromId(new knetid(reader.GetUShort()), out NetBody victim))
            return;
        float aim = Mathf.Clamp(reader.GetFloat(), AimDown, AimUp);
        if (!sender.body.TryGetNetBody(out NetBody self))
            return;
        TryApply(self, victim, aim);
    }

    static bool TryApply(NetBody self, NetBody victim, float aim) {
        if (!Multiplayer.rules.ThrowFriends)
            return false;
        if (!Held(self, out NetBody carried) || carried != victim)
            return false;
        if (self.plr != null && victim.plr != null
            && !ProfileConsent.May(self.plr, victim.plr, d => d.Throw)) {
            return false;
        }
        if (!Reserve(ThrowerId(self)))
            return false;
        Launch(self, victim, Mathf.Clamp(aim, AimDown, AimUp));
        if (self.plr != null && victim.plr != null)
            Chat.LogMedical(self.plr, victim.plr, "threw", null);
        return true;
    }

    static bool Held(NetBody self, out NetBody victim) {
        victim = null;
        if (self == null || self.body == null || !self.body.conscious || !self.body.standing)
            return false;
        NetBody carried = self.carrying_person;
        if (carried == null || !carried.IsPlayer || carried.body == null || carried == self)
            return false;
        if (self.piggybacking_on == carried)
            return false;
        victim = carried;
        return true;
    }

    static void Launch(NetBody self, NetBody victim, float aimDegrees) {
        victim.StopPiggyback(false);
        float facing = self.body.isRight ? 1f : -1f;
        victim.SetBodyPosition(self.pos + Vector2.right * facing * InFront);
        victim.body.Ragdoll();
        if (victim.body.shock < RagdollSeconds)
            victim.body.shock = RagdollSeconds;
        float rad = aimDegrees * Mathf.Deg2Rad;
        float speed = BaseSpeed * SpeciesScale(self.body);
        victim.body.SetVelocity(new Vector2(Mathf.Cos(rad) * facing, Mathf.Sin(rad)) * speed);
        victim.SetNetIgnoreTime(0.75f);
        if (Net.IsServer && !victim.IsLocal)
            victim.Server_RemindPlayersCurrentState(true);
        if (self.body != null)
            self.body.stamina -= StaminaCost;
    }

    // forward along facing. level look is flat. up clamps at 60, down at 10.
    static float AimDegrees(Body body) {
        float facing = body.isRight ? 1f : -1f;
        Vector2 look = (Vector2)body.targetLookPos - (Vector2)body.transform.position;
        float deg = Mathf.Atan2(look.y, look.x * facing) * Mathf.Rad2Deg;
        return Mathf.Clamp(deg, AimDown, AimUp);
    }

    static float SpeciesScale(Body body) {
        if (body == null)
            return 1f;
        if (body.charType == 1)
            return 0.75f;
        if (body.charType == 2)
            return 1.25f;
        return 1f;
    }

    static ushort ThrowerId(NetBody self) {
        if (self != null && self.plr != null)
            return self.plr.playerId.id;
        return 0;
    }

    static bool Reserve(ushort id) {
        float now = Time.unscaledTime;
        float wait = Cooldown < 0.1f ? 0.1f : Cooldown;
        if (NextThrow.TryGetValue(id, out float until) && now < until)
            return false;
        NextThrow[id] = now + wait;
        return true;
    }
}
