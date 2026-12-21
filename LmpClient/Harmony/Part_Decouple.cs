using HarmonyLib;
using LmpClient.Events;
using LmpClient.Extensions;
using LmpClient.Systems.VesselDecoupleSys;
using LmpClient.Systems.VesselUndockSys;
using LmpCommon.Enums;
using System;
using System.Collections.Generic;
using System.Reflection;

// ReSharper disable All

namespace LmpClient.Harmony
{
    /// <summary>
    /// This harmony patch is intended to trigger an event when decoupling a part and avoid triggering it when vessel is immortal
    /// </summary>
    [HarmonyPatch(typeof(Part))]
    [HarmonyPatch("decouple")]
    public class Part_Decouple
    {
        [HarmonyPrefix]
        private static bool PrefixDecouple(Part __instance, float breakForce, ref Vessel __state)
        {
            if (MainSystem.NetworkState < ClientState.Connected || !__instance.vessel) return true;

            if (VesselDecoupleSystem.Singleton.ManuallyDecouplingVesselId == __instance.vessel.id ||
                VesselUndockSystem.Singleton.ManuallyUndockingVesselId == __instance.vessel.id ||
                !__instance.vessel.IsImmortal())
            {
                __state = __instance.vessel;
                PartEvent.onPartDecoupling.Fire(__instance, breakForce);

                return true;
            }

            return false;
        }

        [HarmonyPostfix]
        private static void PostfixDecouple(Part __instance, float breakForce, ref Vessel __state)
        {
            PartEvent.onPartDecoupled.Fire(__instance, breakForce, __state);
        }
    }

    [HarmonyPatch]
    internal static class AttachmentDecoupleScope
    {
        [ThreadStatic]
        private static int _depth;

        internal static bool IsActive => _depth > 0;

        [HarmonyTargetMethods]
        private static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(ModuleDockingNode), nameof(ModuleDockingNode.Decouple));
            yield return AccessTools.Method(typeof(ModuleGrappleNode), nameof(ModuleGrappleNode.Decouple));
            yield return AccessTools.Method(typeof(Part), nameof(Part.Undock));
            yield return AccessTools.Method(typeof(ModuleDockingNode), nameof(ModuleDockingNode.Undock));
            yield return AccessTools.Method(typeof(ModuleGrappleNode), nameof(ModuleGrappleNode.Release));
        }

        [HarmonyPrefix]
        private static void Prefix(ref bool __state)
        {
            _depth++;
            __state = true;
        }

        [HarmonyFinalizer]
        private static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state) _depth--;
            return __exception;
        }
    }
}
