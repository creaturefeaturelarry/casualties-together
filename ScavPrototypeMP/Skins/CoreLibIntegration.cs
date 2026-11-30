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

        MethodInfo create = definition.GetMethod(
            "Int",
            BindingFlags.Static | BindingFlags.Public,
            null,
            new[] {
                typeof(string), typeof(string), typeof(string), typeof(string),
                typeof(int), typeof(int), typeof(int), typeof(Action)
            },
            null);
        MethodInfo register = registry.GetMethod(
            "Register",
            BindingFlags.Static | BindingFlags.Public,
            null,
            new[] { definition },
            null);
        if (create == null || register == null) {
            if (SpriteReplacerPlugin.Log != null) {
                SpriteReplacerPlugin.Log.LogWarning(
                    "CUCoreLib rejected the Skin Replacer category.");
            }
            return;
        }

        object anchor = create.Invoke(null, new object[] {
            AnchorOptionId,
            CategoryName,
            "Bug reports and links for the sprite replacer.",
            CategoryName,
            0,
            0,
            0,
            null
        });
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
