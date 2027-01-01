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
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization
{
    /// <summary>
    /// Shared parameter binding seam: pairs serialized <see cref="GhJsonParameterSettings"/>
    /// entries with live <see cref="IGH_Param"/> instances for one parameter side.
    /// Every settings consumer (identification, modifiers, internalized data) binds
    /// through this single contract so index authority and name rules cannot diverge.
    /// </summary>
    internal static class ParameterBinding
    {
        /// <summary>
        /// Binds serialized parameter settings to live parameters.
        /// </summary>
        /// <param name="settings">The serialized settings, in document order.</param>
        /// <param name="live">The live parameter list for the same side.</param>
        /// <param name="ordered">
        /// When <see langword="true"/> the side is positionally authoritative: settings
        /// and live parameters pair by index after variable-parameter maintenance, so
        /// repeated or renamed parameters still resolve deterministically. When
        /// <see langword="false"/> (ordinary sparse settings) each settings entry binds
        /// only to a live parameter whose <see cref="IGH_Param.Name"/> matches exactly
        /// and unambiguously; ambiguous or missing names produce no binding.
        /// </param>
        /// <returns>The bound (settings, parameter) pairs in settings order.</returns>
        internal static IReadOnlyList<(GhJsonParameterSettings Settings, IGH_Param Parameter)> Bind(
            IReadOnlyList<GhJsonParameterSettings>? settings,
            IList<IGH_Param>? live,
            bool ordered)
        {
            var pairs = new List<(GhJsonParameterSettings, IGH_Param)>();
            if (settings == null || settings.Count == 0 || live == null || live.Count == 0)
            {
                return pairs;
            }

            if (ordered)
            {
                var count = Math.Min(settings.Count, live.Count);
                for (var i = 0; i < count; i++)
                {
                    pairs.Add((settings[i], live[i]));
                }

                return pairs;
            }

            var byName = new Dictionary<string, IGH_Param>(StringComparer.Ordinal);
            var ambiguous = new HashSet<string>(StringComparer.Ordinal);
            foreach (var param in live)
            {
                var name = param?.Name;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                if (byName.ContainsKey(name))
                {
                    ambiguous.Add(name);
                }
                else
                {
                    byName[name] = param;
                }
            }

            foreach (var setting in settings)
            {
                var name = setting?.ParameterName;
                if (string.IsNullOrEmpty(name) || ambiguous.Contains(name))
                {
                    continue;
                }

                if (byName.TryGetValue(name, out var param))
                {
                    pairs.Add((setting, param));
                }
            }

            return pairs;
        }

        /// <summary>
        /// Determines whether the serialized side of <paramref name="obj"/> is
        /// positionally authoritative: only variable-parameter components whose
        /// parameter shape is owned by the grow/recreate pipeline (not script
        /// components, whose shape <see cref="ScriptIOHandler"/> rebuilds from
        /// settings) bind by index.
        /// </summary>
        /// <param name="component">The serialized component definition.</param>
        /// <param name="obj">The live document object.</param>
        /// <returns><see langword="true"/> when index binding applies.</returns>
        internal static bool UsesOrderedBinding(GhJsonComponent? component, IGH_DocumentObject obj)
        {
            if (component == null ||
                obj is not IGH_Component comp ||
                comp is not IGH_VariableParameterComponent)
            {
                return false;
            }

            return !ScriptIOHandler.OwnsParameterShape(component) &&
                   !ScriptIOHandler.OwnsParameterShape(comp);
        }
    }
}
