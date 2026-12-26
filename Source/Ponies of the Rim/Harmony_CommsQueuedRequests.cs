using System;
using System.Runtime.CompilerServices;
using RimWorld;
using Verse;

namespace PoniesOfTheRim
{
    public static class CommsQueuedIncidentHooks
    {
        internal static bool Enabled { get; set; }
        private const string ReceiptSaveKey = "PoniesOfTheRimReceipt";
        private static readonly ConditionalWeakTable<QueuedIncident, CommsRequestReceipt> receipts = new();
        private static readonly ConditionalWeakTable<FiringIncident, CommsRequestReceipt> firingReceipts = new();

        internal static void Attach(QueuedIncident queued, CommsRequestReceipt receipt)
        {
            if (queued == null || receipt == null) return;
            receipts.Remove(queued);
            receipts.Add(queued, receipt);

            FiringIncident firing = queued.FiringIncident;
            if (firing != null)
            {
                firingReceipts.Remove(firing);
                firingReceipts.Add(firing, receipt);
            }

            if (Scribe.mode == LoadSaveMode.Inactive)
            {
                Find.World?.GetComponent<FactionIncidentCooldown>()?.TrackQueuedIncident(queued);
            }
        }

        internal static bool TryGetReceipt(QueuedIncident queued, out CommsRequestReceipt receipt)
        {
            receipt = null;
            return queued != null && receipts.TryGetValue(queued, out receipt);
        }

        public static void ExposeData_Postfix(QueuedIncident __instance)
        {
            TryGetReceipt(__instance, out CommsRequestReceipt receipt);
            if (receipt == null && Scribe.mode == LoadSaveMode.Saving) return;

            Scribe_References.Look(ref receipt, ReceiptSaveKey);
            if (receipt != null) Attach(__instance, receipt);
        }

        public static void TryFire_Prefix(FiringIncident __0, bool __1, out CommsRequestReceipt __state)
        {
            __state = null;
            if (__1 && __0 != null) firingReceipts.TryGetValue(__0, out __state);
        }

        public static void TryFire_Finalizer(
            FiringIncident __0, bool __1, CommsRequestReceipt __state, bool __result, Exception __exception)
        {
            if (__exception != null || !__result) return;
            CommsRequestReceipt receipt = __state;
            if (receipt == null && __1 && __0 != null)
                firingReceipts.TryGetValue(__0, out receipt);
            if (receipt != null)
            {
                try
                {
                    receipt.MarkSucceeded();
                    Find.World?.GetComponent<FactionIncidentCooldown>()?.RequestQueueCheck();
                }
                catch (Exception ex)
                {
                    PonyLog.ErrorCaught("Comms: queued incident outcome tracking failed", ex);
                }
            }
        }

        public static void QueueChanged_Postfix(IncidentQueue __instance)
        {
            if (ReferenceEquals(__instance, Find.Storyteller?.incidentQueue))
            {
                Find.World?.GetComponent<FactionIncidentCooldown>()?.RequestQueueCheck();
            }
        }
    }
}
