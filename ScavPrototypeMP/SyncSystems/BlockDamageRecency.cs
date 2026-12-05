using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Together;

// stock DamageBlock keeps at most 128 cracked cells. a new crack past that drops blockDamages[0],
// the cell cracked first, even while someone is still hitting it. unbroken cracks are never
// removed otherwise, so once a run fills the list, a hard block mid-dig can lose its entry and
// reset toward full health. move a re-hit cell to the end so eviction drops the least-recent hit.
[HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.DamageBlock), new[] { typeof(Vector2Int), typeof(float), typeof(bool), typeof(bool), typeof(bool) })]
static class WorldGeneration_DamageBlock_RecencyPatch {
    static void Prefix(WorldGeneration __instance, Vector2Int pos) {
        if (!Net.IsRunning)
            return;
        List<BlockDamage> list = __instance.blockDamages;
        int n = list.Count;
        // first match at pos, same as stock GetBlockDamage; skip if already last
        for (int i = 0; i < n - 1; i++) {
            BlockDamage d = list[i];
            if (d.pos == pos) {
                list.RemoveAt(i);
                list.Add(d);
                return;
            }
        }
    }
}
