using System.Collections.Generic;
using LiteEntitySystem;
using LiteEntitySystem.Internal;
using UnityEngine;

namespace Together;

// a skipped diff is not queued. the next allowed tick sends the latest pose in one step,
// which flung a grab that had been waiting. players, anything they are holding, and an
// awake body inside that viewer's range stay on every tick. idle ground clutter goes
// to each viewer on one tick out of four.
internal static class SendBudget
{
	internal static bool Allow(InternalEntity entity, NetPlayer player)
	{
		if (player == null || entity == null)
			return true;
		if (entity is SyncBody body)
			return BodyEveryTick(body, player) || Quarter(entity);
		if (entity is not SyncInfo info)
			return true;
		if (Driven(info) || LiveInView(info, player))
			return true;
		bool send = Quarter(entity);
		SyncStep.Dist(send);
		return send;
	}

	static bool Quarter(InternalEntity entity)
	{
		ushort tick = entity.EntityManager != null ? entity.EntityManager.Tick : (ushort)0;
		return (entity.Id & 3) == (tick & 3);
	}

	static bool BodyEveryTick(SyncBody body, NetPlayer player)
	{
		NetBody nb = body.nb;
		if (nb == null)
			return true;
		if (nb.plr != null)
			return true;
		if (nb.body != null && DragPatch.HeldVictim == nb.body)
			return true;
		if (!SyncStep.Hot(nb.transform.position, player))
			return false;
		Rigidbody2D rb = nb.body != null ? nb.body.rb : null;
		if (rb == null)
			return true;
		return rb.simulated && !rb.IsSleeping() && rb.bodyType == RigidbodyType2D.Dynamic;
	}

	static bool Driven(SyncInfo info)
	{
		if (info.placeGhost.Value)
			return true;
		if (Dragged(info.Id))
			return true;
		GameObject go = info.go;
		if (go == null)
			return false;
		if (Grab.Driving(go))
			return true;
		Transform parent = go.transform.parent;
		return parent != null && parent.GetComponentInParent<Body>() != null;
	}

	static bool Dragged(ushort id)
	{
		if (id == 0)
			return false;
		List<ScavPlayer> living = ScavPlayer.AllLivingPlayers;
		for (int i = 0; i < living.Count; i++)
		{
			ScavPlayer plr = living[i];
			if (plr != null && plr.DragItemId.id == id)
				return true;
		}
		return false;
	}

	static bool LiveInView(SyncInfo info, NetPlayer player)
	{
		GameObject go = info.go;
		if (go == null)
			return false;
		if (!SyncStep.Hot(go.transform.position, player))
			return false;
		SyncInfoGameObjectTracker tracker = info.tracker;
		if (tracker != null && tracker.IsCrystal())
			return true;
		if (!info.TryCachedRigidbody(out Rigidbody2D rb) || rb == null)
			return false;
		return rb.simulated && !rb.IsSleeping() && rb.bodyType == RigidbodyType2D.Dynamic;
	}
}
