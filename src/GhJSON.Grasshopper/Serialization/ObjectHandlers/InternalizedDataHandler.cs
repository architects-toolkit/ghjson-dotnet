/*
 * GhJSON - JSON format for Grasshopper definitions
 * Copyright (C) 2026-2027 Marc Roca Musach
 *
 * Licensed under the Apache License, Version 2.0 (the "License");
 * you may not use this file except in compliance with the License.
 * You may obtain a copy of the License at
 *
 *     http://www.apache.org/licenses/LICENSE-2.0
 *
 * Unless required by applicable law or agreed to in writing, software
 * distributed under the License is distributed on an "AS IS" BASIS,
 * WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
 * See the License for the specific language governing permissions and
 * limitations under the License.
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using GhJSON.Grasshopper.Shared;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Types;
using Rhino;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for internalized (persistent) and runtime (volatile) data in parameters.
    /// </summary>
    internal sealed class InternalizedDataHandler : IObjectHandler
    {
        /// <inheritdoc/>
        public int Priority => 1000;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl => null;

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is IGH_Component || obj is IGH_Param;
        }

        /// <inheritdoc/>
        public bool CanHandle(GhJsonComponent component)
        {
            return true;
        }

        /// <inheritdoc/>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
#if DEBUG
            Debug.WriteLine($"[InternalizedDataHandler.Serialize] Serializing data for: {obj?.Name}, ObjType: {obj?.GetType().Name}");
#endif

            var options = ObjectHandlerOrchestrator.CurrentOptions;
            bool includeInternalized = options?.IncludeInternalizedData ?? true;
            bool includeRuntime = options?.IncludeRuntimeData ?? false;

            if (!includeInternalized && !includeRuntime)
            {
#if DEBUG
                Debug.WriteLine($"[InternalizedDataHandler.Serialize] SKIPPED {obj?.Name}: both IncludeInternalizedData and IncludeRuntimeData are false");
#endif
                return;
            }

            if (obj is IGH_Component comp)
            {
#if DEBUG
                Debug.WriteLine($"[InternalizedDataHandler.Serialize] Object is IGH_Component, InputCount: {comp.Params.Input.Count}, OutputCount: {comp.Params.Output.Count}, InputSettingsCount: {component.InputSettings?.Count}, OutputSettingsCount: {component.OutputSettings?.Count}");
#endif
                if (includeInternalized)
                {
                    SerializeInternalizedData(comp.Params.Input, component.InputSettings);
                }

                if (includeRuntime)
                {
                    SerializeRuntimeData(comp.Params.Output, component.OutputSettings);
                }
            }
            else if (obj is IGH_Param param)
            {
#if DEBUG
                Debug.WriteLine($"[InternalizedDataHandler.Serialize] Object is IGH_Param, DataType: {param.DataType}");
#endif

                // List is guaranteed to exist by orchestrator - find or create settings for
                // this param. The key is the same one IOIdentificationHandler emits
                // (param_{guid} fallback for unnamed params) or the lookup misses and
                // produces a duplicated settings entry.
                var outputSettings = component.OutputSettings!;
                var settingsKey = IOIdentificationHandler.ParameterSettingsName(param);
                var settings = outputSettings.FirstOrDefault(s => s.ParameterName == settingsKey);
                if (settings == null)
                {
                    settings = new GhJsonParameterSettings { ParameterName = settingsKey };
                    outputSettings.Add(settings);
                }

                if (includeInternalized)
                {
                    SerializeParamData(param, settings);
                }

                if (includeRuntime)
                {
                    SerializeParamRuntimeData(param, settings);
                }
            }
            else
            {
#if DEBUG
                Debug.WriteLine($"[InternalizedDataHandler.Serialize] SKIPPED: Object is neither IGH_Component nor IGH_Param");
#endif
            }
        }

        /// <inheritdoc/>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
#if DEBUG
            Debug.WriteLine($"[InternalizedDataHandler.Deserialize] Deserializing internalized data for: {obj?.Name}");
#endif

            if (obj is IGH_Component)
            {
                // Settings bind through the shared ParameterBinding seam: variable
                // parameter sides pair positionally after maintenance, ordinary
                // sides bind by unique exact name.
                foreach (var side in new[] { GH_ParameterSide.Input, GH_ParameterSide.Output })
                {
                    foreach (var (paramSettings, param) in HandlerExecutionContext.BindParameters(component, obj, side))
                    {
                        DeserializeParamData(paramSettings, param, component);
                    }
                }
            }
            else if (obj is IGH_Param param)
            {
                if (param is GH_Panel panel)
                {
                    DeserializePanelData(component, panel);
                }
                else
                {
                    var pairs = ParameterBinding.Bind(component.OutputSettings, new[] { param }, ordered: false);
                    foreach (var (paramSettings, boundParam) in pairs)
                    {
                        DeserializeParamData(paramSettings, boundParam, component);
                    }
                }
            }
        }

        /// <summary>
        /// Applies parameter data to a <see cref="GH_Panel"/>. Panels are not persistent
        /// parameters: their "internalized" data is the user text, which they emit as
        /// one item per line while <c>Properties.Multiline</c> is false (despite its
        /// name, "Multiline Data" collapses the whole text into a single item).
        /// Items from <c>internalizedData</c> — with <c>runtimeData</c> as a fallback,
        /// since panels have no separate persistent store — therefore map to
        /// newline-separated <see cref="GH_Panel.UserText"/>.
        /// </summary>
        /// <param name="component">The component carrying the output settings.</param>
        /// <param name="panel">The panel to configure.</param>
        private static void DeserializePanelData(GhJsonComponent component, GH_Panel panel)
        {
            var settingsList = component.OutputSettings;
            if (settingsList == null || settingsList.Count == 0)
            {
                return;
            }

            // A standalone panel exposes a single output, so prefer the name-matched
            // entry and fall back to any entry carrying data.
            var settings = settingsList.FirstOrDefault(s => s.ParameterName == panel.Name && HasData(s))
                ?? settingsList.FirstOrDefault(HasData);

            var items = CollectTextItems(settings?.InternalizedData)
                ?? CollectTextItems(settings?.RuntimeData);
            if (items == null || items.Count == 0)
            {
                return;
            }

            panel.Properties.Multiline = false;
            panel.UserText = string.Join(Environment.NewLine, items);
        }

        private static bool HasData(GhJsonParameterSettings settings)
        {
            return settings.InternalizedData?.Count > 0 || settings.RuntimeData?.Count > 0;
        }

        /// <summary>
        /// Flattens a serialized data tree into ordered text items: branches in path
        /// order, items in index order, each value resolved through the data type
        /// registry with the raw string as fallback.
        /// </summary>
        internal static List<string>? CollectTextItems(Dictionary<string, Dictionary<string, string>>? dataTree)
        {
            if (dataTree == null || dataTree.Count == 0)
            {
                return null;
            }

            var items = new List<string>();
            foreach (var pathEntry in dataTree.OrderBy(kv => ParsePathIndices(kv.Key), IndexSequenceComparer.Instance))
            {
                foreach (var item in OrderItemsByIndex(pathEntry.Value))
                {
                    var decoded = GhJsonValueCodec.Decode(item.Value);
                    items.Add(decoded.Kind switch
                    {
                        // Explicit nulls and declared losses become empty lines so
                        // the panel's line positions stay aligned with the tree.
                        GhJsonValueKind.Null or GhJsonValueKind.DeclaredLoss => string.Empty,
                        GhJsonValueKind.Value => decoded.Value switch
                        {
                            null => item.Value,
                            string s => s,
                            _ => Convert.ToString(decoded.Value, CultureInfo.InvariantCulture) ?? item.Value,
                        },
                        // Invalid tokens keep their raw text rather than guessing.
                        _ => item.Value,
                    });
                }
            }

            return items;
        }

        /// <summary>
        /// Extracts the index sequence from a data-tree path key such as "{0;2}".
        /// Equivalent to <see cref="ParsePath"/> but returns plain indices so callers
        /// that only need ordering do not construct a <see cref="GH_Path"/>.
        /// </summary>
        internal static int[] ParsePathIndices(string pathString)
        {
            if (string.IsNullOrWhiteSpace(pathString))
            {
                return new[] { 0 };
            }

            var clean = pathString.Trim('{', '}', ' ', '\t');
            var indices = new List<int>();
            foreach (var part in clean.Split(';'))
            {
                if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                {
                    indices.Add(index);
                }
            }

            return indices.Count > 0 ? indices.ToArray() : new[] { 0 };
        }

        /// <summary>
        /// Orders path index sequences lexicographically: "{0;2}" &lt; "{0;10}" &lt; "{1}".
        /// </summary>
        private sealed class IndexSequenceComparer : IComparer<int[]>
        {
            internal static readonly IndexSequenceComparer Instance = new IndexSequenceComparer();

            public int Compare(int[]? x, int[]? y)
            {
                var xLength = x?.Length ?? 0;
                var yLength = y?.Length ?? 0;
                var count = Math.Min(xLength, yLength);
                for (var i = 0; i < count; i++)
                {
                    var comparison = x![i].CompareTo(y![i]);
                    if (comparison != 0)
                    {
                        return comparison;
                    }
                }

                return xLength.CompareTo(yLength);
            }
        }

        /// <summary>
        /// Applies the persistent (internalized) data declared by <paramref name="settings"/>
        /// to a parameter on the live canvas. Executes on the Rhino UI thread. Callers are
        /// responsible for recording undo, expiring downstream objects, and triggering a
        /// recompute or redraw afterwards.
        /// </summary>
        /// <param name="param">The live parameter to mutate.</param>
        /// <param name="settings">The parameter settings; only <see cref="GhJsonParameterSettings.InternalizedData"/> is applied.</param>
        /// <param name="diagnostics">Optional collection that receives the typed diagnostics produced while decoding.</param>
        /// <returns><c>true</c> if the persistent data was replaced; <c>false</c> otherwise.</returns>
        internal static bool ApplyParamData(
            IGH_Param param,
            GhJsonParameterSettings settings,
            ICollection<GhJsonOperationDiagnostic>? diagnostics = null)
        {
            var applied = false;
            UiThreadDispatcher.RunAndWait(() =>
            {
                var ambient = HandlerExecutionContext.Current;
                var diagnosticStart = ambient?.Diagnostics.Count ?? 0;
                HandlerExecutionContext? owned = null;
                if (ambient == null)
                {
                    owned = HandlerExecutionContext.Begin(null, null);
                }

                try
                {
                    applied = DeserializeParamData(settings, param, null);
                }
                finally
                {
                    owned?.Dispose();
                }

                if (diagnostics != null)
                {
                    var source = ambient ?? owned;
                    if (source != null)
                    {
                        for (var i = diagnosticStart; i < source.Diagnostics.Count; i++)
                        {
                            diagnostics.Add(source.Diagnostics[i]);
                        }
                    }
                }
            });
            return applied;
        }

        /// <summary>
        /// Rebuilds a parameter's persistent data tree from the serialized
        /// <see cref="GhJsonParameterSettings.InternalizedData"/> map. Every slot
        /// decodes through <see cref="GhJsonValueCodec"/> and is placed at its
        /// declared item index via <c>GH_Structure.Insert</c>, so explicit
        /// <c>null:</c> markers, declared losses, sparse indexes, and failed
        /// conversions all preserve position instead of shifting data. The whole
        /// replacement structure is built before <c>SetPersistentData</c> runs:
        /// when any slot is malformed or cannot be appended, the import fails
        /// with a location diagnostic and the parameter keeps its previous data.
        /// </summary>
        /// <param name="settings">The parameter settings carrying the data tree.</param>
        /// <param name="param">The live parameter to mutate.</param>
        /// <param name="component">The owning component for diagnostic attribution, when known.</param>
        /// <returns><c>true</c> when the persistent data was replaced.</returns>
        internal static bool DeserializeParamData(
            GhJsonParameterSettings settings,
            IGH_Param param,
            GhJsonComponent? component = null)
        {
            if (settings?.InternalizedData == null || settings.InternalizedData.Count == 0 || param == null)
            {
                return false;
            }

            var persistentParamBaseType = GooFactory.FindGenericBaseType(param.GetType(), typeof(global::Grasshopper.Kernel.GH_PersistentParam<>));
            if (persistentParamBaseType == null)
            {
                return false;
            }

            var gooType = persistentParamBaseType.GetGenericArguments()[0];
            var structureType = typeof(GH_Structure<>).MakeGenericType(gooType);

            var insertMethod = structureType.GetMethod("Insert", new[] { gooType, typeof(GH_Path), typeof(int) });
            var setPersistentDataMethod = param.GetType().GetMethod(
                "SetPersistentData",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { structureType },
                null);
            if (insertMethod == null || setPersistentDataMethod == null)
            {
                return false;
            }

            var structure = Activator.CreateInstance(structureType);
            if (structure == null)
            {
                return false;
            }

            var failures = new List<string>();
            foreach (var pathEntry in settings.InternalizedData
                         .OrderBy(kv => ParsePathIndices(kv.Key), IndexSequenceComparer.Instance))
            {
                var path = ParsePath(pathEntry.Key);
                foreach (var item in OrderItemsByIndex(pathEntry.Value))
                {
                    var index = ExtractItemIndex(item.Key);
                    if (index == int.MaxValue || index < 0)
                    {
                        failures.Add($"'{item.Key}' does not declare a valid item index.");
                        continue;
                    }

                    var decoded = GhJsonValueCodec.Decode(item.Value);
                    object? goo = null;
                    var placeable = true;
                    switch (decoded.Kind)
                    {
                        case GhJsonValueKind.Null:
                            // Explicit null slot: a real null keeps the index.
                            break;
                        case GhJsonValueKind.DeclaredLoss:
                            HandlerExecutionContext.Report(
                                component,
                                GhJsonDiagnosticSeverity.Warning,
                                "data.declared-loss",
                                $"Parameter '{param.Name}' item '{item.Key}' declared a lost value ({decoded.Detail}); restored as an empty slot.");
                            break;
                        case GhJsonValueKind.Invalid:
                            failures.Add($"'{item.Key}': {decoded.Detail}");
                            placeable = false;
                            break;
                        case GhJsonValueKind.Value:
                            goo = GooFactory.Create(gooType, decoded.Value);
                            if (goo == null)
                            {
                                var detail = decoded.Value is Guid
                                    ? $"referenced object '{decoded.Value}' is session-local and was not restored"
                                    : $"value '{item.Value}' could not be converted to {gooType.Name}";
                                HandlerExecutionContext.Report(
                                    component,
                                    GhJsonDiagnosticSeverity.Warning,
                                    "data.value-unconvertible",
                                    $"Parameter '{param.Name}' item '{item.Key}': {detail}; restored as an empty slot.");
                            }

                            break;
                    }

                    if (!placeable)
                    {
                        continue;
                    }

                    try
                    {
                        insertMethod.Invoke(structure, new object?[] { goo, path, index });
                    }
                    catch (Exception ex)
                    {
                        failures.Add($"'{item.Key}': could not be placed at index {index} ({ex.Message}).");
                    }
                }
            }

            if (failures.Count > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Error,
                    "data.import-failed",
                    $"Parameter '{param.Name}' internalized data was not applied: {string.Join(" ", failures)}");
                return false;
            }

            try
            {
                setPersistentDataMethod.Invoke(param, new object?[] { structure });
            }
            catch (Exception ex)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Error,
                    "data.import-failed",
                    $"Parameter '{param.Name}' internalized data could not be applied: {ex.Message}");
                return false;
            }

            return true;
        }

        private static IEnumerable<KeyValuePair<string, string>> OrderItemsByIndex(Dictionary<string, string> items)
        {
            if (items == null || items.Count == 0)
            {
                return Array.Empty<KeyValuePair<string, string>>();
            }

            return items.OrderBy(kv => ExtractItemIndex(kv.Key));
        }

        private static int ExtractItemIndex(string itemKey)
        {
            if (string.IsNullOrWhiteSpace(itemKey))
            {
                return int.MaxValue;
            }

            var openParen = itemKey.LastIndexOf('(');
            var closeParen = itemKey.LastIndexOf(')');
            if (openParen >= 0 && closeParen > openParen)
            {
                var indexStr = itemKey.Substring(openParen + 1, closeParen - openParen - 1);
                if (int.TryParse(indexStr, out var index))
                {
                    return index;
                }
            }

            return int.MaxValue;
        }

        private static GH_Path ParsePath(string pathString)
        {
            if (string.IsNullOrWhiteSpace(pathString))
            {
                return new GH_Path(0);
            }

            // Strip parentheses if present: "{0;1}" -> "0;1"
            var clean = pathString.Trim('{', '}', ' ', '\t');
            if (string.IsNullOrWhiteSpace(clean))
            {
                return new GH_Path(0);
            }

            var parts = clean.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
            var indices = new List<int>();
            foreach (var part in parts)
            {
                if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
                {
                    indices.Add(index);
                }
            }

            return indices.Count > 0 ? new GH_Path(indices.ToArray()) : new GH_Path(0);
        }


        private static void SerializeInternalizedData(
            IList<IGH_Param> parameters,
            List<GhJsonParameterSettings>? settings)
        {
            if (parameters == null || settings == null)
            {
                return;
            }

            // IOIdentificationHandler creates settings in parameter order
            // Simple index matching is sufficient
            int count = Math.Min(parameters.Count, settings.Count);
            for (int i = 0; i < count; i++)
            {
                SerializeParamData(parameters[i], settings[i]);
            }
        }

        private static void SerializeRuntimeData(
            IList<IGH_Param> parameters,
            List<GhJsonParameterSettings>? settings)
        {
            if (parameters == null || settings == null)
            {
                return;
            }

            int count = Math.Min(parameters.Count, settings.Count);
            for (int i = 0; i < count; i++)
            {
                SerializeParamRuntimeData(parameters[i], settings[i]);
            }
        }

        private static void SerializeParamData(IGH_Param param, GhJsonParameterSettings settings)
        {
#if DEBUG
            Debug.WriteLine($"[InternalizedDataHandler.SerializeParamData] Checking param: {param.Name}, DataType: {param.DataType}");
#endif

            if (param.DataType != GH_ParamData.local)
            {
#if DEBUG
                Debug.WriteLine($"[InternalizedDataHandler.SerializeParamData] SKIPPED {param.Name}: DataType is {param.DataType} (not local)");
#endif
                return; // No persistent data
            }

            var persistentData = GetPersistentDataStructure(param);
            if (persistentData == null)
            {
                return;
            }

            var dataTree = SerializeStructureData(persistentData);
            if (dataTree.Count > 0)
            {
                settings.InternalizedData = dataTree;
#if DEBUG
                Debug.WriteLine($"[InternalizedDataHandler.SerializeParamData] SUCCESS: Serialized {dataTree.Count} paths for {param.Name}");
#endif
            }
        }

        private static void SerializeParamRuntimeData(IGH_Param param, GhJsonParameterSettings settings)
        {
#if DEBUG
            Debug.WriteLine($"[InternalizedDataHandler.SerializeParamRuntimeData] Checking param: {param.Name}");
#endif

            try
            {
                var volatileData = param.VolatileData as IGH_Structure;
                if (volatileData == null || volatileData.IsEmpty)
                {
#if DEBUG
                    Debug.WriteLine($"[InternalizedDataHandler.SerializeParamRuntimeData] SKIPPED {param.Name}: volatile data is null or empty");
#endif
                    return;
                }

                var dataTree = SerializeStructureData(volatileData);
                if (dataTree.Count > 0)
                {
                    settings.RuntimeData = dataTree;
#if DEBUG
                    Debug.WriteLine($"[InternalizedDataHandler.SerializeParamRuntimeData] SUCCESS: Serialized {dataTree.Count} paths for {param.Name}");
#endif
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[InternalizedDataHandler.SerializeParamRuntimeData] Error reading volatile data for {param.Name}: {ex.Message}");
            }
        }

        private static IGH_Structure? GetPersistentDataStructure(IGH_Param param)
        {
            // Access PersistentData via reflection (it's on GH_PersistentParam<T>, not IGH_Param)
            var persistentDataProperty = ReflectionCache.GetProperty(param.GetType(), "PersistentData");
            if (persistentDataProperty == null)
            {
#if DEBUG
                Debug.WriteLine($"[InternalizedDataHandler.GetPersistentDataStructure] SKIPPED {param.Name}: PersistentData property not found on {param.GetType().FullName}");
#endif
                return null;
            }

            var persistentData = persistentDataProperty.GetValue(param) as IGH_Structure;
            if (persistentData == null)
            {
#if DEBUG
                Debug.WriteLine($"[InternalizedDataHandler.GetPersistentDataStructure] SKIPPED {param.Name}: persistentData is null");
#endif
                return null;
            }

            if (persistentData.IsEmpty)
            {
#if DEBUG
                Debug.WriteLine($"[InternalizedDataHandler.GetPersistentDataStructure] SKIPPED {param.Name}: persistentData is empty");
#endif
                return null;
            }

            return persistentData;
        }

        private static Dictionary<string, Dictionary<string, string>> SerializeStructureData(IGH_Structure structure)
        {
            var dataTree = new Dictionary<string, Dictionary<string, string>>();

            foreach (var path in structure.Paths)
            {
                var branch = structure.get_Branch(path);
                if (branch == null || branch.Count == 0)
                {
                    continue;
                }

                var pathKey = path.ToString();
                var branchData = new Dictionary<string, string>();

                for (var i = 0; i < branch.Count; i++)
                {
                    var itemKey = $"{pathKey}({i})";
                    var goo = branch[i] as IGH_Goo;

                    if (goo == null)
                    {
                        // Explicit null item: preserves the index instead of
                        // silently shifting the remaining items.
                        branchData[itemKey] = "null:";
                        continue;
                    }

                    // Referenced Rhino geometry is checked before ScriptVariable:
                    // such goos may still expose a script value, but the slot is
                    // fed by a live document object whose identity cannot be
                    // re-resolved, so the loss is declared up front. The
                    // session-local reference id is deliberately not emitted.
                    if (goo is IGH_GeometricGoo geometricGoo && geometricGoo.IsReferencedGeometry)
                    {
                        branchData[itemKey] = $"unhandled:{goo.GetType().FullName}:Referenced Rhino geometry";
                        continue;
                    }

                    var scriptVar = goo.ScriptVariable();
                    if (scriptVar == null)
                    {
                        // A live goo with no script value is a declared loss of
                        // the goo's own CLR type, not an empty slot.
                        branchData[itemKey] = $"unhandled:{goo.GetType().FullName}";
                        continue;
                    }

                    var serialized = DataTypeRegistry.Serialize(scriptVar);
                    if (!string.IsNullOrEmpty(serialized))
                    {
                        branchData[itemKey] = serialized;
                    }
                    else
                    {
                        // Declared-loss marker: record the CLR type (plus a short
                        // summary when the value offers a useful one) instead of a
                        // text: cast that would restore as a string and poison the
                        // parameter.
                        branchData[itemKey] = $"unhandled:{scriptVar.GetType().FullName}{SummarySuffix(scriptVar)}";
                    }
                }

                if (branchData.Count > 0)
                {
                    dataTree[pathKey] = branchData;
                }
            }

            return dataTree;
        }

        /// <summary>
        /// Builds the optional summary segment of an <c>unhandled:</c> item:
        /// a single-line, separator-free, length-capped <see cref="object.ToString"/>
        /// when it carries more information than the bare type name.
        /// </summary>
        private static string SummarySuffix(object value)
        {
            try
            {
                var text = value.ToString();
                if (string.IsNullOrWhiteSpace(text) || text == value.GetType().FullName)
                {
                    return string.Empty;
                }

                var builder = new System.Text.StringBuilder(text.Length);
                foreach (var c in text)
                {
                    builder.Append(c == ':' || c == ';' || char.IsControl(c) ? ' ' : c);
                }

                var clean = builder.ToString().Trim();
                if (clean.Length > 120)
                {
                    clean = clean.Substring(0, 120);
                }

                return clean.Length > 0 ? $":{clean}" : string.Empty;
            }
            catch
            {
                return string.Empty;
            }
        }
    }
}
