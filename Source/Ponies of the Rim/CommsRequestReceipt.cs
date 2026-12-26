using System;
using RimWorld;
using Verse;

namespace PoniesOfTheRim
{
    public sealed class CommsRequestReceipt : IExposable, ILoadReferenceable
    {
        public long requestId;
        public Faction faction;
        public string cooldownDefName;
        public float cooldownTick;
        public bool hasCooldown;
        public int goodwillRefund;
        public bool settled;
        public bool succeeded;
        public bool refundPending;

        internal int nextRefundTick;
        private System.WeakReference<DiaOption> boundOption;
        private int boundMinGoodwill;
        private float boundCooldownDays;

        internal void BindOption(DiaOption option, int minGoodwill, float cooldownDays)
        {
            boundOption = new System.WeakReference<DiaOption>(option);
            boundMinGoodwill = minGoodwill;
            boundCooldownDays = cooldownDays;
            if (refundPending || (settled && !succeeded))
            {
                RefreshOption(Find.World?.GetComponent<FactionIncidentCooldown>());
            }
        }

        internal void MarkSucceeded()
        {
            if (settled || refundPending) return;
            succeeded = true;
            settled = true;
            boundOption = null;
        }

        internal void RefreshOption(FactionIncidentCooldown cooldownComp)
        {
            if (cooldownComp != null && boundOption != null
                && boundOption.TryGetTarget(out DiaOption option))
            {
                CommsConsolePatch.RefreshRequestAvailability(
                    option, faction, boundMinGoodwill, cooldownComp,
                    new CooldownKey(faction, cooldownDefName), boundCooldownDays);
            }
            if (settled) boundOption = null;
        }

        public string GetUniqueLoadID()
        {
            return "PoniesOfTheRim.CommsRequest_" + requestId;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref requestId, "requestId", 0L);
            Scribe_References.Look(ref faction, "faction");
            Scribe_Values.Look(ref cooldownDefName, "cooldownDefName");
            Scribe_Values.Look(ref cooldownTick, "cooldownTick", 0f);
            Scribe_Values.Look(ref hasCooldown, "hasCooldown", false);
            Scribe_Values.Look(ref goodwillRefund, "goodwillRefund", 0);
            Scribe_Values.Look(ref settled, "settled", false);
            Scribe_Values.Look(ref succeeded, "succeeded", false);
            Scribe_Values.Look(ref refundPending, "refundPending", false);
        }
    }
}
