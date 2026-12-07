using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Together;

// Install a catalog skin.json into a local slot. Only skin JSON + image folders are allowed —
// anything else in the slot (dlls, scripts, odd binaries) is stripped before write.
internal static class CatalogSkinInstaller {
    static readonly HashSet<string> AllowedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "Body", "Head", "WoundView", "Items"
    };

    static readonly HashSet<string> AllowedImageExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".png", ".jpg", ".jpeg", ".webp"
    };

    // Sidecar next to PNGs that the stock importer sometimes keeps.
    static readonly HashSet<string> AllowedMetaExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".txt"
    };

    static readonly HashSet<string> AllowedRootJson = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        "skin.json",
        "save.json"
    };

    static readonly HashSet<string> DeniedExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
        ".dll", ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".js", ".mjs", ".cs", ".csx",
        ".so", ".dylib", ".sys", ".com", ".scr", ".msi", ".jar", ".py", ".sh",
        ".hta", ".reg", ".lnk", ".url", ".wasm", ".bin", ".dat"
    };

    internal static bool InstallJson(string jsonText, string slot, int species, out string error) {
        error = null;
        string normalized = SlotFolders.Normalize(slot);
        if (normalized == null) {
            error = "Invalid slot.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(jsonText)) {
            error = "Skin data is empty.";
            return false;
        }

        if (jsonText.Length > SkinJson.MaxJsonChars) {
            error = "Skin JSON is too large.";
            return false;
        }

        // Reject payloads that look like they smuggled a non-JSON binary / PE header.
        if (LooksLikeBinary(jsonText)) {
            error = "Skin payload is not text JSON.";
            return false;
        }

        species = Mathf.Clamp(species, 0, 2);
        if (!SkinJson.TryParse(jsonText, species, out SkinJsonSet set, out string parseError)) {
            error = parseError ?? "Could not parse skin JSON.";
            return false;
        }

        if (set == null || set.Right == null || set.Right.Count == 0) {
            error = "Skin has no sprites.";
            return false;
        }

        string targetRoot = SpriteReplacerPlugin.SlotDirectory(normalized, species);
        try {
            Directory.CreateDirectory(targetRoot);
            PurgeSlot(targetRoot, out int stripped);
            if (stripped > 0)
                Plugin.log.LogInfo("Catalog install stripped " + stripped + " foreign file(s) from " + normalized);

            // Body/head live in skin.json. Custom wearables from the editor save's "items"
            // map are written as Items/<name>.png (same layout as a zip import).
            string path = SkinJsonFile.SlotPath(targetRoot);
            File.WriteAllText(path, jsonText, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            SkinJsonFile.InvalidatePreview(targetRoot);

            Directory.CreateDirectory(Path.Combine(targetRoot, "Body"));
            Directory.CreateDirectory(Path.Combine(targetRoot, "Head"));
            int itemCount = WriteItemsFromSave(jsonText, targetRoot);
            if (itemCount > 0)
                Plugin.log.LogInfo("Catalog install wrote " + itemCount + " item skin(s) into "
                    + normalized + "/" + ItemSkins.FolderName);
            return true;
        } catch (Exception ex) {
            error = ex.Message;
            return false;
        }
    }

    // Editor save.json carries changed item art as items: { "scarf": grid, ... }.
    static int WriteItemsFromSave(string jsonText, string targetRoot) {
        JObject root;
        try {
            root = JObject.Parse(jsonText);
        } catch {
            return 0;
        }

        JObject items = root["items"] as JObject;
        if (items == null || !items.HasValues)
            return 0;

        string itemsDir = Path.Combine(targetRoot, ItemSkins.FolderName);
        Directory.CreateDirectory(itemsDir);
        int written = 0;
        foreach (JProperty prop in items.Properties()) {
            string name = prop.Name;
            if (!ItemSkins.IsName(name))
                continue;
            if (!SkinJson.TryReadGrid(prop.Value, out SkinGrid grid))
                continue;
            if (!SkinJsonFile.HasColorPixels(grid))
                continue;
            string file = Path.Combine(itemsDir, name + ".png");
            if (!SkinJsonFile.TryWritePng(file, grid))
                continue;
            written++;
        }
        return written;
    }

    // Wipe Body/Head/WoundView/Items and any non-skin files at the slot root.
    internal static void PurgeSlot(string slotRoot, out int stripped) {
        stripped = 0;
        if (string.IsNullOrEmpty(slotRoot) || !Directory.Exists(slotRoot))
            return;

        foreach (string dir in Directory.GetDirectories(slotRoot)) {
            string name = Path.GetFileName(dir);
            if (AllowedDirs.Contains(name)) {
                try {
                    Directory.Delete(dir, true);
                    stripped++;
                } catch (Exception ex) {
                    Plugin.log.LogWarning("Could not clear " + name + ": " + ex.Message);
                }
                continue;
            }

            // Unknown folder — deny (could hide a dll).
            try {
                if (DirectoryHasDenied(dir) || !DirectoryOnlyAllowedImages(dir)) {
                    Directory.Delete(dir, true);
                    stripped++;
                } else {
                    Directory.Delete(dir, true);
                    stripped++;
                }
            } catch (Exception ex) {
                Plugin.log.LogWarning("Could not remove foreign folder " + name + ": " + ex.Message);
            }
        }

        foreach (string file in Directory.GetFiles(slotRoot)) {
            string name = Path.GetFileName(file);
            string ext = Path.GetExtension(file);
            bool keepJson = AllowedRootJson.Contains(name)
                || name.EndsWith(".save.json", StringComparison.OrdinalIgnoreCase);
            if (keepJson) {
                try {
                    File.Delete(file);
                    stripped++;
                } catch (Exception ex) {
                    Plugin.log.LogWarning("Could not clear " + name + ": " + ex.Message);
                }
                continue;
            }

            if (DeniedExt.Contains(ext) || !AllowedImageExt.Contains(ext)) {
                try {
                    File.Delete(file);
                    stripped++;
                } catch (Exception ex) {
                    Plugin.log.LogWarning("Denied file left behind " + name + ": " + ex.Message);
                }
            } else {
                // Loose images at slot root are not part of the install layout — strip them.
                try {
                    File.Delete(file);
                    stripped++;
                } catch {
                    // ignore
                }
            }
        }
    }

    static bool LooksLikeBinary(string text) {
        if (string.IsNullOrEmpty(text))
            return true;
        // PE / MZ
        if (text.Length >= 2 && text[0] == 'M' && text[1] == 'Z')
            return true;
        int sample = Math.Min(text.Length, 512);
        int weird = 0;
        for (int i = 0; i < sample; i++) {
            char c = text[i];
            if (c == '\0')
                return true;
            if (c < 32 && c != '\n' && c != '\r' && c != '\t')
                weird++;
        }
        return weird > 8;
    }

    static bool DirectoryHasDenied(string dir) {
        try {
            foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) {
                if (DeniedExt.Contains(Path.GetExtension(file)))
                    return true;
            }
        } catch {
            return true;
        }
        return false;
    }

    static bool DirectoryOnlyAllowedImages(string dir) {
        try {
            foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) {
                string ext = Path.GetExtension(file);
                if (!AllowedImageExt.Contains(ext) && !AllowedMetaExt.Contains(ext))
                    return false;
            }
            return true;
        } catch {
            return false;
        }
    }
}
