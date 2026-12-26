using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PoniesOfTheRim.Abilities
{
    public static class AbilityToggleEnforcer
    {
        private static Dictionary<string, List<string>> _grantToRacesCache;

        internal static void BuildGrantToRacesCache()
        {
            _grantToRacesCache = new Dictionary<string, List<string>>();
            foreach (AbilityDef def in DefDatabase<AbilityDef>.AllDefs)
            {
                AbilityToggleExtension ext = def.GetModExtension<AbilityToggleExtension>();
                if (ext == null || ext.grantToRaces.NullOrEmpty())
                    continue;

                _grantToRacesCache[def.defName] = ext.grantToRaces;
            }
        }

        internal static void SpawnSetup_Postfix(Pawn __instance, bool respawningAfterLoad)
        {
            if (respawningAfterLoad)
                return;

            if (__instance.abilities == null)
                return;

            EnforcePawn(__instance);
        }

        internal static void FinalizeInit_Postfix()
        {
            PoniesOfTheRimSettingsData settings = PoniesOfTheRimSettings.settings;
            if (settings == null)
                return;

            List<AbilityDef> disabled = new List<AbilityDef>();
            List<AbilityDef> enabled = new List<AbilityDef>();

            foreach (KeyValuePair<string, bool> kv in settings.abilityToggles)
            {
                AbilityDef def = DefDatabase<AbilityDef>.GetNamedSilentFail(kv.Key);
                if (def == null)
                    continue;

                if (settings.IsAbilityEnabled(kv.Key)) enabled.Add(def);
                else disabled.Add(def);
            }

            if (disabled.Count == 0 && enabled.Count == 0)
                return;

            int checkedPawns = 0;

            foreach (Pawn pawn in AllRelevantPawns())
            {
                if (pawn.abilities == null)
                    continue;

                foreach (AbilityDef def in disabled)
                {
                    if (!IsGrantedByActiveSource(pawn, def))
                        pawn.abilities.RemoveAbility(def);
                }

                foreach (AbilityDef def in enabled)
                {
                    if (ShouldGrantToPawn(def, pawn))
                        pawn.abilities.GainAbility(def);
                }

                checkedPawns++;
            }

            if (checkedPawns > 0)
                PonyLog.Trace($"Abilities: toggles checked on {checkedPawns} pawns after load");
        }

        public static void EnforcePawn(Pawn pawn)
        {
            if (pawn?.abilities == null)
                return;

            PoniesOfTheRimSettingsData settings = PoniesOfTheRimSettings.settings;
            if (settings == null)
                return;

            foreach (KeyValuePair<string, bool> kv in settings.abilityToggles)
            {
                AbilityDef def = DefDatabase<AbilityDef>.GetNamedSilentFail(kv.Key);
                if (def == null)
                    continue;

                if (!settings.IsAbilityEnabled(kv.Key))
                {
                    if (!IsGrantedByActiveSource(pawn, def))
                        pawn.abilities.RemoveAbility(def);
                }
                else if (ShouldGrantToPawn(def, pawn))
                {
                    pawn.abilities.GainAbility(def);
                }
            }
        }

        private static bool ShouldGrantToPawn(AbilityDef def, Pawn pawn)
        {
            if (_grantToRacesCache == null)
                return false;

            if (!_grantToRacesCache.TryGetValue(def.defName, out List<string> races))
                return false;

            return races.Contains(pawn.def.defName);
        }

        public static bool IsGrantedByActiveSource(Pawn pawn, AbilityDef def)
        {
            if (ModsConfig.BiotechActive && pawn.genes != null)
            {
                List<Gene> genes = pawn.genes.GenesListForReading;
                for (int i = 0; i < genes.Count; i++)
                {
                    Gene gene = genes[i];
                    if (gene.Active && gene.def.abilities != null && gene.def.abilities.Contains(def))
                    {
                        return true;
                    }
                }
            }
            List<Hediff> hediffs = pawn.health?.hediffSet?.hediffs;
            if (hediffs != null)
            {
                for (int i = 0; i < hediffs.Count; i++)
                {
                    HediffCompProperties_GiveAbility props = hediffs[i].def?.CompProps<HediffCompProperties_GiveAbility>();
                    if (props != null && props.abilityDef == def)
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static IEnumerable<Pawn> AllRelevantPawns()
        {
            foreach (Map map in Find.Maps)
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                    yield return pawn;

            foreach (Pawn pawn in Find.WorldPawns.AllPawnsAliveOrDead)
                yield return pawn;
        }
    }
}