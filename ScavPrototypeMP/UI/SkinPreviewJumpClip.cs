#if FULLGAME
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Together;

// Website Run/Jump track (casutogether.com/skineditor jumpTrack) baked into Unity AnimationClips.
// Source JSON + .anim live under assets/anim; playback samples the runtime clip onto Body.limbs.
internal static class SkinPreviewJumpClip {
    const string ResourceName = "SkinPreviewJumpTracks.json";

    // Body.limbs indices — LimbNum chains of 3 for arms/legs.
    static readonly string[] BoneOrder = {
        "head", "upper", "lower",
        "thighF", "crusF", "footF",
        "thighB", "crusB", "footB",
        "upArmF", "downArmF", "handF",
        "upArmB", "downArmB", "handB",
    };

    static readonly int[] LimbIndex = {
        0, 1, 2,
        9, 10, 11,
        12, 13, 14,
        3, 4, 5,
        6, 7, 8,
    };

    static bool _loaded;
    static float _duration = 3.02f;
    static readonly Dictionary<string, AnimationClip> _clips = new Dictionary<string, AnimationClip>(3);
    static readonly Dictionary<string, Track> _tracks = new Dictionary<string, Track>(3);

    sealed class Track {
        public float[] Times;
        public float[] Values; // times.Length * bones * 3 (x,y,angle)
        public int BoneCount;
    }

    internal static float Duration {
        get {
            EnsureLoaded();
            return _duration;
        }
    }

    internal static AnimationClip GetClip(int species) {
        EnsureLoaded();
        string key = SpeciesKey(species);
        return _clips.TryGetValue(key, out AnimationClip clip) ? clip : null;
    }

    internal static bool Sample(int species, float time, Limb[] limbs, float facing) {
        EnsureLoaded();
        string key = SpeciesKey(species);
        if (!_tracks.TryGetValue(key, out Track track) || limbs == null)
            return false;

        float dur = _duration > 0.01f ? _duration : 1f;
        float t = time % dur;
        if (t < 0f)
            t += dur;

        int i0, i1;
        float blend;
        FindKeys(track.Times, t, out i0, out i1, out blend);
        int bones = track.BoneCount;
        for (int b = 0; b < bones && b < LimbIndex.Length; b++) {
            int limbIdx = LimbIndex[b];
            if (limbIdx < 0 || limbIdx >= limbs.Length)
                continue;
            Limb limb = limbs[limbIdx];
            if (limb == null)
                continue;

            int a0 = (i0 * bones + b) * 3;
            int a1 = (i1 * bones + b) * 3;
            float x = Mathf.Lerp(track.Values[a0], track.Values[a1], blend);
            float y = Mathf.Lerp(track.Values[a0 + 1], track.Values[a1 + 1], blend);
            float ang = LerpAngle(track.Values[a0 + 2], track.Values[a1 + 2], blend);

            limb.transform.localPosition = new Vector3(x, y, 0f);
            limb.transform.eulerAngles = new Vector3(0f, 0f, ang * facing);
            if (limb.rb != null) {
                limb.rb.simulated = false;
                limb.rb.position = limb.transform.position;
                limb.rb.rotation = limb.transform.eulerAngles.z;
                limb.rb.velocity = Vector2.zero;
                limb.rb.angularVelocity = 0f;
            }
        }
        return true;
    }

    // Runtime AnimationClip matching the baked .anim (legacy, paths = bone names).
    static AnimationClip BuildClip(string species, Track track) {
        AnimationClip clip = new AnimationClip {
            name = "SkinPreviewJump_" + species,
            legacy = true,
            wrapMode = WrapMode.Loop,
            frameRate = 50f
        };
        int bones = track.BoneCount;
        int n = track.Times.Length;
        for (int b = 0; b < bones; b++) {
            string path = BoneOrder[b];
            AnimationCurve cx = new AnimationCurve();
            AnimationCurve cy = new AnimationCurve();
            AnimationCurve cz = new AnimationCurve();
            AnimationCurve cAng = new AnimationCurve();
            for (int i = 0; i < n; i++) {
                float t = track.Times[i];
                int baseIdx = (i * bones + b) * 3;
                float x = track.Values[baseIdx];
                float y = track.Values[baseIdx + 1];
                float ang = track.Values[baseIdx + 2];
                cx.AddKey(new Keyframe(t, x, 0f, 0f));
                cy.AddKey(new Keyframe(t, y, 0f, 0f));
                cz.AddKey(new Keyframe(t, 0f, 0f, 0f));
                cAng.AddKey(new Keyframe(t, ang, 0f, 0f));
            }
            clip.SetCurve(path, typeof(Transform), "localPosition.x", cx);
            clip.SetCurve(path, typeof(Transform), "localPosition.y", cy);
            clip.SetCurve(path, typeof(Transform), "localPosition.z", cz);
            clip.SetCurve(path, typeof(Transform), "localEulerAngles.z", cAng);
        }
        return clip;
    }

    static void EnsureLoaded() {
        if (_loaded)
            return;
        _loaded = true;
        try {
            Assembly asm = Assembly.GetExecutingAssembly();
            using Stream stream = asm.GetManifestResourceStream(ResourceName);
            if (stream == null) {
                Plugin.log.LogWarning("Skin preview jump tracks missing embedded resource " + ResourceName);
                return;
            }
            string json;
            using (var reader = new StreamReader(stream))
                json = reader.ReadToEnd();
            JObject root = JObject.Parse(json);
            _duration = root.Value<float?>("duration") ?? 3.02f;
            JArray boneArr = root["bones"] as JArray;
            if (boneArr != null && boneArr.Count == BoneOrder.Length) {
                for (int i = 0; i < BoneOrder.Length; i++) {
                    string name = boneArr[i]?.ToString();
                    if (!string.IsNullOrEmpty(name) && name != BoneOrder[i])
                        Plugin.log.LogWarning("Skin preview bone order mismatch at " + i + ": " + name);
                }
            }
            JObject species = root["species"] as JObject;
            if (species == null)
                return;
            foreach (JProperty prop in species.Properties()) {
                Track track = ParseTrack(prop.Value as JObject, BoneOrder.Length);
                if (track == null)
                    continue;
                _tracks[prop.Name] = track;
                _clips[prop.Name] = BuildClip(prop.Name, track);
            }
            Plugin.log.LogInfo("Skin preview jump clips loaded: " + _clips.Count + " duration=" + _duration);
        } catch (Exception ex) {
            Plugin.log.LogWarning("Skin preview jump clip load failed: " + ex.Message);
        }
    }

    static Track ParseTrack(JObject obj, int boneCount) {
        if (obj == null)
            return null;
        JArray timesArr = obj["times"] as JArray;
        JArray valuesArr = obj["values"] as JArray;
        if (timesArr == null || valuesArr == null || timesArr.Count == 0)
            return null;
        float[] times = new float[timesArr.Count];
        for (int i = 0; i < timesArr.Count; i++)
            times[i] = timesArr[i].Value<float>();
        float[] values = new float[valuesArr.Count];
        for (int i = 0; i < valuesArr.Count; i++)
            values[i] = valuesArr[i].Value<float>();
        if (values.Length != times.Length * boneCount * 3) {
            Plugin.log.LogWarning("Skin preview track value count mismatch");
            return null;
        }
        return new Track { Times = times, Values = values, BoneCount = boneCount };
    }

    static string SpeciesKey(int species) {
        switch (Mathf.Clamp(species, 0, 2)) {
            case 1: return "milky";
            case 2: return "dune";
            default: return "expie";
        }
    }

    static void FindKeys(float[] times, float t, out int i0, out int i1, out float blend) {
        int n = times.Length;
        if (n == 1) {
            i0 = i1 = 0;
            blend = 0f;
            return;
        }
        if (t <= times[0]) {
            i0 = i1 = 0;
            blend = 0f;
            return;
        }
        if (t >= times[n - 1]) {
            i0 = i1 = n - 1;
            blend = 0f;
            return;
        }
        int lo = 0, hi = n - 1;
        while (hi - lo > 1) {
            int mid = (lo + hi) >> 1;
            if (times[mid] <= t)
                lo = mid;
            else
                hi = mid;
        }
        i0 = lo;
        i1 = hi;
        float span = times[hi] - times[lo];
        blend = span > 1e-6f ? (t - times[lo]) / span : 0f;
    }

    static float LerpAngle(float a, float b, float t) {
        float delta = Mathf.DeltaAngle(a, b);
        return a + delta * t;
    }
}
#endif
