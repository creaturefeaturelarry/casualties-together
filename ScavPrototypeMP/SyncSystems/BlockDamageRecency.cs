using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Together;

// stock DamageBlock keeps at most 128 cracked cells. a new crack past that drops blockDamages[0], the cell that was
// cracked first, even while someone is still hitting it. a crack that never breaks is never removed otherwise, so the
// list stays full once a run has cracked 128 cells. a hard block (copper 2000, ilmenite 4000, steel 5000) takes about 20-50
// pickaxe swings, and if enough new cracks appear meanwhile (gunfire, explosions, other players digging) it is dropped mid-dig
// and goes back to full health. each machine keeps its own list, so this happens on the host and on clients.
// a hit now moves its cell to the end of the list, so the crack dropped is the one hit longest ago.
[HarmonyPatch(typeof(WorldGeneration), nameof(WorldGeneration.DamageBlock), new Type[] { typeof(Vector2Int), typeof(float), typeof(bool), typeof(bool), typeof(bool) })]
static class WorldGeneration_DamageBlock_RecencyPatch {
    static void Prefix(WorldGeneration __instance, Vector2Int pos) {
        if (!Net.IsRunning)
            return;
        List<BlockDamage> list = __instance.blockDamages;
        int n = list.Count;
        // the first crack at pos, like stock GetBlockDamage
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
