using System;
using RimWorld;
using Verse;

namespace PoniesOfTheRim
{
    internal static class HiveFactionNamePatch
    {
        private const string NameKey = "Pony_HiveFactionName";
        public static void TryGenerateNewLeader_Postfix(Faction __instance, bool __result)
        {
            if (__result)
                UpdateName(__instance);
        }

        public static void ExposeData_Postfix(Faction __instance)
        {
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
                UpdateName(__instance);
        }

        private static void UpdateName(Faction faction)
        {
            FactionDef def = faction?.def;
            if (def == null || (def != Pony_DefOf.Pony_ChangelingHive && def != Pony_DefOf.Pony_ChangedlingHive))
                return;

            if (faction.IsPlayer || faction.temporary || faction.Hidden || !def.fixedName.NullOrEmpty())
                return;

            try
            {
                string leaderName = faction.leader?.Name?.ToStringShort?.Trim();
                if (string.IsNullOrEmpty(leaderName))
                    return;

                string name = NameKey.Translate(leaderName.Named("LEADER")).RawText;
                if (!string.IsNullOrWhiteSpace(name) && name != NameKey && name != faction.Name)
                    faction.Name = name;
            }
            catch (Exception ex)
            {
                PonyLog.WarnCaught($"Could not update the hive name for {def.defName}", ex);
            }
        }
    }
}
