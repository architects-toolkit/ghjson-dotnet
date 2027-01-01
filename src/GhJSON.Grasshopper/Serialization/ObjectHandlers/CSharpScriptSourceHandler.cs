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
    /// Handler for the hidden classic C# Script component
    /// (<c>Component_CSNET_Script</c>) and its superseded
    /// <c>*_OBSOLETE</c> variant — the pre-Rhino-8 C# editor still shipped for
    /// backward compatibility. The source lives in a
    /// <c>ScriptComponents.ScriptSource</c> object (public property on the
    /// current component, private <c>m_script</c> field on the obsolete one)
    /// and is captured under the <c>gh.csharpscript</c> extension with the
    /// same <c>imports</c>/<c>script</c>/<c>additional</c> sections the VB
    /// Script handler uses. Unlike VB Script the component keeps its fixed
    /// <c>out</c>/<c>A</c> outputs, so no <c>showStandardOutput</c> option
    /// exists.
    /// </summary>
    internal sealed class CSharpScriptSourceHandler : BaseScriptHandler
    {
        public override string ExtensionKey => "gh.csharpscript";

        /// <inheritdoc/>
        public override string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/gh.csharpscript.schema.json";

        public override Guid ComponentGuid => ScriptComponentRegistry.CSharpClassic;

        public override string ComponentName => "C# Script";

        /// <inheritdoc/>
        public override bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is IGH_Component comp &&
                   (comp.ComponentGuid == ScriptComponentRegistry.CSharpClassic ||
                    comp.ComponentGuid == ScriptComponentRegistry.CSharpClassicObsolete);
        }

        public override void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            if (obj is not IGH_Component scriptComp)
            {
                return;
            }

            var csCode = ScriptSourceSections.ExtractSections(scriptComp);
            if (csCode == null)
            {
                return;
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[ExtensionKey] = new Dictionary<string, object>
            {
                ["csCode"] = csCode,
            };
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

            if (data.TryGetValue("csCode", out var csCodeObj) && csCodeObj is Dictionary<string, object> csCode)
            {
                ScriptSourceSections.ApplySections(scriptComp, csCode);
            }
        }
    }
}
