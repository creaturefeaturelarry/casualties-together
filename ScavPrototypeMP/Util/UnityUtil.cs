using CasualtiesTogetherUtils;
using HarmonyLib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using TMPro;
using Together;
using Unity.VisualScripting;
using UnityEngine;
using Random = UnityEngine.Random;
using Object = UnityEngine.Object;
using UnityEngine.UI;

namespace CasualtiesTogetherUtils;

public static class PlayerPrefsExtended {
    public static bool GetBool(string key, bool defaultValue = false) {
        return PlayerPrefs.GetInt(key, defaultValue.ToInt32()) != 0;
    }
    public static void SetBool(string key, bool value) {
        PlayerPrefs.SetInt(key, value.ToInt32());
    }
}

public static class Util_UnityExtensions {


    public static TMP_Text SetAlpha(this TMP_Text img, float alpha) {
        if (img != null)
            img.color = img.color.WithAlpha(alpha);
        return img;
    }
    public static Image SetAlpha(this Image img, float alpha) {
        if (img != null) {
            img.color = img.color.WithAlpha(alpha);
        }
        return img;
    }

    public static Rect GetScreenRect(this RectTransform rt, Camera camera = null) {
        var corners = new Vector3[4];
        rt.GetWorldCorners(corners);

        var min = RectTransformUtility.WorldToScreenPoint(camera, corners[0]);
        var max = RectTransformUtility.WorldToScreenPoint(camera, corners[2]);

        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetParent(this Transform t, Component p, bool worldPositionStays = true) => t.SetParent(p.transform, worldPositionStays);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void SetParent(this Transform t, GameObject p, bool worldPositionStays = true) => t.SetParent(p.transform, worldPositionStays);
    public static void DestroyGameObject(this UnityEngine.Object uo) {
        if (uo != null)
            GameObject.Destroy(uo.GameObject());
    }
    public static void DestroyGameObjectImmediate(this UnityEngine.Object uo) {
        if (uo != null) {
            try {
                GameObject.DestroyImmediate(uo.GameObject());
            } catch (Exception e) {
                log.error(e);
            }
        }
    }

    public static Component GetOrAddComponent(this UnityEngine.Object uo, Type componentType) {
        var go = uo.GameObject();
        if (go == null)
            throw new NotSupportedException(uo.GetType().ToString());
        return go.GetComponent(componentType) ?? go.AddComponent(componentType);
    }

    public static Transform Transform(this UnityEngine.Object uo) {
        if (uo != null) {
            if (uo is GameObject)
                return ((GameObject)uo).transform;
            if (uo is Component)
                return ((Component)uo).transform;
        }
        return null;
    }
}










