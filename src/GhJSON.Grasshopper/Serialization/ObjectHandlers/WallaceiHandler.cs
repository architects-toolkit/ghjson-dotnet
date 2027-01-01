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
    /// Handler for the Wallacei X evolutionary engine
    /// (<c>Wallacei_7WIP.gha</c>, componentGuid
    /// <c>31c3b95d-be66-41aa-9219-9fda28c0b847</c>). The plugin is an obfuscated
    /// .NET assembly — member-level contracts are impossible — so the
    /// persistent surface is archive-driven: the component's own
    /// <c>Write()</c> emits exactly eight custom top-level items, captured
    /// verbatim under <c>items</c> and replayed through the native
    /// <c>Read()</c>, overlaid on the object's own live archive (see
    /// <see cref="ArchiveChunkProjection.SeedReplayChunk"/>).
    /// <para>
    /// The verified surface is seven CSV strings carrying run results and
    /// counters (<c>allFitness</c>, <c>allFrontIdx</c>, <c>allGenomes</c>,
    /// <c>curFrontIdx</c>, <c>curFrontIdxSave</c>, <c>popGen</c>, <c>total</c>)
    /// plus the <c>wlcDone</c> run-completed boolean — the "purple logo"
    /// stored-data flag. <c>allGenomes</c>/<c>allFitness</c> may hold the whole
    /// generation history and can be large; they are captured faithfully,
    /// exactly as <c>.gh</c> stores them.
    /// </para>
    /// <para>
    /// Two surfaces are intentionally absent — verified against the installed
    /// build's <c>Write()</c> output. Gene links (the
    /// <c>List&lt;GH_NumberSlider&gt;</c> associations) are not persisted as
    /// archive GUIDs: Wallacei re-establishes them from the wired
    /// <c>Genes</c> input parameter plus the <c>wlc_</c> nickname convention,
    /// both covered by baseline <c>connections</c>/<c>nickName</c> capture, so
    /// no document-link conversion is needed. Solver settings (population
    /// size, mutation rates) are editor-window state outside the archive.
    /// </para>
    /// </summary>
    internal sealed class WallaceiHandler : IObjectHandler
    {
        /// <summary>The verified component GUID of the Wallacei X engine.</summary>
        internal static readonly Guid WallaceiGuid = new Guid("31c3b95d-be66-41aa-9219-9fda28c0b847");

        /// <summary>
        /// The verified top-level archive items the engine persists —
        /// name → expected archive type. The same map drives capture
        /// (only matching items are projected) and restore (only matching
        /// keys are replayed), which prevents a crafted payload from
        /// injecting standard fields through the native <c>Read()</c>.
        /// </summary>
        internal static readonly IReadOnlyDictionary<string, GH_Types> ItemWhitelist =
            new Dictionary<string, GH_Types>(StringComparer.Ordinal)
            {
                ["allFitness"] = GH_Types.gh_string,
                ["allFrontIdx"] = GH_Types.gh_string,
                ["allGenomes"] = GH_Types.gh_string,
                ["curFrontIdx"] = GH_Types.gh_string,
                ["curFrontIdxSave"] = GH_Types.gh_string,
                ["popGen"] = GH_Types.gh_string,
                ["total"] = GH_Types.gh_string,
                ["wlcDone"] = GH_Types.gh_bool,
            };

        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/wallacei.solver.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "wallacei.solver";

        /// <inheritdoc/>
        public Guid ComponentGuid => WallaceiGuid;

        /// <inheritdoc/>
        public string? ComponentName => "Wallacei X";

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj?.ComponentGuid == WallaceiGuid;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Runs the component's own <c>Write()</c> into a loose chunk and
        /// projects the whitelisted items verbatim — the same values a
        /// <c>.gh</c> file would persist. A component whose <c>Write()</c>
        /// yields none of them emits no extension.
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

            var items = new JObject();
            foreach (var item in chunk.Items)
            {
                if (item.HasIndex ||
                    string.IsNullOrEmpty(item.Name) ||
                    !ItemWhitelist.TryGetValue(item.Name!, out var expected) ||
                    item.Type != expected)
                {
                    continue;
                }

                items[item.Name!] = item.Type == GH_Types.gh_bool
                    ? new JValue(item._bool)
                    : new JValue(item._string);
            }

            if (items.Count == 0)
            {
                return;
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[this.ExtensionKey] = new JObject
            {
                ["items"] = items,
            };
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Overlays the whitelisted items on top of the component's own
        /// <c>Write()</c> archive and feeds it to the native <c>Read()</c> —
        /// its <c>GetString</c>/<c>GetBoolean</c>/<c>ItemExists</c> reads
        /// restore the run-results surface while standard fields
        /// (<c>NickName</c>, pivot, parameter signature) stay untouched.
        /// Keys outside the whitelist — or with a mismatched value type — are
        /// skipped with a diagnostic so a crafted payload cannot re-stamp
        /// standard archive fields through the replay.
        /// <para>
        /// Verified against the installed build: the engine parses each CSV
        /// and validates the result arrays for consistency with
        /// <c>popGen</c>/<c>total</c> (an inconsistent set is silently
        /// discarded while counters and <c>wlcDone</c> still apply), and a
        /// malformed CSV throws inside <c>Read()</c> — reported as
        /// <c>wallacei.invalid-state</c>. Real captures are internally
        /// consistent, so a faithful replay restores the run state.
        /// </para>
        /// </remarks>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (obj?.ComponentGuid != WallaceiGuid ||
                component?.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData))
            {
                return;
            }

            if (ExtensionPayload.ToJToken(extData) is not JObject payload ||
                payload["items"] is not JObject items)
            {
                return;
            }

            var chunk = new GH_LooseChunk("root");
            ArchiveChunkProjection.SeedReplayChunk(obj, payload, chunk);
            var applied = 0;
            var skipped = 0;
            foreach (var entry in items)
            {
                if (ItemWhitelist.TryGetValue(entry.Key, out var expected) &&
                    TryApplyItem(chunk, entry.Key, entry.Value, expected))
                {
                    applied++;
                }
                else
                {
                    skipped++;
                }
            }

            if (skipped > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "wallacei.unknown-item",
                    $"Component '{obj.Name}' ignored {skipped} 'wallacei.solver' item(s) outside the verified whitelist or with an unexpected value type.");
            }

            if (applied == 0)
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
                        "wallacei.invalid-state",
                        $"Component '{obj.Name}' rejected the replayed archive items; the run-results state was not applied.");
                }
            }
            catch (Exception ex)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "wallacei.invalid-state",
                    $"Component '{obj.Name}' could not read the replayed archive items ({ex.Message}); the run-results state was not applied.");
            }
        }

        /// <summary>
        /// Applies one whitelisted item to the replay chunk when the JSON
        /// value type matches the expected archive type. Returns
        /// <see langword="false"/> for a mismatched value so the caller can
        /// count it among the skipped entries.
        /// </summary>
        private static bool TryApplyItem(GH_IWriter chunk, string name, JToken? value, GH_Types expected)
        {
            switch (expected)
            {
                case GH_Types.gh_string:
                    if (value is not JValue { Type: JTokenType.String } text)
                    {
                        return false;
                    }

                    // Overlay on the live archive: Set* throws on a duplicate name.
                    chunk.RemoveItem(name);
                    chunk.SetString(name, text.Value<string>() ?? string.Empty);
                    return true;

                case GH_Types.gh_bool:
                    if (value is not JValue { Type: JTokenType.Boolean } boolean)
                    {
                        return false;
                    }

                    chunk.RemoveItem(name);
                    chunk.SetBoolean(name, boolean.Value<bool>());
                    return true;

                default:
                    return false;
            }
        }
    }
}
