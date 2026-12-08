using HarmonyLib;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Together;

// a remote player outside the view circle keeps a root position for the shift arrow.
// the body, its limbs, and its rigidbodies do not tick.
static class FarBody
{
	const float Band = 8f;
	const string Slow = "SlowerUpdate";

	sealed class State
	{
		public List<Behaviour> Off;
		public List<Rigidbody2D> Asleep;
	}

	static readonly Dictionary<NetBody, State> Held = new Dictionary<NetBody, State>();
	static readonly List<NetBody> SweepList = new List<NetBody>(8);
	static int _playerSlot;
	static float _nextPlayer;

	internal static void Install(Harmony harmony)
	{
		MethodInfo update = AccessTools.DeclaredMethod(typeof(NetBody), "Update");
		MethodInfo step = AccessTools.DeclaredMethod(typeof(NetBody), "FixedUpdate");
		if (update != null)
			harmony.Patch(update, prefix: new HarmonyMethod(typeof(FarBody), nameof(SkipNet)));
		if (step != null)
			harmony.Patch(step, prefix: new HarmonyMethod(typeof(FarBody), nameof(SkipNet)));
	}

	static bool SkipNet(NetBody __instance)
	{
		return !Held.ContainsKey(__instance);
	}

	// Body is disabled while parked. this is the check if something turns it back on.
	internal static bool Parked(Body body)
	{
		if (body == null || !body.TryGetNetBody(out NetBody nb) || nb == null)
			return false;
		return Held.ContainsKey(nb);
	}

	// true: caller leaves the body alone. the root was just moved.
	internal static bool Hold(NetBody nb, Vector2 at)
	{
		if (nb == null || nb.body == null)
			return false;
		if (!Away(nb, at))
		{
			if (Held.ContainsKey(nb))
				Release(nb);
			return false;
		}
		Park(nb);
		nb.body.transform.position = at;
		if (nb.visual != null)
			nb.visual.SnapToBody();
		TalkerAnchor.Pull(nb.body);
		return true;
	}

	static bool Away(NetBody nb, Vector2 at)
	{
		if (!Net.IsRunning || Net.IsServer || !Net.IsClient)
			return false;
		if (!nb.IsPlayer || nb.IsBodyLocal())
			return false;
		if (nb.carrying_person != null || nb.piggybacking_on != null)
			return false;
		if (UIInGame.SpectatorModeActive && UIInGame.SpectatorCurrentTarget == nb.transform)
			return false;
		// End Lab: CullWorld is off and health already fans out; parking remotes still stalls Body.Update.
		if (WorldGeneration.world != null && WorldGeneration.world.biomeDepth == 11)
			return false;
		bool parked = Held.ContainsKey(nb);
		return !SyncStep.NearAny(at, parked ? -Band : Band);
	}

	static void Park(NetBody nb)
	{
		if (!Held.TryGetValue(nb, out State state))
		{
			state = new State { Off = new List<Behaviour>(), Asleep = new List<Rigidbody2D>() };
			Behaviour[] behaviours = nb.GetComponentsInChildren<Behaviour>(true);
			for (int i = 0; i < behaviours.Length; i++)
			{
				Behaviour behaviour = behaviours[i];
				// nametag, talk text, and the scarf line follow the body on their own.
				// disabling those updaters leaves them where the player last stood.
				if (behaviour == null || behaviour is NetBody || behaviour is CharStatusVisuals || behaviour is ScarfPhysics || !behaviour.enabled)
					continue;
				behaviour.enabled = false;
				state.Off.Add(behaviour);
			}
			Rigidbody2D[] bodies = nb.GetComponentsInChildren<Rigidbody2D>(true);
			for (int i = 0; i < bodies.Length; i++)
			{
				Rigidbody2D rb = bodies[i];
				if (rb == null || !rb.simulated)
					continue;
				rb.velocity = Vector2.zero;
				rb.angularVelocity = 0f;
				rb.simulated = false;
				state.Asleep.Add(rb);
			}
			nb.CancelInvoke(Slow);
			Held[nb] = state;
			return;
		}
		for (int i = 0; i < state.Off.Count; i++)
		{
			Behaviour behaviour = state.Off[i];
			if (behaviour != null)
				behaviour.enabled = false;
		}
		for (int i = 0; i < state.Asleep.Count; i++)
		{
			Rigidbody2D rb = state.Asleep[i];
			if (rb != null)
				rb.simulated = false;
		}
	}

	// bodies already inside a view. the client does its own view. the host does one player every quarter second.
	internal static void Sweep()
	{
		if (!Net.IsRunning)
			return;
		if (Net.IsServer)
			HostStep();
		else if (Net.IsClient)
			ClientStep();
	}

	static void ClientStep()
	{
		if (!SyncStep.LocalCircle(out Vector2 center, out float radius))
			return;
		InView(center, radius);
	}

	static void HostStep()
	{
		float now = Time.unscaledTime;
		if (now < _nextPlayer)
			return;
		_nextPlayer = now + 0.25f;
		ScavPlayer plr = NextPlayer();
		if (plr == null)
			return;
		InView(plr.pos, SyncStep.ViewRadius((byte)plr.playerId.id));
	}

	static ScavPlayer NextPlayer()
	{
		int living = ScavPlayer.AllLivingPlayers.Count;
		int dead = ScavPlayer.AllDeadPlayers.Count;
		int total = living + dead;
		if (total == 0)
			return null;
		if (_playerSlot >= total)
			_playerSlot = 0;
		int slot = _playerSlot++;
		ScavPlayer plr = slot < living
			? ScavPlayer.AllLivingPlayers[slot]
			: ScavPlayer.AllDeadPlayers[slot - living];
		if (plr != null && plr.body != null)
			return plr;
		return null;
	}

	static void InView(Vector2 center, float radius)
	{
		if (radius < 1f)
			return;
		SweepList.Clear();
		NetBody.GetBodiesInRadius(center, radius, SweepList);
		for (int i = 0; i < SweepList.Count; i++)
			Wake(SweepList[i]);
	}

	static void Wake(NetBody nb)
	{
		if (nb == null || nb.body == null || nb.IsBodyLocal())
			return;
		Vector2 at = nb.syncBody != null ? nb.syncBody._position.Value : (Vector2)nb.body.transform.position;
		if (Away(nb, at))
			return;
		bool parked = Held.ContainsKey(nb);
		GameObject root = nb.gameObject;
		bool rootOff = root != null && !root.activeSelf;
		bool bodyOff = !nb.body.gameObject.activeSelf || !nb.body.enabled;
		Rigidbody2D rootRb = nb.body.rb;
		bool physicsOff = rootRb != null && !rootRb.simulated;
		if (!parked && !rootOff && !bodyOff && !physicsOff)
			return;
		if (parked)
			Release(nb);
		if (rootOff)
			root.SetActive(true);
		if (!nb.body.gameObject.activeSelf)
			nb.body.gameObject.SetActive(true);
		if (!nb.body.enabled)
			nb.body.enabled = true;
		if (rootRb != null && !rootRb.simulated)
			rootRb.simulated = true;
		Limb[] limbs = nb.body.limbs;
		if (limbs == null)
			return;
		for (int i = 0; i < limbs.Length; i++)
		{
			Limb limb = limbs[i];
			if (limb != null && limb.rb != null && !limb.rb.simulated)
				limb.rb.simulated = true;
		}
	}

	static void Release(NetBody nb)
	{
		if (!Held.TryGetValue(nb, out State state))
			return;
		Held.Remove(nb);
		for (int i = 0; i < state.Asleep.Count; i++)
		{
			Rigidbody2D rb = state.Asleep[i];
			if (rb != null)
				rb.simulated = true;
		}
		for (int i = 0; i < state.Off.Count; i++)
		{
			Behaviour behaviour = state.Off[i];
			if (behaviour != null)
				behaviour.enabled = true;
		}
		nb.InvokeRepeating(Slow, 0.1f, 0.1f);
	}
}
