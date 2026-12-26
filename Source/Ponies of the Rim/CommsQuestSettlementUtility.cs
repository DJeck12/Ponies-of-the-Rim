using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace PoniesOfTheRim
{
    internal static class CommsQuestSettlementUtility
    {
        internal static Settlement FindBest(
            Faction faction, Map map, QuestNode_GetNearbySettlement node = null, Slate slate = null)
        {
            if (faction == null || faction.IsPlayer || map == null || !map.Tile.Valid
                || (node != null && slate == null)) return null;

            PlanetTile origin = map.Tile;
            bool hasGravEngine = GravshipUtility.PlayerHasGravEngine();
            bool canBeSpace = node != null && node.canBeSpace.GetValue(slate);
            bool requireAdjacent = node != null && node.requireSameOrAdjacentLayer.GetValue(slate);
            bool allowActiveTrade = node == null || node.allowActiveTradeRequest.GetValue(slate);
            float maxDistance = node == null ? float.PositiveInfinity : node.maxTileDistance.GetValue(slate);
            List<PlanetLayerDef> whitelist = node?.layerWhitelist.GetValue(slate);
            List<PlanetLayerDef> blacklist = node?.layerBlacklist.GetValue(slate);

            Settlement best = null;
            float bestDistance = float.PositiveInfinity;
            foreach (Settlement settlement in Find.WorldObjects.SettlementBases)
            {
                if (settlement == null || settlement.Faction != faction || !settlement.Tile.Valid
                    || !settlement.Visitable) continue;

                PlanetTile tile = settlement.Tile;
                if (!canBeSpace && tile.LayerDef.isSpace) continue;
                if (whitelist != null && whitelist.Count > 0 && !whitelist.Contains(tile.LayerDef)) continue;
                if (blacklist != null && blacklist.Count > 0 && blacklist.Contains(tile.LayerDef)) continue;
                if (requireAdjacent && tile.Layer != origin.Layer && !tile.Layer.DirectConnectionTo(origin.Layer)) continue;
                if (!allowActiveTrade && HasActiveTradeRequest(settlement)) continue;

                float distance = Find.WorldGrid.ApproxDistanceInTiles(origin, tile);
                if (float.IsNaN(distance) || float.IsInfinity(distance) || distance < 0f) continue;
                // Vanilla bypasses reachability and max distance when a grav engine exists.
                if (!hasGravEngine && (!Find.WorldReachability.CanReach(origin, tile) || !(distance < maxDistance))) continue;

                if (distance < bestDistance)
                {
                    best = settlement;
                    bestDistance = distance;
                }
            }
            return best;
        }

        private static bool HasActiveTradeRequest(Settlement settlement)
        {
            TradeRequestComp trade = settlement.GetComponent<TradeRequestComp>();
            if (trade != null && trade.ActiveRequest) return true;

            foreach (Quest quest in Find.QuestManager.QuestsListForReading)
            {
                if (quest.Historical) continue;
                foreach (QuestPart part in quest.PartsListForReading)
                {
                    if (part is QuestPart_InitiateTradeRequest request && request.settlement == settlement) return true;
                }
            }
            return false;
        }
    }
}
