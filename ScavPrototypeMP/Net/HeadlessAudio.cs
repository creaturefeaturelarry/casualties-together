using System;
using System.Runtime.InteropServices;

namespace Together {

    // Windows keeps one volume slider for every CasualtiesUnknown.exe. Muting the headless
    // process mutes this window too, so the headless process silences itself in Unity instead.
    // This only puts the playing window's slider back if that earlier mute turned it down.
    static class HeadlessAudio {
        static readonly Guid EventContext = Guid.NewGuid();

        static bool _logged;

        public static void RestoreThisWindow() {
            int pid = System.Diagnostics.Process.GetCurrentProcess().Id;
            try {
                bool found = Touch(pid, 0) || Touch(pid, 1);
                if (!_logged && found) {
                    _logged = true;
                    log.l("windows volume restored for this window");
                }
            } catch (Exception e) {
                if (!_logged) {
                    _logged = true;
                    log.l("windows volume restore failed: " + e.Message);
                }
            }
        }

        static bool Touch(int pid, int role) {
            bool found = false;
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorComObject();
            IMMDevice device;
            if (enumerator.GetDefaultAudioEndpoint(0, role, out device) != 0 || device == null)
                return false;
            Guid iid = typeof(IAudioSessionManager2).GUID;
            object managerObj;
            if (device.Activate(ref iid, 23, IntPtr.Zero, out managerObj) != 0 || managerObj == null)
                return false;
            var manager = (IAudioSessionManager2)managerObj;
            IAudioSessionEnumerator sessions;
            if (manager.GetSessionEnumerator(out sessions) != 0 || sessions == null)
                return false;
            int count;
            if (sessions.GetCount(out count) != 0)
                return false;
            Guid ctx = EventContext;
            for (int i = 0; i < count; i++) {
                IAudioSessionControl2 session;
                if (sessions.GetSession(i, out session) != 0 || session == null)
                    continue;
                int sessionPid;
                if (session.GetProcessId(out sessionPid) != 0 || sessionPid != pid)
                    continue;
                IntPtr volume = VolumePtr(session);
                if (volume == IntPtr.Zero)
                    continue;
                found = true;
                try {
                    int mute = 0;
                    float level = 1f;
                    GetMute(volume, out mute);
                    GetLevel(volume, out level);
                    if (!_logged)
                        log.l("windows session pid=" + sessionPid + " mute=" + mute + " level=" + level.ToString("0.00"));
                    if (mute != 0)
                        SetMuted(volume, 0, ref ctx);
                    if (level < 0.01f)
                        SetLevel(volume, 1f, ref ctx);
                } finally {
                    Marshal.Release(volume);
                }
            }
            return found;
        }

        static readonly Guid SimpleVolumeId = new Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8");

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int SetLevelFn(IntPtr self, float level, ref Guid ctx);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int GetLevelFn(IntPtr self, out float level);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int SetMuteFn(IntPtr self, int mute, ref Guid ctx);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        delegate int GetMuteFn(IntPtr self, out int mute);

        static IntPtr VolumePtr(IAudioSessionControl2 session) {
            IntPtr unknown = Marshal.GetIUnknownForObject(session);
            Guid iid = SimpleVolumeId;
            IntPtr iface;
            int hr = Marshal.QueryInterface(unknown, ref iid, out iface);
            Marshal.Release(unknown);
            if (hr != 0)
                return IntPtr.Zero;
            return iface;
        }

        static int SetLevel(IntPtr self, float level, ref Guid ctx) {
            return Call<SetLevelFn>(self, 3)(self, level, ref ctx);
        }

        static int GetLevel(IntPtr self, out float level) {
            return Call<GetLevelFn>(self, 4)(self, out level);
        }

        static int SetMuted(IntPtr self, int mute, ref Guid ctx) {
            return Call<SetMuteFn>(self, 5)(self, mute, ref ctx);
        }

        static int GetMute(IntPtr self, out int mute) {
            return Call<GetMuteFn>(self, 6)(self, out mute);
        }

        static T Call<T>(IntPtr self, int slot) where T : class {
            IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * IntPtr.Size);
            return Marshal.GetDelegateForFunctionPointer<T>(fn);
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        class MMDeviceEnumeratorComObject { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator {
            [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice {
            [PreserveSig] int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2 {
            [PreserveSig] int GetAudioSessionControl(ref Guid sessionGuid, int streamFlags, out IntPtr control);
            [PreserveSig] int GetSimpleAudioVolume(ref Guid sessionGuid, int streamFlags, out IntPtr volume);
            [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator enumerator);
        }

        [Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator {
            [PreserveSig] int GetCount(out int count);
            [PreserveSig] int GetSession(int index, out IAudioSessionControl2 session);
        }

        [Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2 {
            [PreserveSig] int GetState(out int state);
            [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            [PreserveSig] int SetDisplayName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid ctx);
            [PreserveSig] int GetIconPath([MarshalAs(UnmanagedType.LPWStr)] out string path);
            [PreserveSig] int SetIconPath([MarshalAs(UnmanagedType.LPWStr)] string path, ref Guid ctx);
            [PreserveSig] int GetGroupingParam(out Guid grouping);
            [PreserveSig] int SetGroupingParam(ref Guid grouping, ref Guid ctx);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr notification);
            [PreserveSig] int UnregisterAudioSessionNotification(IntPtr notification);
            [PreserveSig] int GetSessionIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetSessionInstanceIdentifier([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetProcessId(out int pid);
            [PreserveSig] int IsSystemSoundsSession();
            [PreserveSig] int SetDuckingPreference([MarshalAs(UnmanagedType.Bool)] bool optOut);
        }

    }
}
