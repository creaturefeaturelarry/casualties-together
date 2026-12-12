using BepInEx.Logging;
using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteNetLib;
using LiteNetLib.Utils;
using Steamworks;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Unity.VisualScripting;
using UnityEngine;
using static Together.KSteam;

namespace Together {


    public class TransportSteamworks : NetTransportBase {

        public TransportSteamworks() {
            hostLobbyBucket = (byte)UnityEngine.Random.Range(0, KSteam.MAX_LOBBY_BUCKETS);

            // https://partner.steamgames.com/doc/api/steamnetworkingtypes#:~:text=k_ESteamNetworkingConfig_SendBufferSize
            const int defaultBufferSizeLimit = 524288;

            int sendBufferSizeBytes = defaultBufferSizeLimit * 2;

            GCHandle handle = System.Runtime.InteropServices.GCHandle.Alloc(sendBufferSizeBytes, System.Runtime.InteropServices.GCHandleType.Pinned);

            SteamNetworkingUtils.SetConfigValue(
                Steamworks.ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendBufferSize,
                Steamworks.ESteamNetworkingConfigScope.k_ESteamNetworkingConfig_Global,
                IntPtr.Zero,
                Steamworks.ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32,
                handle.AddrOfPinnedObject()
            );

            // Floor, not a target. A slow peer stays here until a probe succeeds.
            // 512 KB/s filled the 1 MB mailbox and showed up as a 2 second queue.
            SetSteamInt(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_SendRateMin, 256 * 1024);

        }

        public bool is_steamserver = false;

        public int DefaultTimeoutMS = 30000;

        public bool i_am_owner_of_this_lobby => KSteam.CURRENT_LOBBY.ownerID == KSteam.GetLocalUserSteamID();

        public bool IsInitialized {
            get {
                try {
                    if (is_steamserver) {
                        InteropHelp.TestIfAvailableGameServer();
                    } else {
                        InteropHelp.TestIfAvailableClient();
                    }

                    return true;
                } catch {
                    return false;
                }
            }
        }

        private void OnConnectionStatusChanged(SteamNetConnectionStatusChangedCallback_t pCallback) {
            try {
                // Disposed transports can still have callbacks queued by Steam.
                if (!ReferenceEquals(Net.Transport, this)) return;
                // dedicated browser-ping virtual port - never treat as a game client
                if (BrowserSteamPing.HandleTransportCallback(pCallback)) {
                    return;
                }
                if (BrowserSteamPing.IsStrayPing(pCallback)) {
                    log.l("[steam] ignore ping conn=" + pCallback.m_hConn.m_HSteamNetConnection
                        + " state=" + pCallback.m_info.m_eState
                        + " debug=\"" + OneLine(pCallback.m_info.m_szEndDebug) + "\""
                        + " desc=\"" + OneLine(pCallback.m_info.m_szConnectionDescription) + "\"");
                    return;
                }
                LogSteamState(pCallback);


#if !RELEASE
                KSteam.steamtestlog($"{this.GetType().Name}.OnConnectionStatusChanged [" + SteamNetConnectionStatusChangedCallback_t.k_iCallback + " - SteamNetConnectionStatusChangedCallback] - " + pCallback.m_hConn + " -- " + pCallback.m_info + " -- " + pCallback.m_eOldState);
#endif


                if (pCallback.m_info.m_eState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connecting) {
                    //this happens when someone asked to connect to us, in the case of NetCode for GameObject this should only happen if we are a server/host
                    //the current standard is to blindly accept ... NetCode for GO should really consider a validation model for connections
                    if (log.verbose) {
                        KSteam.steamtestlog($"OnConnectionStatusChanged: - connection request from " + pCallback.m_info.m_identityRemote.GetSteamID64());
                    }

                    if (Net.IsServer) {

                        if (connectionMapping.Count > Multiplayer.PLAYER_COUNT_LIMIT) {
#if !RELEASE
                            if (log.verbose) {
                                KSteam.steamtestlog($"OnConnectionStatusChanged: Rejecting connection {pCallback.m_info.m_identityRemote.GetSteamID64()}");
                            }
#endif

                            bool res2;
                            if (is_steamserver) {
                                res2 = SteamGameServerNetworkingSockets.CloseConnection(pCallback.m_hConn, 0, "MP max players", false);
                            } else {
                                res2 = SteamNetworkingSockets.CloseConnection(pCallback.m_hConn, 0, "MP max players", false);
                            }


                            return;
                        }


                        EResult res;
                        if (is_steamserver) {
                            res = SteamGameServerNetworkingSockets.AcceptConnection(pCallback.m_hConn);
                        } else {
                            res = SteamNetworkingSockets.AcceptConnection(pCallback.m_hConn);
                        }

                        if (res == EResult.k_EResultOK) {
                            if (Net.IsServer) {
                                if (log.verbose) {
                                    KSteam.steamtestlog($"OnConnectionStatusChanged: Accepting connection {pCallback.m_info.m_identityRemote.GetSteamID64()}");
                                }

                                var clientId = pCallback.m_info.m_identityRemote.GetSteamID64();

                                //this should be a new connection, record it
                                if (connectionMapping.ContainsKey(clientId) == false) {
                                    SteamConnectionData nCon = new SteamConnectionData(pCallback.m_info.m_identityRemote.GetSteamID());
                                    nCon.connection = pCallback.m_hConn;
                                    connectionMapping.Add(clientId, nCon);
                                }
                            } else {
                                if (log.verbose) {
                                    KSteam.steamtestlog($"OnConnectionStatusChanged: Connection {pCallback.m_info.m_identityRemote.GetSteamID64()} could not be accepted: this is not a server");
                                }
                            }
                        } else {
                            if (log.verbose) {
                                KSteam.steamtestlog($"OnConnectionStatusChanged: Connection {pCallback.m_info.m_identityRemote.GetSteamID64()} could not be accepted: {res}");
                            }
                        }
                    }
                } else if (pCallback.m_info.m_eState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_Connected) {
                    if (log.verbose) {
                        KSteam.steamtestlog($"OnConnectionStatusChanged: connection request to " + pCallback.m_info.m_identityRemote.GetSteamID64() + " was accepted!");
                    }

                    var clientId = pCallback.m_info.m_identityRemote.GetSteamID64();


                    //we should already have it but if not record the server connection that was just accepted
                    if (connectionMapping.ContainsKey(clientId) == false) {
                        SteamConnectionData nCon = new SteamConnectionData(pCallback.m_info.m_identityRemote.GetSteamID());
                        nCon.connection = pCallback.m_hConn;
                        nCon.Ready = true;
                        connectionMapping.Add(clientId, nCon);
                    } else {
                        //should be redundent but update the conneciton handle anyway
                        connectionMapping[clientId].connection = pCallback.m_hConn;
                        connectionMapping[clientId].Ready = true;
                    }

                    //return NetworkEvent.Connect;
                    return;
                } else if (
                    pCallback.m_info.m_eState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ClosedByPeer
                    || pCallback.m_info.m_eState == ESteamNetworkingConnectionState.k_ESteamNetworkingConnectionState_ProblemDetectedLocally
                ) {

                    var client_steamId = pCallback.m_info.m_identityRemote.GetSteamID64();

                    //the connection is no more
                    if (log.verbose) {
                        KSteam.steamtestlog($"OnConnectionStatusChanged: Connection closed for {BetterToStringFromSteamID(client_steamId)} state changed: {pCallback.m_info.m_eState}    lobby owner:{BetterToStringFromSteamID(KSteam.CURRENT_LOBBY.ownerID.m_SteamID)}");
                    }

                    if (LobbyHostTransfer.HandlePlannedDisconnect(client_steamId)) return;
                    bool gameLink = serverUser != null && pCallback.m_hConn == serverUser.connection;
                    if (client_steamId == KSteam.CURRENT_LOBBY.ownerID.m_SteamID && gameLink) {
                        ESteamNetConnectionEnd ownerEnd = (ESteamNetConnectionEnd)pCallback.m_info.m_eEndReason;
                        log.l("[steam] owner-down end=" + ownerEnd
                            + " (" + pCallback.m_info.m_eEndReason + ")"
                            + " debug=\"" + OneLine(pCallback.m_info.m_szEndDebug) + "\""
                            + " state=" + pCallback.m_info.m_eState);
                        Multiplayer.ShutdownNetwork();
                        Multiplayer.DoMultiplayerStatusMessageLog(string.Format(Lang.Get("steam_connection_closed"), pCallback.m_info.m_eState.ToString().TrimStart("k_ESteamNetworkingConnectionState_")));
                    } else if (client_steamId == KSteam.CURRENT_LOBBY.ownerID.m_SteamID) {
                        log.l("[steam] ignore other owner conn=" + pCallback.m_hConn.m_HSteamNetConnection
                            + " game=" + (serverUser != null ? serverUser.connection.m_HSteamNetConnection.ToString() : "none")
                            + " state=" + pCallback.m_info.m_eState
                            + " debug=\"" + OneLine(pCallback.m_info.m_szEndDebug) + "\"");
                    } else {
                        // socket died on its own. not a lobby callback. log it before we stop sending.
                        ESteamNetConnectionEnd endReason = (ESteamNetConnectionEnd)pCallback.m_info.m_eEndReason;
                        string endDebug = OneLine(pCallback.m_info.m_szEndDebug);
                        string persona = SteamFriends.GetFriendPersonaName((CSteamID)client_steamId);
                        bool closeP2p = connectionMapping.ContainsKey(client_steamId);
                        ulong lobbyId = KSteam.CURRENT_LOBBY.lobby_steamID.m_SteamID;
                        int memberCount = SteamMatchmaking.GetNumLobbyMembers(KSteam.CURRENT_LOBBY.lobby_steamID);
                        log.l("[lobby-left] trigger=OnConnectionStatusChanged steam=" + client_steamId
                            + " name=\"" + OneLine(persona) + "\""
                            + " state=" + pCallback.m_info.m_eState + " (" + ((int)pCallback.m_info.m_eState) + ")"
                            + " old=" + pCallback.m_eOldState + " (" + ((int)pCallback.m_eOldState) + ")"
                            + " end=" + endReason + " (" + pCallback.m_info.m_eEndReason + ")"
                            + " debug=\"" + endDebug + "\""
                            + " lobby=" + lobbyId
                            + " members=" + memberCount
                            + " closeP2P=" + (closeP2p ? 1 : 0)
                            + " method=TransportSteamworks.RemoveSteamUser");
                        //remove the mapped connection info
                        RemoveSteamUser(client_steamId);
                    }

                    //return NetworkEvent.Disconnect;
                    return;
                } else {
                    var client_steamId = pCallback.m_info.m_identityRemote.GetSteamID64();
                    if (log.verbose) {
                        KSteam.steamtestlog($"OnConnectionStatusChanged: Connection closed for {BetterToStringFromSteamID(client_steamId)} state changed: {pCallback.m_info.m_eState}    lobby owner:{BetterToStringFromSteamID(KSteam.CURRENT_LOBBY.ownerID.m_SteamID)}");
                    }
                }

            } catch (Exception e) {
                Plugin.Logger.LogError("OnConnectionStatusChanged: " + e.ToString());
            }
        }

        // ts is stolen from unity NGO steamworks.net transport
        internal class SteamConnectionData {
            internal SteamConnectionData(CSteamID steamId) {
                id = steamId;
            }

            internal SteamNetConnectionRealTimeStatus_t connectionStatus = new();
            internal CSteamID id;
            internal HSteamNetConnection connection;
            // The IO thread stays off this handle until the handshake has reached Connected.
            internal bool Ready;



            public override string ToString() {
                return $"SteamConnectionData(ID:{id}, connection:{connection})";
            }
        }

        private Callback<SteamNetConnectionStatusChangedCallback_t> onConnectionChange = null;
        public SteamNetworkingConfigValue_t[] options = new SteamNetworkingConfigValue_t[0];

        // Steam leaves TimeoutInitial / TimeoutConnected at 10s when options is empty. The host rule replaces that.
        public static int LobbyTimeoutMs() {
            float seconds = 10f;
            try {
                seconds = Multiplayer.rules.LobbyTimeoutSeconds;
            } catch {
            }
            if (seconds < 5f) seconds = 5f;
            if (seconds > 120f) seconds = 120f;
            return (int)(seconds * 1000f);
        }

        static int ConnectTimeoutMs() {
            int ms = LobbyTimeoutMs();
            try {
                if (KSteam.CURRENT_LOBBY.metadata != null) {
                    foreach (var kv in KSteam.CURRENT_LOBBY.metadata) {
                        if (kv.Key == null || !kv.Key.Equals(KSteam.LOBBYDATAKEY_CONNECT_TIMEOUT, StringComparison.OrdinalIgnoreCase)) continue;
                        if (int.TryParse(kv.Value, out int fromLobby) && fromLobby >= 5000 && fromLobby <= 120000) {
                            ms = fromLobby;
                        }
                        break;
                    }
                }
            } catch {
            }
            return ms;
        }

        static void ApplySteamConnectTimeout(int ms) {
            SetSteamInt(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutInitial, ms);
            SetSteamInt(ESteamNetworkingConfigValue.k_ESteamNetworkingConfig_TimeoutConnected, ms);
        }

        static void SetSteamInt(ESteamNetworkingConfigValue key, int value) {
            GCHandle handle = GCHandle.Alloc(value, GCHandleType.Pinned);
            try {
                SteamNetworkingUtils.SetConfigValue(
                    key,
                    ESteamNetworkingConfigScope.k_ESteamNetworkingConfig_Global,
                    IntPtr.Zero,
                    ESteamNetworkingConfigDataType.k_ESteamNetworkingConfig_Int32,
                    handle.AddrOfPinnedObject()
                );
            } finally {
                if (handle.IsAllocated) handle.Free();
            }
        }
        public HSteamListenSocket listenSocket { get; private set; }
        internal SteamConnectionData serverUser { get; private set; }
        internal readonly Dictionary<ulong, SteamConnectionData> connectionMapping = new Dictionary<ulong, SteamConnectionData>();
        // one buffer for the life of the transport. A client used to allocate 65535 slots every frame.
        const int ClientPollCap = 256;

        public byte hostLobbyBucket;

        //cALLED ONLY FROM  OnWantToHostLobby !!!!
        internal bool CreateServerSocket() {
            if (listenSocket != HSteamListenSocket.Invalid) {
                log.error($"{this.GetType().Name}.CreateServerSocket : Socket already exists !!!!!!!!! {listenSocket}");
                return false;
            }

            if (onConnectionChange == null) {
                if (is_steamserver) {
                    onConnectionChange = Callback<SteamNetConnectionStatusChangedCallback_t>.CreateGameServer(OnConnectionStatusChanged);
                } else {
                    onConnectionChange = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnConnectionStatusChanged);
                }
            }

            if (options == null) {
                options = new SteamNetworkingConfigValue_t[0];
            }

            int timeoutMs = LobbyTimeoutMs();
            ApplySteamConnectTimeout(timeoutMs);

            if (is_steamserver) {
                listenSocket = SteamGameServerNetworkingSockets.CreateListenSocketP2P(0, options.Length, options);
            } else {
                listenSocket = SteamNetworkingSockets.CreateListenSocketP2P(0, options.Length, options);
            }

            // real browser RTT probes connect here; accept+close without joining the game
            if (!is_steamserver) {
                BrowserSteamPing.EnsureHostListen();
            }
            if (Net.IsDedicatedServer)
                OwnerPipe.Listen();

            log.l("[steam] listen role=host socket=" + listenSocket.m_HSteamListenSocket
                + " ok=" + (listenSocket != HSteamListenSocket.Invalid ? 1 : 0)
                + " timeoutMs=" + timeoutMs
                + " " + RelayBits()
                + " " + LobbyBits());

            return listenSocket != HSteamListenSocket.Invalid;
        }
        internal bool CreateClientSocket() {
            if (listenSocket != HSteamListenSocket.Invalid) {
                log.error($"{this.GetType().Name}.CreateClientSocket : Socket already exists! {listenSocket}");
                return false;
            }

            if (onConnectionChange == null) {
                if (is_steamserver) {
                    onConnectionChange = Callback<SteamNetConnectionStatusChangedCallback_t>.CreateGameServer(OnConnectionStatusChanged);
                } else {
                    onConnectionChange = Callback<SteamNetConnectionStatusChangedCallback_t>.Create(OnConnectionStatusChanged);
                }
            }

            var ConnectToSteamID = KSteam.CURRENT_LOBBY.ownerID;
            int timeoutMs = ConnectTimeoutMs();
            ApplySteamConnectTimeout(timeoutMs);

            serverUser = new SteamConnectionData((CSteamID)(ConnectToSteamID));

            try {
                if (is_steamserver) {
                    SteamGameServerNetworkingUtils.InitRelayNetworkAccess();
                } else {
                    SteamNetworkingUtils.InitRelayNetworkAccess();
                }

                SteamNetworkingIdentity smi = new SteamNetworkingIdentity();
                smi.SetSteamID(serverUser.id);
                if (is_steamserver) {
                    serverUser.connection = SteamGameServerNetworkingSockets.ConnectP2P(ref smi, 0, options.Length, options);
                } else {
                    serverUser.connection = SteamNetworkingSockets.ConnectP2P(ref smi, 0, options.Length, options);
                }

                connectionMapping.Add((ulong)ConnectToSteamID, serverUser);

                bool ok = serverUser.connection != HSteamNetConnection.Invalid;
                log.l("[steam] connect role=client target=" + (ulong)ConnectToSteamID
                    + " conn=" + serverUser.connection.m_HSteamNetConnection
                    + " ok=" + (ok ? 1 : 0)
                    + " timeoutMs=" + timeoutMs
                    + " " + RelayBits()
                    + " " + RouteBits(serverUser.connection)
                    + " " + LobbyBits());
                return ok;
            } catch (Exception ex) {
                log.error($"{this.GetType().Name}.CreateClientSocket : Client could not be started !! {ex.Message}");
                log.l("[steam] connect role=client target=" + (ulong)ConnectToSteamID + " fail=\"" + OneLine(ex.Message) + "\"");
                return false;
            }
        }

        // one line per steam state change. release builds were only printing the final "problem detected locally".
        void LogSteamState(SteamNetConnectionStatusChangedCallback_t cb) {
            ulong remote = 0;
            try {
                remote = cb.m_info.m_identityRemote.GetSteamID64();
            } catch (Exception) {
            }
            ESteamNetConnectionEnd end = (ESteamNetConnectionEnd)cb.m_info.m_eEndReason;
            string name = "";
            if (remote != 0) {
                try {
                    name = SteamFriends.GetFriendPersonaName((CSteamID)remote);
                } catch (Exception) {
                }
            }
            bool owner = false;
            try {
                owner = remote != 0 && remote == KSteam.CURRENT_LOBBY.ownerID.m_SteamID;
            } catch (Exception) {
            }
            log.l("[steam] state role=" + (Net.IsServer ? "host" : "client")
                + " conn=" + cb.m_hConn.m_HSteamNetConnection
                + " remote=" + remote
                + " name=\"" + OneLine(name) + "\""
                + " owner=" + (owner ? 1 : 0)
                + " old=" + cb.m_eOldState + "(" + (int)cb.m_eOldState + ")"
                + " state=" + cb.m_info.m_eState + "(" + (int)cb.m_info.m_eState + ")"
                + " end=" + end + "(" + cb.m_info.m_eEndReason + ")"
                + " debug=\"" + OneLine(cb.m_info.m_szEndDebug) + "\""
                + " desc=\"" + OneLine(cb.m_info.m_szConnectionDescription) + "\""
                + " map=" + connectionMapping.Count
                + " " + RelayBits()
                + " " + RouteBits(cb.m_hConn)
                + " " + LobbyBits());
        }

        static string AvailShort(ESteamNetworkingAvailability avail) {
            string name = avail.ToString();
            const string prefix = "k_ESteamNetworkingAvailability_";
            if (name.StartsWith(prefix)) {
                name = name.Substring(prefix.Length);
            }
            return name + "(" + (int)avail + ")";
        }

        // relay readiness at this instant. a slow join that is already Current is not waiting on startup.
        string RelayBits() {
            try {
                SteamRelayNetworkStatus_t status;
                ESteamNetworkingAvailability avail = is_steamserver
                    ? SteamGameServerNetworkingUtils.GetRelayNetworkStatus(out status)
                    : SteamNetworkingUtils.GetRelayNetworkStatus(out status);
                return "relay=" + AvailShort(avail)
                    + " config=" + AvailShort(status.m_eAvailNetworkConfig)
                    + " any=" + AvailShort(status.m_eAvailAnyRelay)
                    + " pinging=" + status.m_bPingMeasurementInProgress
                    + " msg=\"" + OneLine(status.m_debugMsg) + "\"";
            } catch (Exception e) {
                return "relayErr=" + e.GetType().Name;
            }
        }

        // steam's own route text: selected transport, relay pop, and why it is still searching.
        string RouteBits(HSteamNetConnection conn) {
            try {
                string detail;
                int n = is_steamserver
                    ? SteamGameServerNetworkingSockets.GetDetailedConnectionStatus(conn, out detail, 2048)
                    : SteamNetworkingSockets.GetDetailedConnectionStatus(conn, out detail, 2048);
                if (n < 0 || string.IsNullOrEmpty(detail)) {
                    return "route=none";
                }
                string line = OneLine(detail);
                if (line.Length > 800) {
                    line = line.Substring(0, 800);
                }
                return "route=\"" + line + "\"";
            } catch (Exception e) {
                return "routeErr=" + e.GetType().Name;
            }
        }

        string LobbyBits() {
            ulong lobby = 0;
            ulong owner = 0;
            int members = -1;
            try {
                lobby = KSteam.CURRENT_LOBBY.lobby_steamID.m_SteamID;
                owner = KSteam.CURRENT_LOBBY.ownerID.m_SteamID;
                if (lobby != 0) {
                    members = SteamMatchmaking.GetNumLobbyMembers(KSteam.CURRENT_LOBBY.lobby_steamID);
                }
            } catch (Exception) {
            }
            return "lobby=" + lobby + " lobbyOwner=" + owner + " members=" + members;
        }


        internal bool CreateLobby(ELobbyType lobbyType) {

#if PLAYTEST
        lobbyType = ELobbyType.k_ELobbyTypePublic; 
#endif

            if (Multiplayer.PLAYER_COUNT_LIMIT > Multiplayer.CONST_MAX_POSSIBLE_PLAYER_COUNT) {
                Multiplayer.PLAYER_COUNT_LIMIT = Multiplayer.CONST_MAX_POSSIBLE_PLAYER_COUNT;
            }

            KSteam.CURRENT_LOBBY.locked = false;
            SteamAPICall_t handle = SteamMatchmaking.CreateLobby(lobbyType, Multiplayer.PLAYER_COUNT_LIMIT);
            KSteam.OnLobbyCreatedCallResult.Set(handle);

            Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get("steam_creating_lobby"));

            if (log.verbose) {
                log.l(this.GetType().Name + ".CreateLobby");
            }

            return true;
        }


        public static bool OnWantToHostLobby(Net.NetType type, ELobbyType lobbyType) {
            Net.ShutdownReset();

            if (!KSteam.Loaded) {
                log.error($"Steam is not loaded!");
                return false;
            }

            if (type == Net.NetType.Client) {
                log.error($"what  {new StackTrace()}");
                return false;
            }

            if (lobbyType == ELobbyType.k_ELobbyTypePublic) {
                
                if (!GlobalBanList.MayHostPublic(out string denyKey)) {
                    Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get(denyKey));
                    Util.PlayUISound(PlayerCamera.UISoundType.Deny);
                    return false;
                }
            }

            if (!Net.VerifyMyServerName()) {
                if (!NsfwContentFilter.LastCreateWasRejected) {
                    Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get("net_invalid_server_name"));
                }

                return false;
            }

            try {

                UIMainMenu._STEAM_CHOSEN_LOBBYTYPE = KSteam.LobbyTypeToNum(lobbyType);
                Net.TransportCreated(type);
                TransportSteamworks t = new TransportSteamworks();
                Net.Transport = t;

                if (!t.IsInitialized) {
                    log.error($"STEAM: IsInitialized is false!");
                    Net.ShutdownReset();
                    return false;
                }

                if (t.CreateLobby(lobbyType)) {
                    // it waits for steam answer
                    return true;
                } else {
                    // never errors
                }

            } catch (Exception e) {
                log.error("TransportSteamworks.OnWantToHostLobby: " + e.ToString());
                Net.ShutdownReset();
            }

            return false;
        }

        public static bool OnWantToJoinLobby(ulong lobby_steamID) {
            Net.ShutdownReset();

            KSteam.CURRENT_LOBBY.locked = true;

            if (!KSteam.Loaded) {
                log.error($"Steam is not loaded!");
                return false;
            }
            Net.NetType type = Net.NetType.Client;

            try {

                Net.TransportCreated(type);
                TransportSteamworks t = new TransportSteamworks();
                Net.Transport = t;

                if (!t.IsInitialized) {
                    log.error($"STEAM: IsInitialized is false!");
                    Net.ShutdownReset();
                    return false;
                }

                KSteam.OnLobbyEnterCallResult.Set(SteamMatchmaking.JoinLobby(new CSteamID(lobby_steamID)));

                return true;

            } catch (Exception e) {
                log.error("TransportSteamworks.OnWantToConnect: " + e.ToString());
                Net.ShutdownReset();
            }

            return false;
        }




        public void Update() {
            if (!KSteam.Loaded && KSteam.CURRENT_LOBBY.lobby_steamID != CSteamID.Nil) {
                return;
            }

            // callbacks are run by the singleton

            OwnerPipe.Poll(this);
            EnsureIo();
            LogSendFails();
            UpdateTheIDDicts();
            PublishPollSnapshot();
            _ioClient = Net.IsClient;
            DrainHostPace();
            KickIo();
            _Update_PollMessages();

            one_second_timer += Time.unscaledDeltaTime;
            if (one_second_timer > 1) {
                one_second_timer = 0;

                UpdateOneSecond();
            }
        }
        float one_second_timer = -1;

        public SteamNetConnectionRealTimeStatus_t client_status = new();
        void UpdateOneSecond() {
            CheckLobbyMembersList();
            if (_nativeIo != IntPtr.Zero && ApplyNativeStatus())
                return;

            SteamNetConnectionRealTimeStatus_t status = new();
            SteamNetConnectionRealTimeLaneStatus_t laneStatus = new();
            if (Net.IsServer) {

                foreach (SteamConnectionData connectionData in connectionMapping.Values) {
                    var result = SteamNetworkingSockets.GetConnectionRealTimeStatus(connectionData.connection, ref status, 0, ref laneStatus);
                    if (result == EResult.k_EResultOK) {
                        int ping_ms = status.m_nPing;

                        if (SteamIDToNetPlayerDict.TryGetValue(connectionData.id.m_SteamID, out ScavPlayer plr)) {
                            plr.ping = ((float)ping_ms) * 0.001f;
                        }

                        connectionData.connectionStatus = status;
                    }
                }

            } else {
                if (serverUser != null && serverUser.connection != HSteamNetConnection.Invalid) {
                    var result = SteamNetworkingSockets.GetConnectionRealTimeStatus(serverUser.connection, ref status, 0, ref laneStatus);
                    if (result == EResult.k_EResultOK) {
                        int ping_ms = status.m_nPing;

                        float ping_s = ((float)ping_ms) * 0.001f;

                        ClientMain.LOCAL_PING = ping_ms;
                        ClientMain.MY_CONNECTION_QUALITY = (byte)(Mathf.Clamp01(status.m_flConnectionQualityLocal) * 100);
                        client_status = status;
                        return;
                    }
                }
                client_status = new();
            }

        }



        bool ApplyNativeStatus() {
            var rows = new SteamIoNative.NativeStatus[64];
            int n;
            try {
                n = SteamIoNative.CopyStatus(_nativeIo, rows, out int pollUs);
                OffMain.NoteStatus(pollUs);
            } catch (EntryPointNotFoundException) {
                return false;
            }
            if (n <= 0)
                return true;
            if (Net.IsServer) {
                for (int i = 0; i < n; i++) {
                    if (rows[i].Ok == 0)
                        continue;
                    if (SteamIDToNetPlayerDict.TryGetValue(rows[i].SteamId, out ScavPlayer plr))
                        plr.ping = rows[i].Ping * 0.001f;
                }
                return true;
            }
            for (int i = 0; i < n; i++) {
                if (rows[i].Ok == 0)
                    continue;
                SteamIoNative.NativeStatus row = rows[i];
                var status = new SteamNetConnectionRealTimeStatus_t();
                status.m_eState = (ESteamNetworkingConnectionState)row.State;
                status.m_nPing = row.Ping;
                status.m_flConnectionQualityLocal = row.QualityLocal;
                status.m_flConnectionQualityRemote = row.QualityRemote;
                status.m_flOutPacketsPerSec = row.OutPps;
                status.m_flOutBytesPerSec = row.OutBps;
                status.m_flInPacketsPerSec = row.InPps;
                status.m_flInBytesPerSec = row.InBps;
                status.m_nSendRateBytesPerSecond = row.SendRate;
                status.m_cbPendingUnreliable = row.PendingUnreliable;
                status.m_cbPendingReliable = row.PendingReliable;
                status.m_cbSentUnackedReliable = row.SentUnacked;
                status.m_usecQueueTime = (SteamNetworkingMicroseconds)row.QueueTime;
                ClientMain.LOCAL_PING = row.Ping;
                ClientMain.MY_CONNECTION_QUALITY = (byte)(Mathf.Clamp01(row.QualityLocal) * 100f);
                client_status = status;
                return true;
            }
            return true;
        }

        void CheckLobbyMembersList() {
            if (!KSteam.IS_IN_LOBBY) {
                return;
            }

            float DefaultTimeoutInSeconds = (float)DefaultTimeoutMS * 0.001f;

            double curtime = Time.realtimeSinceStartupAsDouble;
            if (i_am_owner_of_this_lobby) {
                foreach (KeyValuePair<CSteamID, LobbyMember> item in KSteam.CURRENT_LOBBY.members) {
                    if (KSteam.GetLocalUserSteamID() == item.Key) {
                        item.Value.server_last_data_receive_time = curtime;
                        continue;
                    }

                    double lastdatareceived_time = curtime - item.Value.server_last_data_receive_time;

                    if (lastdatareceived_time > DefaultTimeoutInSeconds) {
                        // local 1s poll, not a steam callback. DefaultTimeoutMS since their last packet.
                        ulong idleSteam = item.Key.m_SteamID;
                        string idleName = SteamFriends.GetFriendPersonaName(item.Key);
                        bool closeP2p = connectionMapping.ContainsKey(idleSteam);
                        int memberCount = SteamMatchmaking.GetNumLobbyMembers(KSteam.CURRENT_LOBBY.lobby_steamID);
                        string connSnap = DescribeLobbyLeftConnection(idleSteam);
                        log.l("[lobby-left] trigger=CheckLobbyMembersList timer=DefaultTimeoutMS"
                            + " limitMs=" + DefaultTimeoutMS
                            + " idleSec=" + lastdatareceived_time.ToString("0.0")
                            + " steam=" + idleSteam
                            + " name=\"" + OneLine(idleName) + "\""
                            + " lobby=" + KSteam.CURRENT_LOBBY.lobby_steamID.m_SteamID
                            + " members=" + memberCount
                            + " closeP2P=" + (closeP2p ? 1 : 0)
                            + " method=TransportSteamworks.RemoveSteamUser alsoKickChat=1 "
                            + connSnap);
                        item.Value.server_last_data_receive_time = curtime;

#if RELEASE
                        log.l($"Lobby member {BetterToStringFromSteamID(item.Key)} timed out!");
#else
                        log.l($"Lobby member {BetterToStringFromSteamID(item.Key)} timed out!  time:{lastdatareceived_time}");
#endif
                        KickMember(item.Key, "Timed out!");
                        RemoveSteamUser(item.Key.m_SteamID);

                    }
                }
            } else {
                foreach (KeyValuePair<CSteamID, LobbyMember> item in KSteam.CURRENT_LOBBY.members) {
                    item.Value.server_last_data_receive_time = curtime;
                }
            }

        }
        void UpdateTheIDDicts() {
            SteamIDToNetPlayerDict.Clear();
            SteamIDToClientIDDict.Clear();

            foreach (KeyValuePair<knetid, ScavPlayer> item in ScavPlayer.ClientIdToPlayerDict) {
                SteamIDToNetPlayerDict[item.Value.SteamId] = item.Value;
                SteamIDToClientIDDict[item.Value.SteamId] = item.Value.playerId;
                // the owner pipe carries this SteamID, but that player is a real client of this process.
                // marking them host drops ready-count and world-start packets (those skip the host).
                item.Value.IsHost = !OwnerPipe.IsBound(item.Value.playerId)
                    && item.Value.SteamId == KSteam.CURRENT_LOBBY.ownerID.m_SteamID;
            }
        }
        void _Update_PollMessages() {
            if (_nativeIo != IntPtr.Zero) {
                int guard = 0;
                while (guard++ < 4096 && SteamIoNative.PopIn(_nativeIo, out ulong steamId, out byte[] data)) {
                    if (!connectionMapping.TryGetValue(steamId, out SteamConnectionData connectionData)) {
                        continue;
                    }
                    try {
                        _K_OnReceiveNetworkingMessage(connectionData, data);
                    } catch (Exception e) {
                        Plugin.Logger.LogError($"{this.GetType().Name}._K_OnReceiveNetworkingMessage\n ERROR:\n{e.ToString()}\nCURRENT LOBBY:{(KSteam.CURRENT_LOBBY == null ? "NULL_LOBBY" : KSteam.CURRENT_LOBBY.DebugReadableDump())}\nconnectionData: {connectionData}");
                    }
                }
                return;
            }
            // Managed fallback. The native thread is the one that should be running.
            int waiting = _incoming.Count;
            for (int n = 0; n < waiting; n++) {
                if (!_incoming.TryDequeue(out Incoming msg)) {
                    break;
                }
                if (!connectionMapping.TryGetValue(msg.SteamId, out SteamConnectionData connectionData)) {
                    continue;
                }
                try {
                    _K_OnReceiveNetworkingMessage(connectionData, msg.Data);
                } catch (Exception e) {
                    Plugin.Logger.LogError($"{this.GetType().Name}._K_OnReceiveNetworkingMessage\n ERROR:\n{e.ToString()}\nCURRENT LOBBY:{(KSteam.CURRENT_LOBBY == null ? "NULL_LOBBY" : KSteam.CURRENT_LOBBY.DebugReadableDump())}\nconnectionData: {connectionData}");
                }
            }
        }

        void _Server_NewLobbyMember(NetDataReader reader, ulong steamID) {
            bool privileged_user = false;
            {
                if (KnownPersons.IsSteamUserPrivileged(steamID)) {
                    privileged_user = true;
                }
            }

            bool validated = Net.ValidateNewClientHandshake(reader, false, privileged_user, out Multiplayer.IntroductionPlayerInfo userInfo, out string reject_reason, steamID);
            if (validated) {
                if (KnownPersons.IsSteamUserPrivileged(steamID)) { // privileged users
                } else if (BanList.IsBanned(steamID)) {
                    validated = false;
                    reject_reason = "Banned";
                } else if (GlobalBanList.ShouldKickBannedJoiner() && KnownPersons.IsSteamUserBanned(steamID)) {
                    validated = false;
                    reject_reason = GlobalBanList.KickReasonKey;
                }
            }
            if (!validated) {
#if TESTING
                steamtestlog($"Rejected player {BetterToStringFromSteamID(steamID)} for {reject_reason}\ndata:\n{reader.RawData.ToHexString()}", true);
#else
                steamtestlog($"Rejected player {BetterToStringFromSteamID(steamID)} for {reject_reason}");
#endif

                KickMember((CSteamID)steamID, reject_reason);

                Util.DelayCallLambda(0.4f, () => {
                    RemoveSteamUser(steamID);
                });
                return;
            }

            string joined = userInfo.userName;
            if (string.IsNullOrEmpty(joined) || joined == "EMPTY_STRING") {
                joined = steamID.ToString();
            }
            BasePlayer playerEntity = BasePlayer.ServerCreatePlayer(joined, steamID, userInfo.color, false);

            try {
                SteamIDToNetPlayerDict[steamID] = playerEntity.player;
                SteamIDToClientIDDict[steamID] = playerEntity.player.playerId;
            } catch (Exception e) {
                log.error($"Steam: Player creation: {e}");
            }

            log.l($"{this.GetType().Name}: Accepted connection for: {playerEntity.player}  color:{userInfo.color}");
        }

        void _K_OnReceiveNetworkingMessage(SteamConnectionData connection, byte[] data) {
            var steamID = connection.id.m_SteamID;

            NetDataReader reader = new NetDataReader(data);

            if (i_am_owner_of_this_lobby) {

                if (!KSteam.CURRENT_LOBBY.members.TryGetValue(connection.id, out LobbyMember _member)) {
                    _member = new(connection.id);
                    KSteam.CURRENT_LOBBY.members[connection.id] = _member;
                }
                _member.server_last_data_receive_time = Time.realtimeSinceStartupAsDouble;

                if (!SteamIDToClientIDDict.TryGet(steamID, out var clientID)) { // new player !
                    _Server_NewLobbyMember(reader, steamID);
                    return;
                }
                Net.InvokeServerMessage(clientID, reader);

            } else {
                if (connection.id != KSteam.CURRENT_LOBBY.ownerID) {
#if !RELEASE
                    log.error($"RECEIVING MESSAGES NOT FROM A LOBBY HOST !!!!!! connection.id:{connection.id}");
#endif
                    return;
                }
                Net.InvokeClientMessage(Net.SERVER_CLIENTID, reader);
            }

        }


        public readonly Dictionary<ulong, ScavPlayer> SteamIDToNetPlayerDict = new();
        public readonly TwoWayDictionary<ulong, knetid> SteamIDToClientIDDict = new();


        internal static string OneLine(string value) {
            if (value is null) {
                return "";
            }
            return value.Replace('\r', ' ').Replace('\n', ' ').Replace('"', '\'');
        }

        // socket state at the moment steam says they left, before we close it
        internal string DescribeLobbyLeftConnection(ulong steamID) {
            if (!connectionMapping.TryGetValue(steamID, out SteamConnectionData conndata)) {
                return "conn=none";
            }

            HSteamNetConnection conn = conndata.connection;
            string text = "conn=" + conn.m_HSteamNetConnection;

            try {
                SteamNetConnectionInfo_t info;
                bool gotInfo;
                if (is_steamserver) {
                    gotInfo = SteamGameServerNetworkingSockets.GetConnectionInfo(conn, out info);
                } else {
                    gotInfo = SteamNetworkingSockets.GetConnectionInfo(conn, out info);
                }

                if (gotInfo) {
                    ESteamNetConnectionEnd endReason = (ESteamNetConnectionEnd)info.m_eEndReason;
                    string debug = OneLine(info.m_szEndDebug);
                    text += " state=" + info.m_eState + " (" + ((int)info.m_eState) + ")"
                        + " end=" + endReason + " (" + info.m_eEndReason + ")"
                        + " debug=\"" + debug + "\"";
                } else {
                    text += " info=false";
                }
            } catch (Exception e) {
                text += " infoErr=" + e.GetType().Name;
            }

            try {
                SteamNetConnectionRealTimeStatus_t status = new SteamNetConnectionRealTimeStatus_t();
                SteamNetConnectionRealTimeLaneStatus_t laneStatus = new SteamNetConnectionRealTimeLaneStatus_t();
                EResult result;
                if (is_steamserver) {
                    result = SteamGameServerNetworkingSockets.GetConnectionRealTimeStatus(conn, ref status, 0, ref laneStatus);
                } else {
                    result = SteamNetworkingSockets.GetConnectionRealTimeStatus(conn, ref status, 0, ref laneStatus);
                }

                if (result == EResult.k_EResultOK) {
                    text += " rtState=" + status.m_eState
                        + " ping=" + status.m_nPing
                        + " pendingReliable=" + status.m_cbPendingReliable
                        + " pendingUnreliable=" + status.m_cbPendingUnreliable;
                } else {
                    text += " rt=" + result;
                }
            } catch (Exception e) {
                text += " rtErr=" + e.GetType().Name;
            }

            return text;
        }

        internal void RemoveSteamUser(ulong steamID) {
#if TESTING
            KSteam.steamtestlog($"RemoveSteamUser:  {BetterToStringFromSteamID(steamID)} \n{new StackTrace()}");
#endif
            if (steamID == KSteam.GetLocalUserSteamID().m_SteamID) {
                return; // cant delete myself
            }


            if (SteamIDToNetPlayerDict.TryGetValue(steamID, out ScavPlayer player) && player != null) {
                try {
                    GameObject.DestroyImmediate(player.gameObject);
                } catch (Exception e) {
                    Plugin.Logger.LogError(e.ToString());
                }
            }

            SteamIDToNetPlayerDict.Remove(steamID);
            SteamIDToClientIDDict.Remove(steamID);


            if (connectionMapping.TryGetValue(steamID, out SteamConnectionData conndata)) {

                bool res2;
                if (is_steamserver) {
                    res2 = SteamGameServerNetworkingSockets.CloseConnection(conndata.connection, 0, "disconnected", false);
                } else {
                    res2 = SteamNetworkingSockets.CloseConnection(conndata.connection, 0, "disconnected", false);
                }


                connectionMapping.Remove(steamID);
                _pace.Remove(steamID);
#if TESTING
                log.warn($"OnLobbyMemberListChanged: removing {steamID} from connectionMapping ");
#endif
            }

        }


        public void Kick(knetid clientid, in string msg) {
            if (!Net.IsServer) {
                log.error($"Tried to kick {DebugHelp.GetPlayerFullDebugString(clientid)} as a non-host????");
                return;
            }

            if (SteamIDToClientIDDict.TryGet(clientid, out ulong steamid)) {
                KickMember((CSteamID)steamid, msg);
            }
            RemoveSteamUser(steamid);
        }

        // stupid ass VALVE, STPUID GABEN << DOESNT ALLOW TO KICK LOBBY MEMBERS,
        // //AND CHATGPT SUGGESTED THIS BITCHASS CLIEANT-AUTHORITATIBVE BULLSHTI,  AND APPARENTLY EVERYONE DOES IT THIS WAY AND NOBODY SPEAKS UP?? neither will i  lol
        internal void KickMember(CSteamID target, string reason = null) {
            if (SteamMatchmaking.GetLobbyOwner(LobbyId) != SteamUser.GetSteamID()) {
                log.error($"Tried to kick {BetterToStringFromSteamID(target)} as a non-host????");
                return;
            }

            if (reason == null) {
                if (KSteam.CURRENT_LOBBY.members.TryGetValue(target, out LobbyMember member)) {
                    reason = member.disconnectreason;
                }
            }

            string msg = "KICK:" + target.m_SteamID.ToString();
            if (!String.IsNullOrEmpty(reason)) {
                msg += ":" + reason;
            }
            byte[] data = System.Text.Encoding.UTF8.GetBytes(msg);

            SteamMatchmaking.SendLobbyChatMsg(LobbyId, data, data.Length);
        }

        public void Shutdown() {
            Shutdown(true);
        }
        internal void CloseListenSocket() {
            if (listenSocket != HSteamListenSocket.Invalid) {
                if (is_steamserver) {
                    SteamGameServerNetworkingSockets.CloseListenSocket(listenSocket);
                } else {
                    SteamNetworkingSockets.CloseListenSocket(listenSocket);
                }

                listenSocket = HSteamListenSocket.Invalid;
            }
            BrowserSteamPing.CloseHostListen();
        }
        internal bool TryAcceptOwner(byte[] data) {
            ulong steamId = KSteam.GetLocalUserSteamID().m_SteamID;
            NetDataReader reader = new NetDataReader(data);
            if (!Net.ValidateNewClientHandshake(reader, true, false, out Multiplayer.IntroductionPlayerInfo userInfo, out string reject)) {
                log.l("[owner] pipe rejected: " + reject);
                return false;
            }
            string joined = userInfo.userName;
            if (string.IsNullOrEmpty(joined) || joined == "EMPTY_STRING")
                joined = steamId.ToString();
            // player creation sends the ready-up screen. the pipe has to accept that before BindPlayer runs.
            OwnerPipe.ArmNextSend();
            BasePlayer playerEntity = BasePlayer.ServerCreatePlayer(joined, steamId, userInfo.color, false);
            if (playerEntity == null || playerEntity.player == null) {
                log.l("[owner] pipe player was not created");
                return false;
            }
            SteamIDToNetPlayerDict[steamId] = playerEntity.player;
            SteamIDToClientIDDict[steamId] = playerEntity.player.playerId;
            OwnerPipe.BindPlayer(playerEntity.player.playerId);
            playerEntity.player.IsHost = false;
            CharacterSelectWait.SendGateTo(playerEntity.player);
            log.l("[owner] local player is " + playerEntity.player);
            return true;
        }

        internal void DeliverOwner(byte[] data) {
            ulong steamId = KSteam.GetLocalUserSteamID().m_SteamID;
            if (!SteamIDToClientIDDict.TryGet(steamId, out knetid clientId))
                return;
            Net.InvokeServerMessage(clientId, new NetDataReader(data));
        }

        internal void DropOwnerPlayer() {
            ulong steamId = KSteam.GetLocalUserSteamID().m_SteamID;
            if (SteamIDToNetPlayerDict.TryGetValue(steamId, out ScavPlayer player) && player != null) {
                try {
                    UnityEngine.Object.DestroyImmediate(player.gameObject);
                } catch (Exception e) {
                    log.error(e);
                }
            }
            SteamIDToNetPlayerDict.Remove(steamId);
            SteamIDToClientIDDict.Remove(steamId);
            log.l("[owner] local player left the pipe");
        }

        internal void Shutdown(bool reset_net) {

            OwnerPipe.Stop();
            CloseListenSocket();

            CloseP2PSessions();

            if (reset_net) {
                if (CURRENT_LOBBY.lobby_steamID != CSteamID.Nil || KSteam.IS_IN_LOBBY) {
                    KSteam.LeaveLobbyAndResetNet(false);
                }
            }

        }


        private void CloseConnectionOnServerUser() {
            if (serverUser != null) {
                if (connectionMapping.ContainsKey(serverUser.id.m_SteamID)) {
                    connectionMapping.Remove(serverUser.id.m_SteamID);
                    _pace.Remove(serverUser.id.m_SteamID);
                }

                if (is_steamserver) {
                    SteamGameServerNetworkingSockets.CloseConnection(serverUser.connection, 0, "Disconnected", false);
                } else {
                    SteamNetworkingSockets.CloseConnection(serverUser.connection, 0, "Disconnected", false);
                }
            }
            serverUser = null;
        }
        private void CloseP2PSessions() {
            StopIo();
            CloseConnectionOnServerUser();

            foreach (SteamConnectionData user in connectionMapping.Values) {
                if (is_steamserver) {
                    SteamGameServerNetworkingSockets.CloseConnection(user.connection, 0, "Disconnected", false);
                } else {
                    SteamNetworkingSockets.CloseConnection(user.connection, 0, "Disconnected", false);
                }
            }

            connectionMapping.Clear();
            _pace.Clear();
            if (log.verbose) {
                KSteam.steamtestlog($"{this.GetType().Name}.CloseP2PSessions - has Closed P2P Sessions With all Users");
            }

            if (onConnectionChange != null) {
                onConnectionChange.Dispose();
                onConnectionChange = null;
            }
        }



        bool NetTransportBase.IsConnecting() {
            if (Net.IsClient) {
                if (ScavPlayer.LocalPlayer == null) {
                    return true;
                }
            }
            return !KSteam.IS_IN_LOBBY;
        }


        public int ConvertDeliveryMethodToSteamNetworkingSendFlag(in DeliveryMethod delivery) {

            // maybe this will improve latency
            int sendFlag = Steamworks.Constants.k_nSteamNetworkingSend_UnreliableNoDelay;
            switch (delivery) {
                case DeliveryMethod.ReliableUnordered:
                case DeliveryMethod.ReliableSequenced:
                case DeliveryMethod.ReliableOrdered:
                sendFlag = Steamworks.Constants.k_nSteamNetworkingSend_ReliableNoNagle;
                break;
                case DeliveryMethod.Sequenced: // its unused
                sendFlag = Steamworks.Constants.k_nSteamNetworkingSend_UnreliableNoNagle;
                break;
            }

            return sendFlag;
        }



        public void SendThroughSteamSocket(ulong steamID, ReadOnlySpan<byte> data, DeliveryMethod delivery) => SendThroughSteamSocket(steamID, data, ConvertDeliveryMethodToSteamNetworkingSendFlag(delivery));

        // stolen from Unity NGO  Steamworks.NET transport
        public void SendThroughSteamSocket(ulong steamID, ReadOnlySpan<byte> data, int sendFlag) {
            if (!KSteam.CURRENT_LOBBY.lobby_steamID.IsValid()) {
#if !RELEASE || PRERELASE
                Plugin.Logger.LogWarning("SendThroughSteamSocket: Failed cuz lobby is non-existant (program is assuming lobby will get recreated soon)");
#endif
                return;
            }

            if (steamID == 0) {
                if (serverUser == null) {
                    return;
                }

                steamID = serverUser.id.m_SteamID;
            }

            //check if we have a mapped user for this ID
            if (connectionMapping.TryGetValue(steamID, out SteamConnectionData mappedconnection)) {
                // World diffs keep one snapshot per player and wait while Steam still holds it.
                // Everything else goes out now, so an explosion is not stuck behind position updates.
                if (Net.IsServer && TryLesDiff(data, sendFlag, out _)) {
                    EnqueueHostPace(steamID, data, sendFlag);
                } else {
                    if (data.Length > 0)
                        NetTrace.Sent(data[0], data.Length);
                    SendThroughSteamSocket(mappedconnection.connection, data, sendFlag);
                }
            } else {
                //no client found so report that
#if RELEASE && !PLAYTEST
                if (log.verbose)
                    Plugin.Logger.LogError($"{this.GetType().Name}.Send: Trying to send to an unknown connection  {BetterToStringFromSteamID(steamID)}");
#else
                if (log.verbose) // DO NOT CHANGE THESE TO log.error !!! it causes stack overflow!!!
    {
                    Plugin.Logger.LogError($"{this.GetType().Name}.Send: Trying to send to an unknown connection  {BetterToStringFromSteamID(steamID)}\n{new StackTrace()}");
                }
#endif
            }
        }
        double lastExceedWarn = 0;

        // Steady host traffic goes out at the rate it arrives. A one-frame spike is
        // spread over PaceSpread frames. The ceiling rises only while a lane stays
        // backed up, and it stays far under the old 256-message flush.
        const int PaceMin = 8;
        const int PaceCeil = 48;
        const int PaceCeilHard = 96;
        const int PaceSpread = 6;
        const double PaceStaleSec = 1.0;
        const int PaceDiffCap = 256;
        // One world snapshot at a time. 64 KB at the 256 KB/s floor is a quarter of a second, not two.
        const int MailboxPendingCap = 64 * 1024;
        const long MailboxQueueUs = 100L * 1000L;

        struct PacedSend {
            public byte[] Data;
            public int Flag;
            public byte Msg;
            public double Enqueued;
        }

        sealed class PaceLane {
            public readonly Queue<PacedSend> Pending = new Queue<PacedSend>();
            // latest unreliable entity diff for this viewer. a newer tick replaces it.
            public readonly List<PacedSend> Diffs = new List<PacedSend>();
            public ushort DiffTick;
            public bool HaveDiff;
            public int Inflow;
            public int Ceil = PaceCeil;
            public int LastDepth;
            // unreliable bytes handed to the IO queue and not yet accepted by Steam
            public int QueuedUnrel;
            public int BlockPending;
            public int BlockQueued;
            public int BlockSteam;
            public int DiffSentBytes;
            public int DiffSentN;
            public int StaleDrops;
            public int LimitHits;
            public double LastDiffSent;
        }

        readonly Dictionary<ulong, PaceLane> _pace = new Dictionary<ulong, PaceLane>();

        struct Outgoing {
            public ulong SteamId;
            public HSteamNetConnection Conn;
            public byte[] Data;
            public int Flag;
            public int Epoch;
            public int Wait;
            public PaceLane Lane;
        }

        struct Incoming {
            public ulong SteamId;
            public byte[] Data;
        }

        struct SendFail {
            public EResult Result;
            public uint Conn;
            public byte Msg;
            public bool Known;
        }

        internal struct PollTarget {
            public ulong SteamId;
            public HSteamNetConnection Conn;
            public bool Ready;
        }

        readonly ConcurrentQueue<Outgoing> _outNow = new ConcurrentQueue<Outgoing>();
        readonly Queue<Outgoing> _outLater = new Queue<Outgoing>();
        readonly ConcurrentQueue<Outgoing> _outPaced = new ConcurrentQueue<Outgoing>();
        readonly ConcurrentQueue<HSteamNetConnection> _flush = new ConcurrentQueue<HSteamNetConnection>();
        readonly ConcurrentQueue<Incoming> _incoming = new ConcurrentQueue<Incoming>();
        readonly ConcurrentQueue<SendFail> _sendFails = new ConcurrentQueue<SendFail>();
        Thread _ioThread;
        IntPtr _nativeIo;
        AutoResetEvent _wake;
        volatile bool _ioRun;
        volatile bool _ioStopped;
        volatile bool _ioClient;
        volatile PollTarget[] _pollSnap = Array.Empty<PollTarget>();
        long _limitSteamId;
        bool _held;
        Outgoing _heldMsg;
        int _paceEpoch;
        int _batchEpoch = -1;
        bool _haveBatch;
        Outgoing _batchHeld;
        long _nextPaced;

        internal string TraceQueues() {
            int peers = 0;
            int worstRel = 0;
            int worstUnrel = 0;
            int worstUnacked = 0;
            long worstQueueUs = 0;
            int worstPing = 0;
            float outB = 0;
            float inB = 0;
            if (Net.IsClient) {
                peers = 1;
                worstRel = client_status.m_cbPendingReliable;
                worstUnrel = client_status.m_cbPendingUnreliable;
                worstUnacked = client_status.m_cbSentUnackedReliable;
                worstQueueUs = client_status.m_usecQueueTime.m_SteamNetworkingMicroseconds;
                worstPing = client_status.m_nPing;
                outB = client_status.m_flOutBytesPerSec;
                inB = client_status.m_flInBytesPerSec;
            } else {
                foreach (SteamConnectionData connection in connectionMapping.Values) {
                    SteamNetConnectionRealTimeStatus_t status = connection.connectionStatus;
                    peers++;
                    if (status.m_cbPendingReliable > worstRel)
                        worstRel = status.m_cbPendingReliable;
                    if (status.m_cbPendingUnreliable > worstUnrel)
                        worstUnrel = status.m_cbPendingUnreliable;
                    if (status.m_cbSentUnackedReliable > worstUnacked)
                        worstUnacked = status.m_cbSentUnackedReliable;
                    long q = status.m_usecQueueTime.m_SteamNetworkingMicroseconds;
                    if (q > worstQueueUs)
                        worstQueueUs = q;
                    if (status.m_nPing > worstPing)
                        worstPing = status.m_nPing;
                    outB += status.m_flOutBytesPerSec;
                    inB += status.m_flInBytesPerSec;
                }
            }
            int paceDepth = 0;
            foreach (PaceLane lane in _pace.Values) {
                int depth = LaneDepth(lane);
                if (depth > paceDepth)
                    paceDepth = depth;
            }
            return "peers=" + peers
                + " paceNow=" + paceDepth
                + " pendingRel=" + worstRel
                + " pendingUnrel=" + worstUnrel
                + " unacked=" + worstUnacked
                + " steamQueueMs=" + (worstQueueUs / 1000)
                + " ping=" + worstPing
                + " Bps out=" + (int)outB
                + " in=" + (int)inB;
        }

        static int LaneDepth(PaceLane lane) => lane.Pending.Count + lane.Diffs.Count;

        static int SeqDiff(ushort next, ushort prev) {
            int d = (int)next - prev;
            if (d > 32767)
                d -= 65536;
            if (d < -32767)
                d += 65536;
            return d;
        }

        static bool ReliableFlag(int flag) =>
            (flag & Steamworks.Constants.k_nSteamNetworkingSend_Reliable) != 0;

        // unreliable entity diffs for one viewer. parts of the same tick stay together.
        static bool TryLesDiff(ReadOnlySpan<byte> data, int sendFlag, out ushort tick) {
            tick = 0;
            if (ReliableFlag(sendFlag))
                return false;
            int off = LiteEntitySystem.LesPacket.DiffTickOffset;
            if (data.Length < 2 || data.Length < off + 2)
                return false;
            if (data[0] != (byte)NetmsgId.LiteEntitySystem)
                return false;
            byte kind = data[1];
            if (kind != LiteEntitySystem.LesPacket.DiffSync && kind != LiteEntitySystem.LesPacket.DiffSyncLast)
                return false;
            tick = (ushort)(data[off] | (data[off + 1] << 8));
            return true;
        }

        void EnqueueHostPace(ulong steamID, ReadOnlySpan<byte> data, int sendFlag) {
            if (!_pace.TryGetValue(steamID, out PaceLane lane)) {
                lane = new PaceLane();
                _pace.Add(steamID, lane);
            }
            var msg = new PacedSend {
                Data = data.ToArray(),
                Flag = sendFlag,
                Msg = data.Length > 0 ? data[0] : (byte)0,
                Enqueued = UnityEngine.Time.realtimeSinceStartupAsDouble,
            };
            if (TryLesDiff(data, sendFlag, out ushort tick)) {
                int cmp = lane.HaveDiff ? SeqDiff(tick, lane.DiffTick) : 1;
                if (cmp < 0)
                    return;
                if (cmp > 0) {
                    lane.Diffs.Clear();
                    lane.DiffTick = tick;
                    lane.HaveDiff = true;
                }
                lane.Diffs.Add(msg);
            } else {
                lane.Pending.Enqueue(msg);
            }
            lane.Inflow++;
            NetTrace.Pace(LaneDepth(lane), 0);
        }

        void DrainHostPace() {
            _paceEpoch++;
            RefreshMailboxStatus();
            long limited = _nativeIo != IntPtr.Zero
                ? SteamIoNative.TakeLimit(_nativeIo)
                : Interlocked.Exchange(ref _limitSteamId, 0);
            if (limited != 0 && _pace.TryGetValue((ulong)limited, out PaceLane hit)) {
                hit.LimitHits++;
                hit.Ceil = Math.Max(PaceMin, hit.Ceil / 2);
            }
            if (!Net.IsServer || _pace.Count == 0) {
                return;
            }

            List<ulong> drop = null;
            foreach (KeyValuePair<ulong, PaceLane> item in _pace) {
                if (!connectionMapping.TryGetValue(item.Key, out SteamConnectionData conn)) {
                    if (drop == null) {
                        drop = new List<ulong>();
                    }
                    drop.Add(item.Key);
                    continue;
                }
                DrainLane(item.Key, item.Value, conn.connection);
            }
            if (drop != null) {
                for (int i = 0; i < drop.Count; i++) {
                    _pace.Remove(drop[i]);
                }
            }
        }

        void DropStale(PaceLane lane, double now) {
            while (lane.Pending.Count > 0) {
                PacedSend head = lane.Pending.Peek();
                if (ReliableFlag(head.Flag) || now - head.Enqueued <= PaceStaleSec)
                    break;
                lane.Pending.Dequeue();
                lane.StaleDrops++;
            }
            if (lane.HaveDiff && lane.Diffs.Count > 0 && now - lane.Diffs[0].Enqueued > PaceStaleSec) {
                lane.StaleDrops += lane.Diffs.Count;
                lane.Diffs.Clear();
                lane.HaveDiff = false;
            }
        }

        void SendPaced(ulong steamId, HSteamNetConnection connection, PaceLane lane, PacedSend msg, int waitMs, int depthLeft) {
            NetTrace.Sent(msg.Msg, msg.Data != null ? msg.Data.Length : 0);
            NetTrace.Pace(depthLeft, waitMs);
            if (_nativeIo != IntPtr.Zero && SteamIoNative.PushPaced(_nativeIo, steamId, connection.m_HSteamNetConnection, msg.Flag, _paceEpoch, msg.Data))
                return;
            if (!ReliableFlag(msg.Flag) && msg.Data != null)
                Interlocked.Add(ref lane.QueuedUnrel, msg.Data.Length);
            _outPaced.Enqueue(new Outgoing { SteamId = steamId, Conn = connection, Data = msg.Data, Flag = msg.Flag, Epoch = _paceEpoch, Lane = lane });
        }

        void DrainLane(ulong steamId, PaceLane lane, HSteamNetConnection connection) {
            double now = UnityEngine.Time.realtimeSinceStartupAsDouble;
            DropStale(lane, now);
            int inflow = lane.Inflow;
            lane.Inflow = 0;
            int pending = lane.Pending.Count;
            int depth = pending + lane.Diffs.Count;
            int spill = depth - inflow;
            if (spill < 0) {
                spill = 0;
            }
            int budget = inflow + (spill + PaceSpread - 1) / PaceSpread;
            if (depth > lane.Ceil * PaceSpread && depth >= lane.LastDepth && lane.Ceil < PaceCeilHard) {
                lane.Ceil = Math.Min(PaceCeilHard, lane.Ceil + 8);
            } else if (depth < PaceCeil && lane.Ceil > PaceCeil) {
                lane.Ceil = Math.Max(PaceCeil, lane.Ceil - 4);
            }
            int floor = Math.Min(PaceMin, pending);
            if (budget < floor) {
                budget = floor;
            }
            if (budget > lane.Ceil) {
                budget = lane.Ceil;
            }
            if (budget > pending) {
                budget = pending;
            }
            lane.LastDepth = depth;

            for (int n = 0; n < budget && lane.Pending.Count > 0; n++) {
                PacedSend msg = lane.Pending.Dequeue();
                int waitMs = (int)((now - msg.Enqueued) * 1000.0);
                SendPaced(steamId, connection, lane, msg, waitMs, LaneDepth(lane));
            }

            // Steam still holds the previous snapshot, or the IO thread has not handed it over yet.
            // Keep the newest tick in the lane. The next one already contains anything not acked.
            if (lane.Diffs.Count > 0) {
                int why = MailboxWait(steamId, lane);
                if (why == WaitPending)
                    lane.BlockPending++;
                else if (why == WaitQueued)
                    lane.BlockQueued++;
                else if (why == WaitSteam)
                    lane.BlockSteam++;
                if (why != WaitClear)
                    return;
            }

            int diffSend = lane.Diffs.Count;
            if (diffSend > PaceDiffCap)
                diffSend = PaceDiffCap;
            int sentBytes = 0;
            for (int i = 0; i < diffSend; i++) {
                PacedSend msg = lane.Diffs[i];
                int waitMs = (int)((now - msg.Enqueued) * 1000.0);
                if (msg.Data != null)
                    sentBytes += msg.Data.Length;
                SendPaced(steamId, connection, lane, msg, waitMs, LaneDepth(lane) - i);
            }
            if (diffSend > 0) {
                lane.DiffSentN += diffSend;
                lane.DiffSentBytes += sentBytes;
                lane.LastDiffSent = now;
            }
            if (diffSend > 0) {
                if (diffSend >= lane.Diffs.Count) {
                    lane.Diffs.Clear();
                    lane.HaveDiff = false;
                } else {
                    lane.Diffs.RemoveRange(0, diffSend);
                }
            }
        }

        // Once a second was late enough to push a whole second of snapshots into a full mailbox.
        void RefreshMailboxStatus() {
            if (!Net.IsServer)
                return;
            SteamNetConnectionRealTimeStatus_t status = new SteamNetConnectionRealTimeStatus_t();
            SteamNetConnectionRealTimeLaneStatus_t laneStatus = new SteamNetConnectionRealTimeLaneStatus_t();
            foreach (SteamConnectionData conn in connectionMapping.Values) {
                EResult result = is_steamserver
                    ? SteamGameServerNetworkingSockets.GetConnectionRealTimeStatus(conn.connection, ref status, 0, ref laneStatus)
                    : SteamNetworkingSockets.GetConnectionRealTimeStatus(conn.connection, ref status, 0, ref laneStatus);
                if (result == EResult.k_EResultOK)
                    conn.connectionStatus = status;
            }
        }

        const int WaitClear = 0;
        const int WaitPending = 1;
        const int WaitQueued = 2;
        const int WaitSteam = 3;

        // Pending: Steam already holds a snapshot. Queued: our IO thread still has one.
        // Steam: queue time is already over 100 ms. A full 1 MB mailbox at 256 KB/s is four seconds.
        int MailboxWait(ulong steamId, PaceLane lane) {
            if (!connectionMapping.TryGetValue(steamId, out SteamConnectionData conn))
                return WaitClear;
            SteamNetConnectionRealTimeStatus_t status = conn.connectionStatus;
            int queued = Volatile.Read(ref lane.QueuedUnrel);
            if (queued < 0)
                queued = 0;
            if (status.m_cbPendingUnreliable > MailboxPendingCap)
                return WaitPending;
            if (queued > 0 && status.m_cbPendingUnreliable + queued > MailboxPendingCap)
                return WaitQueued;
            long qUs = status.m_usecQueueTime.m_SteamNetworkingMicroseconds;
            if (qUs > MailboxQueueUs && qUs < 10L * 1000L * 1000L)
                return WaitSteam;
            return WaitClear;
        }

        internal void TraceWaits() {
            if (!log.verbose || !Net.IsServer)
                return;
            double now = UnityEngine.Time.realtimeSinceStartupAsDouble;
            int peers = 0;
            int hot = 0;
            int silentMax = 0;
            long qMax = 0;
            var lines = new List<string>();
            foreach (KeyValuePair<ulong, SteamConnectionData> item in connectionMapping) {
                peers++;
                SteamNetConnectionRealTimeStatus_t status = item.Value.connectionStatus;
                _pace.TryGetValue(item.Key, out PaceLane lane);
                long qUs = status.m_usecQueueTime.m_SteamNetworkingMicroseconds;
                bool qReal = qUs >= 0 && qUs < 120L * 1000L * 1000L;
                int qMs = qReal ? (int)(qUs / 1000) : -1;
                if (qReal && qUs > qMax)
                    qMax = qUs;
                int queued = lane == null ? 0 : Volatile.Read(ref lane.QueuedUnrel);
                if (queued < 0)
                    queued = 0;
                int silent = -1;
                int held = 0;
                if (lane != null && lane.LastDiffSent > 0)
                    silent = (int)((now - lane.LastDiffSent) * 1000.0);
                if (lane != null && lane.HaveDiff && lane.Diffs.Count > 0)
                    held = (int)((now - lane.Diffs[0].Enqueued) * 1000.0);
                if (silent > silentMax)
                    silentMax = silent;
                int blocks = lane == null ? 0 : lane.BlockPending + lane.BlockQueued + lane.BlockSteam;
                bool waiting = qMs >= 100
                    || status.m_cbPendingUnreliable + queued > MailboxPendingCap
                    || silent >= 500
                    || blocks > 0
                    || status.m_cbPendingReliable > 16 * 1024
                    || (lane != null && (lane.LimitHits > 0 || lane.StaleDrops > 0));
                if (waiting) {
                    hot++;
                    string why = "clear";
                    if (lane != null) {
                        int kinds = (lane.BlockPending > 0 ? 1 : 0) + (lane.BlockQueued > 0 ? 1 : 0) + (lane.BlockSteam > 0 ? 1 : 0);
                        if (kinds > 1)
                            why = "mixed";
                        else if (lane.BlockPending > 0)
                            why = "pending";
                        else if (lane.BlockQueued > 0)
                            why = "queued";
                        else if (lane.BlockSteam > 0)
                            why = "steam";
                    }
                    string name = item.Key.ToString();
                    if (SteamIDToNetPlayerDict.TryGetValue(item.Key, out ScavPlayer plr) && plr != null && !string.IsNullOrEmpty(plr.playerName))
                        name = OneLine(plr.playerName);
                    lines.Add("net wait name=\"" + name + "\""
                        + " ping=" + status.m_nPing
                        + " rate=" + (status.m_nSendRateBytesPerSecond / 1024) + "KB"
                        + " out=" + ((int)status.m_flOutBytesPerSec / 1024) + "KB"
                        + " in=" + ((int)status.m_flInBytesPerSec / 1024) + "KB"
                        + " q=" + (qReal ? qMs.ToString() : "unset")
                        + " unrel=" + (status.m_cbPendingUnreliable / 1024) + "KB"
                        + " rel=" + (status.m_cbPendingReliable / 1024) + "KB"
                        + " unacked=" + (status.m_cbSentUnackedReliable / 1024) + "KB"
                        + " ours=" + (queued / 1024) + "KB"
                        + " held=" + held
                        + " silent=" + silent
                        + " blocks=" + (lane == null ? 0 : lane.BlockPending)
                        + "/" + (lane == null ? 0 : lane.BlockQueued)
                        + "/" + (lane == null ? 0 : lane.BlockSteam)
                        + " sent=" + (lane == null ? 0 : lane.DiffSentBytes / 1024) + "KB"
                        + " n=" + (lane == null ? 0 : lane.DiffSentN)
                        + " stale=" + (lane == null ? 0 : lane.StaleDrops)
                        + " limit=" + (lane == null ? 0 : lane.LimitHits)
                        + " qual=" + (int)(status.m_flConnectionQualityLocal * 100f)
                        + "/" + (int)(status.m_flConnectionQualityRemote * 100f)
                        + " why=" + why);
                }
                if (lane != null) {
                    lane.BlockPending = 0;
                    lane.BlockQueued = 0;
                    lane.BlockSteam = 0;
                    lane.DiffSentBytes = 0;
                    lane.DiffSentN = 0;
                    lane.StaleDrops = 0;
                    lane.LimitHits = 0;
                }
            }
            log.l("net waits peers=" + peers + " hot=" + hot + " silentMax=" + silentMax + " qMax=" + (qMax / 1000));
            for (int i = 0; i < lines.Count; i++)
                log.l(lines[i]);
        }

        static void ReleaseQueued(Outgoing msg) {
            if (msg.Lane == null || ReliableFlag(msg.Flag) || msg.Data == null)
                return;
            Interlocked.Add(ref msg.Lane.QueuedUnrel, -msg.Data.Length);
        }

        public void SendThroughSteamSocket(in HSteamNetConnection connection, ReadOnlySpan<byte> data, int sendFlag) {
            if (_nativeIo != IntPtr.Zero && SteamIoNative.PushOut(_nativeIo, 0, connection.m_HSteamNetConnection, sendFlag, 0, data)) {
                SteamIoNative.Kick(_nativeIo);
                return;
            }
            _outNow.Enqueue(new Outgoing { Conn = connection, Data = data.ToArray(), Flag = sendFlag });
            KickIo();
        }

        EResult SendBytesOnIo(in HSteamNetConnection connection, byte[] data_copied, int sendFlag) {
            //create an unmanaged array and get a pointer to it
            GCHandle pinnedArray = GCHandle.Alloc(data_copied, GCHandleType.Pinned);
            IntPtr pData = pinnedArray.AddrOfPinnedObject();

            //send to the target
            EResult response;
            if (is_steamserver) {
                response = SteamGameServerNetworkingSockets.SendMessageToConnection(connection, pData, (uint)data_copied.Length, sendFlag, out long _);
            } else {
                response = SteamNetworkingSockets.SendMessageToConnection(connection, pData, (uint)data_copied.Length, sendFlag, out long _);
            }

            //free the unmanaged array
            pinnedArray.Free();


            if (response == EResult.k_EResultOK) {
                FindTheBugInator.NoteSteamOut(data_copied.Length);
            } else if (response != EResult.k_EResultNoConnection || log.verbose) {
                _sendFails.Enqueue(new SendFail {
                    Result = response,
                    Conn = connection.m_HSteamNetConnection,
                    Msg = data_copied.Length > 0 ? data_copied[0] : (byte)0,
                    Known = data_copied.Length > 0
                });
            }

            return response;
        }



        public static string BetterToStringFromSteamID(CSteamID steamid) => BetterToStringFromSteamID(steamid.m_SteamID);
        public static string BetterToStringFromSteamID(ulong steamid) {
            string plrid = "";
            if (Net.TryGetSteamTransport(out TransportSteamworks ttttt) && ttttt.SteamIDToClientIDDict.TryGet(steamid, out knetid plrdknetid)) {
                plrid = $", plrid:{plrdknetid}";
            }
            string tagstr = "";
            {
                List<string> tags = new List<string>();
                if (KSteam.IS_IN_LOBBY && steamid == KSteam.CURRENT_LOBBY.ownerID.m_SteamID) {
                    tags.Add("OWNER");
                }
                if (steamid == KSteam.GetLocalUserSteamID().m_SteamID) {
                    tags.Add("LOCAL");
                }
                if (tags.Count > 0) {
                    tagstr = String.Join(", ", tags) + ", ";
                }
            }

            return $"MEMBER({tagstr}steamID:{steamid}, name:{SteamFriends.GetFriendPersonaName((CSteamID)steamid)}{plrid})";
        }






        public void Server_SendTo(in int steam_sendFlags, in NetDataWriter writer, in knetid clientid) {
            if (OwnerPipe.TrySend(clientid, writer.AsReadOnlySpan()))
                return;
            if (SteamIDToClientIDDict.TryGet(clientid, out ulong user_steamid)) {
                SendThroughSteamSocket(user_steamid, writer.AsReadOnlySpan(), steam_sendFlags);
            } else {
                if (log.verbose) {
                    Plugin.Logger.LogError($"SERVER: TransportSteamworks.Server_SendTo: UNKNOWN PLAYER: {DebugHelp.GetPlayerFullDebugString(clientid)}\n{new StackTrace()}");
                }
            }
        }
        public void Server_SendToClients(in int steam_sendFlags, in NetDataWriter writer, in IReadOnlyList<knetid> clientIds) {
            if (Net.IsClient) {
                throw new Exception("CLIENT CANT DO THAT!!!!");
            }
            foreach (knetid cID in clientIds) {
                Server_SendTo(steam_sendFlags, writer, cID);
            }
        }



        public void Server_SendTo(in DeliveryMethod delivery, in ReadOnlySpan<byte> data, in knetid clientid) {
            if (OwnerPipe.TrySend(clientid, data))
                return;
            if (SteamIDToClientIDDict.TryGet(clientid, out ulong user_steamid)) {
                SendThroughSteamSocket(user_steamid, data, delivery);
            } else {
                if (log.verbose) {
                    Plugin.Logger.LogError($"SERVER: TransportSteamworks.Server_SendTo: UNKNOWN PLAYER: {DebugHelp.GetPlayerFullDebugString(clientid)}\n{new StackTrace()}");
                }
            }
        }
        public void Server_SendToClients(in DeliveryMethod delivery, in ReadOnlySpan<byte> data, in IReadOnlyList<knetid> clientIds) {
            if (Net.IsClient) {
                throw new Exception("CLIENT CANT DO THAT!!!!");
            }
            foreach (knetid cID in clientIds) {
                Server_SendTo(delivery, data, cID);
            }
        }
        public void Client_Send(in DeliveryMethod delivery, in ReadOnlySpan<byte> data) {
            SendThroughSteamSocket(KSteam.CURRENT_LOBBY.ownerID.m_SteamID, data, delivery);
        }





        public void FlushNagle() {
            if (_nativeIo != IntPtr.Zero) {
                if (serverUser != null) {
                    SteamIoNative.PushFlush(_nativeIo, serverUser.connection.m_HSteamNetConnection);
                }
                foreach (KeyValuePair<ulong, SteamConnectionData> item in connectionMapping) {
                    SteamIoNative.PushFlush(_nativeIo, item.Value.connection.m_HSteamNetConnection);
                }
                SteamIoNative.Kick(_nativeIo);
                return;
            }
            if (serverUser != null) {
                _flush.Enqueue(serverUser.connection);
            }
            foreach (KeyValuePair<ulong, SteamConnectionData> item in connectionMapping) {
                _flush.Enqueue(item.Value.connection);
            }
            KickIo();
        }
        public void FlushNagle(knetid plrId) {
            if (SteamIDToClientIDDict.TryGet(plrId, out ulong steamId) && connectionMapping.TryGetValue(steamId, out SteamConnectionData connection)) {
                if (_nativeIo != IntPtr.Zero && SteamIoNative.PushFlush(_nativeIo, connection.connection.m_HSteamNetConnection)) {
                    SteamIoNative.Kick(_nativeIo);
                    return;
                }
                _flush.Enqueue(connection.connection);
                KickIo();
            }
        }

        void EnsureIo() {
            if (_ioStopped || _nativeIo != IntPtr.Zero || _ioThread != null) {
                return;
            }
            // Native TogetherSteamIo was dropping unreliable client body-sync packets
            // (players rubber-banded). Keep the managed IoLoop receive path for now.
            _ioRun = true;
            _wake = new AutoResetEvent(false);
            _ioThread = new Thread(IoLoop) { IsBackground = true, Name = "TogetherSteamIo" };
            _ioThread.Start();
        }

        void StopIo() {
            if (_nativeIo != IntPtr.Zero) {
                IntPtr native = _nativeIo;
                _nativeIo = IntPtr.Zero;
                _ioStopped = true;
                SteamIoNative.Stop(native);
            }
            if (_ioThread == null) {
                _ioStopped = true;
                return;
            }
            _ioRun = false;
            _ioStopped = true;
            _wake.Set();
            _ioThread.Join(2000);
            _ioThread = null;
            _wake.Dispose();
            _wake = null;
        }

        void KickIo() {
            if (_nativeIo != IntPtr.Zero) {
                SteamIoNative.Kick(_nativeIo);
                return;
            }
            _wake?.Set();
        }

        void PublishPollSnapshot() {
            var snap = new PollTarget[connectionMapping.Count];
            int i = 0;
            foreach (SteamConnectionData connection in connectionMapping.Values) {
                snap[i++] = new PollTarget { SteamId = connection.id.m_SteamID, Conn = connection.connection, Ready = connection.Ready };
            }
            _pollSnap = snap;
            if (_nativeIo != IntPtr.Zero) {
                SteamIoNative.Publish(_nativeIo, snap, Net.IsClient, is_steamserver);
            }
        }

        void LogSendFails() {
            if (_nativeIo != IntPtr.Zero) {
                SteamIoNative.TakeBytes(_nativeIo);
                while (SteamIoNative.PopFail(_nativeIo, out int result, out uint conn, out int msg, out int known)) {
                    _sendFails.Enqueue(new SendFail {
                        Result = (EResult)result,
                        Conn = conn,
                        Msg = (byte)msg,
                        Known = known != 0
                    });
                }
            }
            while (_sendFails.TryDequeue(out SendFail fail)) {
                if (fail.Result == EResult.k_EResultNoConnection && !log.verbose) {
                    continue;
                }
                SteamConnectionData found = null;
                foreach (SteamConnectionData connection in connectionMapping.Values) {
                    if (connection.connection.m_HSteamNetConnection == fail.Conn) {
                        found = connection;
                        break;
                    }
                }
                string name = fail.Known ? Net.ByteMsgIdToName(fail.Msg) + " :" : "";
                if (fail.Result == EResult.k_EResultLimitExceeded) {
                    if (Time.realtimeSinceStartupAsDouble - lastExceedWarn <= 30) {
                        continue;
                    }
                    lastExceedWarn = Time.realtimeSinceStartupAsDouble;
                }
                string who = found != null ? BetterToStringFromSteamID(found.id) : "UNKNOWN CONNECTION " + fail.Conn;
                Plugin.Logger.LogError($"{this.GetType().Name}.Send: Could not send: {name}{fail.Result} {who}");
            }
        }

        void IoLoop() {
            IntPtr[] ptrs = new IntPtr[ClientPollCap];
            while (_ioRun) {
                _wake.WaitOne(50);
                if (!_ioRun) {
                    break;
                }
                try {
                    SendQueued();
                    FlushQueued();
                    ReceiveQueued(ptrs);
                } catch (Exception e) {
                    Plugin.Logger.LogError("TogetherSteamIo " + e);
                }
                // The Steam service thread needs the connection lock to finish a join.
                // Coming straight back in here starves that handshake until it times out.
                Thread.Sleep(5);
            }
        }

        enum ConnSeen { Missing, Pending, Ready }

        ConnSeen LookConn(HSteamNetConnection connection) {
            PollTarget[] snap = _pollSnap;
            if (snap == null) {
                return ConnSeen.Missing;
            }
            uint handle = connection.m_HSteamNetConnection;
            for (int i = 0; i < snap.Length; i++) {
                if (snap[i].Conn.m_HSteamNetConnection != handle) {
                    continue;
                }
                return snap[i].Ready ? ConnSeen.Ready : ConnSeen.Pending;
            }
            return ConnSeen.Missing;
        }

        bool DeferSend(Outgoing msg) {
            ConnSeen seen = LookConn(msg.Conn);
            if (seen == ConnSeen.Ready) {
                return false;
            }
            if (seen == ConnSeen.Missing) {
                msg.Wait++;
            }
            if (msg.Wait < 40) {
                _outLater.Enqueue(msg);
                return true;
            }
            ReleaseQueued(msg);
            return true;
        }

        void SendQueued() {
            int waiting = _outLater.Count;
            for (int i = 0; i < waiting; i++) {
                _outNow.Enqueue(_outLater.Dequeue());
            }
            if (_held && !TrySend(_heldMsg)) {
                return;
            }
            _held = false;
            while (_outNow.TryDequeue(out Outgoing msg)) {
                if (DeferSend(msg)) {
                    continue;
                }
                if (!TrySend(msg)) {
                    _held = true;
                    _heldMsg = msg;
                    return;
                }
            }
            long now = Stopwatch.GetTimestamp();
            if (now < _nextPaced) {
                return;
            }
            if (_haveBatch) {
                if (!TrySend(_batchHeld)) {
                    _held = true;
                    _heldMsg = _batchHeld;
                    _haveBatch = false;
                    return;
                }
                _haveBatch = false;
            }
            while (_outPaced.TryDequeue(out Outgoing msg)) {
                if (DeferSend(msg)) {
                    continue;
                }
                if (_batchEpoch == -1) {
                    _batchEpoch = msg.Epoch;
                }
                if (msg.Epoch != _batchEpoch) {
                    _haveBatch = true;
                    _batchHeld = msg;
                    _batchEpoch = -1;
                    _nextPaced = now + (long)(Stopwatch.Frequency * 0.01);
                    return;
                }
                if (!TrySend(msg)) {
                    _held = true;
                    _heldMsg = msg;
                    _batchEpoch = -1;
                    _nextPaced = now + (long)(Stopwatch.Frequency * 0.01);
                    return;
                }
            }
            _batchEpoch = -1;
            _nextPaced = now + (long)(Stopwatch.Frequency * 0.01);
        }

        bool TrySend(Outgoing msg) {
            EResult result = SendBytesOnIo(msg.Conn, msg.Data, msg.Flag);
            if (result != EResult.k_EResultLimitExceeded) {
                ReleaseQueued(msg);
                return true;
            }
            if (msg.SteamId != 0) {
                Interlocked.Exchange(ref _limitSteamId, (long)msg.SteamId);
            }
            return false;
        }

        void FlushQueued() {
            while (_flush.TryDequeue(out HSteamNetConnection connection)) {
                if (connection == HSteamNetConnection.Invalid) {
                    continue;
                }
                if (LookConn(connection) != ConnSeen.Ready) {
                    continue;
                }
                if (is_steamserver) {
                    SteamGameServerNetworkingSockets.FlushMessagesOnConnection(connection);
                } else {
                    SteamNetworkingSockets.FlushMessagesOnConnection(connection);
                }
            }
        }

        void ReceiveQueued(IntPtr[] ptrs) {
            PollTarget[] snap = _pollSnap;
            if (snap == null || snap.Length == 0) {
                return;
            }
            for (int c = 0; c < snap.Length; c++) {
                PollTarget target = snap[c];
                if (!target.Ready) {
                    continue;
                }
                // Pull until Steam has nothing left. One wake used to stop at 256 and leave the rest for later.
                while (true) {
                    int messageCount = is_steamserver
                        ? SteamGameServerNetworkingSockets.ReceiveMessagesOnConnection(target.Conn, ptrs, ptrs.Length)
                        : SteamNetworkingSockets.ReceiveMessagesOnConnection(target.Conn, ptrs, ptrs.Length);
                    if (messageCount <= 0) {
                        break;
                    }
                    if (messageCount > ptrs.Length) {
                        messageCount = ptrs.Length;
                    }
                    for (int i = 0; i < messageCount; i++) {
                        SteamNetworkingMessage_t data = Marshal.PtrToStructure<SteamNetworkingMessage_t>(ptrs[i]);
                        int size = data.m_cbSize;
                        if (size < 0) {
                            size = 0;
                        }
                        FindTheBugInator.NoteSteamIn(size);
                        byte[] buffer = new byte[size];
                        if (size > 0) {
                            Marshal.Copy(data.m_pData, buffer, 0, size);
                        }
                        SteamNetworkingMessage_t.Release(ptrs[i]);
                        _incoming.Enqueue(new Incoming { SteamId = target.SteamId, Data = buffer });
                    }
                    if (messageCount < ptrs.Length) {
                        break;
                    }
                }
            }
        }


    }
}
