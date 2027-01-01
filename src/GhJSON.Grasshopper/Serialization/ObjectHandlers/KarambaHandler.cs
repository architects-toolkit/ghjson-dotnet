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
using GH_IO.Types;
using Grasshopper.Kernel;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for Karamba3D components (<c>Karamba.gha</c>) whose native
    /// <c>Write()</c> persists custom archive content beyond the standard
    /// <c>GH_DocumentObject</c>/<c>GH_Component</c>/<c>GH_ActiveObject</c>
    /// surface. Verified live against the installed 3.1.60921 build (~106
    /// component types): the <c>Karamba.GHopper.Utilities.UIWidgets</c> bases
    /// contribute <c>ExecuteParallel</c> (every <c>GH_AsyncComponent</c>
    /// descendant), the <c>EvalUnits</c> unit-menu chunk (every
    /// <c>GH_SwitcherComponent</c>/<c>GH_AsyncSwitcherComponent</c>
    /// descendant — CroSec families, CodeChecker plugin sets, algorithm
    /// pickers) and <c>ParamsHidden</c> (<c>GH_ReducibleComponent</c>
    /// collapsed-params flag); ~15 direct components add their own items
    /// (<c>ExportFilePath</c>/<c>ExportPath</c>/<c>ImportPath</c>/
    /// <c>TablePath</c>/<c>ReportFilePath</c> strings, <c>GradientIndex</c>/
    /// <c>GuidGeneratorSeed</c>/<c>Legend_*</c> integers,
    /// <c>UseFuzzySearch</c>/<c>Legend_HasHeader</c> booleans).
    /// <para>
    /// Under <c>karamba.state</c> the whole non-standard surface travels as an
    /// archive delta — <see cref="ArchiveChunkProjection"/> projects scalar
    /// items and child chunks verbatim into <c>{ items, chunks }</c> and
    /// restore overlays the delta on the object's own <c>Write()</c> archive
    /// (<see cref="ArchiveChunkProjection.SeedReplayChunk"/>) before the
    /// component's native <c>Read()</c>, so a sparse payload can only
    /// override what it lists and can never unregister or re-stamp
    /// parameters. Items/chunks colliding with the
    /// standard archive surface (<c>Hidden</c>, <c>Locked</c>,
    /// <c>Mutable</c>, <c>Name</c>, the <c>Attributes</c>/<c>param_*</c>
    /// chunks, …) are never emitted and never replayed — they are owned by
    /// the core pipeline (<c>componentState.hidden</c> etc.).
    /// </para>
    /// <para>
    /// Dispatch matches any <see cref="IGH_Component"/> whose declaring
    /// assembly is named <c>Karamba</c> — covering the direct
    /// <c>GH_Component</c> descendants — plus any component whose base-type
    /// chain contains a <c>Karamba.GHopper.Utilities.UIWidgets</c> type, so
    /// third-party components inheriting Karamba widget bases are covered
    /// too. Karamba is not a compile-time reference. Goo/widget
    /// <c>Write</c>/<c>Read</c> types are not document objects and stay out
    /// of scope.
    /// </para>
    /// </summary>
    internal sealed class KarambaHandler : IObjectHandler
    {
        /// <summary>The verified assembly name of the Karamba plugin.</summary>
        internal const string KarambaAssemblyName = "Karamba";

        /// <summary>
        /// The namespace prefix of Karamba's component widget bases
        /// (<c>GH_AsyncComponent</c>, <c>GH_SwitcherComponent</c>,
        /// <c>GH_ExtendableComponent</c>, <c>GH_AsyncExtendableComponent</c>,
        /// <c>GH_AsyncSwitcherComponent</c>, <c>GH_ReducibleComponent</c>) —
        /// matched against the base-type chain so components from other
        /// assemblies that inherit Karamba bases are covered.
        /// </summary>
        internal const string UiWidgetsNamespacePrefix = "Karamba.GHopper.Utilities.UIWidgets.";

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
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/karamba.state.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "karamba.state";

        /// <inheritdoc/>
        public Guid ComponentGuid => Guid.Empty;

        /// <inheritdoc/>
        public string? ComponentName => null;

        /// <inheritdoc/>
        /// <remarks>
        /// Claims components whose declaring assembly is named
        /// <c>Karamba</c> or whose base-type chain contains a
        /// <c>Karamba.GHopper.Utilities.UIWidgets</c> type.
        /// </remarks>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            if (obj is not IGH_Component)
            {
                return false;
            }

            if (string.Equals(
                    obj.GetType().Assembly.GetName().Name,
                    KarambaAssemblyName,
                    StringComparison.Ordinal))
            {
                return true;
            }

            for (var type = obj.GetType(); type != null; type = type.BaseType)
            {
                if (type.FullName != null &&
                    type.FullName.StartsWith(UiWidgetsNamespacePrefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Runs the component's own <c>Write()</c> into a loose chunk and
        /// projects the non-standard items and child chunks verbatim —
        /// archive-driven, so no member-name guessing is needed. A component
        /// that yields neither emits no extension (and stays honestly
        /// uncovered). Selected entries the projection cannot represent are
        /// reported once by name.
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
                    "karamba.unprojected-items",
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
        /// <c>Read()</c> — the same replay contract <c>urbano.state</c> uses.
        /// The live base archive keeps <c>ParameterData</c>, identity and every
        /// unprojectable field intact so a sparse payload can only override
        /// what it lists. Standard-surface names are filtered out of the
        /// overlaid entries so a crafted payload cannot re-stamp fields the
        /// core pipeline owns; malformed entries are skipped individually and
        /// reported once.
        /// </remarks>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (component?.ComponentState?.Extensions == null || obj == null ||
                !component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData))
            {
                return;
            }

            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                return;
            }

            if (!this.CanHandle(obj))
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "karamba.unexpected-target",
                    $"Component '{obj.Name}' declares 'karamba.state' but is not a Karamba component; the archive delta was not applied.");
                return;
            }

            var skipped = new List<string>();
            var chunk = new GH_LooseChunk("root");
            ArchiveChunkProjection.SeedReplayChunk(obj, payload, chunk);
            if (!ArchiveChunkProjection.TryPopulateChunk(
                    payload,
                    chunk,
                    "karamba.state",
                    IsReplayableItemName,
                    IsReplayableChunkName,
                    skipped,
                    out var error))
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "karamba.invalid-state",
                    $"Component '{obj.Name}' has a malformed 'karamba.state' payload ({error}); the archive delta was not applied.");
                return;
            }

            if (skipped.Count > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "karamba.skipped-items",
                    $"Component '{obj.Name}' skipped {skipped.Count} 'karamba.state' entr{(skipped.Count == 1 ? "y" : "ies")} outside the replayable surface: {string.Join(", ", skipped)}.");
            }

            if (chunk.Items.Count == 0 && chunk.Chunks.Count == 0)
            {
                return;
            }

            try
            {
                if (!obj.Read(chunk))
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "karamba.read-failed",
                        $"Component '{obj.Name}' rejected the replayed archive delta; the state was not applied.");
                }
            }
            catch (Exception ex)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "karamba.read-failed",
                    $"Component '{obj.Name}' could not read the replayed archive delta ({ex.Message}); the state was not applied.");
            }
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
        /// connections and the variable-param reconcile) and the <c>param_*</c>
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
