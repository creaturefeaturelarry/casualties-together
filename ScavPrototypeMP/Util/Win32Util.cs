using CasualtiesTogetherUtils;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Together;




public static class Win32Util {

    public static bool changed_the_title = false;


    //og: CasualtiesUnknown    (known from Application.productName )


    static IntPtr hwnd = IntPtr.Zero;

    // Realtime is only possible on an elevated token. A normal Steam launch stays High.
    public static void SetBootPriority() {
        bool raise = true;
        try {
            UIMainMenu.GetSettingsFromStaticClass(typeof(GeneralSettings));
            raise = GeneralSettings.HighProcessPriority;
        } catch (Exception e) {
            Plugin.log.LogError("process priority setting: " + e.Message);
        }
        if (!raise) {
            Plugin.log.LogInfo("process priority left unchanged");
            return;
        }
        try {
            if (TrySetRealtime()) {
                Plugin.log.LogInfo("process priority Realtime");
                return;
            }
        } catch (Exception e) {
            Plugin.log.LogError("process priority realtime: " + e.Message);
        }
        try {
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High;
            Plugin.log.LogInfo("process priority High");
        } catch (Exception e) {
            Plugin.log.LogError("process priority: " + e.Message);
        }
    }

    const uint TokenQuery = 0x0008;
    const uint TokenAdjustPrivileges = 0x0020;
    const int TokenElevationClass = 20;
    const uint PrivilegeEnabled = 0x00000002;
    const int ErrorNotAllAssigned = 1300;

    static bool TrySetRealtime() {
        if (!OpenProcessToken(GetCurrentProcess(), TokenQuery | TokenAdjustPrivileges, out IntPtr token))
            return false;
        try {
            if (!ProcessIsElevated(token) || !EnableIncreaseBasePriority(token))
                return false;
            Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.RealTime;
            return true;
        } finally {
            CloseHandle(token);
        }
    }

    static bool ProcessIsElevated(IntPtr token) {
        if (!GetTokenInformation(token, TokenElevationClass, out TokenElevation elevation, Marshal.SizeOf(typeof(TokenElevation)), out _))
            return false;
        return elevation.TokenIsElevated != 0;
    }

    static bool EnableIncreaseBasePriority(IntPtr token) {
        if (!LookupPrivilegeValue(null, "SeIncreaseBasePriorityPrivilege", out Luid luid))
            return false;
        TokenPrivileges privileges = new TokenPrivileges {
            PrivilegeCount = 1,
            Privileges = new LuidAndAttributes {
                Luid = luid,
                Attributes = PrivilegeEnabled
            }
        };
        if (!AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero))
            return false;
        return Marshal.GetLastWin32Error() != ErrorNotAllAssigned;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TokenElevation {
        public int TokenIsElevated;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Luid {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct LuidAndAttributes {
        public Luid Luid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TokenPrivileges {
        public uint PrivilegeCount;
        public LuidAndAttributes Privileges;
    }

    [DllImport("kernel32.dll")]
    static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetTokenInformation(IntPtr tokenHandle, int tokenInformationClass, out TokenElevation tokenInformation, int tokenInformationLength, out int returnLength);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool LookupPrivilegeValue(string systemName, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges, ref TokenPrivileges newState, int bufferLength, IntPtr previousState, IntPtr returnLength);

    public static void SetTitle(string newname) {
        if (hwnd == IntPtr.Zero) {
            hwnd = Process.GetCurrentProcess().MainWindowHandle;
        }
        if (hwnd == IntPtr.Zero) {
#if TESTING
            log.error($"ERROR FAILED TO CHANGE THE WINDOWTEXT, WINDOW NOT FOUND!!!! WHAT !!!?!?: {Process.GetCurrentProcess()}");
#endif
        } else {
#if TESTING
            log.l($"win32windowtitlechanger: Set name to: {newname}");
#endif
            SetWindowText(hwnd, newname);
            changed_the_title = true;
        }
    }

    [DllImport("user32.dll", EntryPoint = "SetWindowText", CharSet = CharSet.Unicode)]
    static extern bool SetWindowText(System.IntPtr hwnd, System.String lpString);
}





