using System;
using System.Collections.Generic;
using System.Reflection;
using System.Xml;
using HarmonyLib;
using Verse;

namespace PoniesOfTheRim.PatchOperation
{
    internal static class PatchToggleBootstrap
    {
        private const string HarmonyId = "PoniesOfTheRim.PatchToggles";
        private static readonly object Sync = new object();
        private static bool initialized;
        private static FieldInfo cachedPatchesField;

        internal static void Initialize()
        {
            lock (Sync)
            {
                if (initialized)
                    return;

                Harmony harmony = null;
                MethodInfo applyTarget = null;
                MethodInfo loadTarget = null;
                try
                {
                    applyTarget = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.ApplyPatches),
                        new[] { typeof(XmlDocument), typeof(Dictionary<XmlNode, LoadableXmlAsset>) });
                    loadTarget = AccessTools.Method(typeof(ModContentPack), "LoadPatches", Type.EmptyTypes);
                    cachedPatchesField = AccessTools.Field(typeof(ModContentPack), "patches");
                    if (applyTarget == null || loadTarget == null || cachedPatchesField == null
                        || cachedPatchesField.FieldType != typeof(List<Verse.PatchOperation>))
                    {
                        PonyLog.WarnOnce("PatchToggles.ApplyTarget",
                            "Patch toggles: XML patch application method not found; the toggle list is unavailable");
                        return;
                    }

                    harmony = new Harmony(HarmonyId);
                    harmony.Patch(loadTarget,
                        postfix: new HarmonyMethod(typeof(PatchToggleBootstrap), nameof(LoadPatches_Postfix)));
                    harmony.Patch(applyTarget,
                        prefix: new HarmonyMethod(typeof(PatchToggleBootstrap), nameof(ApplyPatches_Prefix)));
                    initialized = true;
                    PonyLog.Trace("Patch toggles: early registry capture registered");
                }
                catch (Exception ex)
                {
                    try
                    {
                        if (harmony != null)
                        {
                            if (loadTarget != null) harmony.Unpatch(loadTarget, HarmonyPatchType.Postfix, HarmonyId);
                            if (applyTarget != null) harmony.Unpatch(applyTarget, HarmonyPatchType.Prefix, HarmonyId);
                        }
                    }
                    catch (Exception rollbackEx)
                    {
                        PonyLog.WarnCaught("Patch toggles: could not remove an incomplete registration", rollbackEx);
                    }
                    PonyLog.WarnCaught("Patch toggles: could not register early registry capture", ex);
                }
            }
        }

        private static void ApplyPatches_Prefix()
        {
            try
            {
                List<KeyValuePair<ModContentPack, IEnumerable<Verse.PatchOperation>>> cached =
                    new List<KeyValuePair<ModContentPack, IEnumerable<Verse.PatchOperation>>>();
                foreach (ModContentPack mod in LoadedModManager.RunningModsListForReading)
                {
                    if (cachedPatchesField.GetValue(mod) is List<Verse.PatchOperation> patches)
                        cached.Add(new KeyValuePair<ModContentPack, IEnumerable<Verse.PatchOperation>>(mod, patches));
                }
                PatchToggleRegistry.BeginApplication(cached, PoniesOfTheRimSettings.settings);
            }
            catch (Exception ex)
            {
                PatchToggleRegistry.Clear();
                PonyLog.WarnCaught("Patch toggles: could not collect the active toggle list", ex);
            }
        }

        private static void LoadPatches_Postfix(ModContentPack __instance, List<Verse.PatchOperation> ___patches)
        {
            try
            {
                PatchToggleRegistry.CaptureMod(__instance, ___patches);
            }
            catch (Exception ex)
            {
                PonyLog.WarnCaught("Patch toggles: could not inspect the loaded patch list", ex);
            }
        }
    }
}