using Newtonsoft.Json.Linq;
using System;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace Together;

// end-of-layer Save opens this. a click writes that expedition slot and then quits to the menu.
public static class SlotSaveMenu {
    const string Layout = "SlotSave.cclui.json";

    static object _screen;
    static WorldGeneration _world;
    static bool _saving;
    static readonly Host _host = new Host();

    public static bool Open(WorldGeneration world) {
        if (world == null || _saving || ScreenIsOpen())
            return false;
        if (CoreLib.Ui == null) {
            Plugin.log.LogError("Slot save needs the CUCoreLib UI runtime. " + CoreLib.LoadedNote);
            return false;
        }
        string json = LoadLayout();
        if (json == null)
            return false;
        _world = world;
        _screen = CoreLib.OpenScreen(json, _host);
        if (_screen == null) {
            _world = null;
            Plugin.log.LogError("CUCoreUI could not open the slot list.");
            return false;
        }
        _screen.GetType().GetEvent("Closed")?.AddEventHandler(_screen, (Action)OnClosed);
        Fill();
        return true;
    }

    static void Fill() {
        MethodInfo spawn = _screen?.GetType().GetMethod("Spawn");
        if (spawn == null)
            return;
        for (int slot = SavesystemPatch.MinSlot; slot <= SavesystemPatch.MaxSlot; slot++) {
            object item = spawn.Invoke(_screen, new object[] { "slotRow" });
            if (item == null)
                continue;
            item.GetType().GetMethod("SetText")?.Invoke(item, new object[] { "slotRow", RowLabel(slot) });
            int picked = slot;
            Action click = () => Commit(picked);
            item.GetType().GetMethod("OnClick")?.Invoke(item, new object[] { "slotRow", click });
        }
    }

    static void Commit(int slot) {
        if (_saving || !SavesystemPatch.TrySelectSlot(slot))
            return;
        _saving = true;
        WorldGeneration world = _world;
        Close();
        try {
            if (world != null)
                WorldGenerationSaveAndExitPatch.RunOriginal(world);
        } finally {
            _saving = false;
        }
    }

    static void OnClosed() {
        _screen = null;
        if (!_saving)
            _world = null;
    }

    static void Close() {
        if (_screen == null)
            return;
        object screen = _screen;
        _screen = null;
        screen.GetType().GetMethod("Close")?.Invoke(screen, null);
    }

    static bool ScreenIsOpen() {
        if (_screen == null)
            return false;
        PropertyInfo open = _screen.GetType().GetProperty("IsOpen");
        if (open != null && open.GetValue(_screen) is bool value && value)
            return true;
        _screen = null;
        return false;
    }

    static string RowLabel(int slot) {
        if (!TryFaceFile(slot, out string path))
            return "Slot " + slot + "    Empty";
        if (path == null)
            return "Slot " + slot + "    Save";
        try {
            JObject obj = JObject.Parse(SaveSystem.Unzip(File.ReadAllBytes(path)));
            string name = CharacterName(SavesystemPatch.SaveInt(obj["character"]));
            int id = SavesystemPatch.SaveInt(obj["cId"]);
            int layer = SavesystemPatch.SaveInt(obj["biome"]);
            string idBit = id > 0 ? "  #" + id : "";
            string layerBit = layer > 0 ? "  Layer " + layer : "";
            return "Slot " + slot + "    " + name + idBit + layerBit + "  " + Clock(SavesystemPatch.SaveFloat(obj["runTime"]));
        } catch (Exception e) {
            Plugin.log.LogWarning("Slot " + slot + " could not be read: " + e.Message);
            return "Slot " + slot + "    Save";
        }
    }

    static bool TryFaceFile(int slot, out string path) {
        path = null;
        string root = SavesystemPatch.mpsavefolder;
        string face = Path.Combine(root, "slot" + slot + ".sv");
        if (File.Exists(face)) {
            path = face;
            return true;
        }
        string folder = Path.Combine(root, "slot" + slot);
        if (!Directory.Exists(folder))
            return false;
        string[] bodies = Directory.GetFiles(folder, "*.sv");
        if (bodies.Length > 0) {
            path = bodies[0];
            return true;
        }
        return File.Exists(Path.Combine(folder, "mp.json"));
    }

    static string CharacterName(int character) {
        string key = character == 1 ? "milky" : character == 2 ? "dune" : "experiment";
        try {
            string name = Locale.GetOther(key);
            return string.IsNullOrEmpty(name) ? key : name;
        } catch (Exception) {
            return key;
        }
    }

    static string Clock(float seconds) {
        int s = Mathf.Max(0, (int)seconds);
        if (s < 60)
            return s + "s";
        int m = s / 60;
        if (m < 60)
            return m + "m";
        return (m / 60) + "h " + (m % 60) + "m";
    }

    static string LoadLayout() {
        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Layout)) {
            if (stream == null) {
                Plugin.log.LogError("Embedded " + Layout + " was not found.");
                return null;
            }
            using (var reader = new StreamReader(stream))
                return reader.ReadToEnd();
        }
    }

    sealed class Host {
    }
}
