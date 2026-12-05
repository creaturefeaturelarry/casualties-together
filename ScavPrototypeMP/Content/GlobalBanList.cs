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
    public const string RemoteUrl = "https://raw.githubusercontent.com/creaturefeaturelarry/casualties-together/main/bans.json";
    public const string LobbyDataKeyPublic = "COOP_MOD_PUBLIC";
    public const string KickReasonKey = "<key:global_banned>";
    const float HostRefreshSeconds = 300f;

    public static GlobalBanList Instance { get; private set; }

    static readonly HashSet<ulong> Banned = new HashSet<ulong>();
    static bool _hasList;
    static bool _refreshing;
    static float _nextHostRefresh;
    static string CachePath => Path.Combine(BepInEx.Paths.CachePath, "together-bans.json");

    public static bool HasList => _hasList;

    void Awake() {
        Instance = this;
    }

    void Start() {
        // seed empty so Public isn't bricked before the first successful GitHub fetch
        if (!LoadCache())
            ApplyBody("{\"v\":1,\"ids\":\"\"}");
        _ = RefreshAsync();
    }

    void Update() {
        if (!Net.IsRunning || !Net.IsServer || !IsHostPublicLobby())
            return;
        if (Time.realtimeSinceStartup < _nextHostRefresh)
            return;
        _nextHostRefresh = Time.realtimeSinceStartup + HostRefreshSeconds;
        _ = RefreshAsync(kickAfter: true);
    }

    public static bool IsBanned(ulong steamId) {
        return steamId != 0 && _hasList && Banned.Contains(steamId);
    }

    public static bool IsLocalBanned() {
        if (!KSteam.Loaded)
            return false;
        return IsBanned(KSteam.GetLocalUserSteamID().m_SteamID);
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
        if (!_hasList) {
            denyKey = "global_ban_list_missing";
            return false;
        }
        if (IsLocalBanned()) {
            denyKey = "global_banned";
            return false;
        }
        return true;
    }

    public static async Task<bool> RefreshAsync(bool kickAfter = false) {
        if (_refreshing)
            return _hasList;
        _refreshing = true;
        try {
            string body = await DownloadAsync();
            if (string.IsNullOrEmpty(body))
                return _hasList;
            if (!ApplyBody(body))
                return _hasList;
            try {
                Directory.CreateDirectory(BepInEx.Paths.CachePath);
                File.WriteAllText(CachePath, body);
            } catch (Exception e) {
                log.warn($"GlobalBanList cache write: {e.Message}");
            }
            if (kickAfter)
                KickBannedMembersIfPublicHost();
            return true;
        } catch (Exception e) {
            log.warn($"GlobalBanList refresh: {e.Message}");
            return _hasList;
        } finally {
            _refreshing = false;
        }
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
            if (!IsBanned(id))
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
        if (!IsBanned(owner))
            return false;
        Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get("global_banned_host"));
        KSteam.LeaveLobbyAndResetNet(true);
        return true;
    }

    static bool LoadCache() {
        try {
            if (!File.Exists(CachePath))
                return false;
            return ApplyBody(File.ReadAllText(CachePath));
        } catch (Exception e) {
            log.warn($"GlobalBanList cache read: {e.Message}");
            return false;
        }
    }

    static async Task<string> DownloadAsync() {
        using (var client = new HttpClient()) {
            client.DefaultRequestHeaders.UserAgent.ParseAdd("CasualtiesTogether/GlobalBanList");
            client.Timeout = TimeSpan.FromSeconds(12);
            HttpResponseMessage result = await client.GetAsync(RemoteUrl);
            result.EnsureSuccessStatusCode();
            return await result.Content.ReadAsStringAsync();
        }
    }

    static bool ApplyBody(string body) {
        if (string.IsNullOrWhiteSpace(body))
            return false;
        FileDto dto;
        try {
            dto = JsonConvert.DeserializeObject<FileDto>(body);
        } catch (Exception e) {
            log.warn($"GlobalBanList parse: {e.Message}");
            return false;
        }
        if (dto == null)
            return false;

        var next = new HashSet<ulong>();
        if (!string.IsNullOrEmpty(dto.ids)) {
            string decoded;
            try {
                decoded = Encoding.UTF8.GetString(Convert.FromBase64String(dto.ids));
            } catch (Exception e) {
                log.warn($"GlobalBanList base64: {e.Message}");
                return false;
            }
            using (var reader = new StringReader(decoded)) {
                string line;
                while ((line = reader.ReadLine()) != null) {
                    line = line.Trim();
                    if (line.Length == 0 || line[0] == '#')
                        continue;
                    if (ulong.TryParse(line, out ulong id) && id != 0)
                        next.Add(id);
                }
            }
        }

        Banned.Clear();
        foreach (ulong id in next)
            Banned.Add(id);
        _hasList = true;
        _nextHostRefresh = Time.realtimeSinceStartup + HostRefreshSeconds;
#if TESTING
        log.l($"GlobalBanList loaded {Banned.Count} id(s)");
#endif
        return true;
    }

    class FileDto {
        public int v;
        public string ids;
    }
}
