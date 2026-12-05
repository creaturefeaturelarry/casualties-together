using CasualtiesTogetherUtils;
using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

namespace Together {

    // This window stays the player. A second process is the headless dedicated server.
    static class HeadlessLaunch {
        const float GiveUpAfter = 120f;
        const int JoinTries = 5;

        static Process _proc;
        static bool _weStarted;
        static bool _busy;
        static float _deadline;
        static float _joinAt;
        static int _joinTries;

        public static bool Busy => _busy;
        public static string Status { get; private set; } = "";

        public static void Begin() {
            if (_busy || Net.IsRunning || Util.IsInWorld())
                return;
            if (UIMainMenu.USERINPUT_NAME.Length < 3) {
                Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get("net_name_too_short"));
                return;
            }
            if (UIMainMenu.USERINPUT_NAME != Multiplayer.SanitizeTextInput(UIMainMenu.USERINPUT_NAME)) {
                Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get("net_invalid_name"));
                return;
            }
            if (!Net.VerifyMyServerName()) {
                if (!NsfwContentFilter.LastCreateWasRejected)
                    Multiplayer.DoMultiplayerStatusMessageLog(Lang.Get("net_invalid_server_name"));
                return;
            }
            if (!KSteam.Loaded) {
                Multiplayer.DoMultiplayerStatusMessageError("Headless server needs Steam.");
                return;
            }

            try {
                DedicatedSettings.WriteLaunchFile();
                AllowAnotherInstance();
            } catch (Exception e) {
                Multiplayer.DoMultiplayerStatusMessageError("Headless server was not started. " + e.Message);
                return;
            }

            bool already = Listening();
            if (!already) {
                try {
                    _proc = StartProcess();
                    _weStarted = true;
                } catch (Exception e) {
                    _proc = null;
                    _weStarted = false;
                    Multiplayer.DoMultiplayerStatusMessageError("Headless server was not started. " + e.Message);
                    return;
                }
            }

            _busy = true;
            _deadline = Time.unscaledTime + GiveUpAfter;
            _joinAt = 0f;
            _joinTries = 0;
            UIMainMenu.USERINPUT_IPPORT = Net.IP_LOCALHOST_IPv4 + ":" + OwnerPipe.Port.ToString();
            Application.runInBackground = true;
            Status = already ? "Joining the headless server..." : "Starting the headless server...";
            Multiplayer.DoMultiplayerStatusMessageLog(Status);
            UIMainMenu.SetOpen(false);
        }

        public static void Tick() {
            if (!_busy)
                return;
            if (UIMainMenu.IsOpen())
                UIMainMenu.SetOpen(false);
            if (_weStarted && _proc != null && _proc.HasExited) {
                Fail("Headless server exited before it was ready.");
                return;
            }
            if (!Listening()) {
                if (Time.unscaledTime >= _deadline)
                    Fail("Headless server did not finish starting.");
                return;
            }
            if (Time.unscaledTime < _joinAt)
                return;
            if (OwnerPipe.BeginClient()) {
                _busy = false;
                Status = "";
                Multiplayer.DoMultiplayerStatusMessageLog("Joined the local dedicated server.");
                return;
            }
            _joinTries++;
            _joinAt = Time.unscaledTime + 1f;
            if (_joinTries >= JoinTries)
                Fail("Could not join the headless server.");
        }

        static void Fail(string message) {
            _busy = false;
            Status = "";
            if (_weStarted && _proc != null && !_proc.HasExited) {
                try {
                    _proc.Kill();
                } catch (Exception) {
                }
            }
            _weStarted = false;
            Multiplayer.DoMultiplayerStatusMessageError(message);
            UIMainMenu.SetOpen(true);
        }

        static Process StartProcess() {
            string root = Directory.GetParent(Application.dataPath).FullName;
            string exe = Path.Combine(root, "CasualtiesUnknown.exe");
            if (!File.Exists(exe))
                throw new FileNotFoundException("Game exe was not found.", exe);
            string log = Path.Combine(BepInEx.Paths.PluginPath, "Together", "Dedicated", "dedicated.log");
            Directory.CreateDirectory(Path.GetDirectoryName(log));
            int typeNum = UIMainMenu._STEAM_CHOSEN_LOBBYTYPE;
            string type = typeNum == 0 ? "private" : typeNum == 1 ? "friendsonly" : "public";
            var args = new StringBuilder();
            args.Append("-batchmode -logFile ").Append(Quote(log));
            args.Append(" --mp-startserver --mp-hoststeam ").Append(type);
            args.Append(" --mp-immidiate-start --mp-servername ").Append(Quote(Net.MyServerInfo.name));
            if (!string.IsNullOrEmpty(Multiplayer.INPUT_PASSWORD))
                args.Append(" --mp-setpass ").Append(Quote(Multiplayer.INPUT_PASSWORD));
            args.Append(" --mp-verifyhash ").Append(Multiplayer.SERVER_TOGGLE_CHECK_GAME_HASH ? "1" : "0");
            args.Append(" --mp-enforcemods ").Append(Multiplayer.SERVER_TOGGLE_ENFORCE_MODLIST ? "1" : "0");
            // Mono's ProcessStartInfo leaves DOORSTOP_DISABLE set, so the child boots with no mods.
            var cmd = new StringBuilder();
            cmd.Append('"').Append(exe).Append("\" ").Append(args);
            Together.log.l("[headless] starting " + exe);
            return StartClean(cmd.ToString(), root);
        }

        static Process StartClean(string command, string directory) {
            var si = new STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            PROCESS_INFORMATION pi;
            IntPtr env = EnvBlock();
            var cmd = new StringBuilder(command, command.Length + 8);
            try {
                bool ok = CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false, 0x00000400, env, directory, ref si, out pi);
                if (!ok)
                    throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            } finally {
                Marshal.FreeHGlobal(env);
            }
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            return Process.GetProcessById((int)pi.dwProcessId);
        }

        static IntPtr EnvBlock() {
            var entries = new System.Collections.Generic.List<string>();
            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables()) {
                string key = (string)entry.Key;
                if (key.Equals("DOORSTOP_DISABLE", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (key.Equals("DOORSTOP_INITIALIZED", StringComparison.OrdinalIgnoreCase))
                    continue;
                entries.Add(key + "=" + entry.Value);
            }
            entries.Sort(StringComparer.Ordinal);
            var block = new StringBuilder();
            for (int i = 0; i < entries.Count; i++)
                block.Append(entries[i]).Append('\0');
            block.Append('\0');
            return Marshal.StringToHGlobalUni(block.ToString());
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO {
            public int cb;
            public IntPtr lpReserved;
            public IntPtr lpDesktop;
            public IntPtr lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        struct PROCESS_INFORMATION {
            public IntPtr hProcess, hThread;
            public uint dwProcessId, dwThreadId;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CreateProcessW(string app, StringBuilder command, IntPtr processAttrs, IntPtr threadAttrs, bool inherit, uint flags, IntPtr env, string directory, ref STARTUPINFO si, out PROCESS_INFORMATION pi);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);

        static void AllowAnotherInstance() {
            string boot = Path.Combine(Application.dataPath, "boot.config");
            if (!File.Exists(boot))
                return;
            string[] lines = File.ReadAllLines(boot);
            bool found = false;
            for (int i = 0; i < lines.Length; i++) {
                if (lines[i].StartsWith("single-instance="))
                    found = true;
            }
            if (!found)
                return;
            var kept = new string[lines.Length];
            int n = 0;
            for (int i = 0; i < lines.Length; i++) {
                if (!lines[i].StartsWith("single-instance="))
                    kept[n++] = lines[i];
            }
            Array.Resize(ref kept, n);
            File.WriteAllLines(boot, kept);
        }

        static bool Listening() {
            try {
                IPEndPoint[] points = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
                for (int i = 0; i < points.Length; i++) {
                    if (points[i].Port == OwnerPipe.Port && IPAddress.IsLoopback(points[i].Address))
                        return true;
                }
            } catch (Exception) {
            }
            return false;
        }

        static string Quote(string value) {
            if (string.IsNullOrEmpty(value))
                return "\"\"";
            if (value.IndexOfAny(new char[] { ' ', '\t', '"' }) < 0)
                return value;
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }
    }
}
