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
            Type best = null;
            Version bestVersion = null;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) {
                if (!IsCoreAssembly(assembly, out Version version))
                    continue;
                Type type;
                try {
                    type = assembly.GetType(fullName, false);
                } catch (Exception) {
                    continue;
                }
                if (type == null)
                    continue;
                if (best == null || version > bestVersion) {
                    best = type;
                    bestVersion = version;
                }
            }
            return best;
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

        static readonly Version MinUiVersion = new Version(1, 2);
        static Type _ui;
        static int _uiAssemblyCount = -1;

        // any loaded 1.2+ build. the type stayed CUCoreUI, the namespace and Open signature did not.
        internal static Type Ui {
            get {
                Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                if (loaded.Length == _uiAssemblyCount)
                    return _ui;
                _uiAssemblyCount = loaded.Length;
                _ui = FindUi(loaded);
                return _ui;
            }
        }

        internal static string LoadedNote {
            get {
                string note = null;
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies()) {
                    if (!IsCoreAssembly(assembly, out Version version))
                        continue;
                    string bit = assembly.GetName().Name + " " + version;
                    note = note == null ? bit : note + ", " + bit;
                }
                return note == null ? "No CUCore assembly is loaded." : "Loaded " + note + ".";
            }
        }

        internal static object OpenScreen(string json, object host) {
            Type ui = Ui;
            if (ui == null || json == null)
                return null;
            MethodInfo open = PickOpen(ui);
            if (open == null)
                return null;
            try {
                return open.Invoke(null, OpenArgs(open, json, host));
            } catch (TargetInvocationException ex) {
                Plugin.log.LogError("CUCoreUI.Open failed: " + (ex.InnerException ?? ex).Message);
                return null;
            } catch (Exception ex) {
                Plugin.log.LogError("CUCoreUI.Open failed: " + ex.Message);
                return null;
            }
        }

        static Type FindUi(Assembly[] loaded) {
            Type best = null;
            Version bestVersion = null;
            bool bestExact = false;
            for (int i = 0; i < loaded.Length; i++) {
                Assembly assembly = loaded[i];
                if (!IsCoreAssembly(assembly, out Version version))
                    continue;
                if (version.Major > 0 && version < MinUiVersion)
                    continue;
                Type exact = null;
                try {
                    exact = assembly.GetType("CUCoreLib.Helpers.CUCoreUI", false);
                } catch (Exception) {
                }
                Type type = PickOpen(exact) != null ? exact : FindUiByName(assembly);
                if (type == null)
                    continue;
                bool exactHit = type == exact;
                if (best == null || version > bestVersion || (version == bestVersion && exactHit && !bestExact)) {
                    best = type;
                    bestVersion = version;
                    bestExact = exactHit;
                }
            }
            return best;
        }

        static Type FindUiByName(Assembly assembly) {
            Type[] types;
            try {
                types = assembly.GetTypes();
            } catch (ReflectionTypeLoadException ex) {
                types = ex.Types;
            } catch (Exception) {
                return null;
            }
            if (types == null)
                return null;
            for (int i = 0; i < types.Length; i++) {
                Type type = types[i];
                if (type == null || type.Name != "CUCoreUI")
                    continue;
                if (PickOpen(type) != null)
                    return type;
            }
            return null;
        }

        static MethodInfo PickOpen(Type type) {
            if (type == null)
                return null;
            MethodInfo withHost = null;
            MethodInfo textOnly = null;
            BindingFlags flags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (MethodInfo method in type.GetMethods(flags)) {
                if (method.Name != "Open" || method.IsGenericMethodDefinition)
                    continue;
                ParameterInfo[] ps = method.GetParameters();
                if (ps.Length == 0 || ps[0].ParameterType != typeof(string))
                    continue;
                if (ps.Length == 1) {
                    if (textOnly == null)
                        textOnly = method;
                    continue;
                }
                Type hostType = ps[1].ParameterType;
                if (hostType == typeof(object))
                    return method;
                if (!hostType.IsValueType && withHost == null)
                    withHost = method;
            }
            return withHost ?? textOnly;
        }

        static object[] OpenArgs(MethodInfo open, string json, object host) {
            ParameterInfo[] ps = open.GetParameters();
            object[] args = new object[ps.Length];
            args[0] = json;
            for (int i = 1; i < ps.Length; i++) {
                ParameterInfo p = ps[i];
                Type want = p.ParameterType;
                if (i == 1 && host != null && (want == typeof(object) || want.IsAssignableFrom(host.GetType()))) {
                    args[i] = host;
                    continue;
                }
                if (p.HasDefaultValue && p.DefaultValue != DBNull.Value) {
                    args[i] = p.DefaultValue;
                    continue;
                }
                if (want.IsValueType && Nullable.GetUnderlyingType(want) == null)
                    args[i] = Activator.CreateInstance(want);
                else
                    args[i] = null;
            }
            return args;
        }

        static bool IsCoreAssembly(Assembly assembly, out Version version) {
            version = new Version(0, 0);
            AssemblyName name;
            try {
                name = assembly.GetName();
            } catch (Exception) {
                return false;
            }
            string n = name.Name;
            if (string.IsNullOrEmpty(n))
                return false;
            bool core = string.Equals(n, "CUCoreLib", StringComparison.OrdinalIgnoreCase)
                || string.Equals(n, "CUCoreUI", StringComparison.OrdinalIgnoreCase)
                || n.StartsWith("CUCoreLib.", StringComparison.OrdinalIgnoreCase);
            if (!core)
                return false;
            version = name.Version ?? version;
            return true;
        }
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
