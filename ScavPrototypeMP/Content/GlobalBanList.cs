using CasualtiesTogetherUtils;
using Newtonsoft.Json;
using Steamworks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace Together;

// Global Steam ID bans for Public lobbies. Host enforces join kicks; clients self-leave banned hosts.
public class GlobalBanList : CasualtiesTogetherSingleton {
    public const string LobbyDataKeyPublic = "COOP_MOD_PUBLIC";
    public const string KickReasonKey = "<key:global_banned>";


    public static bool IsLocalBanned() {
        if (!KSteam.Loaded)
            return false;
        return KnownPersons.IsSteamUserBanned(KSteam.GetLocalUserSteamID().m_SteamID, true);
    }

    public static bool IsHostPublicLobby() {
        return KSteam.NumToLobbyType(UIMainMenu._STEAM_CHOSEN_LOBBYTYPE) == ELobbyType.k_ELobbyTypePublic;
    }

    // Public host kick path. Hosts can opt out via AllowGloballyBannedPlayers.
    public static bool ShouldKickBannedJoiner() {
        return IsHostPublicLobby() && !Multiplayer.rules.AllowGloballyBannedPlayers;
    }

    public static bool LobbyDataSaysPublic(CSteamID lobbyId) {
        if (!lobbyId.IsValid())
            return false;
        string v = SteamMatchmaking.GetLobbyData(lobbyId, LobbyDataKeyPublic);
        return v == "1";
    }

    // Fail-closed for Public create/switch: need a loaded list, and local user must not be banned.
    public static bool MayHostPublic(out string denyKey) {
        denyKey = null;
        if (IsLocalBanned()) {
            denyKey = "global_banned";
            return false;
        }
        return true;
    }

    public static void KickBannedMembersIfPublicHost() {
        if (!Net.IsServer || !ShouldKickBannedJoiner())
            return;
        if (!Net.TryGetSteamTransport(out TransportSteamworks tsteam) || !tsteam.i_am_owner_of_this_lobby)
            return;
        if (KSteam.CURRENT_LOBBY == null || KSteam.CURRENT_LOBBY.members == null)
            return;
        foreach (var kv in KSteam.CURRENT_LOBBY.members) {
            ulong id = kv.Key.m_SteamID;
            if (id == 0 || id == KSteam.GetLocalUserSteamID().m_SteamID)
                continue;
            if (!KnownPersons.IsSteamUserBanned(id))
                continue;
            tsteam.KickMember(kv.Key, KickReasonKey);
            tsteam.RemoveSteamUser(id);
        }
    }

    // Client: leave Public lobby if host is globally banned.
    public static bool TryLeaveIfBannedPublicHost() {
        if (Net.IsServer || !KSteam.IS_IN_LOBBY || KSteam.CURRENT_LOBBY == null)
            return false;
        CSteamID lobbyId = KSteam.CURRENT_LOBBY.lobby_steamID;
        if (!LobbyDataSaysPublic(lobbyId))
            return false;
        ulong owner = KSteam.CURRENT_LOBBY.ownerID.m_SteamID;
        if (!KnownPersons.IsSteamUserBanned(owner))
            return false;
        Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get("global_banned_host"));
        KSteam.LeaveLobbyAndResetNet(true);
        return true;
    }

    



}
