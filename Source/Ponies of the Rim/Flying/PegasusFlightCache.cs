using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using PoniesOfTheRim.Multiplayer;
using Verse;

namespace PoniesOfTheRim.Flying
{
    public static class PonyFlightCache
    {
        public readonly struct WingParts
        {
            public readonly BodyPartRecord Left;
            public readonly BodyPartRecord Right;

            public WingParts(BodyPartRecord left, BodyPartRecord right)
            {
                Left = left;
                Right = right;
            }
        }

        private sealed class PawnFlightData
        {
            public readonly ThingDef race;
            public readonly BodyDef body;
            public readonly HediffSet hediffSet;
            public readonly List<ThingComp> comps;
            public readonly int compCount;
            public readonly CompPegasusFlightToggle toggle;
            public readonly int toggleIndex;
            public readonly CompPegasusFlightTimer timer;
            public readonly int timerIndex;
            public int usableWingsCheckedAtTick = NeverChecked;
            public bool usableWings;

            public PawnFlightData(Pawn pawn, BodyDef body)
            {
                race = pawn.def;
                this.body = body;
                hediffSet = pawn.health?.hediffSet;
                comps = pawn.AllComps;
                compCount = comps.Count;
                toggle = FindCurrentComp<CompPegasusFlightToggle>(pawn, comps, out toggleIndex);
                timer = FindCurrentComp<CompPegasusFlightTimer>(pawn, comps, out timerIndex);
            }
        }

        private const int NeverChecked = -999999;
        private const int UsableWingsTtlTicks = 30;

        private static readonly HashSet<BodyDef> WingedBodies = new HashSet<BodyDef>();
        private static readonly HashSet<BodyDef> CutiemarkBodies = new HashSet<BodyDef>();
        private static readonly Dictionary<BodyDef, WingParts> WingPartsByBody = new Dictionary<BodyDef, WingParts>();

        private static readonly ConditionalWeakTable<Pawn, PawnFlightData> PerPawn =
            new ConditionalWeakTable<Pawn, PawnFlightData>();

        private static int _rebuildOffMainReported;

        public static void BuildStaticCaches()
        {
            WingedBodies.Clear();
            CutiemarkBodies.Clear();
            WingPartsByBody.Clear();

            AddBody(WingedBodies, Pony_DefOf.Pony_PegasusBody);
            AddBody(WingedBodies, Pony_DefOf.Pony_BatponyBody);
            AddBody(WingedBodies, Pony_DefOf.Pony_AlicornBody);
            AddBody(WingedBodies, Pony_DefOf.Pony_ChangedlingBody);
            AddBody(WingedBodies, Pony_DefOf.Pony_ChangelingBody);
            AddBody(WingedBodies, Pony_DefOf.Pony_GriffonBody);
            AddBody(WingedBodies, Pony_DefOf.Pony_HippogriffBody);

            AddBody(CutiemarkBodies, Pony_DefOf.Pony_EarthponyBody);
            AddBody(CutiemarkBodies, Pony_DefOf.Pony_UnicornBody);
            AddBody(CutiemarkBodies, Pony_DefOf.Pony_PegasusBody);
            AddBody(CutiemarkBodies, Pony_DefOf.Pony_ZebraBody);
            AddBody(CutiemarkBodies, Pony_DefOf.Pony_CrystalponyBody);
            AddBody(CutiemarkBodies, Pony_DefOf.Pony_BatponyBody);
            AddBody(CutiemarkBodies, Pony_DefOf.Pony_AlicornBody);

            foreach (BodyDef body in WingedBodies)
            {
                BodyPartRecord left = null;
                BodyPartRecord right = null;
                List<BodyPartRecord> parts = body.AllParts;
                for (int i = 0; i < parts.Count; i++)
                {
                    string defName = parts[i].def?.defName;
                    if (defName == PegasusFlightUtility.LeftWingPartDef)
                        left = parts[i];
                    else if (defName == PegasusFlightUtility.RightWingPartDef)
                        right = parts[i];

                    if (left != null && right != null)
                        break;
                }
                WingPartsByBody[body] = new WingParts(left, right);
            }

            if (PonyLog.Verbose)
            {
                int complete = 0;
                foreach (WingParts wings in WingPartsByBody.Values)
                {
                    if (wings.Left != null && wings.Right != null)
                        complete++;
                }
                PonyLog.Trace($"Flight: {WingedBodies.Count} winged bodies, {complete} with both wing parts");
            }
        }

        private static void AddBody(HashSet<BodyDef> set, BodyDef body)
        {
            if (body != null)
                set.Add(body);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsWingedBody(BodyDef body)
        {
            return body != null && WingedBodies.Contains(body);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsCutiemarkBody(BodyDef body)
        {
            return body != null && CutiemarkBodies.Contains(body);
        }

        public static bool HasWingsFast(Pawn pawn)
        {
            return IsWingedBody(PonyHelper.CurrentBody(pawn));
        }

        public static bool HasCutiemarkFast(Pawn pawn)
        {
            return IsCutiemarkBody(PonyHelper.CurrentBody(pawn));
        }

        private static bool CacheWritable => UnityData.IsInMainThread && MultiplayerCompat.TickCacheWritable;

        private static PawnFlightData GetValidated(Pawn pawn, BodyDef currentBody)
        {
            if (PerPawn.TryGetValue(pawn, out PawnFlightData data) && Matches(pawn, data, currentBody))
                return data;

            PawnFlightData current = new PawnFlightData(pawn, currentBody);
            if (CacheWritable)
            {
                PonyThreadGuard.ReportIfOffMain("PonyFlightCache.Rebuild", ref _rebuildOffMainReported);
                PerPawn.Remove(pawn);
                PerPawn.Add(pawn, current);
            }
            return current;
        }

        private static bool Matches(Pawn pawn, PawnFlightData data, BodyDef body)
        {
            List<ThingComp> comps = pawn.AllComps;
            return data.race == pawn.def && data.body == body && data.hediffSet == pawn.health?.hediffSet
                && ReferenceEquals(data.comps, comps) && data.compCount == comps.Count
                && CompMatches(comps, data.toggleIndex, data.toggle)
                && CompMatches(comps, data.timerIndex, data.timer);
        }

        private static bool CompMatches<T>(List<ThingComp> comps, int index, T cached) where T : ThingComp
        {
            if (index >= 0)
                return ReferenceEquals(comps[index], cached);
            for (int i = 0; i < comps.Count; i++)
                if (comps[i] is T)
                    return false;
            return true;
        }

        private static T FindCurrentComp<T>(Pawn pawn, List<ThingComp> comps, out int index) where T : ThingComp
        {
            if (comps.Count == 0)
            {
                index = -1;
                return null;
            }
            T preferred = pawn.TryGetComp<T>();
            if (preferred != null)
            {
                for (int i = 0; i < comps.Count; i++)
                    if (ReferenceEquals(comps[i], preferred))
                    {
                        index = i;
                        return preferred;
                    }
            }
            for (int i = 0; i < comps.Count; i++)
                if (comps[i] is T current)
                {
                    index = i;
                    return current;
                }
            index = -1;
            return null;
        }

        private static void Forget(Pawn pawn)
        {
            if (CacheWritable)
                PerPawn.Remove(pawn);
        }

        public static void Warmup(Pawn pawn)
        {
            if (pawn == null) return;

            BodyDef body = PonyHelper.CurrentBody(pawn);
            if (IsWingedBody(body))
                GetValidated(pawn, body);
            else
                Forget(pawn);
        }

        public static CompPegasusFlightToggle GetToggle(Pawn pawn)
        {
            if (pawn == null) return null;

            BodyDef body = PonyHelper.CurrentBody(pawn);
            if (!IsWingedBody(body))
            {
                Forget(pawn);
                return null;
            }
            return GetValidated(pawn, body).toggle;
        }

        public static CompPegasusFlightTimer GetTimer(Pawn pawn)
        {
            if (pawn == null) return null;

            BodyDef body = PonyHelper.CurrentBody(pawn);
            if (!IsWingedBody(body))
            {
                Forget(pawn);
                return null;
            }
            return GetValidated(pawn, body).timer;
        }

        public static bool IsPegasusConstantFlight(Pawn p)
        {
            if (p == null) return false;

            BodyDef body = PonyHelper.CurrentBody(p);
            if (!IsWingedBody(body))
            {
                Forget(p);
                return false;
            }
            if (!p.Spawned || p.Dead || p.Downed) return false;

            PawnFlightData data = GetValidated(p, body);
            CompPegasusFlightToggle toggle = data.toggle;
            if (toggle == null || !toggle.FlightEnabled) return false;
            if (!UsableWingsCached(p, data)) return false;
            if (p.Position.Roofed(p.Map)) return false;
            return data.timer?.CanFly ?? true;
        }

        public static bool HasUsableWingsFast(Pawn pawn)
        {
            if (pawn == null) return false;

            BodyDef body = PonyHelper.CurrentBody(pawn);
            if (!IsWingedBody(body))
            {
                Forget(pawn);
                return false;
            }
            return UsableWingsCached(pawn, GetValidated(pawn, body));
        }

        private static bool UsableWingsCached(Pawn pawn, PawnFlightData d)
        {
            if (!UnityData.IsInMainThread || !MultiplayerCompat.TickCacheWritable)
            {
                if (d.usableWingsCheckedAtTick == NeverChecked)
                    return ComputeUsableWings(pawn);
                return d.usableWings;
            }

            int ticksGame = Find.TickManager.TicksGame;
            if (ticksGame - d.usableWingsCheckedAtTick < UsableWingsTtlTicks)
                return d.usableWings;

            bool result = d.usableWings = ComputeUsableWings(pawn);
            Volatile.Write(ref d.usableWingsCheckedAtTick, ticksGame);
            return result;
        }

        private static bool ComputeUsableWings(Pawn pawn)
        {
            HediffSet hediffSet = pawn.health?.hediffSet;
            BodyDef body = PonyHelper.CurrentBody(pawn);
            if (hediffSet == null || body == null) return false;

            if (!WingPartsByBody.TryGetValue(body, out WingParts wings)) return true;
            if (wings.Left == null && wings.Right == null) return true;
            if (wings.Left == null || wings.Right == null) return false;

            return !hediffSet.PartIsMissing(wings.Left) && !hediffSet.PartIsMissing(wings.Right);
        }

        public static bool TryGetWingParts(BodyDef body, out WingParts parts)
        {
            if (body != null)
                return WingPartsByBody.TryGetValue(body, out parts);

            parts = default;
            return false;
        }
    }
}