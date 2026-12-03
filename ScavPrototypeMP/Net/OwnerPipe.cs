using LiteNetLib.Utils;
using System;
using System.Net;
using System.Net.Sockets;

namespace Together {

    // The Steam listen socket and the lobby seat belong to one SteamID, the process that
    // called SteamAPI.InitEx. A second process cannot ConnectP2P to that same id.
    // This pipe is the local player. The dedicated process keeps the lobby. The window joins here.
    static class OwnerPipe {
        public const ushort Port = 7791;
        const int MaxFrame = 1024 * 1024;

        static TcpListener _listen;
        static TcpClient _peer;
        static NetworkStream _stream;
        static byte[] _buf = new byte[8192];
        static int _have;
        static bool _accepted;
        static knetid _clientId;
        static bool _haveClient;
        static bool _arm;
        static bool _broken;

        public static bool HasPlayer => _haveClient;

        // The play window is a normal client of a Steam dedicated server. Its Steam ID is the
        // account that owns the lobby, even though this process is not the Steam transport.
        public static bool IsClient { get; private set; }

        public static bool IsJoinAddress(string text) {
            if (!Net.TryParseIPPORT(text, out string ip, out ushort port))
                return false;
            return port == Port && (ip == Net.IP_LOCALHOST_IPv4 || ip == "localhost" || ip == Net.IP_LOCALHOST_IPv6);
        }

        public static void Listen() {
            Stop();
            _listen = new TcpListener(IPAddress.Loopback, Port);
            _listen.Start(1);
            string join = Net.IP_LOCALHOST_IPv4 + ":" + Port;
            Together.log.l("[owner] pipe listening " + join);
            DedicatedConsole.Line("Join yourself: put " + join + " in the IP/port box, then connect.");
            DedicatedConsole.Line("Start CasualtiesUnknown.exe in the game folder. A Steam shortcut only focuses this server.");
        }

        public static void Stop() {
            ClosePeer();
            if (_listen != null) {
                try {
                    _listen.Stop();
                } catch (Exception) {
                }
                _listen = null;
            }
            _accepted = false;
            _haveClient = false;
            _arm = false;
            _broken = false;
        }

        public static void ArmNextSend() {
            _arm = true;
        }

        public static bool IsBound(knetid id) => _haveClient && id == _clientId;

        public static bool TryGetPlayer(out ScavPlayer player) {
            player = null;
            if (!_haveClient)
                return false;
            return ScavPlayer.TryGetPlayerFromClientId(_clientId, out player) && player != null;
        }

        public static void BindPlayer(knetid id) {
            _clientId = id;
            _haveClient = true;
            _arm = false;
        }

        public static bool TrySend(knetid id, ReadOnlySpan<byte> data) {
            if (_stream == null)
                return false;
            if (!_haveClient && _arm) {
                BindPlayer(id);
            }
            if (!_haveClient || id != _clientId)
                return false;
            try {
                WriteFrame(_stream, data);
            } catch (Exception) {
                // the play window is gone. one note, then stop writing. the lobby stays up.
                if (!_broken)
                    Together.log.l("[owner] play window closed. server stays up.");
                _broken = true;
                ClosePeer();
                return false;
            }
            return true;
        }

        public static void Poll(TransportSteamworks host) {
            if (_broken) {
                _broken = false;
                Drop(host);
            }
            if (_listen != null && _peer == null && _listen.Pending()) {
                _peer = _listen.AcceptTcpClient();
                _peer.NoDelay = true;
                _peer.SendTimeout = 250;
                _stream = _peer.GetStream();
                _have = 0;
                _accepted = false;
                _haveClient = false;
                Together.log.l("[owner] pipe accepted local player");
            }
            if (_stream == null)
                return;
            try {
                while (_stream.DataAvailable) {
                    int n = _stream.Read(_buf, _have, _buf.Length - _have);
                    if (n <= 0) {
                        Drop(host);
                        return;
                    }
                    _have += n;
                    if (_have == _buf.Length)
                        Array.Resize(ref _buf, _buf.Length * 2);
                    Drain(host);
                }
            } catch (Exception e) {
                Together.log.l("[owner] pipe read " + e.GetType().Name);
                Drop(host);
            }
        }

        public static bool BeginClient() {
            if (UIMainMenu.USERINPUT_NAME.Length < 3)
                return false;
            Net.ShutdownReset();
            Net.TransportCreated(Net.NetType.Client);
            OwnerPipeClient transport = new OwnerPipeClient();
            Net.Transport = transport;
            if (!transport.Connect()) {
                Net.ShutdownReset();
                return false;
            }
            IsClient = true;
            Net.OnTransportConnected();
            NetDataWriter hello = Multiplayer.GetClientConnectIntroductionPacket();
            transport.Client_Send(LiteNetLib.DeliveryMethod.ReliableOrdered, hello.AsReadOnlySpan());
            Together.log.l("[owner] joined local dedicated pipe 127.0.0.1:" + Port);
            return true;
        }

        static void Drain(TransportSteamworks host) {
            while (_have >= 4) {
                int len = _buf[0] | (_buf[1] << 8) | (_buf[2] << 16) | (_buf[3] << 24);
                if (len <= 0 || len > MaxFrame) {
                    Drop(host);
                    return;
                }
                if (_have < 4 + len)
                    return;
                byte[] frame = new byte[len];
                Buffer.BlockCopy(_buf, 4, frame, 0, len);
                int rest = _have - 4 - len;
                if (rest > 0)
                    Buffer.BlockCopy(_buf, 4 + len, _buf, 0, rest);
                _have = rest;
                if (!_accepted) {
                    _accepted = true;
                    if (!host.TryAcceptOwner(frame))
                        Drop(host);
                } else {
                    host.DeliverOwner(frame);
                }
            }
        }

        static void Drop(TransportSteamworks host) {
            bool had = _haveClient;
            ClosePeer();
            _accepted = false;
            _haveClient = false;
            if (had && host != null)
                host.DropOwnerPlayer();
        }

        static void ClosePeer() {
            if (_stream != null) {
                try {
                    _stream.Close();
                } catch (Exception) {
                }
                _stream = null;
            }
            if (_peer != null) {
                try {
                    _peer.Close();
                } catch (Exception) {
                }
                _peer = null;
            }
            _have = 0;
        }

        static void WriteFrame(NetworkStream stream, ReadOnlySpan<byte> data) {
            byte[] len = new byte[4];
            int n = data.Length;
            len[0] = (byte)n;
            len[1] = (byte)(n >> 8);
            len[2] = (byte)(n >> 16);
            len[3] = (byte)(n >> 24);
            stream.Write(len, 0, 4);
            byte[] copy = data.ToArray();
            stream.Write(copy, 0, copy.Length);
        }

        sealed class OwnerPipeClient : NetTransportBase {
            TcpClient _tcp;
            NetworkStream _stream;
            byte[] _buf = new byte[8192];
            int _have;
            bool _ready;

            public bool Connect() {
                _tcp = new TcpClient();
                IAsyncResult wait = _tcp.BeginConnect(IPAddress.Loopback, Port, null, null);
                if (!wait.AsyncWaitHandle.WaitOne(1500) || !_tcp.Connected) {
                    try {
                        _tcp.Close();
                    } catch (Exception) {
                    }
                    return false;
                }
                _tcp.EndConnect(wait);
                _tcp.NoDelay = true;
                _tcp.SendTimeout = 250;
                _stream = _tcp.GetStream();
                _ready = true;
                return true;
            }

            public bool IsConnecting() => !_ready;

            public void Shutdown() {
                IsClient = false;
                _ready = false;
                if (_stream != null) {
                    try {
                        _stream.Close();
                    } catch (Exception) {
                    }
                    _stream = null;
                }
                if (_tcp != null) {
                    try {
                        _tcp.Close();
                    } catch (Exception) {
                    }
                    _tcp = null;
                }
            }

            public void Update() {
                if (_stream == null)
                    return;
                try {
                    while (_stream.DataAvailable) {
                        int n = _stream.Read(_buf, _have, _buf.Length - _have);
                        if (n <= 0) {
                            Multiplayer.ShutdownNetwork();
                            return;
                        }
                        _have += n;
                        if (_have == _buf.Length)
                            Array.Resize(ref _buf, _buf.Length * 2);
                        while (_have >= 4) {
                            int len = _buf[0] | (_buf[1] << 8) | (_buf[2] << 16) | (_buf[3] << 24);
                            if (len <= 0 || len > MaxFrame) {
                                Multiplayer.ShutdownNetwork();
                                return;
                            }
                            if (_have < 4 + len)
                                return;
                            byte[] frame = new byte[len];
                            Buffer.BlockCopy(_buf, 4, frame, 0, len);
                            int rest = _have - 4 - len;
                            if (rest > 0)
                                Buffer.BlockCopy(_buf, 4 + len, _buf, 0, rest);
                            _have = rest;
                            Net.InvokeClientMessage(Net.SERVER_CLIENTID, new NetDataReader(frame));
                        }
                    }
                } catch (Exception) {
                    Multiplayer.ShutdownNetwork();
                }
            }

            public void Kick(knetid clinetId, in string msg) {
            }

            public void Server_SendTo(in LiteNetLib.DeliveryMethod delivery, in ReadOnlySpan<byte> data, in knetid clientid) {
            }

            public void Server_SendToClients(in LiteNetLib.DeliveryMethod delivery, in ReadOnlySpan<byte> data, in System.Collections.Generic.IReadOnlyList<knetid> clientIds) {
            }

            public void Client_Send(in LiteNetLib.DeliveryMethod delivery, in ReadOnlySpan<byte> data) {
                if (_stream == null)
                    return;
                try {
                    WriteFrame(_stream, data);
                } catch (Exception) {
                    // a blocked pipe write freezes this window. drop the packet; spawn asks again.
                }
            }
        }
    }
}
