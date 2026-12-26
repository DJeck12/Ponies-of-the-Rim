using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace PoniesOfTheRim.Compatibility
{
    [StaticConstructorOnStartup]
    public static class CombatExtendedBootstrap
    {
        public static readonly Harmony Harmony = new Harmony("rimworld.poniesoftherim.combatextended");

        private static int _patched;
        private static int _failed;

        static CombatExtendedBootstrap()
        {
            if (!CombatExtendedCompatability.Active)
            {
                return;
            }

            CombatExtendedCompatability.BuildFlightExtensionCache();
            RegisterCollisionPatches();
            PonyLog.Trace($"CE: {_patched} patched, {_failed} failed");

            LongEventHandler.ExecuteWhenFinished(() =>
            {
                CombatExtendedCompatability.EnsureRaceComps();
                CombatExtendedCompatability.AuditRaces();
            });
        }

        private static void RegisterCollisionPatches()
        {
            TryPatch(() => AccessTools.Method("CombatExtended.CE_Utility:GetCollisionBodyFactors"),
                postfix: () => new HarmonyMethod(typeof(Patch_CE_GetCollisionBodyFactors), "Postfix"));

            Func<MethodBase> heightRange = () => Patch_CE_CollisionVerticalLift.TargetMethod();
            TryPatch(heightRange,
                prefix: () => new HarmonyMethod(typeof(Patch_CE_CollisionVerticalLift), "Prefix"),
                postfix: () => new HarmonyMethod(typeof(Patch_CE_CollisionVerticalLift), "Postfix"),
                finalizer: () => new HarmonyMethod(typeof(Patch_CE_CollisionVerticalLift), "Finalizer"));
            TryPatch(heightRange,
                postfix: () => new HarmonyMethod(typeof(Patch_CE_PonyCoverPeek), "Postfix"));

            TryPatch(() => Patch_CE_SuppressionOffMap.TargetMethod(),
                prefix: () => new HarmonyMethod(typeof(Patch_CE_SuppressionOffMap), "Prefix"));
        }

        private static void TryPatch(
            Func<MethodBase> resolveOriginal,
            Func<HarmonyMethod> prefix = null,
            Func<HarmonyMethod> postfix = null,
            Func<HarmonyMethod> finalizer = null)
        {
            MethodBase original = null;
            HarmonyMethod prefixPatch = null;
            HarmonyMethod postfixPatch = null;
            HarmonyMethod finalizerPatch = null;
            try
            {
                original = resolveOriginal?.Invoke();
                prefixPatch = prefix?.Invoke();
                postfixPatch = postfix?.Invoke();
                finalizerPatch = finalizer?.Invoke();
                if (original == null)
                {
                    _failed++;
                    PonyLog.Error($"CE: target of {Describe(prefixPatch ?? postfixPatch ?? finalizerPatch)} not found, skipped");
                    return;
                }
                Harmony.Patch(original, prefixPatch, postfixPatch, null, finalizerPatch);
                _patched++;
            }
            catch (Exception ex)
            {
                _failed++;
                string target = original == null ? "unresolved target" : original.DeclaringType?.Name + "." + original.Name;
                PonyLog.Error($"CE: {Describe(prefixPatch ?? postfixPatch ?? finalizerPatch)} failed on {target}\n{ex}");
                return;
            }
        }

        private static string Describe(HarmonyMethod patch)
        {
            MethodInfo method = patch?.method;
            return method == null ? "?" : method.DeclaringType?.Name + "." + method.Name;
        }
    }
}