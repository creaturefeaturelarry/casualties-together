using Unity.VisualScripting;
using UnityEngine;

namespace Together;

internal static class Keep
{
	internal static bool Reject(GameObject go)
	{
		if (go == null)
			return true;
		for (Transform cur = go.transform; cur != null; cur = cur.parent)
		{
			if (cur.GetComponent<Body>() != null)
				return true;
			if (cur.GetComponent<Limb>() != null)
				return true;
			if (cur.GetComponent<BlueHeart>() != null)
				return true;
			if (cur.GetComponent<CeilingTurret>() != null)
				return true;
			if (cur.GetComponent<GuardScript>() != null)
				return true;
			if (cur.GetComponent<ElderThornbackBehaviour>() != null)
				return true;
			if (NameKept(cur.name))
				return true;
			BuildingEntity build = cur.GetComponent<BuildingEntity>();
			if (build != null && NameKept(build.id))
				return true;
		}
		return false;
	}

	internal static bool UsesWideRange(GameObject go)
	{
		if (go == null)
			return false;
		if (go.GetComponent<SpiderHandler>() != null)
			return true;
		if (go.GetComponent<DamagingCrate>() != null)
			return true;
		if (go.GetComponent<TurretScript>() != null)
			return true;
		if (go.GetComponent<CeilingTurret>() != null)
			return true;
		if (go.GetComponent<StalactiteDropper>() != null)
			return true;
		if (go.GetComponent<SoundCannon>() != null)
			return true;
		// traps share the enemy wake so they arm before the prop ring.
		if (go.GetComponent<BearTrap>() != null)
			return true;
		if (go.GetComponent<FanTrap>() != null)
			return true;
		if (go.GetComponent<SpikeStabberScript>() != null)
			return true;
		if (go.GetComponent<JumpPadScript>() != null)
			return true;
		if (go.GetComponent<MineScript>() != null)
			return true;
		if (go.GetComponent<CoilScript>() != null)
			return true;
		if (go.GetComponent<GunmineScript>() != null)
			return true;
		if (HazardName(go.name))
			return true;
		BuildingEntity build = go.GetComponent<BuildingEntity>();
		if (build != null && HazardName(build.id))
			return true;
		Item item = go.GetComponent<Item>();
		if (item != null && HazardName(item.id))
			return true;
		return false;
	}

	// sandvine / rope / spicevine / grabber. not a trap name match.
	internal static bool IsClimbable(GameObject go)
	{
		if (go == null)
			return false;
		if (go.GetComponent<Climbable>() != null)
			return true;
		if (go.GetComponent<TrackerClimbableEntity>() != null)
			return true;
		if (go.GetComponent<GrabberPlant>() != null)
			return true;
		return false;
	}

	internal static bool IsEnemy(GameObject go)
	{
		return UsesWideRange(go);
	}

	internal static bool IsCullable(GameObject go)
	{
		if (go == null || Reject(go))
			return false;
		if (go.GetComponent<SpiderHandler>() != null)
			return true;
		if (go.GetComponent<BuildingEntity>() != null)
			return true;
		if (go.GetComponent<Item>() != null)
			return true;
		if (go.name.ContainsInsensitive("wallhole"))
			return true;
		return false;
	}

	internal static bool IsCullRoot(Transform t)
	{
		if (t == null || !IsCullable(t.gameObject))
			return false;
		for (Transform p = t.parent; p != null; p = p.parent)
		{
			if (Reject(p.gameObject))
				return false;
			if (IsCullable(p.gameObject))
				return false;
		}
		return true;
	}

	private static bool NameKept(string value)
	{
		if (string.IsNullOrEmpty(value))
			return false;
		if (value.ContainsInsensitive("thornbackelder"))
			return true;
		if (value.ContainsInsensitive("blueheart"))
			return true;
		return false;
	}

	private static bool HazardName(string value)
	{
		if (string.IsNullOrEmpty(value))
			return false;
		if (value.ContainsInsensitive("stalactite"))
			return true;
		if (value.ContainsInsensitive("skullcrusher"))
			return true;
		if (value.ContainsInsensitive("turret"))
			return true;
		if (value.ContainsInsensitive("dynamite"))
			return true;
		if (value.ContainsInsensitive("soundcannon"))
			return true;
		if (value.ContainsInsensitive("beartrap"))
			return true;
		if (value.ContainsInsensitive("fantrap"))
			return true;
		if (value.ContainsInsensitive("spikestab"))
			return true;
		if (value.ContainsInsensitive("jumppad"))
			return true;
		if (value.ContainsInsensitive("gunmine"))
			return true;
		if (value.ContainsInsensitive("landmine"))
			return true;
		return false;
	}
}
