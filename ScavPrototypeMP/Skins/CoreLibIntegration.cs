using System;
using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using Together;

// CUCoreLib only shows a tab for a category that owns an option. Register one
// anchor option to create the "Skin Replacer" tab, take both the option and its
// settings row out again, and keep the tab for the bug report buttons.
internal static class CoreLibIntegration {
    private const string CategoryName = "Skin Replacer";
    private const string AnchorOptionId = "spritereplacer.tab";

    private static bool _tried;
    private static int _categoryIndex = -1;

    // -1 until the CUCoreLib category exists. the bug report row reads this.
    internal static int BugReportCategoryIndex => _categoryIndex;

    internal static void TryRegister() {
        if (_tried) {
            return;
        }

        if (CoreLib.Latest == null) {
            return;
        }

        _tried = true;

        try {
            RegisterCategory();
        } catch (Exception ex) {
            if (SpriteReplacerPlugin.Log != null) {
                SpriteReplacerPlugin.Log.LogWarning(
                    "Could not register the Skin Replacer settings tab: " + ex);
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RegisterCategory() {
        Type definition = CoreLib.Type("CUCoreLib.Data.ModOptionDefinition");
        Type registry = CoreLib.Type("CUCoreLib.Registries.ModOptionsRegistry");
        if (definition == null || registry == null) {
            if (SpriteReplacerPlugin.Log != null) {
                SpriteReplacerPlugin.Log.LogInfo(
                    "CUCoreLib not found. The bug report tab is disabled.");
            }
            return;
        }

        MethodInfo create = FindInt(definition);
        if (create == null) {
            if (SpriteReplacerPlugin.Log != null) {
                SpriteReplacerPlugin.Log.LogWarning(
                    "CUCoreLib rejected the Skin Replacer category.");
            }
            return;
        }

        object anchor = create.Invoke(null, IntArgs(create));
        MethodInfo register = FindRegister(registry, anchor);
        if (register == null) {
            if (SpriteReplacerPlugin.Log != null) {
                SpriteReplacerPlugin.Log.LogWarning(
                    "CUCoreLib rejected the Skin Replacer category.");
            }
            return;
        }
        object registered = register.Invoke(null, new[] { anchor });
        if (!(registered is bool accepted) || !accepted) {
            if (SpriteReplacerPlugin.Log != null) {
                SpriteReplacerPlugin.Log.LogWarning(
                    "CUCoreLib rejected the Skin Replacer category.");
            }
            return;
        }

        PropertyInfo category = definition.GetProperty("Category", BindingFlags.Instance | BindingFlags.Public);
        _categoryIndex = category == null ? -1 : Convert.ToInt32(category.GetValue(anchor, null));
        RemoveAnchor(registry);

        if (SpriteReplacerPlugin.Log != null) {
            SpriteReplacerPlugin.Log.LogInfo(
                "Skin Replacer bug report tab registered at category "
                + _categoryIndex + ".");
        }
    }

    // 1.2 takes Action<int> in the last slot. an exact Action lookup never matched it.
    static MethodInfo FindInt(Type definition) {
        MethodInfo best = null;
        foreach (MethodInfo method in definition.GetMethods(BindingFlags.Static | BindingFlags.Public)) {
            if (method.Name != "Int" || method.IsGenericMethodDefinition)
                continue;
            ParameterInfo[] ps = method.GetParameters();
            int strings = 0;
            int ints = 0;
            for (int i = 0; i < ps.Length; i++) {
                Type t = ps[i].ParameterType;
                if (t == typeof(string))
                    strings++;
                else if (t == typeof(int))
                    ints++;
            }
            if (strings < 4 || ints < 3)
                continue;
            if (ps.Length > 3 && ps[3].ParameterType == typeof(string))
                return method;
            best = method;
        }
        return best;
    }

    static object[] IntArgs(MethodInfo method) {
        ParameterInfo[] ps = method.GetParameters();
        object[] args = new object[ps.Length];
        int strings = 0;
        for (int i = 0; i < ps.Length; i++) {
            Type t = ps[i].ParameterType;
            if (t == typeof(string)) {
                if (strings == 0)
                    args[i] = AnchorOptionId;
                else if (strings == 1)
                    args[i] = CategoryName;
                else if (strings == 2)
                    args[i] = "Bug reports and links for the sprite replacer.";
                else
                    args[i] = CategoryName;
                strings++;
                continue;
            }
            if (t == typeof(int)) {
                args[i] = 0;
                continue;
            }
            if (ps[i].HasDefaultValue && ps[i].DefaultValue != DBNull.Value)
                args[i] = ps[i].DefaultValue;
            else if (t.IsValueType && Nullable.GetUnderlyingType(t) == null)
                args[i] = Activator.CreateInstance(t);
            else
                args[i] = null;
        }
        return args;
    }

    static MethodInfo FindRegister(Type registry, object anchor) {
        if (anchor == null)
            return null;
        Type option = anchor.GetType();
        MethodInfo fallback = null;
        foreach (MethodInfo method in registry.GetMethods(BindingFlags.Static | BindingFlags.Public)) {
            if (method.Name != "Register" || method.IsGenericMethodDefinition)
                continue;
            ParameterInfo[] ps = method.GetParameters();
            if (ps.Length != 1)
                continue;
            Type want = ps[0].ParameterType;
            if (want.IsAssignableFrom(option))
                return method;
            if (fallback == null && want.Name == option.Name)
                fallback = method;
        }
        return fallback;
    }

    // the anchor exists only to create the tab. remove its settings row so the
    // tab shows the bug report buttons and nothing else.
    private static void RemoveAnchor(Type registry) {
        FieldInfo field = registry.GetField(
            "RegisteredOptions",
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        if (field != null && field.GetValue(null) is IList options) {
            for (int i = options.Count - 1; i >= 0; i--) {
                object option = options[i];
                if (option == null) {
                    continue;
                }

                PropertyInfo id = option.GetType().GetProperty("Id", BindingFlags.Instance | BindingFlags.Public);
                if (id != null && (string)id.GetValue(option, null) == AnchorOptionId) {
                    options.RemoveAt(i);
                }
            }
        }

        if (Settings.settings != null) {
            Settings.settings.RemoveAll(setting =>
                setting != null && setting.name == AnchorOptionId);
        }
    }

    // the MP build keeps the slot and backup count in the Together settings tab.
    internal static void StoreActiveSlot(string slot) {
    }

    internal static void StoreBackupCount(int count) {
    }
}
