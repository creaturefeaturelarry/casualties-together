using System;
using System.Collections.Generic;
using UnityEngine;

namespace Together;

// the list of watched items and buildings. CullWorld is what deactivates them.
// this list is what the host sync scan and the modder report read.
public static class ChunkSleep {
    sealed class Entry {
        public int Id;
        public GameObject Go;
    }

    static readonly List<Entry> Entries = new List<Entry>();
    static readonly Dictionary<int, Entry> ById = new Dictionary<int, Entry>();
    static readonly HashSet<Type> IgnoredTypes = new HashSet<Type>();
    static readonly HashSet<int> IgnoredIds = new HashSet<int>();

    // every watched object with this component stays on, even outside the camera.
    public static void Ignore(Type componentType) {
        if (componentType != null)
            IgnoredTypes.Add(componentType);
    }

    // this one object stays on.
    public static void Ignore(GameObject go) {
        if (go != null)
            IgnoredIds.Add(go.GetInstanceID());
    }

    // one watched item or building. Asleep means the object is inactive.
    public readonly struct ChunkObject {
        public readonly GameObject Object;
        public readonly bool Asleep;
        public readonly bool Ignored;

        internal ChunkObject(GameObject go, bool asleep, bool ignored) {
            Object = go;
            Asleep = asleep;
            Ignored = ignored;
        }
    }

    // watched items and buildings in this chunk. the list is cleared first. tiles and fluids are not tracked.
    public static int Report(Vector2Int chunk, List<ChunkObject> into) {
        if (into == null)
            return 0;
        into.Clear();
        long key = ChunkStamp.Pack(chunk);
        for (int i = 0; i < Entries.Count; i++) {
            Entry entry = Entries[i];
            if (entry.Go == null)
                continue;
            if (ChunkStamp.Pack(ChunkStamp.ChunkOf(entry.Go.transform.position)) != key)
                continue;
            AddReport(into, entry);
        }
        return into.Count;
    }

    // the chunk under this world position.
    public static int Report(Vector2 worldPos, List<ChunkObject> into) {
        WorldGeneration world = WorldGeneration.world;
        if (world == null || !world.worldExists) {
            if (into != null)
                into.Clear();
            return 0;
        }
        return Report(world.BlockToChunkPos(world.WorldToBlockPos(worldPos)), into);
    }

    static void AddReport(List<ChunkObject> into, Entry entry) {
        into.Add(new ChunkObject(entry.Go, !entry.Go.activeSelf, OptOut(entry.Go)));
    }

    // CullWorld leaves this object on.
    internal static bool OptOut(GameObject go) {
        if (go == null)
            return false;
        if (IgnoredIds.Contains(go.GetInstanceID()))
            return true;
        if (IgnoredTypes.Count == 0)
            return false;
        foreach (Type type in IgnoredTypes) {
            if (go.GetComponentInChildren(type, true) != null)
                return true;
        }
        return false;
    }

    internal static void Watch(Component body) {
        if (body == null)
            return;
        GameObject go = body.gameObject;
        if (go == null)
            return;
        int id = go.GetInstanceID();
        if (ById.ContainsKey(id))
            return;
        if (go.GetComponent<ChunkSleepAnchor>() == null)
            go.AddComponent<ChunkSleepAnchor>();
        Entry entry = new Entry { Id = id, Go = go };
        Entries.Add(entry);
        ById[id] = entry;
    }

    internal static void Drop(GameObject go) {
        if (go == null)
            return;
        int id = go.GetInstanceID();
        if (!ById.TryGetValue(id, out Entry entry))
            return;
        ById.Remove(id);
        IgnoredIds.Remove(id);
        int index = Entries.IndexOf(entry);
        if (index < 0)
            return;
        int last = Entries.Count - 1;
        Entries[index] = Entries[last];
        Entries.RemoveAt(last);
    }

    // items and buildings the host already tracks. the safety net registers from this instead of an overlap.
    internal static void CollectForSync(Vector2 pos, float radius, List<GameObject> into) {
        if (into == null || radius <= 0f)
            return;
        float keepSqr = radius * radius;
        for (int i = 0; i < Entries.Count; i++) {
            GameObject go = Entries[i].Go;
            if (go == null)
                continue;
            if (((Vector2)go.transform.position - pos).sqrMagnitude > keepSqr)
                continue;
            into.Add(go);
        }
    }
}

// destroyed with the object. disable does not remove it, or a slept mesh would be forgotten.
sealed class ChunkSleepAnchor : MonoBehaviour {
    void OnDestroy() {
        ChunkSleep.Drop(gameObject);
    }
}
