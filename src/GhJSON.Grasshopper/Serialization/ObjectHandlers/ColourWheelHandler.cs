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

using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;

using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the Colour Wheel component (<see cref="GH_ColourWheel"/>)
    /// state. Captures the wheel style and every colour-grip parameter that
    /// defines the generated palette under the <c>gh.colourwheel</c> extension:
    /// the ordered grip angles (<c>grips</c>), the two luminance stops
    /// (<c>luminance</c>), the two saturation stops (<c>saturation</c>) and the
    /// per-grip angle ranges (<c>ranges</c>). Editor-only state (dragging,
    /// wheel geometry) is not captured.
    /// Values travel through the same <c>ColourGrips</c> archive chunk the
    /// native <see cref="GH_ColourWheelState"/> uses for .gh files, so capture
    /// and restore stay aligned with the official persistence contract.
    /// Restore is all-or-nothing: a malformed payload reports
    /// <c>colourwheel.invalid-state</c> and leaves the live state untouched.
    /// </summary>
    internal sealed class ColourWheelHandler : IObjectHandler
    {
        private const string GripsChunkName = "ColourGrips";

        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/gh.colourwheel.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "gh.colourwheel";

        /// <inheritdoc/>
        string IObjectHandler.ComponentName => "Colour Wheel";

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is GH_ColourWheel;
        }

        /// <inheritdoc/>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            if (obj is not GH_ColourWheel wheel)
            {
                return;
            }

            var state = wheel.State;
            if (state == null)
            {
                return;
            }

            // The state object writes its palette definition into a nested
            // "ColourGrips" chunk; reading the items back through the reader
            // API yields exactly the values the .gh archive would persist.
            var chunk = new GH_LooseChunk("root");
            if (!state.Write(chunk))
            {
                return;
            }

            var grips = chunk.FindChunk(GripsChunkName);
            if (grips == null)
            {
                return;
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[ExtensionKey] = new JObject
            {
                ["style"] = state.Style.ToString(),
                ["grips"] = ToArray(grips, "Grip"),
                ["luminance"] = ToArray(grips, "Lum"),
                ["saturation"] = ToArray(grips, "Sat"),
                ["ranges"] = ToArray(grips, "Range"),
            };
        }

        /// <inheritdoc/>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (obj is not GH_ColourWheel wheel ||
                component?.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(ExtensionKey, out var extData))
            {
                return;
            }

            // Parsed documents materialize extension values as CLR dictionaries
            // and lists; normalize back to the JObject shape capture emits.
            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                ReportInvalid(component, obj, "payload is not an object");
                return;
            }

            if (!TryBuildChunk(payload, out var chunk, out var error))
            {
                ReportInvalid(component, obj, error!);
                return;
            }

            var state = wheel.State;
            if (state == null)
            {
                ReportInvalid(component, obj, "the component exposes no colour wheel state");
                return;
            }

            try
            {
                state.Read(chunk);
            }
            catch (Exception ex)
            {
                ReportInvalid(component, obj, $"native state restore failed ({ex.Message})");
            }
        }

        /// <summary>
        /// Reads every indexed item group (<paramref name="itemName"/>) in
        /// declaration order. Absent indices terminate the series, matching how
        /// the native writer lays items out.
        /// </summary>
        private static JArray ToArray(GH_IReader chunk, string itemName)
        {
            var array = new JArray();
            for (var i = 0; chunk.ItemExists(itemName, i); i++)
            {
                array.Add(chunk.GetDouble(itemName, i));
            }

            return array;
        }

        /// <summary>
        /// Validates the payload and builds a detached archive chunk so a
        /// malformed document never leaves a half-applied wheel state behind.
        /// </summary>
        private static bool TryBuildChunk(JObject payload, out GH_LooseChunk chunk, out string? error)
        {
            chunk = null!;
            error = null;

            if (payload["style"] is not JValue { Type: JTokenType.String } styleToken ||
                styleToken.Value is not string styleName ||
                string.IsNullOrWhiteSpace(styleName))
            {
                error = "'style' must be a colour wheel style name.";
                return false;
            }

            if (!Enum.TryParse<GH_ColourWheelStyle>(styleName, ignoreCase: true, out var style))
            {
                error = $"'style' '{styleName}' is not a valid colour wheel style.";
                return false;
            }

            if (!TryReadDoubleArray(payload["grips"], "grips", out var grips, out error) ||
                !TryReadDoubleArray(payload["luminance"], "luminance", out var luminance, out error) ||
                !TryReadDoubleArray(payload["saturation"], "saturation", out var saturation, out error) ||
                !TryReadDoubleArray(payload["ranges"], "ranges", out var ranges, out error))
            {
                return false;
            }

            var root = new GH_LooseChunk("root");
            var gripsChunk = root.CreateChunk(GripsChunkName);
            for (var i = 0; i < grips.Count; i++)
            {
                gripsChunk.SetDouble("Grip", i, grips[i]);
            }

            for (var i = 0; i < luminance.Count; i++)
            {
                gripsChunk.SetDouble("Lum", i, luminance[i]);
            }

            for (var i = 0; i < saturation.Count; i++)
            {
                gripsChunk.SetDouble("Sat", i, saturation[i]);
            }

            for (var i = 0; i < ranges.Count; i++)
            {
                gripsChunk.SetDouble("Range", i, ranges[i]);
            }

            gripsChunk.SetInt32("Style", Convert.ToInt32(style));
            chunk = root;
            return true;
        }

        private static bool TryReadDoubleArray(
            JToken? token,
            string field,
            out List<double> values,
            out string? error)
        {
            values = new List<double>();
            error = null;

            if (token is not JArray items)
            {
                error = $"'{field}' must be an array of finite numbers.";
                return false;
            }

            for (var i = 0; i < items.Count; i++)
            {
                if (items[i] is not JValue { Type: JTokenType.Float or JTokenType.Integer } number)
                {
                    error = $"'{field}' item {i} must be a finite number.";
                    return false;
                }

                double value;
                try
                {
                    value = number.Value<double>();
                }
                catch
                {
                    error = $"'{field}' item {i} must be a finite number.";
                    return false;
                }

                if (!double.IsFinite(value))
                {
                    error = $"'{field}' item {i} must be a finite number.";
                    return false;
                }

                values.Add(value);
            }

            return true;
        }

        private static void ReportInvalid(GhJsonComponent component, IGH_DocumentObject obj, string detail)
        {
            HandlerExecutionContext.Report(
                component,
                GhJsonDiagnosticSeverity.Warning,
                "colourwheel.invalid-state",
                $"Component '{obj.Name}' colour wheel state was not applied: {detail}.");
        }
    }
}
