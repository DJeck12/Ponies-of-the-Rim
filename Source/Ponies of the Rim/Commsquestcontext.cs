using System;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace PoniesOfTheRim
{
    public static class CommsQuestContext
    {
        [ThreadStatic]
        public static Faction TargetFaction;
    }

    public static class QuestFactionPatches
    {
        public static void IsGoodFaction_Postfix(
            ref bool __result, Faction faction, QuestNode_GetFaction __instance, Slate slate)
        {
            Faction target = CommsQuestContext.TargetFaction;
            if (!__result || target == null || __instance == null || slate == null) return;

            if (!slate.TryGet("commsFaction", out Faction requestFaction, isAbsoluteName: true)
                || requestFaction != target || !slate.CurrentPrefix.NullOrEmpty()) return;

            string storeAs = __instance.storeAs.GetValue(slate);
            if (storeAs != "faction" && storeAs != "askerFaction") return;
            if (storeAs == "faction" && !__instance.allowNeutral.GetValue(slate)
                && !__instance.allowAlly.GetValue(slate)) return;
            __result = faction == target;
        }

        public static bool GetNearbySettlement_RunInt_Prefix(QuestNode_GetNearbySettlement __instance)
        {
            Slate slate = QuestGen.slate;
            if (!TryGetSettlementTarget(__instance, slate, out Faction target)) return true;

            slate.TryGet("map", out Map map);
            Settlement settlement = CommsQuestSettlementUtility.FindBest(target, map, __instance, slate);
            if (settlement == null)
            {
                throw new InvalidOperationException(
                    $"[PoniesOfTheRim] Comms: no eligible settlement of {target.Name} for this quest node");
            }
            StoreSettlement(__instance, slate, settlement, map);
            return false;
        }

        public static bool GetNearbySettlement_TestRunInt_Prefix(ref bool __result, QuestNode_GetNearbySettlement __instance, Slate slate)
        {
            if (!TryGetSettlementTarget(__instance, slate, out Faction target)) return true;

            slate.TryGet("map", out Map map);
            Settlement settlement = CommsQuestSettlementUtility.FindBest(target, map, __instance, slate);
            if (settlement == null)
            {
                __result = false;
                return false;
            }
            StoreSettlement(__instance, slate, settlement, map);
            __result = true;
            return false;
        }

        private static bool TryGetSettlementTarget(QuestNode_GetNearbySettlement node, Slate slate, out Faction target)
        {
            target = CommsQuestContext.TargetFaction;
            if (target == null || node == null || slate == null || !slate.CurrentPrefix.NullOrEmpty()
                || !slate.TryGet("commsFaction", out Faction requestFaction, isAbsoluteName: true)
                || requestFaction != target) return false;

            string factionKey = node.storeFactionAs.GetValue(slate);
            if (factionKey == "faction" || factionKey == "askerFaction") return true;
            return factionKey.NullOrEmpty() && node.storeAs.GetValue(slate) == "settlement";
        }

        private static void StoreSettlement(QuestNode_GetNearbySettlement node, Slate slate, Settlement settlement, Map map)
        {
            slate.Set(node.storeAs.GetValue(slate) ?? "settlement", settlement);

            string storeFactionAs = node.storeFactionAs.GetValue(slate);
            if (!storeFactionAs.NullOrEmpty())
            {
                slate.Set(storeFactionAs, settlement.Faction);
            }

            string storeFactionLeaderAs = node.storeFactionLeaderAs.GetValue(slate);
            if (!storeFactionLeaderAs.NullOrEmpty())
            {
                slate.Set(storeFactionLeaderAs, settlement.Faction.leader);
            }

            string storeCanCaravanAs = node.storeCanCaravanAs.GetValue(slate);
            if (!storeCanCaravanAs.NullOrEmpty())
            {
                bool canCaravan = map != null && settlement.Tile.Valid && map.Tile.Valid
                    && settlement.Tile.Layer == map.Tile.Layer && settlement.Tile.LayerDef.SurfaceTiles;
                slate.Set(storeCanCaravanAs, canCaravan);
            }
        }
    }
}
