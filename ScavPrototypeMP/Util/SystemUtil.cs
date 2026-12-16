using CasualtiesTogetherUtils;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using UnityEngine;

namespace CasualtiesTogetherUtils;

public static class Util_MiscSystemExtensions {
    public static object SafeDynamicInvoke(this Delegate d, params object[] args) {
        if (d != null) {
            try {
                d.DynamicInvoke(args);
            } catch (Exception e) {

            }
        }
        return null;
    }

    public static void AddIfNotPresent<T>(this List<T> list, T value) {
        if (!list.Contains(value))
            list.Add(value);
    }


    public static float NextFloat(this System.Random r, float min, float max) {
        return (float)(r.NextDouble() * (max - min) + min);
    }
    public static bool IsSimpleType(this Type type) {
        return type.IsPrimitive
        || type == typeof(string);
    }

    public static bool ContainsOrdinal(this string s, string needle) {
        return s.Contains(needle, StringComparison.Ordinal);
    }


    public static int CountOccurences(this string text, string substring) {
        int c = 0;
        int i = 0;
        while ((i = text.IndexOf(substring, i)) != -1) {
            c++;
            i += substring.Length;
        }
        return c;
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float ToFloat(this bool b) {
        return b ? 1f : 0f;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ToInt32(this bool b) {
        return b ? 1 : 0;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte ToByte(this bool b) {
        return b ? (byte)1 : (byte)0;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ToBool(this byte b) {
        return b != (byte)0;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ToBool(this int i) {
        return i != 0;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ToBool(this float i) {
        return i != 0f;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ToBoolApprox(this float i) {
        return !Mathf.Approximately(i, 0f);
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 Clamp(this Vector2 v2, in Vector2 a, in Vector2 b) {
        return new Vector2(Math.Clamp(v2.x, a.x, b.x), Math.Clamp(v2.y, a.y, b.y));
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 Clamp(this Vector2 v2, in float a, in float b) {
        return new Vector2(Math.Clamp(v2.x, a, b), Math.Clamp(v2.y, a, b));
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 Abs(this Vector2 v2) {
        return new Vector2(Math.Abs(v2.x), Math.Abs(v2.y));
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 Max(this Vector2 v2, in Vector2 other) {
        return new Vector2(Math.Max(v2.x, other.x), Math.Max(v2.y, other.y));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector2 Min(this Vector2 v2, in Vector2 other) {
        return new Vector2(Math.Min(v2.x, other.x), Math.Min(v2.y, other.y));
    }


    public static (IEnumerable<T> True, IEnumerable<T> False) Partition<T>(this IEnumerable<T> source, Func<T, bool> predicate) {
        var trueList = new List<T>();
        var falseList = new List<T>();

        foreach (var item in source) {
            if (predicate(item))
                trueList.Add(item);
            else
                falseList.Add(item);
        }

        return (trueList, falseList);
    }

    public static byte[] ToBytes(this BitArray bits) {
        int numBytes = (bits.Length + 7) / 8;
        byte[] bytes = new byte[numBytes];
        bits.CopyTo(bytes, 0);
        return bytes;
    }

    public static string ToStringInvariant(this object obj) {
        string aaa = null;
        var prev = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

            aaa = obj.ToString();
        } finally {
            CultureInfo.CurrentCulture = prev;
        }
        return aaa;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool IsInRange(this RangeF r, in float number) {
        return number >= r.min && number <= r.max;
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float Center(this RangeF r) {
        return Mathf.LerpUnclamped(r.min, r.max, 0.5f);
    }
    public static RangeF Widen(this RangeF r, in float number) {
        var r1 = new RangeF(r.min, r.max);
        r1.min -= number;
        r1.max += number;
        return r1;
    }
    public static Rect ShrinkBorder(this Rect r, in float number) {
        var reeeee = new Rect(r);
        var n = Vector2.one * number;
        reeeee.min += n;
        reeeee.max -= n;
        return reeeee;
    }

    public static int StableHash(this string s) {
        if (s == null)
            return 0;

        unchecked {
            const int fnvPrime = 16777619;
            int hash = (int)2166136261;

            byte[] bytes = Encoding.UTF8.GetBytes(s);

            foreach (byte b in bytes) {
                hash ^= b;
                hash *= fnvPrime;
            }
            return hash;
        }
    }
    public static byte[] GetUTF8Bytes(this string s) {
        return Encoding.UTF8.GetBytes(s);
    }
    public static string ToStringFromUTF8Bytes(this byte[] b) {
        return Encoding.UTF8.GetString(b);
    }
    public static byte[] ToByteArray(this string s) {
        var arr = new byte[s.Length];
        for (int i = 0; i < s.Length; i++) {
            arr[i] = (byte)s[i];
        }
        return arr;
    }
    public static string ToStringFromCharBytes(this byte[] b) {
        var arr = new StringBuilder(b.Length);
        foreach (var c in b) {
            arr.Append((char)c);
        }
        return arr.ToString();
    }

    public static T PickRandom<T>(this IEnumerable<T> source) {
        return source.ElementAt(UnityEngine.Random.Range(0, source.Count()));
    }
    public static void ShuffleRandom<T>(this IList<T> array) {
        for (int i = array.Count - 1; i > 0; i--) {
            int randomIndex = UnityEngine.Random.Range(0, i + 1);

            // swap
            T temp = array[i];
            array[i] = array[randomIndex];
            array[randomIndex] = temp;
        }
    }

    public static bool TryTrimStart(this string source, string value, out string trimmed) {
        if (source.StartsWith(value)) {
            trimmed = source.Substring(value.Length);
            return true;
        }
        trimmed = source;
        return false;
    }
    public static bool TryTrimStart(this string source, string value, out string trimmed, bool ignoreCase) {
        if (source.StartsWith(value, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)) {
            trimmed = source.Substring(value.Length);
            return true;
        }
        trimmed = source;
        return false;
    }
    public static bool TryTrimEnd(this string source, string value, out string trimmed, bool ignoreCase) {
        if (source.EndsWith(value, ignoreCase, CultureInfo.InvariantCulture)) {
            trimmed = source.Substring(0, source.Length - value.Length);
            return true;
        }
        trimmed = source;
        return false;
    }
    public static Vector2 GetSize(this Texture2D t) {
        return new Vector2(t.width, t.height);
    }

    public static Texture2D Clone(this Texture2D s) {
        var t = new Texture2D(s.width, s.height, s.format, s.mipmapCount > 1);
        t.SetPixels(s.GetPixels());
        t.Apply();
        return t;
    }
    public static Sprite Clone(this Sprite spr) {
        var t = spr.texture.Clone();
        return Sprite.Create(t, spr.rect, spr.pivot, spr.pixelsPerUnit);
    }
    public static void TextureBW(this Texture2D t) {
        var p = t.GetPixels();
        for (int i = 0; i < p.Length; i++) {
            //var c = p[i];
            //var avg = Mathf.Max(c.r, c.g ,c.b);
            //p[i] = new Color(avg, avg, avg, c.a);

            p[i] = p[i].ColorBW();
        }
        t.SetPixels(p);
    }
    public static Color ColorBW(this Color t) {
        var avg = Mathf.Max(t.r, t.g, t.b);
        return new Color(avg, avg, avg, t.a);
    }

}







