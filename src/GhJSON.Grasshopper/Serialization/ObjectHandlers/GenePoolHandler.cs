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
using System.Reflection;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using Grasshopper.Kernel;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the Galapagos <c>Gene Pool</c> parameter
    /// (<c>GalapagosComponents.GalapagosGeneListObject</c>, componentGuid
    /// <c>21553c44-ea62-475e-a8bb-62b2a3ee5ca5</c>, Params ▸ Util). Captures the
    /// full param state under <c>gh.genepool</c>: <c>count</c>, <c>decimals</c>,
    /// <c>minimum</c>, <c>maximum</c> and the ordered raw <c>values</c>.
    /// The type ships inside <c>GalapagosComponents.gha</c>, which is not a
    /// compile-time reference, so every member is resolved through reflection
    /// against the live object's type (cached per type).
    /// <para>
    /// Values mirror the native <c>Write()</c> semantics exactly: the private
    /// <c>m_values</c> list may be lazily short, in which case missing entries
    /// carry the range midpoint, and entries outside the limits are clamped —
    /// the same normalization the component's own <c>FixValueList</c> applies.
    /// Restore is all-or-nothing: the payload is fully validated, applied
    /// (decimals → bounds → count, then <c>m_values</c> rebuilt by
    /// <c>Clear()</c>/<c>Add()</c> with midpoint padding, matching the native
    /// <c>Read()</c> — the public indexer cannot be used because the real
    /// object names it <c>Value</c>, producing a <c>set_Value</c> accessor),
    /// then echo-verified against the live state; failures roll the pool back
    /// and report <c>genepool.invalid-state</c>.
    /// </para>
    /// <para>
    /// Decimal payloads travel as JSON numbers when they round-trip exactly
    /// through a double, and as invariant-culture strings otherwise — parsed
    /// documents materialize numbers as doubles, which is lossy past 15
    /// significant digits.
    /// </para>
    /// </summary>
    internal sealed class GenePoolHandler : IObjectHandler
    {
        /// <summary>The verified component GUID of <c>GalapagosGeneListObject</c>.</summary>
        internal static readonly Guid GenePoolGuid = new Guid("21553c44-ea62-475e-a8bb-62b2a3ee5ca5");

        private static readonly Dictionary<Type, Surface?> SurfaceCache = new Dictionary<Type, Surface?>();

        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/gh.genepool.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "gh.genepool";

        /// <inheritdoc/>
        public Guid ComponentGuid => GenePoolGuid;

        /// <inheritdoc/>
        public string ComponentName => "Gene Pool";

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj?.ComponentGuid == GenePoolGuid;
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
                    "genepool.unverified-surface",
                    $"Component '{obj?.Name}' is a Gene Pool but its reflection surface does not match the verified contract; state was not captured.");
                return;
            }

            var minimum = (decimal)surface.Minimum.GetValue(obj)!;
            var maximum = (decimal)surface.Maximum.GetValue(obj)!;
            var count = (int)surface.Count.GetValue(obj)!;
            var decimals = (int)surface.Decimals.GetValue(obj)!;
            var stored = surface.Values.GetValue(obj) as IList;

            var values = new JArray();
            for (var i = 0; i < count; i++)
            {
                values.Add(EncodeDecimal(EffectiveValue(stored, i, minimum, maximum)));
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[this.ExtensionKey] = new JObject
            {
                ["count"] = count,
                ["decimals"] = decimals,
                ["minimum"] = EncodeDecimal(minimum),
                ["maximum"] = EncodeDecimal(maximum),
                ["values"] = values,
            };
        }

        /// <inheritdoc/>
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

            if (!TryReadPayload(payload, out var state, out var error))
            {
                ReportInvalid(component, obj, error!);
                return;
            }

            var surface = ResolveSurface(obj);
            if (surface == null)
            {
                ReportInvalid(component, obj, "the live object's reflection surface does not match the verified contract");
                return;
            }

            Apply(component, obj, surface, state);
        }

        /// <summary>
        /// Reads the effective value the component would emit for index
        /// <paramref name="index"/>: the stored raw value clamped to the limits,
        /// or the range midpoint when <c>m_values</c> is lazily short.
        /// </summary>
        private static decimal EffectiveValue(IList? stored, int index, decimal minimum, decimal maximum)
        {
            var raw = stored != null && index < stored.Count
                ? Convert.ToDecimal(stored[index], CultureInfo.InvariantCulture)
                : Midpoint(minimum, maximum);
            return Clamp(raw, minimum, maximum);
        }

        private static decimal Midpoint(decimal minimum, decimal maximum)
        {
            return 0.5m * (minimum + maximum);
        }

        private static decimal Clamp(decimal value, decimal minimum, decimal maximum)
        {
            return value < minimum ? minimum : value > maximum ? maximum : value;
        }

        /// <summary>
        /// Encodes a decimal losslessly: a JSON number when the value survives
        /// the double round-trip verbatim, an invariant-culture string otherwise
        /// (parsed documents decode floats as doubles, which rounds to ~15
        /// significant digits).
        /// </summary>
        internal static JToken EncodeDecimal(decimal value)
        {
            var asDouble = (double)value;
            return (decimal)asDouble == value
                ? new JValue(asDouble)
                : new JValue(value.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// Decodes a decimal from a JSON number or an invariant-culture string.
        /// </summary>
        private static bool TryDecodeDecimal(JToken? token, out decimal value)
        {
            value = 0m;
            switch (token)
            {
                case JValue { Type: JTokenType.Float or JTokenType.Integer } number:
                    try
                    {
                        value = Convert.ToDecimal(number.Value, CultureInfo.InvariantCulture);
                        return true;
                    }
                    catch
                    {
                        return false;
                    }

                case JValue { Type: JTokenType.String } text when
                    text.Value is string s &&
                    decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed):
                    value = parsed;
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Validates the whole payload into a detached state model; nothing is
        /// applied until every field parses.
        /// </summary>
        private static bool TryReadPayload(JObject payload, out PoolState state, out string? error)
        {
            state = default;
            error = null;

            if (payload["count"] is not JValue { Type: JTokenType.Integer } countToken ||
                countToken.Value<long>() is < 0 or > 1000000)
            {
                error = "'count' must be a non-negative integer.";
                return false;
            }

            if (payload["decimals"] is not JValue { Type: JTokenType.Integer } decimalsToken ||
                decimalsToken.Value<long>() is < 0 or > 12)
            {
                error = "'decimals' must be an integer between 0 and 12.";
                return false;
            }

            if (!TryDecodeDecimal(payload["minimum"], out var minimum))
            {
                error = "'minimum' must be a decimal number (or invariant string).";
                return false;
            }

            if (!TryDecodeDecimal(payload["maximum"], out var maximum))
            {
                error = "'maximum' must be a decimal number (or invariant string).";
                return false;
            }

            if (maximum < minimum)
            {
                error = "'maximum' must be greater than or equal to 'minimum'.";
                return false;
            }

            var values = new List<decimal>();
            if (payload["values"] is not JArray items)
            {
                error = "'values' must be an array of decimal numbers.";
                return false;
            }

            for (var i = 0; i < items.Count; i++)
            {
                if (!TryDecodeDecimal(items[i], out var item))
                {
                    error = $"'values' item {i} must be a decimal number (or invariant string).";
                    return false;
                }

                values.Add(item);
            }

            state = new PoolState(
                (int)countToken.Value<long>(),
                (int)decimalsToken.Value<long>(),
                minimum,
                maximum,
                values);
            return true;
        }

        /// <summary>
        /// Applies the validated state in the native <c>Read()</c> order —
        /// decimals, limits, count, then a rebuild of the private
        /// <c>m_values</c> list — and echo-verifies every written entry against
        /// the live state. Bounds are assigned so the valid window only grows
        /// during the swap (defensive: the verified setters write raw values
        /// and tolerate an inverted range, but the ordering stays valid for any
        /// future implementation that does not). The values list is rebuilt the
        /// way <c>Read()</c> does — <c>Clear()</c> then <c>Add()</c> per index,
        /// clamped payload values first and the range midpoint padding the rest
        /// — so the list always ends exactly <c>count</c>-long without invoking
        /// the indexer's per-write <c>FixValueList</c> pass. No explicit
        /// <c>ExpireSolution</c>: the caller's document-level solve refreshes.
        /// </summary>
        private static void Apply(GhJsonComponent component, IGH_DocumentObject obj, Surface surface, PoolState state)
        {
            var backup = CaptureBackup(obj, surface);
            try
            {
                surface.Decimals.SetValue(obj, state.Decimals);

                var currentMax = (decimal)surface.Maximum.GetValue(obj)!;
                if (state.Minimum >= currentMax)
                {
                    surface.Maximum.SetValue(obj, state.Maximum);
                    surface.Minimum.SetValue(obj, state.Minimum);
                }
                else
                {
                    surface.Minimum.SetValue(obj, state.Minimum);
                    surface.Maximum.SetValue(obj, state.Maximum);
                }

                surface.Count.SetValue(obj, state.Count);

                var stored = surface.Values.GetValue(obj) as IList;
                if (stored == null)
                {
                    RestoreBackup(obj, surface, backup);
                    ReportInvalid(component, obj, "the values list could not be accessed");
                    return;
                }

                var applied = Math.Min(state.Values.Count, state.Count);
                stored.Clear();
                for (var i = 0; i < state.Count; i++)
                {
                    var value = i < applied
                        ? Clamp(state.Values[i], state.Minimum, state.Maximum)
                        : Midpoint(state.Minimum, state.Maximum);
                    stored.Add(value);
                }

                if (!Verify(obj, surface, state, applied))
                {
                    RestoreBackup(obj, surface, backup);
                    ReportInvalid(component, obj, "the restored state did not echo back correctly");
                    return;
                }
            }
            catch (Exception ex)
            {
                RestoreBackup(obj, surface, backup);
                ReportInvalid(component, obj, $"state apply failed ({ex.Message})");
            }
        }

        /// <summary>
        /// Snapshots the raw private state so a failed apply can roll back.
        /// </summary>
        private static PoolBackup CaptureBackup(IGH_DocumentObject obj, Surface surface)
        {
            var stored = surface.Values.GetValue(obj) as IList;
            var values = new List<decimal>();
            if (stored != null)
            {
                foreach (var item in stored)
                {
                    values.Add(Convert.ToDecimal(item, CultureInfo.InvariantCulture));
                }
            }

            return new PoolBackup(
                (decimal)surface.Minimum.GetValue(obj)!,
                (decimal)surface.Maximum.GetValue(obj)!,
                (int)surface.Count.GetValue(obj)!,
                (int)surface.Decimals.GetValue(obj)!,
                values);
        }

        private static void RestoreBackup(IGH_DocumentObject obj, Surface surface, PoolBackup backup)
        {
            try
            {
                surface.Minimum.SetValue(obj, backup.Minimum);
                surface.Maximum.SetValue(obj, backup.Maximum);
                surface.Decimals.SetValue(obj, backup.Decimals);
                surface.Count.SetValue(obj, backup.Count);

                var stored = surface.Values.GetValue(obj) as IList;
                if (stored != null)
                {
                    stored.Clear();
                    foreach (var value in backup.Values)
                    {
                        stored.Add(value);
                    }
                }
            }
            catch
            {
                // Rollback is best-effort; the original diagnostic stands.
            }
        }

        /// <summary>
        /// Re-reads the live state and requires the applied entries to equal the
        /// clamped payload values (entries the payload left unspecified are the
        /// native pad/preservation zone and are intentionally not compared).
        /// </summary>
        private static bool Verify(IGH_DocumentObject obj, Surface surface, PoolState state, int applied)
        {
            if ((int)surface.Count.GetValue(obj)! != state.Count ||
                (int)surface.Decimals.GetValue(obj)! != state.Decimals ||
                (decimal)surface.Minimum.GetValue(obj)! != state.Minimum ||
                (decimal)surface.Maximum.GetValue(obj)! != state.Maximum)
            {
                return false;
            }

            var stored = surface.Values.GetValue(obj) as IList;
            for (var i = 0; i < applied; i++)
            {
                var expected = Clamp(state.Values[i], state.Minimum, state.Maximum);
                var actual = EffectiveValue(stored, i, state.Minimum, state.Maximum);
                if (actual != expected)
                {
                    return false;
                }
            }

            return true;
        }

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

        /// <summary>
        /// Builds the verified surface for the concrete type. The contract was
        /// decompiled from <c>GalapagosComponents.gha</c> v8.37: public
        /// <c>decimal Minimum/Maximum</c> (raw setters), public
        /// <c>int Count/Decimals</c> (clamping setters), and a private
        /// <c>List&lt;decimal&gt; m_values</c>. The public indexer is
        /// intentionally not required — the real object names it
        /// <c>Value</c> (<c>[IndexerName("Value")]</c>), so its IL accessor is
        /// <c>set_Value</c>, and restore writes through <c>m_values</c>
        /// directly instead.
        /// </summary>
        private static Surface? BuildSurface(Type type)
        {
            var minimum = type.GetProperty("Minimum", BindingFlags.Public | BindingFlags.Instance);
            var maximum = type.GetProperty("Maximum", BindingFlags.Public | BindingFlags.Instance);
            var count = type.GetProperty("Count", BindingFlags.Public | BindingFlags.Instance);
            var decimals = type.GetProperty("Decimals", BindingFlags.Public | BindingFlags.Instance);
            var values = type.GetField("m_values", BindingFlags.NonPublic | BindingFlags.Instance);

            if (minimum?.PropertyType != typeof(decimal) || !minimum.CanWrite || !minimum.CanRead ||
                maximum?.PropertyType != typeof(decimal) || !maximum.CanWrite || !maximum.CanRead ||
                count?.PropertyType != typeof(int) || !count.CanWrite || !count.CanRead ||
                decimals?.PropertyType != typeof(int) || !decimals.CanWrite || !decimals.CanRead ||
                values == null ||
                !typeof(IList).IsAssignableFrom(values.FieldType))
            {
                return null;
            }

            return new Surface(minimum, maximum, count, decimals, values);
        }

        private static void ReportInvalid(GhJsonComponent component, IGH_DocumentObject obj, string detail)
        {
            HandlerExecutionContext.Report(
                component,
                GhJsonDiagnosticSeverity.Warning,
                "genepool.invalid-state",
                $"Component '{obj.Name}' gene pool state was not applied: {detail}.");
        }

        /// <summary>The validated payload model applied in one shot.</summary>
        private readonly struct PoolState
        {
            internal PoolState(int count, int decimals, decimal minimum, decimal maximum, List<decimal> values)
            {
                this.Count = count;
                this.Decimals = decimals;
                this.Minimum = minimum;
                this.Maximum = maximum;
                this.Values = values;
            }

            internal int Count { get; }

            internal int Decimals { get; }

            internal decimal Minimum { get; }

            internal decimal Maximum { get; }

            internal List<decimal> Values { get; }
        }

        /// <summary>The raw state snapshot used for rollback.</summary>
        private readonly struct PoolBackup
        {
            internal PoolBackup(decimal minimum, decimal maximum, int count, int decimals, List<decimal> values)
            {
                this.Minimum = minimum;
                this.Maximum = maximum;
                this.Count = count;
                this.Decimals = decimals;
                this.Values = values;
            }

            internal decimal Minimum { get; }

            internal decimal Maximum { get; }

            internal int Count { get; }

            internal int Decimals { get; }

            internal List<decimal> Values { get; }
        }

        /// <summary>The verified reflection surface for one concrete type.</summary>
        internal sealed class Surface
        {
            internal Surface(
                PropertyInfo minimum,
                PropertyInfo maximum,
                PropertyInfo count,
                PropertyInfo decimals,
                FieldInfo values)
            {
                this.Minimum = minimum;
                this.Maximum = maximum;
                this.Count = count;
                this.Decimals = decimals;
                this.Values = values;
            }

            internal PropertyInfo Minimum { get; }

            internal PropertyInfo Maximum { get; }

            internal PropertyInfo Count { get; }

            internal PropertyInfo Decimals { get; }

            internal FieldInfo Values { get; }
        }
    }
}
