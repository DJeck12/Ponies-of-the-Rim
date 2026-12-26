using AlienRace;
using UnityEngine;
using Verse;

namespace PoniesOfTheRim
{
    internal static partial class PonyFurskinPatch
    {
        public static void CaptureSkin_Prefix(Pawn ___pawn, out Color? __state)
        {
            __state = ___pawn?.story?.skinColorOverride;
        }

        public static void HairColorSetter_Postfix(Pawn ___pawn, Color __0, Color? __state, bool __runOriginal)
        {
            if (__runOriginal && IsTarget(___pawn) && ___pawn.story.skinColorOverride == __0
                && TryGetNonHairOverride(___pawn, out _))
            {
                ___pawn.story.skinColorOverride = __state;
            }
        }

        public static void GenesChanged_Postfix(Pawn ___pawn, GeneDef __0, Color? __state, bool __runOriginal)
        {
            if (!__runOriginal || __0 == null
                || (!__0.skinIsHairColor && !__0.hairColorOverride.HasValue && !__0.skinColorOverride.HasValue)
                || !IsTarget(___pawn) || ___pawn.story.skinColorOverride != ___pawn.story.HairColor
                || !TryGetNonHairOverride(___pawn, out Color? skin))
            {
                return;
            }

            bool skinGeneChanged = __0.skinColorOverride.HasValue || (__0.skinIsHairColor && __0 != Furskin);
            ___pawn.story.skinColorOverride = skinGeneChanged ? skin : (__state ?? skin);
        }

        private static bool TryGetNonHairOverride(Pawn pawn, out Color? skin)
        {
            skin = pawn.kindDef?.skinColorOverride;
            bool found = false;
            foreach (Gene gene in pawn.genes.GenesListForReading)
            {
                GeneDef def = gene?.def;
                if (def == null || (!def.skinIsHairColor && !def.skinColorOverride.HasValue) || !gene.Active)
                {
                    continue;
                }

                if (def.skinIsHairColor)
                {
                    if (def != Furskin)
                    {
                        return false;
                    }
                    found = true;
                }
                else
                {
                    skin = def.skinColorOverride;
                }
            }
            return found;
        }

        public static void ExposeData_Postfix(Pawn ___pawn, bool __runOriginal)
        {
            if (!__runOriginal || Scribe.mode != LoadSaveMode.PostLoadInit || !IsTarget(___pawn)
                || !___pawn.story.skinColorOverride.HasValue
                || ___pawn.story.skinColorOverride.Value != ___pawn.story.HairColor
                || !TryGetNonHairOverride(___pawn, out Color? skin) || skin == ___pawn.story.HairColor)
            {
                return;
            }

            ___pawn.story.skinColorOverride = skin;
            var comp = ___pawn.TryGetComp<AlienPartGenerator.AlienComp>();
            if (comp != null && comp.ColorChannels.TryGetValue("skin", out var current)
                && current != null && current.first == ___pawn.story.HairColor
                && comp.ColorChannels.TryGetValue("skinBase", out var saved)
                && saved != null && saved.first != Color.clear && saved.first != current.first)
            {
                ___pawn.story.SkinColorBase = saved.first;
                comp.OverwriteColorChannel("skin", saved.first);
            }
        }
    }
}
