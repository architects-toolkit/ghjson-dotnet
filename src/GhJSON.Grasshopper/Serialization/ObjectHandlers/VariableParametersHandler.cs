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
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Reconciles the parameter list of variable-parameter components
    /// (<see cref="IGH_VariableParameterComponent"/>: Merge, Entwine, Stream
    /// Filter/Gate, Explode, Pick'n'Choose, etc.) with the counts declared in
    /// <c>inputSettings</c>/<c>outputSettings</c>.
    /// </summary>
    /// <remarks>
    /// Runs before the core I/O handlers so parameters created here receive
    /// names, modifiers, and internalized data through the normal pipeline, and
    /// so connection endpoints that target previously missing indexes resolve.
    /// Reconciliation is grow-only: declared settings never remove default
    /// parameters (documents are expected to list every existing parameter, so
    /// a full round-trip preserves the count; minimal documents keep component
    /// defaults). Script components are skipped — their parameter lifecycle is
    /// owned by <see cref="ScriptIOHandler"/>.
    /// </remarks>
    internal sealed class VariableParametersHandler : IObjectHandler
    {
        /// <inheritdoc/>
        /// <remarks>Runs before the core I/O handlers (priority 1000).</remarks>
        public int Priority => 1100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl => null;

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is IGH_VariableParameterComponent;
        }

        /// <inheritdoc/>
        public bool CanHandle(GhJsonComponent component)
        {
            return component.InputSettings?.Count > 0 || component.OutputSettings?.Count > 0;
        }

        /// <inheritdoc/>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            // Parameter lists are already fully captured by IOIdentificationHandler;
            // the declared counts are the contract this handler enforces on deserialize.
        }

        /// <inheritdoc/>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (obj is not IGH_Component comp || comp is not IGH_VariableParameterComponent varParamComp)
            {
                return;
            }

            // Script components recreate their parameters from settings; interfering
            // here would break their typed ScriptVariableParam creation. Detection is
            // owned by ScriptIOHandler so document and instance checks cannot diverge.
            if (ScriptIOHandler.OwnsParameterShape(component) || ScriptIOHandler.OwnsParameterShape(comp))
            {
                return;
            }

            // Ironbug_ObjParams/Ironbug_OutputParams implement the interface but
            // CanInsertParameter always returns false (ObjParams.CreateParameter
            // throws; OutputParams.CreateParameter returns null) — their inputs are
            // recreated through the components' own APIs by IronbugHandler, which
            // owns their parameter shape instead.
            if (IronbugHandler.OwnsParameterShape(comp))
            {
                return;
            }

            var grew = false;
            grew |= GrowParameters(component, comp, varParamComp, component.InputSettings, GH_ParameterSide.Input);
            grew |= GrowParameters(component, comp, varParamComp, component.OutputSettings, GH_ParameterSide.Output);

            // The live lists changed: any binding cached by an earlier handler is stale.
            HandlerExecutionContext.Current?.InvalidateParameterBindings();

            if (grew)
            {
                try
                {
                    varParamComp.VariableParameterMaintenance();
                }
                catch (Exception ex)
                {
#if DEBUG
                    Debug.WriteLine($"[VariableParametersHandler] VariableParameterMaintenance failed on '{comp.Name}': {ex.Message}");
#endif
                }
            }
        }

        /// <summary>
        /// Creates parameters until the live list reaches the declared count.
        /// Returns true when at least one parameter was created.
        /// </summary>
        private static bool GrowParameters(
            GhJsonComponent component,
            IGH_Component comp,
            IGH_VariableParameterComponent varParamComp,
            List<GhJsonParameterSettings>? settings,
            GH_ParameterSide side)
        {
            if (settings == null || settings.Count == 0)
            {
                return false;
            }

            var paramList = side == GH_ParameterSide.Input ? comp.Params.Input : comp.Params.Output;
            var sideLabel = side == GH_ParameterSide.Input ? "input" : "output";
            var created = false;

            // Grow-only contract: settings shorter than the live list never claim an
            // exact count — the surplus parameters stay, and the mismatch is reported
            // instead of silently shrinking targets.
            if (paramList.Count > settings.Count)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "params.count-mismatch",
                    $"Component '{comp.Name}' declares {settings.Count} {sideLabel} parameter(s) " +
                    $"but exposes {paramList.Count}; surplus parameters were kept.");
            }

            while (paramList.Count < settings.Count)
            {
                var index = paramList.Count;
                IGH_Param? param = null;

                try
                {
                    if (varParamComp.CanInsertParameter(side, index))
                    {
                        param = varParamComp.CreateParameter(side, index);
                    }
                }
                catch (Exception ex)
                {
#if DEBUG
                    Debug.WriteLine($"[VariableParametersHandler] CreateParameter({side}, {index}) failed on '{comp.Name}': {ex.Message}");
#endif
                }

                if (param == null)
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "params.grow-failed",
                        $"Component '{comp.Name}' declared {settings.Count} {sideLabel} parameter(s) " +
                        $"but only {paramList.Count} could be created; connections targeting " +
                        $"{sideLabel} index {index} or higher will be dropped.");
                    break;
                }

                if (side == GH_ParameterSide.Input)
                {
                    comp.Params.RegisterInputParam(param);
                }
                else
                {
                    comp.Params.RegisterOutputParam(param);
                }

                created = true;
            }

#if DEBUG
            if (created)
            {
                Debug.WriteLine($"[VariableParametersHandler] Grew '{comp.Name}' {sideLabel} parameters to {paramList.Count}");
            }
#endif

            return created;
        }
    }
}
