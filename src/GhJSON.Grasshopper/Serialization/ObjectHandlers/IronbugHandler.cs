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
using System.Reflection;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using GH_IO.Serialization;
using GH_IO.Types;
using Grasshopper.Kernel;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for Ironbug components (<c>Ironbug.Grasshopper.gha</c> — the
    /// Ladybug Tools family OpenStudio/EnergyPlus HVAC plugin) whose native
    /// <c>Write()</c> persists custom archive content beyond the standard
    /// <c>GH_DocumentObject</c>/<c>GH_Component</c>/<c>GH_ActiveObject</c>
    /// surface. Verified against the installed 1.22.0.0 build (~266 document
    /// objects — the persisted surface lives on shared base classes):
    /// <c>Ironbug_Component</c> writes <c>InstanceVersion</c> and
    /// <c>IconDisplayMode</c>; <c>Ironbug_HVACComponent</c> writes
    /// <c>_dupNum</c> (whose <c>Read()</c> re-registers the
    /// <c>DuplicateNumber_</c> input via <c>AddDupParam()</c>);
    /// <c>Ironbug_ObjParams</c> writes <c>DataFieldSetType</c> (the
    /// <c>IB_*_FieldSet</c> type name that rebuilds <c>FieldSet</c>);
    /// <c>Ironbug_OutputParams</c> writes <c>_outputFrequency</c>;
    /// <c>Ironbug_SaveOSModel</c> writes <c>OverrideMode</c>/<c>_writeMode</c>;
    /// <c>Ironbug_ThermalZone</c> writes
    /// <c>IsAirTerminalPriorToZoneEquipments</c>/<c>_allowMultiAirloops</c>;
    /// <c>Ironbug_PlantBranches</c> writes <c>mapBranchToLoop</c>; the VRF
    /// terminal components write <c>_airloop</c>.
    /// <para>
    /// Under <c>ironbug.state</c> the whole non-standard surface travels as an
    /// archive delta — <see cref="ArchiveChunkProjection"/> projects scalar
    /// items and child chunks verbatim into <c>{ items, chunks }</c> and
    /// restore overlays the delta on the object's own <c>Write()</c> archive
    /// (<see cref="ArchiveChunkProjection.SeedReplayChunk"/>) before the
    /// component's native <c>Read()</c>, so a sparse payload can only
    /// override what it lists and can never unregister or re-stamp
    /// parameters.
    /// </para>
    /// <para>
    /// Variable-input caveat: <c>Ironbug_ObjParams</c> and
    /// <c>Ironbug_OutputParams</c> implement
    /// <see cref="IGH_VariableParameterComponent"/> but
    /// <c>CanInsertParameter</c> always returns <see langword="false"/>
    /// (<c>ObjParams.CreateParameter</c> throws
    /// <see cref="NotImplementedException"/>; <c>OutputParams.CreateParameter</c>
    /// returns <see langword="null"/>), so the generic
    /// <see cref="VariableParametersHandler"/> cannot grow their inputs — it is
    /// skipped via <see cref="OwnsParameterShape(IGH_Component)"/> and this
    /// handler recreates the declared <c>inputSettings</c> entries through the
    /// components' own APIs instead (<c>AddFieldToParam(IB_Field)</c> /
    /// <c>AddVariableToParam(string)</c>, reached by reflection — Ironbug is
    /// not a compile-time reference). <c>Ironbug_PlantBranches</c>/
    /// <c>Ironbug_AirLoopBranches</c> are ordinary variable-parameter
    /// components and keep the generic path.
    /// </para>
    /// </summary>
    internal sealed class IronbugHandler : IObjectHandler
    {
        /// <summary>The verified assembly name of the Ironbug Grasshopper plugin.</summary>
        internal const string IronbugAssemblyName = "Ironbug.Grasshopper";

        /// <summary>
        /// Full type name of the shared Ironbug component base — matched
        /// against the base-type chain so descendant components from the same
        /// assembly are covered.
        /// </summary>
        internal const string IronbugComponentBaseTypeName = "Ironbug.Grasshopper.Component.Ironbug_Component";

        /// <summary>The <c>Ironbug_ObjParams</c> type name (field-set param component).</summary>
        internal const string ObjParamsTypeName = "Ironbug.Grasshopper.Component.Ironbug_ObjParams";

        /// <summary>The <c>Ironbug_OutputParams</c> type name (output-variable param component).</summary>
        internal const string OutputParamsTypeName = "Ironbug.Grasshopper.Component.Ironbug_OutputParams";

        /// <summary>
        /// Top-level item names the standard
        /// <c>GH_DocumentObject</c>/<c>GH_Component</c>/<c>GH_ActiveObject</c>
        /// archive surface owns — excluded on capture and blocked on restore
        /// so the delta never touches core-pipeline fields.
        /// </summary>
        private static readonly HashSet<string> StandardItemNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Name",
            "NickName",
            "Description",
            "InstanceGuid",
            "MutableNickName",
            "IconDisplay",
            "Obsolete",
            "Exposure",
            "DataMapping",
            "Message",
            "RuntimeMessages",
            "AdditionalSources",
            "SourceInfo",
            "Hidden",
            "Locked",
            "Mutable",
            "Selected",
            "PrincipalIndex",
            "DataComparison",
            "InputId",
            "OutputId",
        };

        /// <inheritdoc/>
        /// <remarks>
        /// Runs before <see cref="VariableParametersHandler"/> (1100) so the
        /// recreated ObjParams/OutputParams inputs exist before the generic
        /// reconcile evaluates counts, and before the core I/O handlers apply
        /// names/modifiers to the new parameters.
        /// </remarks>
        public int Priority => 1200;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/ironbug.state.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "ironbug.state";

        /// <inheritdoc/>
        public Guid ComponentGuid => Guid.Empty;

        /// <inheritdoc/>
        public string? ComponentName => null;

        /// <inheritdoc/>
        /// <remarks>
        /// Claims components whose declaring assembly is named
        /// <c>Ironbug.Grasshopper</c> or whose base-type chain contains
        /// <c>Ironbug.Grasshopper.Component.Ironbug_Component</c>.
        /// </remarks>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            if (obj is not IGH_Component)
            {
                return false;
            }

            if (string.Equals(
                    obj.GetType().Assembly.GetName().Name,
                    IronbugAssemblyName,
                    StringComparison.Ordinal))
            {
                return true;
            }

            for (var type = obj.GetType(); type != null; type = type.BaseType)
            {
                if (string.Equals(type.FullName, IronbugComponentBaseTypeName, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Determines whether the live component is an Ironbug parameter-shape
        /// component (<c>Ironbug_ObjParams</c>/<c>Ironbug_OutputParams</c>)
        /// whose input list the generic variable-parameter reconcile cannot
        /// grow — this handler recreates the declared inputs instead.
        /// </summary>
        /// <param name="comp">The live component.</param>
        /// <returns><see langword="true"/> when the instance is Ironbug param-shape owned.</returns>
        internal static bool OwnsParameterShape(IGH_Component comp)
        {
            var typeName = comp?.GetType().FullName;
            return string.Equals(typeName, ObjParamsTypeName, StringComparison.Ordinal) ||
                   string.Equals(typeName, OutputParamsTypeName, StringComparison.Ordinal);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Runs the component's own <c>Write()</c> into a loose chunk and
        /// projects the non-standard items and child chunks verbatim —
        /// archive-driven, so no member-name guessing is needed. A component
        /// that yields neither emits no extension (and stays honestly
        /// uncovered). Entries the projection cannot represent are reported
        /// once by name.
        /// </remarks>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            if (obj == null)
            {
                return;
            }

            var chunk = new GH_LooseChunk("root");
            try
            {
                if (!obj.Write(chunk))
                {
                    return;
                }
            }
            catch
            {
                return;
            }

            var skipped = new List<string>();
            var projected = new JObject();
            ArchiveChunkProjection.ProjectChunk(
                chunk,
                IsNonStandardItem,
                IsNonStandardChunk,
                projected,
                skipped);

            if (skipped.Count > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "ironbug.unprojected-items",
                    $"Component '{obj.Name}' persists archive entrie(s) outside the representable scalar shape and they were not captured: {string.Join(", ", skipped)}.");
            }

            var extension = new JObject();
            if (projected["items"] is JObject items && items.Count > 0)
            {
                extension["items"] = items;
            }

            if (projected["chunks"] is JArray chunks && chunks.Count > 0)
            {
                extension["chunks"] = chunks;
            }

            if (extension.Count == 0)
            {
                return;
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[this.ExtensionKey] = extension;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Overlays the <c>items</c>/<c>chunks</c> delta on top of the
        /// component's own <c>Write()</c> archive and feeds it to the native
        /// <c>Read()</c> — the same replay contract <c>karamba.state</c> uses.
        /// The live base archive keeps <c>ParameterData</c>, identity and every
        /// unprojectable field intact so a sparse payload can only override
        /// what it lists. The replay re-establishes
        /// <c>Ironbug_ObjParams.FieldSet</c> (via <c>DataFieldSetType</c>) and
        /// re-registers the <c>DuplicateNumber_</c> input (via <c>_dupNum</c>)
        /// before the field/variable inputs below are reconciled. Standard
        /// surface names are filtered out so a crafted payload cannot re-stamp
        /// fields the core pipeline owns.
        /// </remarks>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (component == null || obj == null)
            {
                return;
            }

            if (component.ComponentState?.Extensions != null &&
                component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData))
            {
                if (ExtensionPayload.ToJToken(extData) is not JObject payload)
                {
                    return;
                }

                if (!this.CanHandle(obj))
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "ironbug.unexpected-target",
                        $"Component '{obj.Name}' declares 'ironbug.state' but is not an Ironbug component; the archive delta was not applied.");
                    return;
                }

                var skipped = new List<string>();
                var chunk = new GH_LooseChunk("root");
                ArchiveChunkProjection.SeedReplayChunk(obj, payload, chunk);
                if (!ArchiveChunkProjection.TryPopulateChunk(
                        payload,
                        chunk,
                        "ironbug.state",
                        IsReplayableItemName,
                        IsReplayableChunkName,
                        skipped,
                        out var error))
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "ironbug.invalid-state",
                        $"Component '{obj.Name}' has a malformed 'ironbug.state' payload ({error}); the archive delta was not applied.");
                    return;
                }

                if (skipped.Count > 0)
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "ironbug.skipped-items",
                        $"Component '{obj.Name}' skipped {skipped.Count} 'ironbug.state' entr{(skipped.Count == 1 ? "y" : "ies")} outside the replayable surface: {string.Join(", ", skipped)}.");
                }

                if (chunk.Items.Count > 0 || chunk.Chunks.Count > 0)
                {
                    try
                    {
                        if (!obj.Read(chunk))
                        {
                            HandlerExecutionContext.Report(
                                component,
                                GhJsonDiagnosticSeverity.Warning,
                                "ironbug.read-failed",
                                $"Component '{obj.Name}' rejected the replayed archive delta; the state was not applied.");
                        }
                    }
                    catch (Exception ex)
                    {
                        HandlerExecutionContext.Report(
                            component,
                            GhJsonDiagnosticSeverity.Warning,
                            "ironbug.read-failed",
                            $"Component '{obj.Name}' could not read the replayed archive delta ({ex.Message}); the state was not applied.");
                    }
                }
            }

            if (obj is IGH_Component comp && OwnsParameterShape(comp))
            {
                ReconcileDeclaredInputs(component, comp);
            }
        }

        // ─────────────────────── variable-input reconcile ───────────────────────

        /// <summary>
        /// Recreates the declared <c>inputSettings</c> entries that the generic
        /// variable-parameter reconcile cannot grow: <c>Ironbug_ObjParams</c>
        /// inputs come from <c>AddFieldToParam(IB_Field)</c> against the
        /// replay-rebuilt <c>FieldSet</c>; <c>Ironbug_OutputParams</c> inputs
        /// come from <c>AddVariableToParam(string)</c>. Both are private
        /// members reached by reflection — Ironbug is not a compile-time
        /// reference.
        /// </summary>
        private static void ReconcileDeclaredInputs(GhJsonComponent component, IGH_Component comp)
        {
            var declared = component.InputSettings;
            if (declared == null || declared.Count == 0)
            {
                return;
            }

            var type = comp.GetType();
            var changed = false;

            if (string.Equals(type.FullName, ObjParamsTypeName, StringComparison.Ordinal))
            {
                changed = ReconcileObjParams(component, comp, type, declared);
            }
            else if (string.Equals(type.FullName, OutputParamsTypeName, StringComparison.Ordinal))
            {
                changed = ReconcileOutputParams(component, comp, type, declared);
            }

            if (changed)
            {
                try
                {
                    comp.Params.OnParametersChanged();
                    comp.OnDisplayExpired(true);
                }
                catch
                {
                    // Display expiry is cosmetic — the params are registered.
                }

                HandlerExecutionContext.Current?.InvalidateParameterBindings();
            }
        }

        /// <summary>
        /// Adds one input per declared <c>inputSettings</c> entry through
        /// <c>AddFieldToParam</c>: the <c>IB_Field</c> is resolved inside the
        /// component's <c>FieldSet</c> by <c>FullName</c>/<c>FULLNAME</c>.
        /// </summary>
        private static bool ReconcileObjParams(
            GhJsonComponent component,
            IGH_Component comp,
            Type type,
            List<GhJsonParameterSettings> declared)
        {
            var fieldSetProp = type.GetProperty("FieldSet", BindingFlags.NonPublic | BindingFlags.Instance);
            var addField = type.GetMethod("AddFieldToParam", BindingFlags.NonPublic | BindingFlags.Instance);
            var fieldSet = fieldSetProp?.GetValue(comp) as IEnumerable;

            if (fieldSet == null || addField == null)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "ironbug.missing-fieldset",
                    $"Component '{comp.Name}' declares {declared.Count} input parameter(s) but its FieldSet could not be established (is 'DataFieldSetType' missing from 'ironbug.state'?); the inputs were not created.");
                return false;
            }

            var fields = new List<object>();
            foreach (var field in fieldSet)
            {
                if (field != null)
                {
                    fields.Add(field);
                }
            }

            var created = false;
            var unresolved = new List<string>();
            foreach (var settings in declared)
            {
                var name = settings?.ParameterName;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var field = FindField(fields, name!);
                if (field == null)
                {
                    unresolved.Add(name!);
                    continue;
                }

                try
                {
                    addField.Invoke(comp, new[] { field });
                    created = true;
                }
                catch (Exception ex)
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "ironbug.addfield-failed",
                        $"Component '{comp.Name}' could not add input '{name}' ({Innermost(ex)}); the parameter was not created.");
                }
            }

            if (unresolved.Count > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "ironbug.unresolved-fields",
                    $"Component '{comp.Name}' declares input(s) that match no field in its FieldSet and were not created: {string.Join(", ", unresolved)}.");
            }

            return created;
        }

        /// <summary>
        /// Adds one input per declared <c>inputSettings</c> entry through
        /// <c>AddVariableToParam(name)</c> — the EnergyPlus output-variable
        /// list is free-form text, so no lookup is needed.
        /// </summary>
        private static bool ReconcileOutputParams(
            GhJsonComponent component,
            IGH_Component comp,
            Type type,
            List<GhJsonParameterSettings> declared)
        {
            var addVariable = type.GetMethod("AddVariableToParam", BindingFlags.NonPublic | BindingFlags.Instance);
            if (addVariable == null)
            {
                return false;
            }

            var created = false;
            foreach (var settings in declared)
            {
                var name = settings?.ParameterName;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                try
                {
                    addVariable.Invoke(comp, new object[] { name! });
                    created = true;
                }
                catch (Exception ex)
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "ironbug.addvariable-failed",
                        $"Component '{comp.Name}' could not add output-variable input '{name}' ({Innermost(ex)}); the parameter was not created.");
                }
            }

            return created;
        }

        /// <summary>
        /// Finds an <c>IB_Field</c> whose <c>FullName</c> or <c>FULLNAME</c>
        /// matches the declared parameter name.
        /// </summary>
        private static object? FindField(List<object> fields, string name)
        {
            foreach (var field in fields)
            {
                var fullName = ReadFieldName(field, "FullName");
                if (string.Equals(fullName, name, StringComparison.Ordinal))
                {
                    return field;
                }
            }

            foreach (var field in fields)
            {
                var upper = ReadFieldName(field, "FULLNAME");
                if (string.Equals(upper, name, StringComparison.OrdinalIgnoreCase))
                {
                    return field;
                }
            }

            return null;
        }

        /// <summary>
        /// Reads a string member (property first, then field) off an
        /// <c>IB_Field</c> instance without a compile-time reference.
        /// </summary>
        private static string? ReadFieldName(object field, string memberName)
        {
            var type = field.GetType();
            var prop = type.GetProperty(memberName, BindingFlags.Public | BindingFlags.Instance);
            if (prop != null)
            {
                try
                {
                    return prop.GetValue(field) as string;
                }
                catch
                {
                    return null;
                }
            }

            var fi = type.GetField(memberName, BindingFlags.Public | BindingFlags.Instance);
            if (fi != null)
            {
                try
                {
                    return fi.GetValue(field) as string;
                }
                catch
                {
                    return null;
                }
            }

            return null;
        }

        private static string Innermost(Exception ex)
        {
            while (ex.InnerException != null)
            {
                ex = ex.InnerException;
            }

            return ex.Message;
        }

        // ─────────────────────────── filters ───────────────────────────

        /// <summary>Whether an archive item is part of the non-standard delta.</summary>
        private static bool IsNonStandardItem(GH_Item item)
        {
            return !string.IsNullOrEmpty(item.Name) &&
                !StandardItemNames.Contains(item.Name!);
        }

        /// <summary>Whether a child archive chunk is part of the non-standard delta.</summary>
        private static bool IsNonStandardChunk(GH_IChunk chunk)
        {
            return !IsStandardChunkName(chunk.Name);
        }

        /// <summary>Whether a payload item name may be replayed into <c>Read()</c>.</summary>
        private static bool IsReplayableItemName(string name)
        {
            return !StandardItemNames.Contains(name);
        }

        /// <summary>Whether a payload chunk name may be replayed into <c>Read()</c>.</summary>
        private static bool IsReplayableChunkName(string name)
        {
            return !IsStandardChunkName(name);
        }

        /// <summary>
        /// The standard child-chunk surface: <c>Attributes</c> (pivot, owned by
        /// the core pipeline), <c>ParameterData</c> (param counts, identity,
        /// settings and source wiring — owned by inputSettings/outputSettings/
        /// connections and the variable-input reconcile) and the <c>param_*</c>
        /// family (parameter signature, owned by the params pipeline).
        /// </summary>
        private static bool IsStandardChunkName(string? name)
        {
            return string.IsNullOrEmpty(name) ||
                string.Equals(name, "Attributes", StringComparison.Ordinal) ||
                string.Equals(name, "ParameterData", StringComparison.Ordinal) ||
                name.StartsWith("param_", StringComparison.Ordinal);
        }
    }
}
