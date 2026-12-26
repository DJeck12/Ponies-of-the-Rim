using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Verse;

namespace PoniesOfTheRim
{
    internal static class Patch_DialogNamePawn_SingleName
    {
        private static readonly MethodInfo NameIsValidGetter =
            AccessTools.PropertyGetter(typeof(Name), nameof(Name.IsValid));
        private static readonly MethodInfo PawnNameGetter =
            AccessTools.PropertyGetter(typeof(Pawn), nameof(Pawn.Name));
        private static readonly FieldInfo DialogPawnField =
            AccessTools.Field(typeof(Dialog_NamePawn), "pawn");
        private static readonly MethodInfo ValidateNameMethod =
            AccessTools.Method(typeof(Patch_DialogNamePawn_SingleName), nameof(IsValidForPawn));
        private static readonly MethodInfo ValidatePawnMethod =
            AccessTools.Method(typeof(Patch_DialogNamePawn_SingleName), nameof(IsPawnNameValid));

        internal static bool IsValidForPawn(Name name, Pawn pawn)
        {
            if (name == null)
                return false;
            if (name.IsValid)
                return true;

            if (name.GetType() != typeof(NameTriple) || !pawn.IsPony())
                return false;

            NameTriple triple = (NameTriple)name;
            return !triple.Nick.NullOrEmpty() && triple.Last.NullOrEmpty();
        }

        private static bool IsPawnNameValid(Pawn pawn)
        {
            return IsValidForPawn(pawn?.Name, pawn);
        }

        public static IEnumerable<CodeInstruction> DoWindowContents_Transpiler(
            IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            if (NameIsValidGetter == null || ValidateNameMethod == null || DialogPawnField == null
                || DialogPawnField.IsStatic || DialogPawnField.FieldType != typeof(Pawn))
            {
                PonyLog.WarnOnce("SingleName.DialogMembers",
                    "Names: naming dialog members not found; keeping its original validation");
                return code;
            }

            int index = -1;
            int matches = 0;
            for (int i = 0; i < code.Count; i++)
            {
                if (!code[i].Calls(NameIsValidGetter))
                    continue;
                index = i;
                matches++;
            }

            if (matches != 1)
            {
                PonyLog.WarnOnce("SingleName.DialogPattern",
                    $"Names: expected one validation in the naming dialog, found {matches}; keeping the original method");
                return code;
            }

            if (index > 0 && code[index - 1].opcode.OpCodeType == OpCodeType.Prefix)
            {
                PonyLog.WarnOnce("SingleName.DialogPrefix",
                    "Names: naming dialog validation has an IL prefix; keeping the original method");
                return code;
            }

            CodeInstruction original = code[index];
            CodeInstruction loadDialog = new CodeInstruction(OpCodes.Ldarg_0);
            CodeInstruction validate = new CodeInstruction(OpCodes.Call, ValidateNameMethod);
            loadDialog.labels.AddRange(original.labels);
            foreach (ExceptionBlock block in original.blocks)
            {
                if (block.blockType == ExceptionBlockType.EndExceptionBlock)
                    validate.blocks.Add(block);
                else
                    loadDialog.blocks.Add(block);
            }

            code[index] = loadDialog;
            code.Insert(index + 1, new CodeInstruction(OpCodes.Ldfld, DialogPawnField));
            code.Insert(index + 2, validate);
            return code;
        }

        public static IEnumerable<CodeInstruction> CanDoNext_Transpiler(
            IEnumerable<CodeInstruction> instructions)
        {
            List<CodeInstruction> code = new List<CodeInstruction>(instructions);
            if (NameIsValidGetter == null || PawnNameGetter == null || ValidatePawnMethod == null)
            {
                PonyLog.WarnOnce("SingleName.StartingMembers",
                    "Names: starting pawn validation members not found; keeping the original validation");
                return code;
            }

            int index = -1;
            int matches = 0;
            for (int i = 1; i < code.Count; i++)
            {
                if (!code[i - 1].Calls(PawnNameGetter) || !code[i].Calls(NameIsValidGetter))
                    continue;
                index = i;
                matches++;
            }

            if (matches != 1 || code[index].labels.Count != 0 || code[index].blocks.Count != 0
                || code[index - 1].blocks.Count != 0)
            {
                PonyLog.WarnOnce("SingleName.StartingPattern",
                    "Names: starting pawn validation pattern changed; keeping the original method");
                return code;
            }

            CodeInstruction validate = new CodeInstruction(OpCodes.Call, ValidatePawnMethod);
            validate.labels.AddRange(code[index - 1].labels);
            code[index - 1] = validate;
            code.RemoveAt(index);
            return code;
        }
    }
}