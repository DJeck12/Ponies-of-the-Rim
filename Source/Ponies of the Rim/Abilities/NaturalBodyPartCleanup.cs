using Verse;

namespace PoniesOfTheRim.Abilities
{
    internal static class NaturalBodyPartCleanup
    {
        internal static void ShouldRemove_Postfix(Hediff __instance, ref bool __result)
        {
            if (__result)
                return;

            string defName = __instance?.def?.defName;
            if (defName != "Pony_NaturalWing" &&
                defName != "Pony_NaturalHorn" &&
                defName != "Pony_BirdTalons" &&
                defName != "Pony_Underdeveloped")
                return;

            Pawn pawn = __instance.pawn;
            if (pawn?.def == null)
                return;

            BodyDef body = pawn.RaceProps?.body;
            if (body == null)
                return;
            BodyPartRecord part = __instance.Part;
            __result = part == null || !body.AllParts.Contains(part);
        }
    }
}