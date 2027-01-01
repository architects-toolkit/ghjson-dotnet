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
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using Grasshopper.Kernel;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the Octopus multi-objective solver component
    /// (<c>Octopus.OctopusOriginal.OctopusOriginalComponent</c>, componentGuid
    /// <c>f0913905-0d71-4c22-b63d-60d6e6cf4cf6</c>). Captures the component's
    /// wire-less links (<c>Inputs</c>/<c>Output</c> — ordered instance-GUID
    /// lists of genome and objective params), the per-parameter wrapper
    /// settings (<c>ga.Inputs</c>/<c>ga.Outputs</c>) and the persistent GA
    /// solver settings under <c>octopus.solver</c>.
    /// <para>
    /// The plugin is not a compile-time reference and its GA object graph
    /// persists natively as a BinaryFormatter blob (<c>gaByteArr</c>) — opaque
    /// and run-data-heavy — so this handler projects the verified persistent
    /// contract instead: solver/scalar settings, objective axis/visibility
    /// flags, genome slider bounds. Solver run data (populations, archives,
    /// history, meshes) is intentionally not captured.
    /// </para>
    /// <para>
    /// Several wrapper setters (<c>CheckMax</c>, <c>maxVal</c>, <c>Modify</c>,
    /// <c>ShowOnAxe*</c>) dereference a null <c>MainViewModel1</c> on a detached
    /// GA, so restore writes their <c>m_*</c> backing fields — the same pattern
    /// the digit scroller uses for <c>m_currentValue</c>. Everything applies in
    /// the late <see cref="IDocumentLinkHandler"/> pass because genome wrapper
    /// constructors require the resolved parameter objects.
    /// </para>
    /// </summary>
    internal sealed class OctopusHandler : IObjectHandler, IDocumentLinkHandler
    {
        /// <summary>The verified component GUID of <c>OctopusOriginalComponent</c>.</summary>
        internal static readonly Guid OctopusGuid = new Guid("f0913905-0d71-4c22-b63d-60d6e6cf4cf6");

        private static readonly Dictionary<Type, Surface?> SurfaceCache = new Dictionary<Type, Surface?>();

        /// <summary>
        /// The verified persistent GA scalar whitelist:
        /// <c>(json key, member name, expected CLR type)</c>. Run data,
        /// display-only flags and derived counters are excluded.
        /// </summary>
        private static readonly (string Key, string Member, Type Type)[] GaSettingsWhitelist =
        {
            ("gaType", "GAtype", typeof(int)),
            ("fitnessType", "fitnessType", typeof(int)),
            ("hypeMatingType", "HypeMatingType", typeof(int)),
            ("problemType", "ProblemType", typeof(int)),
            ("bound", "bound", typeof(double)),
            ("nrOfSamples", "nrOfSamples", typeof(int)),
            ("populationSize", "PopulationSize", typeof(int)),
            ("archiveSize", "ArchiveSize", typeof(int)),
            ("generations", "Generations", typeof(int)),
            ("crossoverRate", "CrossoverRate", typeof(double)),
            ("elitism", "Elitism", typeof(double)),
            ("mutationRate", "MutationRate", typeof(double)),
            ("mutationProbability", "MutationProbability", typeof(double)),
            ("mutationType", "MutationType", typeof(int)),
            ("etaMutation", "eta_mutation", typeof(double)),
            ("etaRecombination", "eta_recombination", typeof(double)),
            ("individualMutationProbability", "individual_mutation_probability", typeof(double)),
            ("individualRecombinationProbability", "individual_recombination_probability", typeof(double)),
            ("variableMutationProbability", "variable_mutation_probability", typeof(double)),
            ("variableRecombinationProbability", "variable_recombination_probability", typeof(double)),
            ("variableSwapProbability", "variable_swap_probability", typeof(double)),
            ("useSymmetricRecombination", "use_symmetric_recombination", typeof(int)),
            ("tournamentSize", "TournamentSize", typeof(int)),
            ("timeLimitPerSolution", "timeLimitPerSolution", typeof(int)),
            ("updateInterval", "UpdateInterval", typeof(double)),
            ("keepExtremes", "KeepExtremes", typeof(bool)),
            ("dynamicSeeding", "DynamicSeeding", typeof(bool)),
            ("diversifyParameters", "DiversifyParameters", typeof(bool)),
            ("autoAdaptR", "AutoAdaptR", typeof(bool)),
            ("baFastTruncation", "BAfastTruncation", typeof(bool)),
            ("fillByRandomTries", "fillByRandomTries", typeof(bool)),
            ("singleStepping", "SingleStepping", typeof(bool)),
            ("runWithinNetwork", "runWithinNetwork", typeof(bool)),
            ("connectionCheck", "connectionCheck", typeof(bool)),
            ("minimizeRhinoOnStart", "minimizeRhinoOnStart", typeof(bool)),
            ("modifyViewportBkgrd", "ModifyViewportBkgrd", typeof(bool)),
            ("weightPrefered", "WeightPrefered", typeof(double)),
            ("discrepancyFactor", "discrepancyFactor", typeof(double)),
            ("sensitivityFrom", "SensitivityFrom", typeof(int)),
            ("sensitivityTo", "SensitivityTo", typeof(int)),
            ("recordHistoryInterval", "recordHistoryInterval", typeof(int)),
            ("writeHistoryInterval", "writeHistoryInterval", typeof(int)),
            ("noOfHistorySolutions", "NoOfHistorySolutions", typeof(int)),
            ("historyDirectory", "historyDirectory", typeof(string)),
            ("exportFrom", "ExportFrom", typeof(int)),
            ("exportTo", "ExportTo", typeof(int)),
            ("exportFront", "ExportFront", typeof(bool)),
            ("exportGeneration", "ExportGeneration", typeof(bool)),
            ("exportNonFront", "ExportNonFront", typeof(bool)),
            ("exportObjectives", "ExportObjectives", typeof(bool)),
            ("exportParameters", "ExportParameters", typeof(bool)),
            ("archiveFromJustParetosWithTruncation", "m_archiveFromJustParetosWithTruncation", typeof(int)),
            ("archiveFromParetosPlusFittestAdded", "m_archiveFromParetosPlusFittestAdded", typeof(int)),
        };

        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/octopus.solver.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "octopus.solver";

        /// <inheritdoc/>
        public Guid ComponentGuid => OctopusGuid;

        /// <inheritdoc/>
        public string ComponentName => "Octopus";

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj?.ComponentGuid == OctopusGuid;
        }

        /// <inheritdoc/>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            var surface = ResolveSurface(obj);
            if (surface == null)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "octopus.unverified-surface",
                    $"Component '{obj?.Name}' is an Octopus solver but its reflection surface does not match the verified contract; state was not captured.");
                return;
            }

            var extension = new JObject
            {
                ["genomes"] = GuidListToArray(surface.Inputs.GetValue(obj) as IEnumerable),
                ["objectives"] = GuidListToArray(surface.Output.GetValue(obj) as IEnumerable),
            };

            var ga = surface.GaField.GetValue(obj);
            if (ga != null)
            {
                extension["settings"] = CaptureSettings(ga, surface);
                extension["genomeSettings"] = CaptureGenomeWrappers(ga, surface);
                extension["objectiveSettings"] = CaptureObjectiveWrappers(ga, surface);
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[this.ExtensionKey] = extension;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Everything (links, GA construction, wrapper lists, scalar settings)
        /// applies in the late <see cref="ApplyDocumentLinks"/> pass — genome
        /// wrapper constructors require the resolved parameter objects.
        /// </remarks>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Rewrites GUID links to document-local component ids: the
        /// <c>genomes</c>/<c>objectives</c> arrays and the <c>id</c> keys inside
        /// <c>genomeSettings</c>/<c>objectiveSettings</c> entries. Unresolvable
        /// links are dropped (or nulled) with a capture warning.
        /// </remarks>
        public void ConvertLinkGuidsToIds(GhJsonComponent component, IReadOnlyDictionary<Guid, int> guidToId)
        {
            if (component.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData))
            {
                return;
            }

            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                return;
            }

            var dropped = 0;
            dropped += ConvertGuidArray(payload, "genomes", guidToId);
            dropped += ConvertGuidArray(payload, "objectives", guidToId);
            dropped += ConvertIdKeys(payload, "genomeSettings", guidToId);
            dropped += ConvertIdKeys(payload, "objectiveSettings", guidToId);

            if (dropped > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "octopus.unresolved-link",
                    $"Component '{component.Name}' references {dropped} genome/objective object(s) outside the captured set; the link(s) were dropped.");
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Applies the captured contract in order: <c>genomes</c>/<c>objectives</c>
        /// id lists → the component's <c>Inputs</c>/<c>Output</c> GUID lists;
        /// then, when <c>settings</c>/<c>genomeSettings</c>/<c>objectiveSettings</c>
        /// are present, a detached <c>GA</c> is built, populated and assigned to
        /// the component's <c>ga</c> field (<c>owner_</c> points back at the
        /// component). Missing keys leave the corresponding native state
        /// untouched, so a links-only payload never resets a live GA.
        /// </remarks>
        public void ApplyDocumentLinks(GhJsonComponent component, IGH_DocumentObject obj, IReadOnlyDictionary<int, IGH_DocumentObject> idToObject)
        {
            if (component?.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData))
            {
                return;
            }

            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                return;
            }

            var surface = ResolveSurface(obj);
            if (surface == null)
            {
                return;
            }

            var droppedLinks = 0;
            droppedLinks += ApplyGuidList(payload, "genomes", surface.Inputs, obj, idToObject);
            droppedLinks += ApplyGuidList(payload, "objectives", surface.Output, obj, idToObject);

            var hasGaState =
                payload["settings"] != null ||
                payload["genomeSettings"] is JArray ||
                payload["objectiveSettings"] is JArray;
            if (!hasGaState)
            {
                if (droppedLinks > 0)
                {
                    ReportUnresolvedLinks(component, obj, droppedLinks);
                }

                return;
            }

            if (!TryValidateGaState(payload, out var error))
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "octopus.invalid-state",
                    $"Component '{obj.Name}' octopus GA state was not applied: {error}.");
                return;
            }

            try
            {
                var ga = BuildGa(obj, payload, surface, idToObject, ref droppedLinks);
                surface.GaField.SetValue(obj, ga);
            }
            catch (Exception ex)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "octopus.invalid-state",
                    $"Component '{obj.Name}' octopus GA state was not applied: build failed ({ex.Message}).");
                return;
            }

            if (droppedLinks > 0)
            {
                ReportUnresolvedLinks(component, obj, droppedLinks);
            }
        }

        // ─────────────────────────── capture ───────────────────────────

        private static JArray GuidListToArray(IEnumerable? list)
        {
            var array = new JArray();
            if (list != null)
            {
                foreach (var item in list)
                {
                    array.Add(item?.ToString());
                }
            }

            return array;
        }

        private static JObject CaptureSettings(object ga, Surface surface)
        {
            var settings = new JObject();
            foreach (var (key, accessor) in surface.SettingAccessors)
            {
                var value = accessor.Get(ga);
                if (value == null)
                {
                    continue;
                }

                settings[key] = value switch
                {
                    int i => new JValue(i),
                    double d => new JValue(d),
                    bool b => new JValue(b),
                    string s => new JValue(s),
                    _ => null,
                };
            }

            return settings;
        }

        private static JArray CaptureGenomeWrappers(object ga, Surface surface)
        {
            var array = new JArray();
            if (surface.GaInputs.GetValue(ga) is not IEnumerable list)
            {
                return array;
            }

            foreach (var item in list)
            {
                if (item == null)
                {
                    continue;
                }

                array.Add(new JObject
                {
                    ["id"] = ((Guid)surface.GenomeId.GetValue(item)!).ToString(),
                    ["paramType"] = (int)surface.GenomeParamType.GetValue(item)!,
                    ["poolIndex"] = (int)surface.GenomePoolIndex.GetValue(item)!,
                    ["name"] = surface.GenomeName.GetValue(item)?.ToString(),
                    ["modify"] = (bool)surface.GenomeModify.GetValue(item)!,
                    ["minSlider"] = (double)surface.GenomeMinSlider.GetValue(item)!,
                    ["maxSlider"] = (double)surface.GenomeMaxSlider.GetValue(item)!,
                    ["minSliderSet"] = (double)surface.GenomeMinSliderSet.GetValue(item)!,
                    ["maxSliderSet"] = (double)surface.GenomeMaxSliderSet.GetValue(item)!,
                    ["value"] = (double)surface.GenomeValue.GetValue(item)!,
                });
            }

            return array;
        }

        private static JArray CaptureObjectiveWrappers(object ga, Surface surface)
        {
            var array = new JArray();
            if (surface.GaOutputs.GetValue(ga) is not IEnumerable list)
            {
                return array;
            }

            foreach (var item in list)
            {
                if (item == null)
                {
                    continue;
                }

                var id = (Guid)surface.ObjectiveId.GetValue(item)!;
                array.Add(new JObject
                {
                    ["id"] = id != Guid.Empty ? new JValue(id.ToString()) : JValue.CreateNull(),
                    ["objType"] = surface.ObjectiveObjType.GetValue(item)?.ToString(),
                    ["name"] = surface.ObjectiveName.GetValue(item)?.ToString(),
                    ["givenName"] = surface.ObjectiveGivenNameField.GetValue(item)?.ToString(),
                    ["listIndex"] = (int)surface.ObjectiveListIndex.GetValue(item)!,
                    ["canvasName"] = surface.ObjectiveCanvasName.GetValue(item)?.ToString(),
                    ["checkMax"] = (bool)surface.ObjectiveCheckMaxField.GetValue(item)!,
                    ["maxVal"] = (double)surface.ObjectiveMaxValField.GetValue(item)!,
                    ["forceDiversity"] = (bool)surface.ObjectiveForceDiversity.GetValue(item)!,
                    ["modify"] = (bool)surface.ObjectiveModifyField.GetValue(item)!,
                    ["showOnAxes"] = new JArray(
                        surface.ObjectiveShowOnAxeFields.Select(f => (bool)f.GetValue(item)!)),
                });
            }

            return array;
        }

        // ─────────────────────────── link pass ───────────────────────────

        private static int ConvertGuidArray(JObject payload, string key, IReadOnlyDictionary<Guid, int> guidToId)
        {
            if (payload[key] is not JArray array)
            {
                return 0;
            }

            var dropped = 0;
            var ids = new JArray();
            foreach (var token in array)
            {
                if (token is JValue { Type: JTokenType.String } text &&
                    Guid.TryParse(text.Value as string, out var guid) &&
                    guidToId.TryGetValue(guid, out var id))
                {
                    ids.Add(id);
                }
                else
                {
                    dropped++;
                }
            }

            payload[key] = ids;
            return dropped;
        }

        /// <summary>
        /// Rewrites the <c>id</c> key inside each entry of a settings array:
        /// guid → numeric id, unresolved → null (a null id is already the
        /// pseudo-objective marker for objectives, and a dropped link for
        /// genomes).
        /// </summary>
        private static int ConvertIdKeys(JObject payload, string key, IReadOnlyDictionary<Guid, int> guidToId)
        {
            if (payload[key] is not JArray entries)
            {
                return 0;
            }

            var dropped = 0;
            foreach (var entry in entries.OfType<JObject>())
            {
                if (entry["id"] is JValue { Type: JTokenType.String } idToken &&
                    idToken.Value is string text)
                {
                    if (Guid.TryParse(text, out var guid) && guidToId.TryGetValue(guid, out var id))
                    {
                        entry["id"] = id;
                    }
                    else
                    {
                        entry["id"] = JValue.CreateNull();
                        dropped++;
                    }
                }
            }

            return dropped;
        }

        private static int ApplyGuidList(
            JObject payload,
            string key,
            PropertyInfo listProp,
            IGH_DocumentObject obj,
            IReadOnlyDictionary<int, IGH_DocumentObject> idToObject)
        {
            if (payload[key] is not JArray array ||
                listProp.GetValue(obj) is not IList list)
            {
                return 0;
            }

            var resolved = new List<Guid>();
            var dropped = 0;
            foreach (var token in array)
            {
                if (token is JValue { Type: JTokenType.Integer } idToken &&
                    idToObject.TryGetValue((int)idToken.Value<long>(), out var target))
                {
                    resolved.Add(target.InstanceGuid);
                }
                else
                {
                    dropped++;
                }
            }

            list.Clear();
            foreach (var guid in resolved)
            {
                list.Add(guid);
            }

            return dropped;
        }

        // ─────────────────────────── GA build ───────────────────────────

        private static bool TryValidateGaState(JObject payload, out string? error)
        {
            error = null;

            if (payload["settings"] != null && payload["settings"] is not JObject)
            {
                error = "'settings' must be an object.";
                return false;
            }

            if (payload["genomeSettings"] != null &&
                (payload["genomeSettings"] is not JArray genomes ||
                 genomes.Any(e => e is not JObject)))
            {
                error = "'genomeSettings' must be an array of objects.";
                return false;
            }

            if (payload["objectiveSettings"] != null &&
                (payload["objectiveSettings"] is not JArray objectives ||
                 objectives.Any(e => e is not JObject)))
            {
                error = "'objectiveSettings' must be an array of objects.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Builds a detached GA: constructs via the parameterless ctor, wires
        /// <c>owner_</c>, applies the scalar whitelist, then rebuilds the
        /// wrapper lists through their verified constructors.
        /// </summary>
        private static object BuildGa(
            IGH_DocumentObject obj,
            JObject payload,
            Surface surface,
            IReadOnlyDictionary<int, IGH_DocumentObject> idToObject,
            ref int droppedLinks)
        {
            var ga = surface.GaCtor.Invoke(Array.Empty<object>());
            surface.OwnerField.SetValue(ga, obj);

            if (payload["settings"] is JObject settings)
            {
                ApplySettings(ga, settings, surface);
            }

            if (payload["genomeSettings"] is JArray genomes &&
                surface.GaInputs.GetValue(ga) is IList genomeList)
            {
                foreach (var entry in genomes.OfType<JObject>())
                {
                    var wrapper = BuildGenomeWrapper(entry, ga, surface, idToObject, ref droppedLinks);
                    if (wrapper != null)
                    {
                        genomeList.Add(wrapper);
                    }
                }
            }

            if (payload["objectiveSettings"] is JArray objectives &&
                surface.GaOutputs.GetValue(ga) is IList objectiveList)
            {
                foreach (var entry in objectives.OfType<JObject>())
                {
                    objectiveList.Add(BuildObjectiveWrapper(entry, ga, surface, idToObject, ref droppedLinks));
                }
            }

            return ga;
        }

        private static void ApplySettings(object ga, JObject settings, Surface surface)
        {
            foreach (var (key, accessor) in surface.SettingAccessors)
            {
                var token = settings[key];
                if (token == null)
                {
                    continue;
                }

                object? value = null;
                var ok = false;
                if (accessor.Type == typeof(int) && token is JValue { Type: JTokenType.Integer } intToken)
                {
                    var raw = intToken.Value<long>();
                    if (raw >= int.MinValue && raw <= int.MaxValue)
                    {
                        value = (int)raw;
                        ok = true;
                    }
                }
                else if (accessor.Type == typeof(double) &&
                    token is JValue { Type: JTokenType.Float or JTokenType.Integer } dblToken)
                {
                    var d = dblToken.Value<double>();
                    if (double.IsFinite(d))
                    {
                        value = d;
                        ok = true;
                    }
                }
                else if (accessor.Type == typeof(bool) && token is JValue { Type: JTokenType.Boolean } boolToken)
                {
                    value = boolToken.Value<bool>();
                    ok = true;
                }
                else if (accessor.Type == typeof(string) && token is JValue { Type: JTokenType.String } strToken)
                {
                    value = strToken.Value<string>();
                    ok = true;
                }

                if (!ok)
                {
                    throw new System.IO.InvalidDataException($"'settings.{key}' has an unexpected type for member '{accessor.Name}'.");
                }

                accessor.Set(ga, value!);
            }
        }

        /// <summary>
        /// Builds one genome wrapper through its verified 8-argument ctor,
        /// then applies the Set/Modify props. Unresolvable ids skip the entry
        /// (the ctor requires the live parameter object).
        /// </summary>
        private static object? BuildGenomeWrapper(
            JObject entry,
            object ga,
            Surface surface,
            IReadOnlyDictionary<int, IGH_DocumentObject> idToObject,
            ref int droppedLinks)
        {
            IGH_DocumentObject? target = null;
            var id = entry["id"];
            if (id is JValue { Type: JTokenType.Integer } idToken)
            {
                if (!idToObject.TryGetValue((int)idToken.Value<long>(), out target))
                {
                    droppedLinks++;
                    return null;
                }
            }
            else
            {
                droppedLinks++;
                return null;
            }

            var wrapper = surface.GenomeCtor.Invoke(new object[]
            {
                ReadInt(entry["paramType"], 0),
                ReadInt(entry["poolIndex"], -1),
                target!,
                target!.InstanceGuid,
                ReadString(entry["name"], string.Empty),
                ReadDouble(entry["minSlider"], 0),
                ReadDouble(entry["maxSlider"], 0),
                ReadDouble(entry["value"], 0),
            });

            if (entry["minSliderSet"] is JValue { Type: JTokenType.Float or JTokenType.Integer } minSet)
            {
                surface.GenomeMinSliderSet.SetValue(wrapper, minSet.Value<double>());
            }

            if (entry["maxSliderSet"] is JValue { Type: JTokenType.Float or JTokenType.Integer } maxSet)
            {
                surface.GenomeMaxSliderSet.SetValue(wrapper, maxSet.Value<double>());
            }

            if (entry["modify"] is JValue { Type: JTokenType.Boolean } modify)
            {
                surface.GenomeModify.SetValue(wrapper, modify.Value<bool>());
            }

            return wrapper;
        }

        /// <summary>
        /// Builds one objective wrapper through its verified 4-argument ctor,
        /// then applies auto-props and — to avoid the side-effecting setters —
        /// writes the <c>m_*</c> backing fields directly.
        /// </summary>
        private static object BuildObjectiveWrapper(
            JObject entry,
            object ga,
            Surface surface,
            IReadOnlyDictionary<int, IGH_DocumentObject> idToObject,
            ref int droppedLinks)
        {
            var id = Guid.Empty;
            if (entry["id"] is JValue { Type: JTokenType.Integer } idToken)
            {
                if (idToObject.TryGetValue((int)idToken.Value<long>(), out var target))
                {
                    id = target.InstanceGuid;
                }
                else
                {
                    droppedLinks++;
                }
            }

            var name = ReadString(entry["name"], string.Empty);
            var wrapper = surface.ObjectiveCtor.Invoke(new object[]
            {
                id,
                name,
                ReadInt(entry["listIndex"], 0),
                ga,
            });

            if (entry["objType"] is JValue { Type: JTokenType.String } objTypeToken &&
                objTypeToken.Value is string objTypeName)
            {
                try
                {
                    surface.ObjectiveObjType.SetValue(
                        wrapper,
                        Enum.Parse(surface.ObjectiveObjType.PropertyType, objTypeName, ignoreCase: true));
                }
                catch
                {
                    // Unknown enum name leaves the ctor default — non-fatal.
                }
            }

            SetStringProp(surface.ObjectiveName, wrapper, entry["name"]);
            SetStringProp(surface.ObjectiveCanvasName, wrapper, entry["canvasName"]);
            SetBoolProp(surface.ObjectiveForceDiversity, wrapper, entry["forceDiversity"]);

            if (entry["givenName"] is JValue { Type: JTokenType.String } givenName)
            {
                surface.ObjectiveGivenNameField.SetValue(wrapper, givenName.Value<string>() ?? string.Empty);
            }

            if (entry["checkMax"] is JValue { Type: JTokenType.Boolean } checkMax)
            {
                surface.ObjectiveCheckMaxField.SetValue(wrapper, checkMax.Value<bool>());
            }

            if (entry["maxVal"] is JValue { Type: JTokenType.Float or JTokenType.Integer } maxVal)
            {
                surface.ObjectiveMaxValField.SetValue(wrapper, maxVal.Value<double>());
            }

            if (entry["modify"] is JValue { Type: JTokenType.Boolean } modify)
            {
                surface.ObjectiveModifyField.SetValue(wrapper, modify.Value<bool>());
            }

            if (entry["showOnAxes"] is JArray axes)
            {
                for (var i = 0; i < surface.ObjectiveShowOnAxeFields.Length && i < axes.Count; i++)
                {
                    if (axes[i] is JValue { Type: JTokenType.Boolean } axis)
                    {
                        surface.ObjectiveShowOnAxeFields[i].SetValue(wrapper, axis.Value<bool>());
                    }
                }
            }

            return wrapper;
        }

        private static void SetStringProp(PropertyInfo prop, object target, JToken? token)
        {
            if (token is JValue { Type: JTokenType.String } text)
            {
                prop.SetValue(target, text.Value<string>());
            }
        }

        private static void SetBoolProp(PropertyInfo prop, object target, JToken? token)
        {
            if (token is JValue { Type: JTokenType.Boolean } boolean)
            {
                prop.SetValue(target, boolean.Value<bool>());
            }
        }

        private static int ReadInt(JToken? token, int fallback)
        {
            return token is JValue { Type: JTokenType.Integer } v ? (int)v.Value<long>() : fallback;
        }

        private static double ReadDouble(JToken? token, double fallback)
        {
            return token is JValue { Type: JTokenType.Float or JTokenType.Integer } v
                ? v.Value<double>()
                : fallback;
        }

        private static string ReadString(JToken? token, string fallback)
        {
            return token is JValue { Type: JTokenType.String } v ? v.Value<string>() ?? fallback : fallback;
        }

        private static bool ReadBool(JToken? token, bool fallback)
        {
            return token is JValue { Type: JTokenType.Boolean } v ? v.Value<bool>() : fallback;
        }

        private static void ReportUnresolvedLinks(GhJsonComponent component, IGH_DocumentObject obj, int dropped)
        {
            HandlerExecutionContext.Report(
                component,
                GhJsonDiagnosticSeverity.Warning,
                "octopus.unresolved-link",
                $"Component '{obj.Name}' skipped {dropped} genome/objective link(s) that did not resolve to placed objects.");
        }

        // ─────────────────────────── reflection surface ───────────────────────────

        /// <summary>
        /// Resolves and caches the verified reflection surface for the concrete
        /// object type: the component link lists and <c>ga</c> field, the GA
        /// ctor/owner/settings surface, and both wrapper member surfaces.
        /// Returns <see langword="null"/> on any mismatch — never partial.
        /// </summary>
        internal static Surface? ResolveSurface(IGH_DocumentObject obj)
        {
            var type = obj.GetType();
            lock (SurfaceCache)
            {
                if (SurfaceCache.TryGetValue(type, out var cached))
                {
                    return cached;
                }
            }

            var surface = BuildSurface(type);
            lock (SurfaceCache)
            {
                SurfaceCache[type] = surface;
            }

            return surface;
        }

        /// <summary>
        /// Builds the surface against a resolved component type — internal for
        /// tests, which exercise it on a stand-in mirroring the real shape.
        /// </summary>
        internal static Surface? BuildSurface(Type type)
        {
            var inputs = type.GetProperty("Inputs", BindingFlags.Public | BindingFlags.Instance);
            var output = type.GetProperty("Output", BindingFlags.Public | BindingFlags.Instance);
            var gaField = type.GetField("ga", BindingFlags.Public | BindingFlags.Instance);

            if (inputs == null || !inputs.CanRead || !typeof(IList).IsAssignableFrom(inputs.PropertyType) ||
                output == null || !output.CanRead || !typeof(IList).IsAssignableFrom(output.PropertyType) ||
                gaField == null)
            {
                return null;
            }

            var gaType = gaField.FieldType;
            var gaCtor = gaType.GetConstructor(Type.EmptyTypes);
            var ownerField = FindField(gaType, "owner_");
            var gaInputs = gaType.GetField("Inputs", BindingFlags.Public | BindingFlags.Instance);
            var gaOutputs = gaType.GetField("Outputs", BindingFlags.Public | BindingFlags.Instance);

            if (gaCtor == null || ownerField == null ||
                gaInputs == null || !typeof(IList).IsAssignableFrom(gaInputs.FieldType) ||
                gaOutputs == null || !typeof(IList).IsAssignableFrom(gaOutputs.FieldType))
            {
                return null;
            }

            var genomeType = gaInputs.FieldType.IsGenericType ? gaInputs.FieldType.GetGenericArguments()[0] : null;
            var objectiveType = gaOutputs.FieldType.IsGenericType ? gaOutputs.FieldType.GetGenericArguments()[0] : null;
            if (genomeType == null || objectiveType == null)
            {
                return null;
            }

            var accessors = new List<(string, MemberAccessor)>(GaSettingsWhitelist.Length);
            foreach (var (key, member, expectedType) in GaSettingsWhitelist)
            {
                var accessor = MemberAccessor.Resolve(gaType, member, expectedType);
                if (accessor == null)
                {
                    return null;
                }

                accessors.Add((key, accessor));
            }

            var genome = BuildGenomeSurface(genomeType);
            var objective = BuildObjectiveSurface(objectiveType, gaType);
            if (genome == null || objective == null)
            {
                return null;
            }

            return new Surface(
                inputs, output, gaField, gaCtor, ownerField, gaInputs, gaOutputs,
                accessors, genome, objective);
        }

        private static GenomeSurface? BuildGenomeSurface(Type type)
        {
            var ctor = type.GetConstructor(new[]
            {
                typeof(int), typeof(int), typeof(object), typeof(Guid),
                typeof(string), typeof(double), typeof(double), typeof(double),
            });
            var paramType = RequireRwProp(type, "ParamType", typeof(int));
            var poolIndex = RequireRwProp(type, "PoolIndex", typeof(int));
            var id = RequireRwProp(type, "ID", typeof(Guid));
            var name = RequireRwProp(type, "Name", typeof(string));
            var modify = RequireRwProp(type, "Modify", typeof(bool));
            var minSlider = RequireRwProp(type, "MinSlider", typeof(double));
            var minSliderSet = RequireRwProp(type, "MinSliderSet", typeof(double));
            var maxSlider = RequireRwProp(type, "MaxSlider", typeof(double));
            var maxSliderSet = RequireRwProp(type, "MaxSliderSet", typeof(double));
            var value = RequireRwProp(type, "Value", typeof(double));

            if (ctor == null || paramType == null || poolIndex == null || id == null || name == null ||
                modify == null || minSlider == null || minSliderSet == null || maxSlider == null ||
                maxSliderSet == null || value == null)
            {
                return null;
            }

            return new GenomeSurface(
                ctor, paramType, poolIndex, id, name, modify,
                minSlider, minSliderSet, maxSlider, maxSliderSet, value);
        }

        private static ObjectiveSurface? BuildObjectiveSurface(Type type, Type gaType)
        {
            var ctor = type.GetConstructor(new[] { typeof(Guid), typeof(string), typeof(int), gaType });
            var id = RequireRwProp(type, "ID", typeof(Guid));
            var name = RequireRwProp(type, "Name", typeof(string));
            var listIndex = RequireRwProp(type, "ListIndex", typeof(int));
            var canvasName = RequireRwProp(type, "CanvasName", typeof(string));
            var forceDiversity = RequireRwProp(type, "ForceDiversity", typeof(bool));
            var objType = type.GetProperty("objType", BindingFlags.Public | BindingFlags.Instance);
            var givenName = FindField(type, "m_givenName");
            var checkMax = FindField(type, "m_CheckMax");
            var maxVal = FindField(type, "m_maxVal");
            var modify = FindField(type, "m_modify");
            var axes = new[]
            {
                FindField(type, "m_showOnAxe1"),
                FindField(type, "m_showOnAxe2"),
                FindField(type, "m_showOnAxe3"),
                FindField(type, "m_showOnAxe4"),
                FindField(type, "m_showOnAxe5"),
            };

            if (ctor == null || id == null || name == null || listIndex == null || canvasName == null ||
                forceDiversity == null ||
                objType == null || !objType.PropertyType.IsEnum || objType.GetSetMethod() == null ||
                givenName == null || givenName.FieldType != typeof(string) ||
                checkMax == null || checkMax.FieldType != typeof(bool) ||
                maxVal == null || maxVal.FieldType != typeof(double) ||
                modify == null || modify.FieldType != typeof(bool) ||
                axes.Any(a => a == null || a.FieldType != typeof(bool)))
            {
                return null;
            }

            return new ObjectiveSurface(
                ctor, id, name, listIndex, canvasName, forceDiversity, objType,
                givenName, checkMax, maxVal, modify, axes!);
        }

        /// <summary>
        /// Finds an instance field regardless of accessibility — the wrapper
        /// <c>m_*</c> fields are private while <c>m_showOnAxe*</c> are assigned
        /// cross-class inside the plugin and may be public or internal.
        /// </summary>
        private static FieldInfo? FindField(Type type, string name)
        {
            return type.GetField(name, BindingFlags.Public | BindingFlags.Instance) ??
                type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        }

        private static PropertyInfo? RequireRwProp(Type type, string name, Type expected)
        {
            var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            return prop != null && prop.CanRead && prop.GetSetMethod() != null &&
                prop.PropertyType == expected
                ? prop
                : null;
        }

        /// <summary>A resolved read/write member accessor (property or field).</summary>
        internal sealed class MemberAccessor
        {
            private readonly PropertyInfo? _prop;
            private readonly FieldInfo? _field;

            private MemberAccessor(PropertyInfo? prop, FieldInfo? field, string name, Type type)
            {
                this._prop = prop;
                this._field = field;
                this.Name = name;
                this.Type = type;
            }

            internal string Name { get; }

            internal Type Type { get; }

            internal object? Get(object obj)
            {
                return this._prop != null ? this._prop.GetValue(obj) : this._field!.GetValue(obj);
            }

            internal void Set(object obj, object value)
            {
                if (this._prop != null)
                {
                    this._prop.SetValue(obj, value);
                }
                else
                {
                    this._field!.SetValue(obj, value);
                }
            }

            /// <summary>
            /// Resolves a public read/write property, then a public field, then
            /// a non-public field of the expected type. Returns
            /// <see langword="null"/> when nothing matches.
            /// </summary>
            internal static MemberAccessor? Resolve(Type type, string name, Type expectedType)
            {
                var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                if (prop != null && prop.CanRead && prop.GetSetMethod() != null && prop.PropertyType == expectedType)
                {
                    return new MemberAccessor(prop, null, name, expectedType);
                }

                var field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance) ??
                    type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
                return field != null && field.FieldType == expectedType
                    ? new MemberAccessor(null, field, name, expectedType)
                    : null;
            }
        }

        /// <summary>The verified genome-wrapper member surface.</summary>
        internal sealed class GenomeSurface
        {
            internal GenomeSurface(
                ConstructorInfo ctor,
                PropertyInfo paramType, PropertyInfo poolIndex, PropertyInfo id, PropertyInfo name,
                PropertyInfo modify, PropertyInfo minSlider, PropertyInfo minSliderSet,
                PropertyInfo maxSlider, PropertyInfo maxSliderSet, PropertyInfo value)
            {
                this.Ctor = ctor;
                this.ParamType = paramType;
                this.PoolIndex = poolIndex;
                this.Id = id;
                this.Name = name;
                this.Modify = modify;
                this.MinSlider = minSlider;
                this.MinSliderSet = minSliderSet;
                this.MaxSlider = maxSlider;
                this.MaxSliderSet = maxSliderSet;
                this.Value = value;
            }

            internal ConstructorInfo Ctor { get; }

            internal PropertyInfo ParamType { get; }

            internal PropertyInfo PoolIndex { get; }

            internal PropertyInfo Id { get; }

            internal PropertyInfo Name { get; }

            internal PropertyInfo Modify { get; }

            internal PropertyInfo MinSlider { get; }

            internal PropertyInfo MinSliderSet { get; }

            internal PropertyInfo MaxSlider { get; }

            internal PropertyInfo MaxSliderSet { get; }

            internal PropertyInfo Value { get; }
        }

        /// <summary>The verified objective-wrapper member surface.</summary>
        internal sealed class ObjectiveSurface
        {
            internal ObjectiveSurface(
                ConstructorInfo ctor,
                PropertyInfo id, PropertyInfo name, PropertyInfo listIndex,
                PropertyInfo canvasName, PropertyInfo forceDiversity, PropertyInfo objType,
                FieldInfo givenName, FieldInfo checkMax, FieldInfo maxVal, FieldInfo modify,
                FieldInfo[] showOnAxes)
            {
                this.Ctor = ctor;
                this.Id = id;
                this.Name = name;
                this.ListIndex = listIndex;
                this.CanvasName = canvasName;
                this.ForceDiversity = forceDiversity;
                this.ObjType = objType;
                this.GivenName = givenName;
                this.CheckMax = checkMax;
                this.MaxVal = maxVal;
                this.Modify = modify;
                this.ShowOnAxes = showOnAxes;
            }

            internal ConstructorInfo Ctor { get; }

            internal PropertyInfo Id { get; }

            internal PropertyInfo Name { get; }

            internal PropertyInfo ListIndex { get; }

            internal PropertyInfo CanvasName { get; }

            internal PropertyInfo ForceDiversity { get; }

            internal PropertyInfo ObjType { get; }

            internal FieldInfo GivenName { get; }

            internal FieldInfo CheckMax { get; }

            internal FieldInfo MaxVal { get; }

            internal FieldInfo Modify { get; }

            internal FieldInfo[] ShowOnAxes { get; }
        }

        /// <summary>The verified Octopus component + GA + wrapper surface.</summary>
        internal sealed class Surface
        {
            internal Surface(
                PropertyInfo inputs,
                PropertyInfo output,
                FieldInfo gaField,
                ConstructorInfo gaCtor,
                FieldInfo ownerField,
                FieldInfo gaInputs,
                FieldInfo gaOutputs,
                List<(string Key, MemberAccessor Accessor)> settingAccessors,
                GenomeSurface genome,
                ObjectiveSurface objective)
            {
                this.Inputs = inputs;
                this.Output = output;
                this.GaField = gaField;
                this.GaCtor = gaCtor;
                this.OwnerField = ownerField;
                this.GaInputs = gaInputs;
                this.GaOutputs = gaOutputs;
                this.SettingAccessors = settingAccessors;
                this.Genome = genome;
                this.Objective = objective;
            }

            internal PropertyInfo Inputs { get; }

            internal PropertyInfo Output { get; }

            internal FieldInfo GaField { get; }

            internal ConstructorInfo GaCtor { get; }

            internal FieldInfo OwnerField { get; }

            internal FieldInfo GaInputs { get; }

            internal FieldInfo GaOutputs { get; }

            internal List<(string Key, MemberAccessor Accessor)> SettingAccessors { get; }

            internal GenomeSurface Genome { get; }

            internal ObjectiveSurface Objective { get; }

            // Convenience projections onto the wrapper surfaces.
            internal ConstructorInfo GenomeCtor => this.Genome.Ctor;

            internal PropertyInfo GenomeParamType => this.Genome.ParamType;

            internal PropertyInfo GenomePoolIndex => this.Genome.PoolIndex;

            internal PropertyInfo GenomeId => this.Genome.Id;

            internal PropertyInfo GenomeName => this.Genome.Name;

            internal PropertyInfo GenomeModify => this.Genome.Modify;

            internal PropertyInfo GenomeMinSlider => this.Genome.MinSlider;

            internal PropertyInfo GenomeMinSliderSet => this.Genome.MinSliderSet;

            internal PropertyInfo GenomeMaxSlider => this.Genome.MaxSlider;

            internal PropertyInfo GenomeMaxSliderSet => this.Genome.MaxSliderSet;

            internal PropertyInfo GenomeValue => this.Genome.Value;

            internal ConstructorInfo ObjectiveCtor => this.Objective.Ctor;

            internal PropertyInfo ObjectiveId => this.Objective.Id;

            internal PropertyInfo ObjectiveName => this.Objective.Name;

            internal PropertyInfo ObjectiveListIndex => this.Objective.ListIndex;

            internal PropertyInfo ObjectiveCanvasName => this.Objective.CanvasName;

            internal PropertyInfo ObjectiveForceDiversity => this.Objective.ForceDiversity;

            internal PropertyInfo ObjectiveObjType => this.Objective.ObjType;

            internal FieldInfo ObjectiveGivenNameField => this.Objective.GivenName;

            internal FieldInfo ObjectiveCheckMaxField => this.Objective.CheckMax;

            internal FieldInfo ObjectiveMaxValField => this.Objective.MaxVal;

            internal FieldInfo ObjectiveModifyField => this.Objective.Modify;

            internal FieldInfo[] ObjectiveShowOnAxeFields => this.Objective.ShowOnAxes;
        }
    }
}
