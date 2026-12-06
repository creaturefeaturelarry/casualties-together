using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;

namespace Together {

    // Dedicated host has no game window. This is its console: chat, fps, and commands.
    static class DedicatedConsole {
        const int STD_INPUT_HANDLE = -10;
        const int STD_OUTPUT_HANDLE = -11;
        const uint GENERIC_READ = 0x80000000;
        const uint GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 1;
        const uint FILE_SHARE_WRITE = 2;
        const uint OPEN_EXISTING = 3;

        static StreamWriter _out;
        static readonly ConcurrentQueue<string> _cmds = new ConcurrentQueue<string>();
        const int HeadlessFps = 30;

        static int _frames;
        static float _fpsTime;
        static bool _open;
        static bool _capped;
        static CtrlHandler _ctrl;
        static WndProc _wnd;
        static IntPtr _oldWnd;

        public static bool IsOpen => _open;

        // Before the first scene, so the dedicated process never starts the menu music.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void MuteBeforeScene() {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++) {
                if (args[i] != "--mp-startserver")
                    continue;
                AudioListener.volume = 0f;
                AudioListener.pause = true;
                return;
            }
        }

        public static void Open() {
            if (!Plugin.cmd_start__is_dedicated_server)
                return;
            if (_open)
                return;
            // Started from the desktop shortcut, this process inherits that console.
            // Drop it so the host gets a window of its own.
            FreeConsole();
            if (!AllocConsole())
                return;
            SetConsoleTitle("Casualties Dedicated");
            IntPtr hwnd = GetConsoleWindow();
            if (hwnd != IntPtr.Zero) {
                ShowWindow(hwnd, 5);
                _wnd = ConsoleWndProc;
                _oldWnd = SetWindowLongPtr(hwnd, -4, Marshal.GetFunctionPointerForDelegate(_wnd));
            }
            _ctrl = OnCtrl;
            SetConsoleCtrlHandler(_ctrl, true);

            IntPtr hout = CreateFile("CONOUT$", GENERIC_WRITE, FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            IntPtr hin = CreateFile("CONIN$", GENERIC_READ, FILE_SHARE_READ, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
            SetStdHandle(STD_OUTPUT_HANDLE, hout);
            SetStdHandle(STD_INPUT_HANDLE, hin);
            var writer = new StreamWriter(new FileStream(new SafeFileHandle(hout, false), FileAccess.Write)) { AutoFlush = true };
            var reader = new StreamReader(new FileStream(new SafeFileHandle(hin, false), FileAccess.Read));
            Console.SetOut(writer);
            Console.SetError(writer);
            Console.SetIn(reader);
            _out = writer;
            _open = true;
            Write("dedicated console. type a server command.");
            DedicatedSettings.Open(Write);
            var thread = new Thread(ReadLoop) { IsBackground = true, Name = "DedicatedConsole" };
            thread.Start();
        }

        // Batchmode still renders. Cap it after the menu fps restore, which would otherwise leave it uncapped.
        public static void CapHeadless() {
            if (!Plugin.cmd_start__is_dedicated_server || !Application.isBatchMode)
                return;
            if (QualitySettings.vSyncCount != 0)
                QualitySettings.vSyncCount = 0;
            if (Application.targetFrameRate != HeadlessFps)
                Application.targetFrameRate = HeadlessFps;
            if (_capped)
                return;
            _capped = true;
            Line("fps cap " + HeadlessFps);
        }

        public static void Tick() {
            if (!_open)
                return;
            if (GetConsoleWindow() == IntPtr.Zero)
                ExitProcess(0);
            SetConsoleTitle("Casualties Dedicated");
            DedicatedSettings.Tick(Write);
            _frames++;
            _fpsTime += Time.unscaledDeltaTime;
            if (_fpsTime >= 30f) {
                float fps = _frames / _fpsTime;
                Write("fps " + fps.ToString("0.0"));
                _frames = 0;
                _fpsTime = 0f;
            }
            while (_cmds.TryDequeue(out string cmd)) {
                if (string.IsNullOrWhiteSpace(cmd))
                    continue;
                Write("> " + cmd);
                ConsoleScript con = ConsoleScript.instance;
                if (con == null) {
                    Write("console is not ready");
                    continue;
                }
                try {
                    con.RunCommandString(cmd);
                } catch (Exception e) {
                    Write(e.Message);
                }
            }
        }

        public static void Mirror(string text) {
            if (!_open || string.IsNullOrEmpty(text))
                return;
            if (text.StartsWith("The character with Unicode value \\u"))
                return;
            Write(Plain(text));
        }

        public static void Chat(string name, string msg) {
            if (!_open)
                return;
            Write(Plain(name) + ": " + Plain(msg));
        }

        static void ReadLoop() {
            try {
                while (true) {
                    string line = Console.ReadLine();
                    if (line == null) {
                        ExitProcess(0);
                        return;
                    }
                    _cmds.Enqueue(line);
                }
            } catch (Exception) {
            }
        }

        public static void Line(string line) {
            Write(line);
        }

        static void Write(string line) {
            StreamWriter writer = _out;
            if (writer == null)
                return;
            lock (writer) {
                writer.WriteLine(line);
            }
        }

        static string Plain(string text) {
            if (string.IsNullOrEmpty(text))
                return "";
            var sb = new StringBuilder(text.Length);
            bool tag = false;
            for (int i = 0; i < text.Length; i++) {
                char c = text[i];
                if (c == '<') {
                    tag = true;
                    continue;
                }
                if (c == '>' && tag) {
                    tag = false;
                    continue;
                }
                if (!tag)
                    sb.Append(c);
            }
            return sb.ToString();
        }

        const uint WM_CLOSE = 0x0010;

        delegate bool CtrlHandler(int ctrl);
        delegate IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        static bool OnCtrl(int ctrl) {
            // Close, logoff, shutdown. Unity's own handler keeps the process alive after the window closes.
            if (ctrl == 2 || ctrl == 5 || ctrl == 6)
                ExitProcess(0);
            return false;
        }

        static IntPtr ConsoleWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam) {
            if (msg == WM_CLOSE)
                ExitProcess(0);
            return CallWindowProc(_oldWnd, hWnd, msg, wParam, lParam);
        }

        [DllImport("kernel32.dll")]
        static extern void ExitProcess(uint exitCode);

        [DllImport("kernel32.dll")]
        static extern bool SetConsoleCtrlHandler(CtrlHandler handler, bool add);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr newProc);

        [DllImport("user32.dll")]
        static extern IntPtr CallWindowProc(IntPtr prev, IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool FreeConsole();

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AllocConsole();

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool SetConsoleTitle(string lpConsoleTitle);

        [DllImport("kernel32.dll")]
        static extern IntPtr GetConsoleWindow();

        [DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetStdHandle(int nStdHandle, IntPtr hHandle);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);
    }
}
