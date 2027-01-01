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
using System.Globalization;
using System.Linq;
using System.Reflection;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using Grasshopper.Kernel;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the Galapagos solver floater
    /// (<c>GalapagosComponents.GalapagosObject</c>, componentGuid
    /// <c>e6dd2904-14bc-455b-8376-948bf2e3a7bc</c>, Params ▸ Util). Captures the
    /// solver's internal references — the ordered genome objects
    /// (<c>Inputs</c>, a <see cref="List{T}"/> of instance GUIDs, *not* wires)
    /// and the fitness parameter (<c>Output</c>) — plus the full
    /// <c>Galapagos.Solvers.GP_SolverSettings</c> surface under
    /// <c>gh.galapagos</c>.
    /// <para>
    /// The persisted settings contract mirrors the native
    /// <c>GP_SolverSettings.Serialize()</c> XML exactly: solver kind, target,
    /// threshold, the GA population/mating fields and the SA fields —
    /// <c>UseRuntimeLimit</c>/<c>RuntimeLimit</c> are session-only and are
    /// intentionally not captured. Solver links are stored as GUIDs at capture
    /// and rewritten to document-local component ids by the
    /// <see cref="IDocumentLinkHandler"/> pass; on restore they resolve back to
    /// live objects after placement.
    /// </para>
    /// <para>
    /// Settings restore is all-or-nothing: the payload is fully validated,
    /// applied to a detached settings instance, echoed through the native
    /// <c>Serialize</c>/<c>Deserialize</c> round-trip when available, and only
    /// then assigned — failures report <c>galapagos.invalid-state</c> and leave
    /// the live settings untouched.
    /// </para>
    /// </summary>
    internal sealed class GalapagosHandler : IObjectHandler, IDocumentLinkHandler
    {
        /// <summary>The verified component GUID of <c>GalapagosObject</c>.</summary>
        internal static readonly Guid GalapagosGuid = new Guid("e6dd2904-14bc-455b-8376-948bf2e3a7bc");

        private static readonly Dictionary<Type, Surface?> SurfaceCache = new Dictionary<Type, Surface?>();

        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/gh.galapagos.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "gh.galapagos";

        /// <inheritdoc/>
        public Guid ComponentGuid => GalapagosGuid;

        /// <inheritdoc/>
        public string ComponentName => "Galapagos";

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj?.ComponentGuid == GalapagosGuid;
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
                    "galapagos.unverified-surface",
                    $"Component '{obj?.Name}' is a Galapagos solver but its reflection surface does not match the verified contract; state was not captured.");
                return;
            }

            var extension = new JObject
            {
                ["genomes"] = new JArray(
                    (surface.Inputs.GetValue(obj) as IEnumerable ?? Enumerable.Empty<object>())
                        .Cast<object>()
                        .Select(g => g.ToString())),
                ["fitness"] = (Guid)surface.Output.GetValue(obj)! is var fitness && fitness != Guid.Empty
                    ? new JValue(fitness.ToString())
                    : JValue.CreateNull(),
            };

            var settings = surface.Settings.GetValue(obj);
            if (settings != null)
            {
                extension["settings"] = CaptureSettings(settings, surface.SettingsSurface!);
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[this.ExtensionKey] = extension;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Only the solver settings are applied here; genome/fitness references
        /// resolve in the late <see cref="ApplyDocumentLinks"/> pass once every
        /// component has been placed.
        /// </remarks>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (component?.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData))
            {
                return;
            }

            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                ReportInvalid(component, obj, "payload is not an object");
                return;
            }

            if (payload["settings"] is not JObject settingsToken)
            {
                return;
            }

            var surface = ResolveSurface(obj);
            if (surface?.SettingsSurface == null)
            {
                ReportInvalid(component, obj, "the live object's reflection surface does not match the verified contract");
                return;
            }

            if (!TryValidateSettings(settingsToken, surface.SettingsSurface, out var error))
            {
                ReportInvalid(component, obj, error!);
                return;
            }

            try
            {
                var built = BuildSettings(settingsToken, surface.SettingsSurface);
                if (!EchoVerifySettings(built, surface.SettingsSurface))
                {
                    ReportInvalid(component, obj, "the built settings failed the native serialize/deserialize echo check");
                    return;
                }

                surface.Settings.SetValue(obj, built);
            }
            catch (Exception ex)
            {
                ReportInvalid(component, obj, $"settings build failed ({ex.Message})");
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Rewrites <c>fitness</c> and <c>genomes</c> GUID strings to numeric
        /// component ids; targets outside the captured set are dropped with a
        /// capture warning rather than leaking raw GUIDs.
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

            if (payload["genomes"] is JArray genomes)
            {
                var ids = new JArray();
                foreach (var token in genomes)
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

                payload["genomes"] = ids;
            }

            if (payload["fitness"] is JValue { Type: JTokenType.String } fitnessToken &&
                fitnessToken.Value is string fitnessText)
            {
                if (Guid.TryParse(fitnessText, out var fitnessGuid) &&
                    guidToId.TryGetValue(fitnessGuid, out var fitnessId))
                {
                    payload["fitness"] = fitnessId;
                }
                else
                {
                    payload["fitness"] = JValue.CreateNull();
                    dropped++;
                }
            }

            if (dropped > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "galapagos.unresolved-link",
                    $"Component '{component.Name}' references {dropped} genome/fitness object(s) outside the captured set; the link(s) were dropped.");
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Resolves numeric ids back to live objects: <c>fitness</c> assigns
        /// <c>Output</c> (<see cref="Guid.Empty"/> for an explicit null),
        /// <c>genomes</c> replaces the <c>Inputs</c> list in order. Missing keys
        /// leave the corresponding native state untouched.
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

            if (payload["fitness"] != null)
            {
                if (payload["fitness"] is JValue { Type: JTokenType.Integer } fitnessId &&
                    idToObject.TryGetValue((int)fitnessId.Value<long>(), out var fitnessObj))
                {
                    surface.Output.SetValue(obj, fitnessObj.InstanceGuid);
                }
                else if (payload["fitness"] is JValue { Type: JTokenType.Null })
                {
                    surface.Output.SetValue(obj, Guid.Empty);
                }
                else
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "galapagos.unresolved-link",
                        $"Component '{obj.Name}' fitness reference could not be resolved to a placed object.");
                }
            }

            if (payload["genomes"] is JArray genomes &&
                surface.Inputs.GetValue(obj) is IList inputs)
            {
                var resolved = new List<Guid>();
                var dropped = 0;
                foreach (var token in genomes)
                {
                    if (token is JValue { Type: JTokenType.Integer } idToken &&
                        idToObject.TryGetValue((int)idToken.Value<long>(), out var genomeObj))
                    {
                        resolved.Add(genomeObj.InstanceGuid);
                    }
                    else
                    {
                        dropped++;
                    }
                }

                inputs.Clear();
                foreach (var guid in resolved)
                {
                    inputs.Add(guid);
                }

                if (dropped > 0)
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "galapagos.unresolved-link",
                        $"Component '{obj.Name}' skipped {dropped} genome link(s) that did not resolve to placed objects.");
                }
            }
        }

        // ─────────────────────────── settings projection ───────────────────────────

        /// <summary>
        /// Projects the full <c>GP_SolverSettings</c> surface to JSON: enum
        /// names verbatim, finite doubles as numbers, non-finite target/threshold
        /// as <c>"Infinity"</c>/<c>"-Infinity"</c>/<c>"NaN"</c> strings.
        /// </summary>
        private static JObject CaptureSettings(object settings, SettingsSurface surface)
        {
            var payload = new JObject
            {
                ["solver"] = surface.Solver.GetValue(settings)?.ToString(),
                ["target"] = EncodeDouble((double)surface.Target.GetValue(settings)!),
                ["threshold"] = EncodeDouble((double)surface.Threshold.GetValue(settings)!),
                ["gaInitialSize"] = (int)surface.GaInitialSize.GetValue(settings)!,
                ["gaMinimumSize"] = (int)surface.GaMinimumSize.GetValue(settings)!,
                ["gaInitialBoost"] = (int)surface.GaInitialBoost.GetValue(settings)!,
                ["gaFruitlessLimit"] = (int)surface.GaFruitlessLimit.GetValue(settings)!,
                ["gaInbreedingFactor"] = (int)surface.GaInbreedingFactor.GetValue(settings)!,
                ["gaMaintainPercentage"] = (int)surface.GaMaintainPercentage.GetValue(settings)!,
                ["gaCoupling"] = CaptureCouplings(settings, surface),
                ["gaCoalescence"] = CaptureCoalescences(settings, surface),
                ["gaMutations"] = CaptureMutations(settings, surface),
                ["saInitialEnergy"] = (int)surface.SaInitialEnergy.GetValue(settings)!,
                ["saEnergyDecay"] = EncodeDouble((double)surface.SaEnergyDecay.GetValue(settings)!),
                ["saDriftRate"] = (int)surface.SaDriftRate.GetValue(settings)!,
            };

            return payload;
        }

        private static JArray CaptureCouplings(object settings, SettingsSurface surface)
        {
            var array = new JArray();
            if (surface.GaCoupling.GetValue(settings) is IEnumerable list)
            {
                foreach (var item in list)
                {
                    array.Add(new JObject
                    {
                        ["algorithm"] = surface.CouplingAlgorithm.GetValue(item)?.ToString(),
                        ["bias"] = (int)surface.CouplingBias.GetValue(item)!,
                        ["inclusionFactor"] = (int)surface.CouplingInclusionFactor.GetValue(item)!,
                    });
                }
            }

            return array;
        }

        private static JArray CaptureCoalescences(object settings, SettingsSurface surface)
        {
            var array = new JArray();
            if (surface.GaCoalescence.GetValue(settings) is IEnumerable list)
            {
                foreach (var item in list)
                {
                    array.Add(new JObject
                    {
                        ["algorithm"] = surface.CoalescenceAlgorithm.GetValue(item)?.ToString(),
                        ["preferenceFactor"] = (int)surface.CoalescencePreferenceFactor.GetValue(item)!,
                    });
                }
            }

            return array;
        }

        private static JArray CaptureMutations(object settings, SettingsSurface surface)
        {
            var array = new JArray();
            if (surface.GaMutations.GetValue(settings) is IEnumerable list)
            {
                foreach (var item in list)
                {
                    array.Add(new JObject
                    {
                        ["algorithm"] = surface.MutationAlgorithm.GetValue(item)?.ToString(),
                        ["frequency"] = (int)surface.MutationFrequency.GetValue(item)!,
                        ["pointRange"] = (int)surface.MutationPointRange.GetValue(item)!,
                    });
                }
            }

            return array;
        }

        private static JToken EncodeDouble(double value)
        {
            if (double.IsFinite(value))
            {
                return new JValue(value);
            }

            return new JValue(
                double.IsPositiveInfinity(value) ? "Infinity" :
                double.IsNegativeInfinity(value) ? "-Infinity" : "NaN");
        }

        /// <summary>
        /// Validates every settings field before any object is built.
        /// </summary>
        private static bool TryValidateSettings(JObject settings, SettingsSurface surface, out string? error)
        {
            error = null;

            if (!TryReadEnumName(settings["solver"], "solver", out var solverName) ||
                !Enum.TryParse(surface.Solver.PropertyType, solverName, ignoreCase: true, out _))
            {
                error = "'solver' must be a solver name (None, GA, SA, LS).";
                return false;
            }

            if (!TryReadDouble(settings["target"], "target", out _) ||
                !TryReadDouble(settings["threshold"], "threshold", out _))
            {
                error = "'target' and 'threshold' must be finite numbers or 'Infinity'/'-Infinity'/'NaN'.";
                return false;
            }

            foreach (var (key, _) in IntSettingsFields(surface))
            {
                if (!TryReadInt(settings[key], key, out _))
                {
                    error = $"'{key}' must be a 32-bit integer.";
                    return false;
                }
            }

            if (!TryReadDouble(settings["saEnergyDecay"], "saEnergyDecay", out _))
            {
                error = "'saEnergyDecay' must be a finite number.";
                return false;
            }

            if (settings["gaCoupling"] is not JArray couplings ||
                couplings.Any(item => !ValidateCoupling(item, surface)))
            {
                error = "'gaCoupling' must be an array of {algorithm, bias, inclusionFactor} objects.";
                return false;
            }

            if (settings["gaCoalescence"] is not JArray coalescences ||
                coalescences.Any(item => !ValidateCoalescence(item, surface)))
            {
                error = "'gaCoalescence' must be an array of {algorithm, preferenceFactor} objects.";
                return false;
            }

            if (settings["gaMutations"] is not JArray mutations ||
                mutations.Any(item => !ValidateMutation(item, surface)))
            {
                error = "'gaMutations' must be an array of {algorithm, frequency, pointRange} objects.";
                return false;
            }

            return true;
        }

        private static IEnumerable<(string Key, PropertyInfo Prop)> IntSettingsFields(SettingsSurface surface)
        {
            yield return ("gaInitialSize", surface.GaInitialSize);
            yield return ("gaMinimumSize", surface.GaMinimumSize);
            yield return ("gaInitialBoost", surface.GaInitialBoost);
            yield return ("gaFruitlessLimit", surface.GaFruitlessLimit);
            yield return ("gaInbreedingFactor", surface.GaInbreedingFactor);
            yield return ("gaMaintainPercentage", surface.GaMaintainPercentage);
            yield return ("saInitialEnergy", surface.SaInitialEnergy);
            yield return ("saDriftRate", surface.SaDriftRate);
        }

        private static bool ValidateCoupling(JToken? item, SettingsSurface surface)
        {
            return item is JObject obj &&
                TryReadEnumName(obj["algorithm"], "algorithm", out var name) &&
                Enum.TryParse(surface.CouplingAlgorithm.PropertyType, name, ignoreCase: true, out _) &&
                TryReadInt(obj["bias"], "bias", out _) &&
                TryReadInt(obj["inclusionFactor"], "inclusionFactor", out _);
        }

        private static bool ValidateCoalescence(JToken? item, SettingsSurface surface)
        {
            return item is JObject obj &&
                TryReadEnumName(obj["algorithm"], "algorithm", out var name) &&
                Enum.TryParse(surface.CoalescenceAlgorithm.PropertyType, name, ignoreCase: true, out _) &&
                TryReadInt(obj["preferenceFactor"], "preferenceFactor", out _);
        }

        private static bool ValidateMutation(JToken? item, SettingsSurface surface)
        {
            return item is JObject obj &&
                TryReadEnumName(obj["algorithm"], "algorithm", out var name) &&
                Enum.TryParse(surface.MutationAlgorithm.PropertyType, name, ignoreCase: true, out _) &&
                TryReadInt(obj["frequency"], "frequency", out _) &&
                TryReadInt(obj["pointRange"], "pointRange", out _);
        }

        /// <summary>
        /// Builds a detached settings instance from the validated payload.
        /// </summary>
        private static object BuildSettings(JObject settings, SettingsSurface surface)
        {
            var built = surface.SettingsCtor.Invoke(Array.Empty<object>());
            var solverName = (settings["solver"] as JValue)?.Value as string;
            surface.Solver.SetValue(built, Enum.Parse(surface.Solver.PropertyType, solverName!, ignoreCase: true));
            TryReadDouble(settings["target"], "target", out var target);
            surface.Target.SetValue(built, target);
            TryReadDouble(settings["threshold"], "threshold", out var threshold);
            surface.Threshold.SetValue(built, threshold);

            foreach (var (key, prop) in IntSettingsFields(surface))
            {
                TryReadInt(settings[key], key, out var value);
                prop.SetValue(built, value);
            }

            TryReadDouble(settings["saEnergyDecay"], "saEnergyDecay", out var decay);
            surface.SaEnergyDecay.SetValue(built, decay);

            ReplaceList(
                (IList)surface.GaCoupling.GetValue(built)!,
                (settings["gaCoupling"] as JArray)!,
                item => surface.CouplingCtor.Invoke(new object[]
                {
                    Enum.Parse(surface.CouplingAlgorithm.PropertyType, (string)((JObject)item)["algorithm"]!, true),
                    (int)((JObject)item)["bias"]!.Value<long>(),
                    (int)((JObject)item)["inclusionFactor"]!.Value<long>(),
                }));

            ReplaceList(
                (IList)surface.GaCoalescence.GetValue(built)!,
                (settings["gaCoalescence"] as JArray)!,
                item => surface.CoalescenceCtor.Invoke(new object[]
                {
                    Enum.Parse(surface.CoalescenceAlgorithm.PropertyType, (string)((JObject)item)["algorithm"]!, true),
                    (int)((JObject)item)["preferenceFactor"]!.Value<long>(),
                }));

            ReplaceList(
                (IList)surface.GaMutations.GetValue(built)!,
                (settings["gaMutations"] as JArray)!,
                item => surface.MutationCtor.Invoke(new object[]
                {
                    Enum.Parse(surface.MutationAlgorithm.PropertyType, (string)((JObject)item)["algorithm"]!, true),
                    (int)((JObject)item)["frequency"]!.Value<long>(),
                    (int)((JObject)item)["pointRange"]!.Value<long>(),
                }));

            return built;
        }

        private static void ReplaceList(IList list, JArray items, Func<JToken, object> build)
        {
            list.Clear();
            foreach (var item in items)
            {
                list.Add(build(item));
            }
        }

        /// <summary>
        /// Round-trips the built settings through the native
        /// <c>Serialize</c>/<c>Deserialize</c> pair when both exist — the XML
        /// contract is the authoritative check that the object is internally
        /// consistent. Skipped (returned as pass) when the type exposes no such
        /// methods.
        /// </summary>
        private static bool EchoVerifySettings(object built, SettingsSurface surface)
        {
            if (surface.Serialize == null || surface.Deserialize == null)
            {
                return true;
            }

            var xml = surface.Serialize.Invoke(built, Array.Empty<object>()) as string;
            if (xml == null)
            {
                return false;
            }

            var verify = surface.SettingsCtor.Invoke(Array.Empty<object>());
            var result = surface.Deserialize.Invoke(verify, new object[] { xml });
            return result is bool ok && ok;
        }

        // ─────────────────────────── scalar readers ───────────────────────────

        private static bool TryReadEnumName(JToken? token, string field, out string name)
        {
            name = string.Empty;
            if (token is JValue { Type: JTokenType.String } text && text.Value is string s && s.Length > 0)
            {
                name = s;
                return true;
            }

            return false;
        }

        private static bool TryReadInt(JToken? token, string field, out int value)
        {
            value = 0;
            if (token is JValue { Type: JTokenType.Integer } number)
            {
                var raw = number.Value<long>();
                if (raw >= int.MinValue && raw <= int.MaxValue)
                {
                    value = (int)raw;
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Reads a double from a finite JSON number or the sentinel strings
        /// <c>"Infinity"</c>/<c>"-Infinity"</c>/<c>"NaN"</c> (case-insensitive).
        /// </summary>
        private static bool TryReadDouble(JToken? token, string field, out double value)
        {
            value = 0;
            if (token is JValue { Type: JTokenType.Float or JTokenType.Integer } number)
            {
                value = number.Value<double>();
                return double.IsFinite(value);
            }

            if (token is JValue { Type: JTokenType.String } text && text.Value is string s)
            {
                switch (s.Trim().ToLowerInvariant())
                {
                    case "infinity":
                    case "+infinity":
                        value = double.PositiveInfinity;
                        return true;
                    case "-infinity":
                        value = double.NegativeInfinity;
                        return true;
                    case "nan":
                        value = double.NaN;
                        return true;
                }
            }

            return false;
        }

        // ─────────────────────────── reflection surface ───────────────────────────

        /// <summary>
        /// Resolves and caches the verified reflection surface for the concrete
        /// object type. Returns <see langword="null"/> when any required member
        /// is missing or has an unexpected shape — never a partial surface.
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

        private static Surface? BuildSurface(Type type)
        {
            var inputs = type.GetProperty("Inputs", BindingFlags.Public | BindingFlags.Instance);
            var output = type.GetProperty("Output", BindingFlags.Public | BindingFlags.Instance);
            var settings = type.GetProperty("Settings", BindingFlags.Public | BindingFlags.Instance);

            if (inputs == null || !inputs.CanRead ||
                !typeof(IList).IsAssignableFrom(inputs.PropertyType) ||
                output == null || !output.CanRead || output.GetSetMethod() == null ||
                output.PropertyType != typeof(Guid) ||
                settings == null || !settings.CanRead || settings.GetSetMethod() == null)
            {
                return null;
            }

            var settingsSurface = BuildSettingsSurface(settings.PropertyType);
            if (settingsSurface == null)
            {
                return null;
            }

            return new Surface(inputs, output, settings, settingsSurface);
        }

        /// <summary>
        /// Builds the verified <c>GP_SolverSettings</c> member surface against a
        /// resolved settings type — internal for tests, which exercise it on a
        /// stand-in type with the same member names and shapes.
        /// </summary>
        internal static SettingsSurface? BuildSettingsSurface(Type settingsType)
        {
            var solver = RequireRw(settingsType, "Solver");
            var target = RequireRw(settingsType, "Target", typeof(double));
            var threshold = RequireRw(settingsType, "Threshold", typeof(double));
            var gaInitialSize = RequireRw(settingsType, "GA_InitialSize", typeof(int));
            var gaMinimumSize = RequireRw(settingsType, "GA_MinimumSize", typeof(int));
            var gaInitialBoost = RequireRw(settingsType, "GA_InitialBoost", typeof(int));
            var gaFruitlessLimit = RequireRw(settingsType, "GA_FruitlessLimit", typeof(int));
            var gaInbreedingFactor = RequireRw(settingsType, "GA_InbreedingFactor", typeof(int));
            var gaMaintainPercentage = RequireRw(settingsType, "GA_MaintainPercentage", typeof(int));
            var saInitialEnergy = RequireRw(settingsType, "SA_InitialEnergy", typeof(int));
            var saEnergyDecay = RequireRw(settingsType, "SA_EnergyDecay", typeof(double));
            var saDriftRate = RequireRw(settingsType, "SA_DriftRate", typeof(int));
            var gaCoupling = RequireList(settingsType, "GA_Coupling");
            var gaCoalescence = RequireList(settingsType, "GA_Coalescence");
            var gaMutations = RequireList(settingsType, "GA_Mutations");

            if (solver == null || !solver.PropertyType.IsEnum ||
                target == null || threshold == null ||
                gaInitialSize == null || gaMinimumSize == null || gaInitialBoost == null ||
                gaFruitlessLimit == null || gaInbreedingFactor == null || gaMaintainPercentage == null ||
                saInitialEnergy == null || saEnergyDecay == null || saDriftRate == null ||
                gaCoupling == null || gaCoalescence == null || gaMutations == null)
            {
                return null;
            }

            var settingsCtor = settingsType.GetConstructor(Type.EmptyTypes);
            var serialize = settingsType.GetMethod("Serialize", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            var deserialize = settingsType.GetMethod("Deserialize", BindingFlags.Public | BindingFlags.Instance, null, new[] { typeof(string) }, null);
            if (settingsCtor == null ||
                (serialize != null && serialize.ReturnType != typeof(string)) ||
                (deserialize != null && deserialize.ReturnType != typeof(bool)))
            {
                return null;
            }

            var couplingSurface = BuildEntrySurface(
                gaCoupling, "coupling", ("Algorithm", null), ("Bias", typeof(int)), ("InclusionFactor", typeof(int)),
                new[] { 0, 1, 2 });
            var coalescenceSurface = BuildEntrySurface(
                gaCoalescence, "coalescence", ("Algorithm", null), ("PreferenceFactor", typeof(int)), ((string Name, Type? Type)?)null,
                new[] { 0, 1 });
            var mutationSurface = BuildEntrySurface(
                gaMutations, "mutation", ("Algorithm", null), ("Frequency", typeof(int)), ("PointRange", typeof(int)),
                new[] { 0, 1, 2 });

            if (couplingSurface == null || coalescenceSurface == null || mutationSurface == null)
            {
                return null;
            }

            return new SettingsSurface(
                settingsCtor, serialize, deserialize,
                solver, target, threshold,
                gaInitialSize, gaMinimumSize, gaInitialBoost, gaFruitlessLimit,
                gaInbreedingFactor, gaMaintainPercentage,
                saInitialEnergy, saEnergyDecay, saDriftRate,
                gaCoupling, gaCoalescence, gaMutations,
                couplingSurface.Value, coalescenceSurface.Value, mutationSurface.Value);
        }

        /// <summary>
        /// Verifies a list entry type (coupling/coalescence/mutation): the enum
        /// + int member surface and a constructor taking the members in
        /// <paramref name="ctorOrder"/> order.
        /// </summary>
        private static EntrySurface? BuildEntrySurface(
            PropertyInfo listProp,
            string name,
            (string Name, Type? Type) first,
            (string Name, Type? Type) second,
            (string Name, Type? Type)? third,
            int[] ctorOrder)
        {
            var elementType = listProp.PropertyType.IsGenericType
                ? listProp.PropertyType.GetGenericArguments()[0]
                : null;
            if (elementType == null)
            {
                return null;
            }

            var firstProp = elementType.GetProperty(first.Name, BindingFlags.Public | BindingFlags.Instance);
            var secondProp = elementType.GetProperty(second.Name, BindingFlags.Public | BindingFlags.Instance);
            var thirdProp = third.HasValue
                ? elementType.GetProperty(third.Value.Name, BindingFlags.Public | BindingFlags.Instance)
                : null;

            if (firstProp == null || !firstProp.PropertyType.IsEnum ||
                firstProp.GetSetMethod() == null ||
                secondProp == null || secondProp.PropertyType != second.Type ||
                secondProp.GetSetMethod() == null ||
                (third.HasValue &&
                    (thirdProp == null || thirdProp.PropertyType != third.Value.Type || thirdProp.GetSetMethod() == null)))
            {
                return null;
            }

            var ctorSignature = ctorOrder.Select(i => i switch
            {
                0 => firstProp.PropertyType,
                1 => secondProp.PropertyType,
                _ => thirdProp!.PropertyType,
            }).ToArray();

            var ctor = elementType.GetConstructor(ctorSignature);
            if (ctor == null)
            {
                return null;
            }

            return new EntrySurface(ctor, firstProp, secondProp, thirdProp);
        }

        private static PropertyInfo? RequireRw(Type type, string name, Type? expected = null)
        {
            var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            return prop != null && prop.CanRead && prop.GetSetMethod() != null &&
                (expected == null || prop.PropertyType == expected)
                ? prop
                : null;
        }

        private static PropertyInfo? RequireList(Type type, string name)
        {
            var prop = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            return prop != null && prop.CanRead && typeof(IList).IsAssignableFrom(prop.PropertyType)
                ? prop
                : null;
        }

        private static void ReportInvalid(GhJsonComponent component, IGH_DocumentObject obj, string detail)
        {
            HandlerExecutionContext.Report(
                component,
                GhJsonDiagnosticSeverity.Warning,
                "galapagos.invalid-state",
                $"Component '{obj.Name}' galapagos state was not applied: {detail}.");
        }

        /// <summary>The verified solver-object surface.</summary>
        internal sealed class Surface
        {
            internal Surface(PropertyInfo inputs, PropertyInfo output, PropertyInfo settings, SettingsSurface settingsSurface)
            {
                this.Inputs = inputs;
                this.Output = output;
                this.Settings = settings;
                this.SettingsSurface = settingsSurface;
            }

            internal PropertyInfo Inputs { get; }

            internal PropertyInfo Output { get; }

            internal PropertyInfo Settings { get; }

            internal SettingsSurface SettingsSurface { get; }
        }

        /// <summary>A verified list-entry member surface (ctor + member props).</summary>
        internal readonly struct EntrySurface
        {
            internal EntrySurface(ConstructorInfo ctor, PropertyInfo algorithm, PropertyInfo second, PropertyInfo? third)
            {
                this.Ctor = ctor;
                this.Algorithm = algorithm;
                this.Second = second;
                this.Third = third;
            }

            internal ConstructorInfo Ctor { get; }

            internal PropertyInfo Algorithm { get; }

            internal PropertyInfo Second { get; }

            internal PropertyInfo? Third { get; }
        }

        /// <summary>The verified <c>GP_SolverSettings</c> member surface.</summary>
        internal sealed class SettingsSurface
        {
            internal SettingsSurface(
                ConstructorInfo settingsCtor,
                MethodInfo? serialize,
                MethodInfo? deserialize,
                PropertyInfo solver,
                PropertyInfo target,
                PropertyInfo threshold,
                PropertyInfo gaInitialSize,
                PropertyInfo gaMinimumSize,
                PropertyInfo gaInitialBoost,
                PropertyInfo gaFruitlessLimit,
                PropertyInfo gaInbreedingFactor,
                PropertyInfo gaMaintainPercentage,
                PropertyInfo saInitialEnergy,
                PropertyInfo saEnergyDecay,
                PropertyInfo saDriftRate,
                PropertyInfo gaCoupling,
                PropertyInfo gaCoalescence,
                PropertyInfo gaMutations,
                EntrySurface coupling,
                EntrySurface coalescence,
                EntrySurface mutation)
            {
                this.SettingsCtor = settingsCtor;
                this.Serialize = serialize;
                this.Deserialize = deserialize;
                this.Solver = solver;
                this.Target = target;
                this.Threshold = threshold;
                this.GaInitialSize = gaInitialSize;
                this.GaMinimumSize = gaMinimumSize;
                this.GaInitialBoost = gaInitialBoost;
                this.GaFruitlessLimit = gaFruitlessLimit;
                this.GaInbreedingFactor = gaInbreedingFactor;
                this.GaMaintainPercentage = gaMaintainPercentage;
                this.SaInitialEnergy = saInitialEnergy;
                this.SaEnergyDecay = saEnergyDecay;
                this.SaDriftRate = saDriftRate;
                this.GaCoupling = gaCoupling;
                this.GaCoalescence = gaCoalescence;
                this.GaMutations = gaMutations;
                this.CouplingCtor = coupling.Ctor;
                this.CouplingAlgorithm = coupling.Algorithm;
                this.CouplingBias = coupling.Second;
                this.CouplingInclusionFactor = coupling.Third!;
                this.CoalescenceCtor = coalescence.Ctor;
                this.CoalescenceAlgorithm = coalescence.Algorithm;
                this.CoalescencePreferenceFactor = coalescence.Second;
                this.MutationCtor = mutation.Ctor;
                this.MutationAlgorithm = mutation.Algorithm;
                this.MutationFrequency = mutation.Second;
                this.MutationPointRange = mutation.Third!;
            }

            internal ConstructorInfo SettingsCtor { get; }

            internal MethodInfo? Serialize { get; }

            internal MethodInfo? Deserialize { get; }

            internal PropertyInfo Solver { get; }

            internal PropertyInfo Target { get; }

            internal PropertyInfo Threshold { get; }

            internal PropertyInfo GaInitialSize { get; }

            internal PropertyInfo GaMinimumSize { get; }

            internal PropertyInfo GaInitialBoost { get; }

            internal PropertyInfo GaFruitlessLimit { get; }

            internal PropertyInfo GaInbreedingFactor { get; }

            internal PropertyInfo GaMaintainPercentage { get; }

            internal PropertyInfo SaInitialEnergy { get; }

            internal PropertyInfo SaEnergyDecay { get; }

            internal PropertyInfo SaDriftRate { get; }

            internal PropertyInfo GaCoupling { get; }

            internal PropertyInfo GaCoalescence { get; }

            internal PropertyInfo GaMutations { get; }

            internal ConstructorInfo CouplingCtor { get; }

            internal PropertyInfo CouplingAlgorithm { get; }

            internal PropertyInfo CouplingBias { get; }

            internal PropertyInfo CouplingInclusionFactor { get; }

            internal ConstructorInfo CoalescenceCtor { get; }

            internal PropertyInfo CoalescenceAlgorithm { get; }

            internal PropertyInfo CoalescencePreferenceFactor { get; }

            internal ConstructorInfo MutationCtor { get; }

            internal PropertyInfo MutationAlgorithm { get; }

            internal PropertyInfo MutationFrequency { get; }

            internal PropertyInfo MutationPointRange { get; }
        }
    }
}
