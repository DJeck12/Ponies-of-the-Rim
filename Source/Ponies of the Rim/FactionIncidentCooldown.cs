using System;
using System.Collections.Generic;
using RimWorld;
using RimWorld.Planet;
using RimWorld.QuestGen;
using Verse;

namespace PoniesOfTheRim
{
    public class FactionIncidentCooldown : WorldComponent
    {

        public Dictionary<CooldownKey, float> lastTimes = new Dictionary<CooldownKey, float>();
        public List<DelayedQuest> delayedQuests = new List<DelayedQuest>();
        private List<Faction> cd_factions = new List<Faction>();
        private List<string> cd_defNames = new List<string>();
        private List<float> cd_ticks = new List<float>();
        private List<long> cd_ownerIds = new List<long>();
        private Dictionary<CooldownKey, long> cooldownOwners = new Dictionary<CooldownKey, long>();
        private long nextRequestId;

        private List<CommsRequestReceipt> incidentReceipts = new List<CommsRequestReceipt>();
        private readonly HashSet<CommsRequestReceipt> queuedScratch = new HashSet<CommsRequestReceipt>();
        private int nextQueueCheckTick;
        private int lastQueueCount = -1;
        private int queueChangeVersion;
        private bool incidentRefundsSuspended;

        public FactionIncidentCooldown(World world) : base(world) { }

        public override void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving)
            {
                cd_factions = new List<Faction>();
                cd_defNames = new List<string>();
                cd_ticks = new List<float>();
                cd_ownerIds = new List<long>();

                foreach (var kvp in lastTimes)
                {
                    if (kvp.Key.faction == null) continue;
                    cd_factions.Add(kvp.Key.faction);
                    cd_defNames.Add(kvp.Key.defName);
                    cd_ticks.Add(kvp.Value);
                    cd_ownerIds.Add(cooldownOwners.TryGetValue(kvp.Key, out long ownerId) ? ownerId : 0L);
                }
            }

            Scribe_Collections.Look(ref cd_factions, "cd_factions", LookMode.Reference);
            Scribe_Collections.Look(ref cd_defNames, "cd_defNames", LookMode.Value);
            Scribe_Collections.Look(ref cd_ticks, "cd_ticks", LookMode.Value);
            Scribe_Collections.Look(ref cd_ownerIds, "Pony_CommsCooldownOwners", LookMode.Value);
            Scribe_Values.Look(ref nextRequestId, "Pony_CommsNextRequestId", 0L);
            Scribe_Collections.Look(ref delayedQuests, "delayedQuests", LookMode.Deep);
            Scribe_Collections.Look(ref incidentReceipts, "Pony_CommsIncidentReceipts", LookMode.Deep);

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                lastTimes = new Dictionary<CooldownKey, float>();
                cooldownOwners = new Dictionary<CooldownKey, long>();

                if (cd_factions != null && cd_defNames != null && cd_ticks != null)
                {
                    int count = Math.Min(cd_factions.Count, Math.Min(cd_defNames.Count, cd_ticks.Count));
                    for (int i = 0; i < count; i++)
                    {
                        if (cd_factions[i] != null && cd_defNames[i] != null)
                        {
                            var key = new CooldownKey(cd_factions[i], cd_defNames[i]);
                            lastTimes[key] = cd_ticks[i];
                            if (cd_ownerIds != null && i < cd_ownerIds.Count && cd_ownerIds[i] != 0L)
                            {
                                cooldownOwners[key] = cd_ownerIds[i];
                                nextRequestId = Math.Max(nextRequestId, cd_ownerIds[i]);
                            }
                        }
                    }
                }

                cd_factions = null;
                cd_defNames = null;
                cd_ticks = null;
                cd_ownerIds = null;
                RequestQueueCheck();
            }

            if (delayedQuests == null)
            {
                delayedQuests = new List<DelayedQuest>();
            }
            if (incidentReceipts == null) incidentReceipts = new List<CommsRequestReceipt>();
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                foreach (CommsRequestReceipt receipt in incidentReceipts)
                {
                    if (receipt != null) nextRequestId = Math.Max(nextRequestId, receipt.requestId);
                }
                foreach (DelayedQuest delayed in delayedQuests)
                {
                    if (delayed?.receipt != null)
                        nextRequestId = Math.Max(nextRequestId, delayed.receipt.requestId);
                }
            }
        }

        public override void WorldComponentTick()
        {
            base.WorldComponentTick();

            for (int i = delayedQuests.Count - 1; i >= 0; i--)
            {
                DelayedQuest delayed = delayedQuests[i];
                if (delayed == null || delayed.receipt?.settled == true)
                {
                    delayedQuests.RemoveAt(i);
                    continue;
                }
                if (Find.TickManager.TicksGame < delayed.fireTick)
                {
                    continue;
                }

                delayedQuests.RemoveAt(i);

                if (delayed.receipt?.refundPending == true)
                {
                    TrackRefund(delayed.receipt);
                    continue;
                }

                bool generated = false;
                try
                {
                    QuestScriptDef questScript = DefDatabase<QuestScriptDef>.GetNamed(delayed.questDefName, false);
                    if (questScript != null && delayed.faction != null)
                    {
                        generated = CommsConsolePatch.TryGenerateQuestWithFaction(questScript, delayed.faction);
                    }
                    else if (questScript != null && delayed.receipt == null)
                    {
                        Slate slate = new Slate();
                        Quest quest = QuestGen.Generate(questScript, slate);
                        if (quest != null)
                        {
                            try
                            {
                                Find.QuestManager.Add(quest);
                            }
                            finally
                            {
                                generated = Find.QuestManager.Contains(quest);
                            }
                            if (!generated) continue;
                            QuestUtility.SendLetterQuestAvailable(quest);
                        }
                    }
                    else if (questScript != null)
                    {
                        PonyLog.Warn($"Comms: faction for delayed quest {delayed.questDefName} missing, request cancelled");
                    }
                    else
                    {
                        PonyLog.Warn($"Comms: delayed quest {delayed.questDefName} not found, removed from queue");
                    }
                }
                catch (Exception ex)
                {
                    string failure = generated ? "created, but notification failed" : "failed to start, skipped";
                    PonyLog.ErrorCaught($"Comms: delayed quest {delayed.questDefName} {failure}", ex);
                }
                finally
                {
                    if (delayed.receipt != null)
                    {
                        if (generated) delayed.receipt.MarkSucceeded();
                        else TrackRefund(delayed.receipt);
                    }
                }
            }
            CheckQueuedIncidents();
        }

        internal void RecordRequestPayment(CooldownKey key, float cooldownDays, int goodwillCost, CommsRequestReceipt receipt)
        {
            long requestId = ++nextRequestId;
            if (receipt != null)
            {
                receipt.requestId = requestId;
                receipt.faction = key.faction;
                receipt.cooldownDefName = key.defName;
            }
            if (cooldownDays > 0f)
            {
                float stamp = Find.TickManager.TicksGame;
                lastTimes[key] = stamp;
                cooldownOwners[key] = requestId;
                if (receipt != null)
                {
                    receipt.hasCooldown = true;
                    receipt.cooldownTick = stamp;
                }
            }

            int before = key.faction.BaseGoodwillWith(Faction.OfPlayer);
            try
            {
                if (goodwillCost > 0)
                    key.faction.TryAffectGoodwillWith(Faction.OfPlayer, -goodwillCost);
            }
            catch (Exception ex)
            {
                PonyLog.ErrorCaught($"Comms: payment for request {requestId} failed", ex);
            }
            finally
            {
                if (receipt != null)
                    receipt.goodwillRefund = Math.Max(0, before - key.faction.BaseGoodwillWith(Faction.OfPlayer));
            }
        }

        private void TrackRefund(CommsRequestReceipt receipt)
        {
            if (receipt == null || receipt.settled) return;
            if (!incidentReceipts.Contains(receipt)) incidentReceipts.Add(receipt);
            RefundRequest(receipt);
            RequestQueueCheck();
        }

        private void RefundRequest(CommsRequestReceipt receipt)
        {
            if (receipt.settled) return;
            receipt.refundPending = true;
            receipt.succeeded = false;

            if (receipt.faction != null && receipt.hasCooldown)
            {
                var key = new CooldownKey(receipt.faction, receipt.cooldownDefName);
                if (cooldownOwners.TryGetValue(key, out long ownerId) && ownerId == receipt.requestId)
                {
                    cooldownOwners.Remove(key);
                    if (lastTimes.TryGetValue(key, out float stamp) && stamp == receipt.cooldownTick)
                        lastTimes.Remove(key);
                }
                receipt.hasCooldown = false;
            }
            try
            {
                if (receipt.faction == null)
                {
                    if (receipt.goodwillRefund > 0)
                        PonyLog.WarnOnce("Comms.MissingRefundFaction|" + receipt.requestId,
                            $"Comms: faction for refund {receipt.requestId} no longer exists");
                    receipt.goodwillRefund = 0;
                }
                for (int i = 0; i < 200 && receipt.goodwillRefund > 0; i++)
                {
                    int before = receipt.faction.BaseGoodwillWith(Faction.OfPlayer);
                    if (before >= 100)
                    {
                        receipt.goodwillRefund = 0;
                        break;
                    }
                    bool failed = false;
                    int credited;
                    try
                    {
                        receipt.faction.TryAffectGoodwillWith(Faction.OfPlayer, 1,
                            canSendMessage: false, canSendHostilityLetter: false);
                    }
                    catch (Exception ex)
                    {
                        failed = true;
                        PonyLog.ErrorCaught($"Comms: goodwill refund for request {receipt.requestId} failed, will retry", ex);
                    }
                    finally
                    {
                        credited = Math.Max(0, receipt.faction.BaseGoodwillWith(Faction.OfPlayer) - before);
                        receipt.goodwillRefund = Math.Max(0, receipt.goodwillRefund - credited);
                    }
                    if (failed || credited == 0) break;
                }
                if (receipt.goodwillRefund == 0)
                {
                    receipt.settled = true;
                    receipt.refundPending = false;
                }
            }
            catch (Exception ex)
            {
                PonyLog.ErrorCaught($"Comms: refund for request {receipt.requestId} interrupted, will retry", ex);
            }
            finally
            {
                receipt.nextRefundTick = Find.TickManager.TicksGame + QueuedIncident.RetryIntervalTicks;
                receipt.RefreshOption(this);
            }
        }

        internal void TrackQueuedIncident(QueuedIncident queued)
        {
            if (!CommsQueuedIncidentHooks.TryGetReceipt(queued, out CommsRequestReceipt receipt)) return;
            nextRequestId = Math.Max(nextRequestId, receipt.requestId);
            if (!incidentReceipts.Contains(receipt))
            {
                incidentReceipts.Add(receipt);
                RequestQueueCheck();
            }
        }

        internal void RequestQueueCheck()
        {
            queueChangeVersion++;
            nextQueueCheckTick = 0;
            lastQueueCount = -1;
        }

        private void CheckQueuedIncidents()
        {
            IncidentQueue queue = Find.Storyteller?.incidentQueue;
            if (incidentReceipts.Count == 0) return;
            if (!CommsQueuedIncidentHooks.Enabled && !incidentRefundsSuspended)
            {
                foreach (CommsRequestReceipt receipt in incidentReceipts)
                {
                    if (receipt != null && !receipt.refundPending) receipt.MarkSucceeded();
                }
                incidentRefundsSuspended = true;
                RequestQueueCheck();
            }

            int now = Find.TickManager.TicksGame;
            if ((queue?.Count ?? -1) == lastQueueCount && now < nextQueueCheckTick) return;

            int checkVersion = queueChangeVersion;
            queuedScratch.Clear();
            nextQueueCheckTick = now + QueuedIncident.RetryIntervalTicks;
            if (queue != null)
            {
                foreach (QueuedIncident queued in queue)
                {
                    if (CommsQueuedIncidentHooks.TryGetReceipt(queued, out CommsRequestReceipt receipt))
                    {
                        queuedScratch.Add(receipt);
                        if (!receipt.settled && !queued.TriedToFire)
                        {
                            int checkTick = Math.Max(now + 1, queued.FireTick);
                            nextQueueCheckTick = Math.Min(nextQueueCheckTick, checkTick);
                        }
                    }
                }
            }
            for (int i = incidentReceipts.Count - 1; i >= 0; i--)
            {
                CommsRequestReceipt receipt = incidentReceipts[i];
                if (receipt == null)
                {
                    incidentReceipts.RemoveAt(i);
                }
                else if (receipt.refundPending)
                {
                    if (now >= receipt.nextRefundTick) RefundRequest(receipt);
                    if (receipt.settled && !queuedScratch.Contains(receipt)) incidentReceipts.RemoveAt(i);
                    else nextQueueCheckTick = Math.Min(nextQueueCheckTick, receipt.nextRefundTick);
                }
                else if (queue != null && !queuedScratch.Contains(receipt))
                {
                    if (!receipt.settled) RefundRequest(receipt);
                    if (receipt.settled) incidentReceipts.RemoveAt(i);
                    else nextQueueCheckTick = Math.Min(nextQueueCheckTick, receipt.nextRefundTick);
                }
            }
            lastQueueCount = queue?.Count ?? -1;
            queuedScratch.Clear();
            if (queueChangeVersion != checkVersion)
            {
                nextQueueCheckTick = 0;
                lastQueueCount = -1;
            }
        }
    }

    public struct CooldownKey : IEquatable<CooldownKey>
    {
        public Faction faction;
        public string defName;

        public CooldownKey(Faction faction, string defName)
        {
            this.faction = faction;
            this.defName = defName;
        }

        public bool Equals(CooldownKey other)
        {
            return faction == other.faction && defName == other.defName;
        }

        public override bool Equals(object obj)
        {
            return obj is CooldownKey other && Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return ((faction?.GetHashCode() ?? 0) * 397) ^ (defName?.GetHashCode() ?? 0);
            }
        }
    }

    public class DelayedQuest : IExposable
    {
        public string questDefName;
        public Faction faction;
        public int fireTick;
        public CommsRequestReceipt receipt;

        public void ExposeData()
        {
            Scribe_Values.Look(ref questDefName, "questDefName");
            Scribe_References.Look(ref faction, "faction");
            Scribe_Values.Look(ref fireTick, "fireTick", 0);
            Scribe_Deep.Look(ref receipt, "PoniesOfTheRimReceipt");
        }
    }
}
