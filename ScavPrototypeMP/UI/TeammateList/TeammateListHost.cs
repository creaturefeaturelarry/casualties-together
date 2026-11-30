using BepInEx.Configuration;
using BepInEx.Logging;
using CasualtiesTogetherUtils;
using UnityEngine;

namespace Together.UI.TeammateList;

internal static class TeammateListHost {
    internal static ManualLogSource Log;

    internal static Roster Roster;

    internal static ConfigEntry<KeyboardShortcut> CollapseKey;

    internal static bool ViewerUnchipped;

    internal static void Init(Plugin plugin) {
        Log = Plugin.log;
        CollapseKey = plugin.Config.Bind(
            "TeammateList",
            "CollapseKey",
            new KeyboardShortcut(KeyCode.LeftAlt),
            "Key that collapses and opens the teammate list. A modifier can be included, for example LeftControl + F8.");
        Roster = new Roster();
        Bind.EnsureRow();
        RefreshViewerChip();
        Log.LogInfo($"TeammateList integrated collapse={CollapseKey.Value}");
    }

    internal static void Tick() {
        if (Roster == null || !Multiplayer.IsNetworkActiveAndIsInGame() || Multiplayer.rules.TeammateListDisabled)
            return;
        Roster.Tick();
    }

    internal static void Draw() {
        if (Roster == null || !Multiplayer.IsNetworkActiveAndIsInGame() || Multiplayer.rules.TeammateListDisabled)
            return;
        Roster.Draw();
    }

    internal static void RefreshViewerChip() {
        // a shared run uses the world flag. a personal chip uses this body only,
        // so a chipped player still sees stats while an unchipped teammate is blank.
        bool shared = Net.IsRunning && !Multiplayer.rules.UnchippedIsIndividual;
        ScavPlayer local = ScavPlayer.LocalPlayer;
        bool next = shared || local == null ? Util.IsUnchipped() : local.IsUnchipped();
        ViewerUnchipped = next;
    }

    internal static void NoteUnchipped(ScavPlayer plr, bool unchipped) {
        if (plr == null) {
            return;
        }
        if (plr == ScavPlayer.LocalPlayer || plr.IsLocal) {
            ViewerUnchipped = unchipped;
        }
        Roster?.NoteTargetUnchipped(plr, unchipped);
    }

    internal static void NoteLayerReady() {
        RefreshViewerChip();
        Roster?.ResampleChipFlags();
    }
}