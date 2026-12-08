using CasualtiesTogetherUtils;
using HarmonyLib;
using LiteEntitySystem;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Unity.VisualScripting;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace Together;




public static class BuildingEntityGetters {
    private static readonly FieldInfo _fieldHealth = Util.GetField<BuildingEntity>("_health", "health");
    private static readonly MethodInfo _methodCheckDamage = Util.GetMethod<BuildingEntity>("CheckDamage");

    static BuildingEntityGetters() {
        if (_fieldHealth == null)
            throw new Exception($"{typeof(BuildingEntity)} health wasn't found");
        if (_methodCheckDamage == null && Util.GameIsFull())
            log.error($"{typeof(BuildingEntity)} CheckDamage wasn't found");
    }

    public static float GetHealth(this BuildingEntity b) {
        return (float)_fieldHealth.GetValue(b);
    }

    public static void SetHealth(this BuildingEntity b, float value, bool checkDamage = true) {
        // host already crossed the death line. further subtracts only dig the overkill float
        // when CheckDamage failed after arming didDestroyRoutine; still re-enter CheckDamage
        // so the Finalizer can finish Destroy.
        if (checkDamage && Net.IsRunning && !Net.IsClient) {
            float cur = GetHealth(b);
            SimTrace.Hp(b, cur, value, checkDamage);
            if (cur < 0.5f && value < cur) {
                InvokeCheckDamage(b);
                return;
            }
        } else if (SimTrace.On && b != null && b.animal) {
            SimTrace.Hp(b, GetHealth(b), value, checkDamage);
        }
        _fieldHealth.SetValue(b, value);
        if (checkDamage) {
            InvokeCheckDamage(b);
        }
    }

    static void InvokeCheckDamage(BuildingEntity b) {
        if (_methodCheckDamage == null || b == null)
            return;
        try {
            _methodCheckDamage.Invoke(b, System.Array.Empty<object>());
        } catch (System.Reflection.TargetInvocationException) {
            // CheckDamage Finalizer already destroyed when it could. do not break the hit path.
        }
    }


}








