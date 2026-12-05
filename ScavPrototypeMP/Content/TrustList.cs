using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Together;

public class TrustList : CasualtiesTogetherSingleton {
    public static TrustList Instance { get; private set; }

    public string filePath { get; private set; }

    [Serializable]
    public class TrustEntry {
        public string name;
        public ulong steamid;
        public string notes;
    }

    [Serializable]
    private class PrefData {
        public List<TrustEntry> data = new();
    }

    private PrefData prefs = new PrefData();

    public static IReadOnlyList<TrustEntry> Entries => Instance.prefs.data;

    private void Awake() {
        if (Instance != null && Instance != this) {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        filePath = Path.Combine(Application.persistentDataPath, "mp_trustlist.json");
        Load();
    }

    public static void AddOrUpdate(string name, ulong steamid, string notes) {
        if (Instance == null) return;
        string stored = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        TrustEntry entry = Find(steamid, name);
        if (entry != null) {
            if (!string.IsNullOrEmpty(name))
                entry.name = name;
            if (steamid != 0)
                entry.steamid = steamid;
            entry.notes = stored;
            Instance.Save();
            return;
        }

        Instance.prefs.data.Add(new TrustEntry {
            name = name,
            steamid = steamid,
            notes = stored
        });
        Instance.Save();
    }

    public static bool Remove(TrustEntry entry) {
        if (Instance == null || entry == null) return false;
        bool removed = Instance.prefs.data.Remove(entry);
        if (removed)
            Instance.Save();
        return removed;
    }

    public static void SetNotes(TrustEntry entry, string notes) {
        if (Instance == null || entry == null) return;
        if (!Instance.prefs.data.Contains(entry)) return;
        entry.notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        Instance.Save();
    }

    public static bool IsTrusted(ulong steamid, string name) {
        return Find(steamid, name) != null;
    }

    public static TrustEntry Get(ulong steamid, string name) {
        return Find(steamid, name);
    }

    static TrustEntry Find(ulong steamid, string name) {
        if (Instance == null) return null;
        if (steamid != 0) {
            TrustEntry byId = Instance.prefs.data.Find(e => e.steamid == steamid);
            if (byId != null)
                return byId;
        }
        if (string.IsNullOrEmpty(name))
            return null;
        return Instance.prefs.data.Find(e => e.steamid == 0 && e.name == name);
    }

    private void Save() {
        try {
            File.WriteAllText(filePath, JsonConvert.SerializeObject(prefs, Formatting.Indented));
        } catch (Exception e) {
            Debug.LogError("TrustList Save failed: " + e);
        }
        ProfileConsent.PublishLocal();
    }

    private void Load() {
        try {
            if (File.Exists(filePath)) {
                prefs = JsonConvert.DeserializeObject<PrefData>(File.ReadAllText(filePath)) ?? new PrefData();
                return;
            }
        } catch (Exception e) {
            Debug.LogError("TrustList Load failed: " + e);
        }
        prefs = new PrefData();
    }
}
