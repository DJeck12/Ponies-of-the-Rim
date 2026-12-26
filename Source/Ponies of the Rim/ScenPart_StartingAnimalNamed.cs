using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using RimWorld;
using Verse;

namespace PoniesOfTheRim
{
    public class ScenPart_StartingAnimalNamed : ScenPart_StartingAnimal
    {
        [MustTranslate]
        public string animalName;
        public Gender animalGender = Gender.None;
        public float? animalAge;
        public bool forceHealthy;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Values.Look(ref animalName, "animalName");
            Scribe_Values.Look(ref animalGender, "animalGender", Gender.None);
            Scribe_Values.Look(ref animalAge, "animalAge");
            Scribe_Values.Look(ref forceHealthy, "forceHealthy", false);
        }

        public override IEnumerable<Thing> PlayerStartingThings()
        {
            string name = string.IsNullOrWhiteSpace(animalName) ? null : animalName.Trim();

            IEnumerable<Thing> animals = animalGender == Gender.None && !animalAge.HasValue && !forceHealthy
                ? base.PlayerStartingThings()
                : StartingThingsWithOverrides();

            foreach (Thing thing in animals)
            {
                if (name != null && thing is Pawn animal && animal.RaceProps.Animal)
                {
                    animal.Name = new NameSingle(name);
                }

                yield return thing;
            }
        }

        private IEnumerable<Thing> StartingThingsWithOverrides()
        {
            if (animalAge.HasValue && (animalAge.Value < 0f
                || float.IsNaN(animalAge.Value) || float.IsInfinity(animalAge.Value)))
            {
                throw new InvalidOperationException(
                    "[PoniesOfTheRim] Starting-animal animalAge must be a finite, non-negative number of years.");
            }

            bool useHealthPatches = forceHealthy && StartingAnimalCleanGeneration.Enabled;
            if (forceHealthy && !useHealthPatches)
            {
                PonyLog.WarnOnce("StartingAnimal.HealthPatchesUnavailable",
                    "Starting animal: healthy start unavailable. Check POTR_Bootstrap.RegisterScenarioPatches. "
                    + "Continuing with normal health generation.");
            }

            PawnKindDef animalKind = (PawnKindDef)VanillaAccess.AnimalKind.GetValue(this);
            int count = (int)VanillaAccess.Count.GetValue(this);
            float bondChance = (float)VanillaAccess.BondChance.GetValue(this);

            for (int i = 0; i < count; i++)
            {
                PawnKindDef kind = animalKind;
                if (kind == null)
                {
                    IEnumerable<PawnKindDef> pets = (IEnumerable<PawnKindDef>)
                        VanillaAccess.RandomPets.Invoke(this, null);
                    kind = pets.RandomElementByWeightWithFallback(pet =>
                        (float)VanillaAccess.PetWeight.Invoke(this, new object[] { pet }));
                }

                PawnGenerationRequest request = new PawnGenerationRequest(
                    kind,
                    Faction.OfPlayer,
                    forceGenerateNewPawn: forceHealthy || animalAge.HasValue,
                    allowAddictions: !useHealthPatches,
                    fixedBiologicalAge: animalAge,
                    fixedChronologicalAge: animalAge,
                    fixedGender: animalGender != Gender.None && kind.RaceProps.hasGenders
                        ? (Gender?)animalGender : null);

                if (useHealthPatches)
                {
                    request.ValidatorPreGear = StartingAnimalCleanGeneration.HealthyRequestValidator;
                }

                Pawn animal = PawnGenerator.GeneratePawn(request);

                if (animal.Name == null || animal.Name.Numerical)
                {
                    animal.Name = PawnBioAndNameGenerator.GeneratePawnName(animal);
                }

                if (Rand.Value < bondChance
                    && animal.training.CanAssignToTrain(TrainableDefOf.Obedience).Accepted)
                {
                    Pawn master = Find.GameInitData.startingAndOptionalPawns
                        .Take(Find.GameInitData.startingPawnCount)
                        .Where(pawn => TrainableUtility.CanBeMaster(pawn, animal, checkSpawned: false)
                            && !pawn.story.traits.HasTrait(TraitDefOf.Psychopath)
                            && !pawn.Inhumanized())
                        .RandomElementWithFallback();

                    if (master != null)
                    {
                        animal.training.Train(TrainableDefOf.Obedience, null, complete: true);
                        animal.training.SetWantedRecursive(TrainableDefOf.Obedience, checkOn: true);
                        animal.playerSettings.Master = master;
                        if (master.Ideo == null || master.Ideo.MemberWillingToDo(
                            new HistoryEvent(HistoryEventDefOf.Bonded,
                                master.Named(HistoryEventArgsNames.Doer))))
                        {
                            master.relations.AddDirectRelation(PawnRelationDefOf.Bond, animal);
                        }
                    }
                }

                yield return animal;
            }
        }

        private static class VanillaAccess
        {
            private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

            public static readonly FieldInfo AnimalKind = RequiredField("animalKind");
            public static readonly FieldInfo Count = RequiredField("count");
            public static readonly FieldInfo BondChance = RequiredField("bondToRandomPlayerPawnChance");
            public static readonly MethodInfo RandomPets = RequiredMethod("RandomPets");
            public static readonly MethodInfo PetWeight = RequiredMethod("PetWeight");

            private static FieldInfo RequiredField(string name)
            {
                return typeof(ScenPart_StartingAnimal).GetField(name, Flags)
                    ?? throw new InvalidOperationException(
                        "[PoniesOfTheRim] Starting-animal field not found: " + name);
            }

            private static MethodInfo RequiredMethod(string name)
            {
                return typeof(ScenPart_StartingAnimal).GetMethod(name, Flags)
                    ?? throw new InvalidOperationException(
                        "[PoniesOfTheRim] Starting-animal method not found: " + name);
            }
        }

        public override bool TryMerge(ScenPart other)
        {
            return false;
        }
    }

    public class ScenPart_StartingAnimalName : ScenPart_StartingAnimalNamed
    {
    }

    internal static class StartingAnimalCleanGeneration
    {
        internal static bool Enabled;

        internal static readonly Predicate<Pawn> HealthyRequestValidator = AcceptGeneratedPawn;

        [ThreadStatic]
        private static HashSet<Pawn> activePawns;

        private static bool AcceptGeneratedPawn(Pawn pawn)
        {
            return true;
        }

        public static void InitialHediffs_Prefix(Pawn pawn,
            PawnGenerationRequest request, out bool __state)
        {
            __state = false;
            if (!Enabled || pawn == null || !pawn.RaceProps.Animal
                || request.ValidatorPreGear != HealthyRequestValidator)
            {
                return;
            }

            if (activePawns == null)
            {
                activePawns = new HashSet<Pawn>();
            }

            __state = activePawns.Add(pawn);
        }

        public static void InitialHediffs_Finalizer(Pawn pawn, bool __state)
        {
            if (__state && activePawns != null)
            {
                activePawns.Remove(pawn);
                if (activePawns.Count == 0)
                {
                    activePawns = null;
                }
            }
        }

        public static bool RandomHealthProblems_Prefix(Pawn pawn)
        {
            return !IsHealthyStartingAnimal(pawn);
        }

        public static bool TechHediffs_Prefix(Pawn pawn)
        {
            return !IsHealthyStartingAnimal(pawn)
                || !pawn.kindDef.techHediffsRequired.NullOrEmpty();
        }

        private static bool IsHealthyStartingAnimal(Pawn pawn)
        {
            return pawn != null && activePawns != null && activePawns.Contains(pawn);
        }
    }
}
