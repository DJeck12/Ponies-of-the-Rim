using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Verse;
using GamePatchOperation = Verse.PatchOperation;

namespace PoniesOfTheRim.PatchOperation
{
    internal static class PatchToggleRegistry
    {
        private sealed class Definition
        {
            internal string Id;
            internal bool DefaultState;
            internal string Label;
            internal string Description;
            internal string Source;
        }

        private readonly struct PendingOperation
        {
            internal readonly GamePatchOperation Operation;
            internal readonly string Source;

            internal PendingOperation(GamePatchOperation operation, string source)
            {
                Operation = operation;
                Source = source;
            }
        }

        private sealed class OperationComparer : IEqualityComparer<GamePatchOperation>
        {
            internal static readonly OperationComparer Instance = new OperationComparer();
            public bool Equals(GamePatchOperation x, GamePatchOperation y) => ReferenceEquals(x, y);
            public int GetHashCode(GamePatchOperation obj) => RuntimeHelpers.GetHashCode(obj);
        }

        private static readonly object Sync = new object();
        private static readonly Dictionary<Type, FieldInfo[]> ChildFields = new Dictionary<Type, FieldInfo[]>();
        private static readonly Dictionary<ModContentPack, List<Definition>> DefinitionsByMod =
            new Dictionary<ModContentPack, List<Definition>>();
        private static List<Definition> definitions = new List<Definition>();
        private static Dictionary<string, bool> valuesBeforeApplication = new Dictionary<string, bool>(StringComparer.Ordinal);
        private static Dictionary<string, bool> appliedValues = new Dictionary<string, bool>(StringComparer.Ordinal);
        private static int version;

        internal static int Version
        {
            get { lock (Sync) return version; }
        }

        internal static void BeginApplication(
            IEnumerable<KeyValuePair<ModContentPack, IEnumerable<GamePatchOperation>>> cachedPatches,
            PoniesOfTheRimSettingsData settings)
        {
            Dictionary<ModContentPack, List<Definition>> collected = new Dictionary<ModContentPack, List<Definition>>();
            foreach (KeyValuePair<ModContentPack, IEnumerable<GamePatchOperation>> item in cachedPatches)
                collected[item.Key] = ReadDefinitions(item.Key, item.Value);

            lock (Sync)
            {
                DefinitionsByMod.Clear();
                foreach (KeyValuePair<ModContentPack, List<Definition>> item in collected)
                    if (item.Value.Count > 0)
                        DefinitionsByMod[item.Key] = item.Value;
                valuesBeforeApplication = settings?.patchToggles != null
                    ? new Dictionary<string, bool>(settings.patchToggles, StringComparer.Ordinal)
                    : new Dictionary<string, bool>(StringComparer.Ordinal);
                Rebuild();
            }
        }

        internal static void CaptureMod(ModContentPack mod, IEnumerable<GamePatchOperation> operations)
        {
            List<Definition> collected = ReadDefinitions(mod, operations);
            lock (Sync)
            {
                if (collected.Count == 0)
                {
                    if (!DefinitionsByMod.Remove(mod))
                        return;
                }
                else
                    DefinitionsByMod[mod] = collected;
                Rebuild();
            }
        }

        private static List<Definition> ReadDefinitions(ModContentPack mod, IEnumerable<GamePatchOperation> roots)
        {
            List<Definition> collected = new List<Definition>();
            HashSet<GamePatchOperation> visited = new HashSet<GamePatchOperation>(OperationComparer.Instance);
            Stack<PendingOperation> pending = new Stack<PendingOperation>();
            if (roots == null)
                return collected;

            foreach (GamePatchOperation root in roots)
            {
                pending.Push(new PendingOperation(root, root?.sourceFile ?? mod.PackageId));
                while (pending.Count > 0)
                {
                    PendingOperation item = pending.Pop();
                    GamePatchOperation operation = item.Operation;
                    if (operation == null || !visited.Add(operation))
                        continue;

                    string source = operation.sourceFile ?? item.Source;
                    if (operation is PatchOperationToggleable toggle && !string.IsNullOrWhiteSpace(toggle.settingId))
                    {
                        collected.Add(new Definition
                        {
                            Id = toggle.settingId,
                            DefaultState = toggle.defaultState,
                            Label = toggle.label?.Trim(),
                            Description = toggle.description?.Trim(),
                            Source = source
                        });
                    }

                    List<GamePatchOperation> children = new List<GamePatchOperation>();
                    foreach (FieldInfo field in GetChildFields(operation.GetType()))
                    {
                        try
                        {
                            object value = field.GetValue(operation);
                            if (value is GamePatchOperation child)
                                children.Add(child);
                            else if (value is IEnumerable<GamePatchOperation> sequence)
                                children.AddRange(sequence);
                        }
                        catch (Exception ex)
                        {
                            PonyLog.WarnOnce("PatchToggles.Field." + field.DeclaringType.FullName + "." + field.Name,
                                $"Patch toggles: cannot inspect {field.DeclaringType.FullName}.{field.Name}: {ex.Message}");
                        }
                    }
                    for (int i = children.Count - 1; i >= 0; i--)
                        pending.Push(new PendingOperation(children[i], source));
                }
            }
            return collected;
        }

        private static void Rebuild()
        {
            List<Definition> ordered = new List<Definition>();
            Dictionary<string, Definition> byId = new Dictionary<string, Definition>(StringComparer.Ordinal);
            foreach (ModContentPack mod in LoadedModManager.RunningModsListForReading)
            {
                if (!DefinitionsByMod.TryGetValue(mod, out List<Definition> sourceDefinitions))
                    continue;
                foreach (Definition entry in sourceDefinitions)
                {
                    if (byId.TryGetValue(entry.Id, out Definition previous))
                    {
                        if (previous.DefaultState != entry.DefaultState
                            || (!string.IsNullOrEmpty(previous.Label) && !string.IsNullOrEmpty(entry.Label) && previous.Label != entry.Label)
                            || (!string.IsNullOrEmpty(previous.Description) && !string.IsNullOrEmpty(entry.Description) && previous.Description != entry.Description))
                        {
                            PonyLog.WarnOnce("PatchToggles.Duplicate." + entry.Id,
                                $"Patch toggles: conflicting metadata for {entry.Id} in {entry.Source}; using the first definition from {previous.Source}");
                        }
                        if (string.IsNullOrEmpty(previous.Label)) previous.Label = entry.Label;
                        if (string.IsNullOrEmpty(previous.Description)) previous.Description = entry.Description;
                        continue;
                    }
                    Definition copy = new Definition
                    {
                        Id = entry.Id,
                        DefaultState = entry.DefaultState,
                        Label = entry.Label,
                        Description = entry.Description,
                        Source = entry.Source
                    };
                    byId.Add(copy.Id, copy);
                    ordered.Add(copy);
                }
            }
            Dictionary<string, bool> snapshot = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (Definition entry in ordered)
                snapshot[entry.Id] = valuesBeforeApplication.TryGetValue(entry.Id, out bool value) ? value : entry.DefaultState;
            definitions = ordered;
            appliedValues = snapshot;
            version++;
        }

        private static FieldInfo[] GetChildFields(Type type)
        {
            lock (Sync)
            {
                if (ChildFields.TryGetValue(type, out FieldInfo[] cached))
                    return cached;

                List<Type> hierarchy = new List<Type>();
                for (Type current = type; current != null && typeof(GamePatchOperation).IsAssignableFrom(current);
                    current = current.BaseType)
                    hierarchy.Add(current);
                hierarchy.Reverse();

                List<FieldInfo> fields = new List<FieldInfo>();
                foreach (Type current in hierarchy)
                {
                    FieldInfo[] declared = current.GetFields(BindingFlags.Instance | BindingFlags.Public
                        | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                    Array.Sort(declared, (a, b) => a.MetadataToken.CompareTo(b.MetadataToken));
                    foreach (FieldInfo field in declared)
                        if (typeof(GamePatchOperation).IsAssignableFrom(field.FieldType)
                            || typeof(IEnumerable<GamePatchOperation>).IsAssignableFrom(field.FieldType))
                            fields.Add(field);
                }
                cached = fields.ToArray();
                ChildFields.Add(type, cached);
                return cached;
            }
        }

        internal static Dictionary<string, bool> CopyToSettings(PoniesOfTheRimSettingsData settings,
            Dictionary<string, bool> defaults, Dictionary<string, string> labels,
            Dictionary<string, string> descriptions, out int capturedVersion)
        {
            lock (Sync)
            {
                defaults.Clear();
                labels.Clear();
                descriptions.Clear();
                settings.patchToggles ??= new Dictionary<string, bool>();
                foreach (Definition entry in definitions)
                {
                    defaults[entry.Id] = entry.DefaultState;
                    labels[entry.Id] = string.IsNullOrEmpty(entry.Label) ? entry.Id : entry.Label;
                    descriptions[entry.Id] = entry.Description ?? string.Empty;
                    if (!settings.patchToggles.ContainsKey(entry.Id))
                        settings.patchToggles[entry.Id] = entry.DefaultState;
                }
                capturedVersion = version;
                return new Dictionary<string, bool>(appliedValues, StringComparer.Ordinal);
            }
        }

        internal static void Clear()
        {
            lock (Sync)
            {
                DefinitionsByMod.Clear();
                definitions = new List<Definition>();
                valuesBeforeApplication = new Dictionary<string, bool>(StringComparer.Ordinal);
                appliedValues = new Dictionary<string, bool>(StringComparer.Ordinal);
                version++;
            }
        }
    }
}