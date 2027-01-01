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
using System.Drawing;

using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;

using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Grasshopper.GUI.Gradient;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the Gradient component (<see cref="GH_GradientControl"/>) state.
    /// Captures the interpolation mode and every grip's position plus left/right
    /// colours under the <c>gh.gradient</c> extension. Editor-only state
    /// (locked flag, selected grip, presets, colour-picker UI) is not captured.
    /// Restore is all-or-nothing: a malformed payload reports
    /// <c>gradient.invalid-state</c> and leaves the live gradient untouched.
    /// </summary>
    internal sealed class GradientHandler : IObjectHandler
    {
        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/gh.gradient.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "gh.gradient";

        /// <inheritdoc/>
        string IObjectHandler.ComponentName => "Gradient";

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is GH_GradientControl;
        }

        /// <inheritdoc/>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            if (obj is not GH_GradientControl control || control.Gradient == null)
            {
                return;
            }

            var gradient = control.Gradient;
            var grips = new JArray();
            for (var i = 0; i < gradient.GripCount; i++)
            {
                var grip = gradient[i];
                grips.Add(new JObject
                {
                    ["position"] = grip.Parameter,
                    ["left"] = DataTypeRegistry.Serialize(grip.ColourLeft),
                    ["right"] = DataTypeRegistry.Serialize(grip.ColourRight),
                });
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[ExtensionKey] = new JObject
            {
                ["linear"] = gradient.Linear,
                ["grips"] = grips,
            };
        }

        /// <inheritdoc/>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (obj is not GH_GradientControl control ||
                component?.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(ExtensionKey, out var extData))
            {
                return;
            }

            // Parsed documents materialize extension values as CLR dictionaries
            // and lists; normalize back to the JObject shape handlers emit.
            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "gradient.invalid-state",
                    $"Component '{obj.Name}' gradient state was not applied: payload is not an object.");
                return;
            }

            if (!TryBuildGradient(payload, out var replacement, out var error))
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "gradient.invalid-state",
                    $"Component '{obj.Name}' gradient state was not applied: {error}.");
                return;
            }

            control.Gradient = replacement;
        }

        /// <summary>
        /// Validates the payload and builds a detached <see cref="GH_Gradient"/>
        /// so a malformed document never leaves a half-applied gradient behind.
        /// </summary>
        private static bool TryBuildGradient(JObject payload, out GH_Gradient gradient, out string? error)
        {
            gradient = null!;
            error = null;

            if (payload["linear"] is not JValue { Type: JTokenType.Boolean } linearToken)
            {
                error = "'linear' must be a boolean.";
                return false;
            }

            if (payload["grips"] is not JArray gripTokens)
            {
                error = "'grips' must be an array.";
                return false;
            }

            var staged = new List<(double Position, Color Left, Color Right)>();
            for (var i = 0; i < gripTokens.Count; i++)
            {
                if (gripTokens[i] is not JObject gripObj)
                {
                    error = $"grip {i} must be an object.";
                    return false;
                }

                double position;
                try
                {
                    position = gripObj["position"] is JValue { Type: JTokenType.Float or JTokenType.Integer } positionToken
                        ? positionToken.Value<double>()
                        : double.NaN;
                }
                catch
                {
                    position = double.NaN;
                }

                if (!double.IsFinite(position))
                {
                    error = $"grip {i} 'position' must be a finite number.";
                    return false;
                }

                if (!TryDecodeColor(gripObj["left"], out var left, out var leftError))
                {
                    error = $"grip {i} 'left': {leftError}";
                    return false;
                }

                if (!TryDecodeColor(gripObj["right"], out var right, out var rightError))
                {
                    error = $"grip {i} 'right': {rightError}";
                    return false;
                }

                staged.Add((position, left, right));
            }

            var replacement = new GH_Gradient { Linear = linearToken.Value<bool>() };

            // The parameterless constructor seeds default grips; remove them so
            // only the serialized grips survive.
            while (replacement.GripCount > 0)
            {
                replacement.RemoveGrip(0);
            }

            foreach (var (position, left, right) in staged)
            {
                replacement.AddGrip(new GH_Grip(position, left, right));
            }

            gradient = replacement;
            return true;
        }

        private static bool TryDecodeColor(JToken? token, out Color color, out string? error)
        {
            color = default;
            error = null;

            if (token is not JValue { Type: JTokenType.String } valueToken ||
                valueToken.Value is not string text ||
                string.IsNullOrWhiteSpace(text))
            {
                error = "expected an 'argb:A,R,G,B' string.";
                return false;
            }

            var decoded = GhJsonValueCodec.Decode(text);
            if (decoded.Kind == GhJsonValueKind.Value && decoded.Value is Color decodedColor)
            {
                color = decodedColor;
                return true;
            }

            error = $"'{text}' is not a valid colour encoding.";
            return false;
        }
    }
}
