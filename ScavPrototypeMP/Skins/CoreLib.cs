using Newtonsoft.Json.Linq;
using System;
using System.Reflection;

namespace Together {

    // BepInEx loads the first CUCoreLib.dll it finds and ignores the version.
    // An older copy can sit in front of the plugin that actually starts.
    // Every call goes through the highest version already loaded, and nothing
    // here references CUCoreLib at compile time, so we never pull the old file in.
    internal static class CoreLib {
        private static Assembly _latest;
        private static int _loadedCount = -1;
        private static Type _api;

        internal static Assembly Latest {
            get {
                Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                if (_latest != null && loaded.Length == _loadedCount) {
                    return _latest;
                }

                _loadedCount = loaded.Length;
                Assembly best = null;
                Version bestVersion = null;
                foreach (Assembly assembly in loaded) {
                    AssemblyName name = assembly.GetName();
                    if (!string.Equals(name.Name, "CUCoreLib", StringComparison.Ordinal)) {
                        continue;
                    }

                    Version version = name.Version ?? new Version(0, 0);
                    if (best == null || version > bestVersion) {
                        best = assembly;
                        bestVersion = version;
                    }
                }

                if (!ReferenceEquals(best, _latest)) {
                    _latest = best;
                    _api = null;
                }

                return _latest;
            }
        }

        internal static Type Type(string fullName) {
            Assembly assembly = Latest;
            return assembly == null ? null : assembly.GetType(fullName, false);
        }

        internal static Type Api {
            get {
                if (_api == null) {
                    _api = Type("CUCoreLib.Networking.MultiplayerApi");
                }

                return _api;
            }
        }

        internal static Type Bridge => Type("CUCoreLib.Networking.MultiplayerBridge");
    }

    internal static class CoreMp {
        internal static bool IsAvailable => Flag("IsAvailable");

        internal static bool IsRunning => Flag("IsRunning");

        internal static bool IsHost => Flag("IsHost");

        internal static bool IsClient => Flag("IsClient");

        internal static Assembly KrokMpAssembly {
            get {
                try {
                    return Prop("KrokMpAssembly")?.GetValue(null, null) as Assembly;
                } catch {
                    return null;
                }
            }
        }

        internal static bool Broadcast(string channel, object payload, bool includeHost, bool reliable) {
            object result = Call("Broadcast", channel, payload, includeHost, reliable);
            return result is bool sent && sent;
        }

        internal static bool RequestServer(string channel, object payload, Action<JToken> onResponse, bool reliable) {
            MethodInfo method = Find("RequestServer", 4);
            if (method == null) {
                return false;
            }

            object result = Invoke(method, channel, payload, Adapt(method.GetParameters()[2].ParameterType, onResponse), reliable);
            return result is bool sent && sent;
        }

        internal static void RegisterClientHandler(string channel, Action<JToken> handler) {
            MethodInfo method = Find("RegisterClientHandler", 2);
            if (method == null) {
                throw new MissingMethodException("CUCoreLib.Networking.MultiplayerApi", "RegisterClientHandler");
            }

            Invoke(method, channel, Adapt(method.GetParameters()[1].ParameterType, handler));
        }

        internal static void RegisterServerHandler(string channel, Func<JToken, JToken> handler) {
            MethodInfo method = Find("RegisterServerHandler", 2);
            if (method == null) {
                throw new MissingMethodException("CUCoreLib.Networking.MultiplayerApi", "RegisterServerHandler");
            }

            Invoke(method, channel, Adapt(method.GetParameters()[1].ParameterType, handler));
        }

        internal static MethodInfo FindKrokMpMethod(Type type, string name, Type[] parameterTypes) {
            return Call("FindKrokMpMethod", type, name, parameterTypes) as MethodInfo;
        }

        internal static MemberInfo FindKrokMpMember(Type type, string name) {
            return Call("FindKrokMpMember", type, name) as MemberInfo;
        }

        internal static Type ResolveKrokMpType(string name) {
            return Call("ResolveKrokMpType", name) as Type;
        }

        internal static bool TryGetLocalBody(out Body body) {
            body = null;
            MethodInfo method = Find("TryGetLocalBody", 1);
            if (method == null) {
                return false;
            }

            object[] args = { null };
            object result = Invoke(method, args);
            body = args[0] as Body;
            return result is bool found && found;
        }

        private static bool Flag(string name) {
            try {
                return Prop(name)?.GetValue(null, null) is bool value && value;
            } catch {
                return false;
            }
        }

        private static PropertyInfo Prop(string name) {
            Type api = CoreLib.Api;
            if (api == null) {
                return null;
            }

            return api.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        }

        private static object Call(string name, params object[] args) {
            MethodInfo method = Match(name, args);
            return method == null ? null : Invoke(method, args);
        }

        private static MethodInfo Find(string name, int parameterCount) {
            Type api = CoreLib.Api;
            if (api == null) {
                return null;
            }

            foreach (MethodInfo method in api.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)) {
                if (method.Name == name && method.GetParameters().Length == parameterCount) {
                    return method;
                }
            }

            return null;
        }

        // FindKrokMpMethod has a string overload and a Type overload, both with 3 parameters.
        private static MethodInfo Match(string name, object[] args) {
            Type api = CoreLib.Api;
            if (api == null) {
                return null;
            }

            foreach (MethodInfo method in api.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)) {
                if (method.Name != name) {
                    continue;
                }

                ParameterInfo[] parameters = method.GetParameters();
                if (parameters.Length != args.Length || !Fits(parameters, args)) {
                    continue;
                }

                return method;
            }

            return null;
        }

        private static bool Fits(ParameterInfo[] parameters, object[] args) {
            for (int i = 0; i < parameters.Length; i++) {
                if (args[i] == null) {
                    continue;
                }

                Type want = parameters[i].ParameterType;
                if (want.IsByRef) {
                    want = want.GetElementType();
                }

                if (want != null && (want.IsInstanceOfType(args[i]) || want.IsAssignableFrom(args[i].GetType()))) {
                    continue;
                }

                return false;
            }

            return true;
        }

        private static object Invoke(MethodInfo method, params object[] args) {
            try {
                return method.Invoke(null, args);
            } catch (TargetInvocationException ex) {
                throw ex.InnerException ?? ex;
            }
        }

        private static Delegate Adapt(Type delegateType, Delegate source) {
            if (source == null) {
                return null;
            }

            if (source.Target == null) {
                return Delegate.CreateDelegate(delegateType, source.Method);
            }

            return Delegate.CreateDelegate(delegateType, source.Target, source.Method);
        }
    }
}
