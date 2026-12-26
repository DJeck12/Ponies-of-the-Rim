using AlienRace;
using UnityEngine;
using Verse;

namespace PoniesOfTheRim
{
    internal static partial class PonyFurskinPatch
    {
        private static readonly ThingDef Changeling = DefDatabase<ThingDef>.GetNamedSilentFail("Pony_Changeling");
        private static readonly ThingDef Deer = DefDatabase<ThingDef>.GetNamedSilentFail("Pony_Deer");
        private static readonly GeneDef Furskin = DefDatabase<GeneDef>.GetNamedSilentFail("Furskin");

        internal static bool Available => Furskin != null && (Changeling != null || Deer != null);
        internal static bool LinksSkinToHair => Furskin?.skinIsHairColor == true;

        private static bool IsTarget(Pawn pawn)
        {
            return pawn?.def != null && (pawn.def == Changeling || pawn.def == Deer)
                && pawn.story != null && pawn.genes != null;
        }

        public static void ColorFor_Postfix(PawnRenderNode_Fur __instance, Pawn pawn, ref Color __result, bool __runOriginal)
        {
            if (!__runOriginal || !IsTarget(pawn) || pawn.story.furDef == null || pawn.story.furDef != Furskin.fur
                || (__instance.gene != null && (__instance.gene.def != Furskin || !__instance.gene.Active))
                || !pawn.genes.HasActiveGene(Furskin) || __result != pawn.story.HairColor)
            {
                return;
            }

            Color color = pawn.story.skinColorOverride
                ?? pawn.TryGetComp<AlienPartGenerator.AlienComp>()?.GetChannel("skin")?.first
                ?? pawn.story.SkinColor;
            PawnRenderer renderer = pawn.Drawer.renderer;
            if (renderer.CurRotDrawMode == RotDrawMode.Rotting)
            {
                color = PawnRenderUtility.GetRottenColor(color);
            }
            __result = renderer.StatueColor ?? color;
        }
    }
}
