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

using System.Collections.Generic;
using GhJSON.Core.SchemaModels;
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for input/output parameter identification.
    /// </summary>
    internal sealed class IOIdentificationHandler : IObjectHandler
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
            if (obj is IGH_Component comp)
            {
                // Lists are pre-initialized by orchestrator, just add to them
                SerializeParameters(comp.Params.Input, component.InputSettings);
                SerializeParameters(comp.Params.Output, component.OutputSettings);
            }
            else if (obj is IGH_Param param)
            {
                // Floating parameters have their settings serialized as output settings
                // List is guaranteed to exist by orchestrator
                component.OutputSettings.Add(CreateParameterSettings(param));
            }
        }

        /// <inheritdoc/>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (obj is IGH_Component)
            {
                // Settings bind through the shared ParameterBinding seam: variable
                // parameter sides pair positionally after maintenance, ordinary
                // sides bind by unique exact name.
                foreach (var side in new[] { GH_ParameterSide.Input, GH_ParameterSide.Output })
                {
                    foreach (var (paramSettings, param) in HandlerExecutionContext.BindParameters(component, obj, side))
                    {
                        ApplyParameterSettings(paramSettings, param);
                    }
                }
            }
            else if (obj is IGH_Param param)
            {
                var pairs = ParameterBinding.Bind(component.OutputSettings, new[] { param }, ordered: false);
                foreach (var (paramSettings, boundParam) in pairs)
                {
                    ApplyParameterSettings(paramSettings, boundParam);
                }
            }
        }

        private static void SerializeParameters(
            IList<IGH_Param> parameters,
            List<GhJsonParameterSettings> settings)
        {
            if (parameters == null || parameters.Count == 0)
            {
                return;
            }

            foreach (var param in parameters)
            {
                var paramSettings = CreateParameterSettings(param);
                settings.Add(paramSettings);
            }
        }

        /// <summary>
        /// Computes the <see cref="GhJsonParameterSettings.ParameterName"/> a
        /// parameter serializes under: the parameter's name, or a
        /// <c>param_{instanceGuid}</c> fallback when the name is empty. Every
        /// handler that enriches or looks up a settings entry for the same
        /// parameter must use this same key, or an unnamed parameter ends up
        /// with a duplicated settings entry (one keyed by the fallback, one by
        /// the empty name).
        /// </summary>
        /// <param name="param">The live parameter.</param>
        /// <returns>The settings key.</returns>
        internal static string ParameterSettingsName(IGH_Param param)
        {
            return string.IsNullOrEmpty(param.Name)
                ? $"param_{param.InstanceGuid}"
                : param.Name;
        }

        private static GhJsonParameterSettings CreateParameterSettings(IGH_Param param)
        {
            var settings = new GhJsonParameterSettings
            {
                ParameterName = ParameterSettingsName(param)
            };

            if (param.NickName != param.Name)
            {
                settings.NickName = param.NickName;
            }

            return settings;
        }

        private static void ApplyParameterSettings(GhJsonParameterSettings settings, IGH_Param param)
        {
            if (!string.IsNullOrEmpty(settings.NickName))
            {
                param.NickName = settings.NickName;
            }
        }
    }
}
