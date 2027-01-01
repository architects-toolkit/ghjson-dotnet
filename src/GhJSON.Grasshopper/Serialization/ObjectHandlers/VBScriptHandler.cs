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
using GhJSON.Core.NameResolution;
using GhJSON.Core.SchemaModels;

using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the Rhino 8 VB Script component and its superseded
    /// <c>Component_VBNET_Script_OBSOLETE</c> variant. Both carry a
    /// <c>ScriptComponents.ScriptSource</c> object — the current component
    /// exposes it as a public property, the obsolete one as a private
    /// <c>m_script</c> field — captured under the <c>gh.vbscript</c> extension.
    /// </summary>
    internal sealed class VBScriptHandler : BaseScriptHandler
    {
        public override string ExtensionKey => "gh.vbscript";

        public override Guid ComponentGuid => ScriptComponentRegistry.VB;

        public override string ComponentName => "VB Script";

        /// <inheritdoc/>
        public override bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is IGH_Component comp &&
                   (comp.ComponentGuid == ScriptComponentRegistry.VB ||
                    comp.ComponentGuid == ScriptComponentRegistry.VBObsolete);
        }

        public override void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            if (obj is not IGH_Component scriptComp)
            {
                return;
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();

            var vbCode = ScriptSourceSections.ExtractSections(scriptComp);
            if (vbCode == null)
            {
                return;
            }

            var data = new Dictionary<string, object>
            {
                ["vbCode"] = vbCode,
            };

            if (TryReadUsingStandardOutputParam(scriptComp, out var showStdOutput))
            {
                data["showStandardOutput"] = showStdOutput;
            }

            component.ComponentState.Extensions[ExtensionKey] = data;
        }

        public override void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (obj is not IGH_Component scriptComp ||
                component.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(ExtensionKey, out var extData) ||
                extData is not Dictionary<string, object> data)
            {
                return;
            }

            if (data.TryGetValue("vbCode", out var vbCodeObj) && vbCodeObj is Dictionary<string, object> vbCode)
            {
                ScriptSourceSections.ApplySections(scriptComp, vbCode);
            }

            if (data.TryGetValue("showStandardOutput", out var showObj) && bool.TryParse(showObj?.ToString(), out var desired))
            {
                TryApplyUsingStandardOutputParam(scriptComp, desired);
            }
        }
    }
}
