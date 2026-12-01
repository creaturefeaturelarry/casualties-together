using CasualtiesTogetherUtils;
using System.Collections.Generic;
using Together;
using UnityEngine;

namespace KrokV5Optimization;

internal static class SafetyNet {
    private const float Radius = 80f;
    private const float Close = 10f;
    private const int FarBudget = 16;

    private static readonly List<GameObject> Found = new List<GameObject>(128);
    private static readonly List<NetBody> Bodies = new List<NetBody>(16);

    private static bool _waiting;
    private static bool _logged;
    private static float _wait;
    private static int _player;
    private static int _farLeft = FarBudget;

    // host only. one living player, then the next, then the wait.
    // candidates come from the chunk lists. the overlap was an 80-unit box that filled a 256-hit buffer.
    internal static void Tick() {
        if (!Net.IsServer)
            return;

        if (_waiting) {
            _wait -= Time.deltaTime;
            if (_wait > 0f)
                return;
            _waiting = false;
            _player = 0;
            _farLeft = FarBudget;
        }

        IList<ScavPlayer> living;
        try {
            living = ScavPlayer.AllLivingPlayers;
        } catch (System.Exception ex) {
            OptimizerMain.Log.LogWarning("[KrokV5Optimization] living players: " + ex.Message);
            BeginWait();
            return;
        }

        if (living == null || living.Count == 0) {
            BeginWait();
            return;
        }

        if (_player >= living.Count)
            _player = 0;

        ScavPlayer plr = living[_player];
        if (plr != null)
            Stamp(plr);

        if (!_logged) {
            _logged = true;
            OptimizerMain.Log.LogDebug("[KrokV5Optimization] safety net reads chunk lists, then wait " + Delay().ToString("0.0") + "s");
        }

        _player++;
        if (_player >= living.Count)
            BeginWait();
    }

    // rest after the last living player. the next loop starts at the first player again.
    private static void BeginWait() {
        _waiting = true;
        _wait = Delay();
        _player = 0;
        _farLeft = FarBudget;
    }

    private const float WaitSeconds = 1.9f;

    private static float Delay() {
        return WaitSeconds;
    }

    // chunk lists already hold the items and buildings. backgrounds and inventories stay list walks.
    private static void Stamp(ScavPlayer plr) {
        Vector2 pos = plr.pos;
        _farLeft = FarBudget;
        Found.Clear();
        try {
            ChunkSleep.CollectForSync(pos, Radius, Found);
            for (int i = 0; i < Found.Count; i++) {
                GameObject go = Found[i];
                if (go == null)
                    continue;
                Note(go, pos);
                if (!go.TryGetComponent<Container>(out Container container))
                    continue;
                foreach (Item item in container.GetAllItems()) {
                    if (item != null)
                        Note(item.gameObject, pos);
                }
            }
        } catch (System.Exception ex) {
            OptimizerMain.Log.LogWarning("[KrokV5Optimization] chunk stamp: " + ex.Message);
        }

        try {
            foreach (GameObject go in NetObjectRegistry.GetIdentifiedBackgroundsInRadius(pos, Radius))
                Note(go, pos);

            if (plr.body != null) {
                foreach (Item item in plr.body.GetAllItemsThorough()) {
                    if (item != null)
                        Note(item.gameObject, pos);
                }
            }

            Bodies.Clear();
            NetBody.GetBodiesInRadius(pos, Radius, Bodies);
            if (plr.body != null && plr.body.TryGetNetBody(out NetBody self))
                Bodies.Remove(self);
            for (int i = 0; i < Bodies.Count; i++) {
                NetBody other = Bodies[i];
                if (other == null || other.body == null)
                    continue;
                foreach (Item item in other.body.GetAllItemsThorough()) {
                    if (item != null)
                        Note(item.gameObject, pos);
                }
            }
        } catch (System.Exception ex) {
            OptimizerMain.Log.LogWarning("[KrokV5Optimization] quadrant extras: " + ex.Message);
        }
    }

    // register an unregistered object the game should sync. within 10 units always. farther objects share a budget of 16.
    // crystals are dense on layer 7+: never use the unlimited close band - always spend far budget (skiplayer flood).
    private static void Note(GameObject go, Vector2 pos) {
        if (go == null || NetObjectRegistry.IsRegistered(go) || !NetObjectRegistry.ObjectShouldBeSynced(go))
            return;
        // outside the 3x3 the far pass drops the id and leaves the mesh. registering it out here just repeats that.
        if (!NetObjectRegistry.ShouldKeepRegistered(go))
            return;

#if FULLGAME
		bool crystal = CrystalAuthority.LooksLikeCrystal(go);
#else
        bool crystal = false;
#endif
        bool close = !crystal && ((Vector2)go.transform.position - pos).sqrMagnitude <= Close * Close;
        if (!close) {
            int cost = crystal ? 2 : 1;
            if (_farLeft < cost)
                return;
            _farLeft -= cost;
        }

        NetObjectRegistry.NewGO(go);
    }
}