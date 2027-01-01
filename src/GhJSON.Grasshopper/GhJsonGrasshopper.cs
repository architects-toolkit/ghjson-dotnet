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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GhJSON.Core.DataEditing;
using GhJSON.Core.DependencyGraph;
using GhJSON.Core.Hosting;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.ConnectionOperations;
using GhJSON.Grasshopper.DeleteOperations;
using GhJSON.Grasshopper.Deserialization;
using GhJSON.Grasshopper.Diagnostics;
using GhJSON.Grasshopper.GetOperations;
using GhJSON.Grasshopper.LayoutRefinements;
using GhJSON.Grasshopper.PreviewOperations;
using GhJSON.Grasshopper.PutOperations;
using GhJSON.Grasshopper.Serialization;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using GhJSON.Grasshopper.Shared;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;

namespace GhJSON.Grasshopper
{
    /// <summary>
    /// Main entry point for Grasshopper operations.
    /// Provides methods for serializing and deserializing Grasshopper objects,
    /// and for reading from and writing to the canvas.
    /// </summary>
    public static class GhJsonGrasshopper
    {
        #region Serialize (GH → GhJSON)

        /// <summary>
        /// Serializes Grasshopper document objects to a GhJSON document.
        /// </summary>
        /// <param name="objects">The objects to serialize.</param>
        /// <param name="options">Optional serialization options.</param>
        /// <returns>A GhJSON document containing the serialized objects.</returns>
        public static GhJsonDocument Serialize(
            IEnumerable<IGH_DocumentObject> objects,
            SerializationOptions? options = null)
        {
            return Serialize(objects, options, out _);
        }

        /// <summary>
        /// Serializes Grasshopper objects and returns the coverage assessment for
        /// the components in the returned document, without a second capture.
        /// </summary>
        /// <param name="objects">The objects to serialize.</param>
        /// <param name="options">Optional serialization options.</param>
        /// <param name="coverage">The coverage of each returned component.</param>
        /// <returns>A GhJSON document containing the serialized objects.</returns>
        public static GhJsonDocument Serialize(
            IEnumerable<IGH_DocumentObject> objects,
            SerializationOptions? options,
            out IReadOnlyList<GhJsonCaptureIssue> coverage)
        {
            options ??= SerializationOptions.Default;

            // Convert SerializationOptions to GetOptions for shared extraction logic
            var getOptions = new GetOptions
            {
                SelectedOnly = false,
                IncludeConnections = options.IncludeConnections,
                IncludeGroups = options.IncludeGroups,
                IncludeInternalizedData = options.IncludeInternalizedData,
                IncludeRuntimeData = options.IncludeRuntimeData,
                IncludeRuntimeMessages = options.IncludeRuntimeMessages,
                IncludeSelectedState = options.IncludeSelectedState,
                IncludeMetadata = options.IncludeMetadata,
                Page = options.Page,
                PageSize = options.PageSize,
                MetadataTitle = options.MetadataTitle,
                MetadataDescription = options.MetadataDescription,
                MetadataVersion = options.MetadataVersion,
                MetadataAuthor = options.MetadataAuthor,
                MetadataTags = options.MetadataTags,
                MetadataGeneratorName = options.MetadataGeneratorName,
                MetadataGeneratorVersion = options.MetadataGeneratorVersion,
            };

            var result = CanvasReader.CaptureObjects(objects.ToList(), getOptions);
            coverage = result.Coverage;
            return result.Document;
        }

        #endregion

        #region Deserialize (GhJSON → GH objects)

        /// <summary>
        /// Deserializes a GhJSON document to Grasshopper objects (not placed on canvas).
        /// </summary>
        /// <param name="document">The document to deserialize.</param>
        /// <param name="options">Optional deserialization options.</param>
        /// <returns>The deserialization result containing created objects.</returns>
        public static DeserializationResult Deserialize(
            GhJsonDocument document,
            DeserializationOptions? options = null)
        {
            options ??= DeserializationOptions.Default;
            var result = new DeserializationResult { Success = true };

            foreach (var component in document.Components)
            {
                var componentDiagnostics = new List<GhJsonOperationDiagnostic>();
                var obj = ComponentInstantiator.Create(component, options, componentDiagnostics);
                result.Diagnostics.AddRange(componentDiagnostics);
                foreach (var diagnostic in componentDiagnostics)
                {
                    if (diagnostic.Severity >= GhJsonDiagnosticSeverity.Warning)
                    {
                        result.Warnings.Add(diagnostic.Message);
                    }
                }

                if (obj == null)
                {
                    if (!options.SkipInvalidComponents)
                    {
                        result.Success = false;
                        result.ErrorMessage = $"Failed to create component: {component.Name ?? component.ComponentGuid?.ToString()}";
                        return result;
                    }

                    result.FailedComponents.Add(component.Name ?? component.ComponentGuid?.ToString() ?? "unknown");
                }
                else
                {
                    result.Objects.Add(obj);

                    if (component.Id.HasValue)
                    {
                        result.IdToObjectMapping[component.Id.Value] = obj;
                    }
                }
            }

            // Mirror the declared wiring on the off-canvas objects so attribute
            // bounds and grips reflect the connected state — a wired floating
            // parameter renders taller than an unwired one.
            if (options.WireConnections && document.Connections != null)
            {
                foreach (var connection in document.Connections)
                {
                    try
                    {
                        if (!result.IdToObjectMapping.TryGetValue(connection.From.Id, out var fromObj) ||
                            !result.IdToObjectMapping.TryGetValue(connection.To.Id, out var toObj))
                        {
                            continue;
                        }

                        var source = ConnectionHelper.ResolveEndpointParam(fromObj, connection.From, input: false);
                        var target = ConnectionHelper.ResolveEndpointParam(toObj, connection.To, input: true);
                        if (source != null && target != null && !target.Sources.Contains(source))
                        {
                            target.AddSource(source);
                        }
                    }
                    catch
                    {
                        // Measure wiring is best-effort; unresolved endpoints are skipped.
                    }
                }

                // Placement grows wired panels to fit streamed data rows; apply the
                // same reservation so measured bounds match the placed result.
                foreach (var obj in result.Objects)
                {
                    if (obj is GH_Panel panel)
                    {
                        PanelHandler.ReserveDataRows(panel);
                    }
                }
            }

            // Off-canvas objects keep Grasshopper's stock attribute bounds until a
            // layout pass runs; materialize real bounds and grip positions.
            if (options.PerformLayout)
            {
                foreach (var obj in result.Objects)
                {
                    try
                    {
                        obj.Attributes?.PerformLayout();
                    }
                    catch
                    {
                        // Objects without a fully initialized UI keep their stock bounds.
                    }
                }
            }

            return result;
        }

        /// <summary>
        /// Checks if a component can be instantiated in the current Grasshopper environment.
        /// Useful for pre-validation before calling <see cref="Deserialize"/> or <see cref="Put"/>.
        /// </summary>
        /// <param name="component">The component to check.</param>
        /// <returns>True if the component can be instantiated; false otherwise.</returns>
        public static bool CanInstantiate(GhJsonComponent component)
        {
            return ComponentInstantiator.CanInstantiate(component);
        }

        /// <summary>
        /// Validates all components in a document to check if they can be instantiated.
        /// Returns a dictionary mapping component index to validation result.
        /// </summary>
        /// <param name="document">The document to validate.</param>
        /// <returns>A dictionary where keys are component indices and values indicate if that component can be instantiated.</returns>
        public static Dictionary<int, bool> ValidateComponents(GhJsonDocument document)
        {
            var results = new Dictionary<int, bool>();
            for (int i = 0; i < document.Components.Count; i++)
            {
                results[i] = ComponentInstantiator.CanInstantiate(document.Components[i]);
            }

            return results;
        }

        #endregion

        #region Get (read from canvas)

        /// <summary>
        /// Gets all objects from the current Grasshopper canvas.
        /// </summary>
        /// <param name="options">Optional get options.</param>
        /// <returns>A GhJSON document containing all canvas objects.</returns>
        public static GhJsonDocument Get(GetOptions? options = null)
        {
            return CanvasReader.GetAll(options);
        }

        /// <summary>
        /// Gets only selected objects from the current Grasshopper canvas.
        /// </summary>
        /// <returns>A GhJSON document containing selected objects.</returns>
        public static GhJsonDocument GetSelected()
        {
            return CanvasReader.GetSelected();
        }

        /// <summary>
        /// Gets objects by their GUIDs from the current Grasshopper canvas.
        /// </summary>
        /// <param name="guids">The GUIDs of objects to get.</param>
        /// <returns>A GhJSON document containing the specified objects.</returns>
        public static GhJsonDocument GetByGuids(IEnumerable<Guid> guids)
        {
            return CanvasReader.GetByGuids(guids);
        }

        #endregion

        #region Canvas Access (raw document and object lookup)

        /// <summary>
        /// Gets the active Grasshopper document, swallowing any access exceptions.
        /// </summary>
        /// <returns>The active document, or null if none is available.</returns>
        public static GH_Document? GetActiveDocument()
        {
            return CanvasReader.GetActiveDocument();
        }

        /// <summary>
        /// Finds a canvas object by its instance GUID.
        /// </summary>
        /// <param name="doc">The Grasshopper document to search.</param>
        /// <param name="guid">The instance GUID to match.</param>
        /// <returns>The matching object, or null if not found.</returns>
        public static IGH_DocumentObject? FindObject(GH_Document doc, Guid guid)
        {
            return CanvasReader.FindObject(doc, guid);
        }

        /// <summary>
        /// Creates a node-size provider measuring live canvas bounds, suitable for
        /// <see cref="GhJSON.Core.DependencyGraph.LayoutOptions.NodeSizeProvider"/> so
        /// <c>GhJson.CalculateLayout</c> can reason about real component geometry.
        /// </summary>
        /// <param name="document">The document to measure; when null the active canvas document is used per call.</param>
        /// <returns>A provider mapping layout node keys to measured sizes, or null when unmeasurable.</returns>
        public static Func<Guid, SizeF?> CreateNodeSizeProvider(GH_Document? document = null)
        {
            return CanvasNodeSizeProvider.Create(document);
        }

        /// <summary>
        /// Queues <paramref name="work"/> on the Rhino UI thread with explicit
        /// admission ownership: the queued-start budget bounds only the time the
        /// work may sit unclaimed; a callback that claims its slot after expiry
        /// never runs; a started callback owns its outcome and the caller waits for
        /// the real result. Use this instead of raw
        /// <c>RhinoApp.InvokeOnUiThread</c> whenever a caller must know whether the
        /// work actually ran — reporting <see cref="UiPostState.BusyNotStarted"/> or
        /// <see cref="UiPostState.CancelledNotStarted"/> never hides an in-flight
        /// mutation.
        /// </summary>
        /// <typeparam name="T">The work's result type.</typeparam>
        /// <param name="work">The work to run on the UI thread.</param>
        /// <param name="queuedStartBudget">Maximum time the work may sit unclaimed in the UI queue.</param>
        /// <param name="cancellationToken">Cancels the post while still queued.</param>
        /// <returns>A task completing with the post's terminal state.</returns>
        public static Task<UiPostResult<T>> PostToUiThreadAsync<T>(
            Func<T> work,
            TimeSpan queuedStartBudget,
            CancellationToken cancellationToken)
        {
            return UiThreadDispatcher.PostAsync(work, queuedStartBudget, cancellationToken);
        }

        #endregion

        #region Preview (document preview state)

        /// <summary>
        /// Captures the runtime preview state of a Grasshopper document: the preview
        /// display mode, preview filter, preview mesh source, the stored custom
        /// meshing parameters, the effective parameters and the preview boundary.
        /// This is a live-document view only — preview state is not part of the
        /// GhJSON document schema. Executes on the UI thread.
        /// </summary>
        /// <param name="document">The document to inspect; when null the active canvas document is used.</param>
        /// <returns>The document preview state, or <see langword="null"/> when there is no document.</returns>
        public static DocumentPreviewState? GetPreviewState(GH_Document? document = null)
        {
            return DocumentPreview.GetState(document ?? CanvasReader.GetActiveDocument());
        }

        /// <summary>
        /// Applies a partial update to a Grasshopper document's runtime preview
        /// state. Only the fields supplied on <paramref name="update"/> are applied;
        /// the document's preview caches are then expired so the viewport reflects
        /// the new settings, and the resulting state is returned. Preview settings
        /// are document view settings — like Grasshopper's own UI, the change is
        /// not undoable. Executes on the UI thread.
        /// </summary>
        /// <param name="update">The partial preview update to apply.</param>
        /// <param name="document">The document to update; when null the active canvas document is used.</param>
        /// <returns>The post-update document preview state, or <see langword="null"/> when there is no document.</returns>
        public static DocumentPreviewState? SetPreviewState(
            DocumentPreviewUpdate update,
            GH_Document? document = null)
        {
            if (update == null)
            {
                throw new ArgumentNullException(nameof(update));
            }

            return DocumentPreview.SetState(document ?? CanvasReader.GetActiveDocument(), update);
        }

        #endregion

        #region Layout (compute canvas positions)

        /// <summary>
        /// Computes canvas positions for a GhJSON document through the single shared
        /// layout pipeline: the core dependency-graph pass followed by the
        /// measurement-aware refinements (bounds-aware spacing, port alignment, wire
        /// corridors, collision resolution). Positions are bounds centers; convert them
        /// to pivots with <c>PivotSemantics.CenterToPivot</c> at the application
        /// boundary.
        /// </summary>
        /// <param name="document">The document to lay out.</param>
        /// <param name="options">Shared layout options; null uses defaults.</param>
        /// <returns>Refined bounds-center position per layout key.</returns>
        public static Dictionary<Guid, PointF> ComputeLayout(
            GhJsonDocument document,
            CanvasLayoutOptions? options = null)
        {
            if (document == null)
            {
                throw new ArgumentNullException(nameof(document));
            }

            options ??= CanvasLayoutOptions.Default;

            // Forward the shared providers as defaults; explicitly configured
            // per-stage providers take precedence.
            var layout = options.Layout ?? new LayoutOptions();
            layout.NodeSizeProvider ??= options.NodeSizeProvider;
            var refinements = options.Refinements ?? LayoutRefinementOptions.Default;
            refinements.NodeSizeProvider ??= options.NodeSizeProvider;
            refinements.ObjectProvider ??= options.ObjectProvider;

            // Compose the Grasshopper providers and live canvas measurements into the
            // core metrics contract so the refinement passes stay host-independent. A
            // caller-supplied metrics provider always wins. When no measurement source
            // exists at all, the provider is left unset so the passes keep the
            // dependency-graph positions untouched (the historical no-document no-op).
            if (refinements.ObjectProvider != null ||
                refinements.NodeSizeProvider != null ||
                CanvasReader.GetActiveDocument() != null)
            {
                refinements.NodeMetricsProvider ??= CanvasNodeMetricsProvider.Create(
                    null,
                    refinements.ObjectProvider,
                    refinements.NodeSizeProvider);
            }

            var layoutResult = Core.GhJson.CalculateLayout(document, layout);
            return Core.LayoutRefinements.LayoutRefinementEngine.ApplyRefinements(layoutResult, document, refinements);
        }

        #endregion

        #region Put (place on canvas)

        /// <summary>
        /// Places a GhJSON document on the Grasshopper canvas.
        /// </summary>
        /// <param name="document">The document to place.</param>
        /// <param name="options">Optional put options.</param>
        /// <returns>The put result.</returns>
        public static PutResult Put(
            GhJsonDocument document,
            PutOptions? options = null)
        {
            return CanvasPlacer.Put(document, options);
        }

        /// <summary>
        /// Prepares a placement against a specific document without mutating the
        /// canvas: update targets resolve, off-document prototypes instantiate,
        /// real bounds are measured, and layout positions are computed. The returned
        /// <see cref="PreparedPut"/> is bound to <paramref name="document"/> — a
        /// switched active document never retargets it. Dispose the handle when the
        /// plan is refused, or pass it to <see cref="ApplyPreparedPut"/>.
        /// Must run on the UI thread.
        /// </summary>
        /// <param name="document">The document to place.</param>
        /// <param name="options">Optional put options.</param>
        /// <param name="target">The Grasshopper document the plan binds to.</param>
        /// <returns>The prepared placement handle, or <c>null</c> when there is no document.</returns>
        public static PreparedPut? PreparePut(
            GhJsonDocument document,
            PutOptions? options,
            GH_Document? target)
        {
            if (target == null)
            {
                return null;
            }

            return CanvasPlacer.Prepare(document, options, target);
        }

        /// <summary>
        /// Applies a <see cref="PreparedPut"/> to its bound document in one pass:
        /// bound targets are revalidated, updates/removals/placements run under one
        /// commit, undo records seal, and a solution is requested only when the
        /// options ask for it (<see cref="PutOptions.RequestSolution"/>). The handle
        /// is consumed by the call and cannot apply twice.
        /// Must run on the UI thread.
        /// </summary>
        /// <param name="prepared">The prepared placement handle.</param>
        /// <returns>The put result.</returns>
        public static PutResult ApplyPreparedPut(PreparedPut prepared)
        {
            return CanvasPlacer.Apply(prepared);
        }

        #endregion

        #region Delete (remove from canvas)

        /// <summary>
        /// Deletes objects from the canvas by their GUIDs.
        /// </summary>
        /// <param name="guids">The GUIDs of objects to delete.</param>
        /// <param name="options">Optional delete options.</param>
        /// <returns>The delete result containing deleted and failed GUIDs.</returns>
        public static DeleteResult Delete(
            IEnumerable<Guid> guids,
            DeleteOptions? options = null)
        {
            return CanvasDeleter.DeleteByGuids(guids, options);
        }

        /// <summary>
        /// Clears all objects from the canvas.
        /// </summary>
        /// <param name="options">Optional delete options.</param>
        /// <returns>The delete result containing deleted and failed GUIDs.</returns>
        public static DeleteResult Clear(DeleteOptions? options = null)
        {
            return CanvasDeleter.Clear(options);
        }

        #endregion

        #region Connect (wire components)

        /// <summary>
        /// Connects two parameters on the active canvas by component GUID and parameter name.
        /// Executes on the UI thread and records a single undo event. Callers are responsible
        /// for triggering a canvas redraw or solution recompute after batch operations.
        /// </summary>
        /// <param name="sourceGuid">Instance GUID of the source component or parameter.</param>
        /// <param name="targetGuid">Instance GUID of the target component or parameter.</param>
        /// <param name="sourceParamName">NickName or Name of the source output parameter. If null or empty, the first output is used.</param>
        /// <param name="targetParamName">NickName or Name of the target input parameter. If null or empty, the first input is used.</param>
        /// <returns><c>true</c> if the connection was created or already existed.</returns>
        public static bool Connect(
            Guid sourceGuid,
            Guid targetGuid,
            string? sourceParamName = null,
            string? targetParamName = null)
        {
            return CanvasConnector.Connect(sourceGuid, targetGuid, sourceParamName, targetParamName);
        }

        /// <summary>
        /// Strictly resolves a parameter endpoint on a document object. Returns a typed
        /// <see cref="EndpointResolution"/> so callers requiring an unambiguous port can
        /// reject a plan with the precise reason instead of silently skipping the wire.
        /// Must run on the UI thread when <paramref name="obj"/> is live.
        /// </summary>
        /// <param name="obj">The document object owning the parameter.</param>
        /// <param name="paramName">Optional parameter nickname or name.</param>
        /// <param name="paramIndex">Optional zero-based parameter index.</param>
        /// <param name="input">True to resolve an input parameter; false for output.</param>
        /// <returns>The typed resolution result.</returns>
        public static EndpointResolution TryResolveEndpoint(
            IGH_DocumentObject obj,
            string? paramName,
            int? paramIndex,
            bool input)
        {
            var endpoint = new GhJsonConnectionEndpoint
            {
                ParamName = paramName,
                ParamIndex = paramIndex,
            };
            return ConnectionHelper.TryResolveEndpointParam(obj, endpoint, input);
        }

        /// <summary>
        /// Disconnects two parameters on the active canvas by component GUID and parameter name.
        /// Executes on the UI thread and records a single undo event. Callers are responsible
        /// for triggering a canvas redraw or solution recompute after batch operations.
        /// </summary>
        /// <param name="sourceGuid">Instance GUID of the source component or parameter.</param>
        /// <param name="targetGuid">Instance GUID of the target component or parameter.</param>
        /// <param name="sourceParamName">NickName or Name of the source output parameter. If null or empty, the first output is used.</param>
        /// <param name="targetParamName">NickName or Name of the target input parameter. If null or empty, the first input is used.</param>
        /// <returns><c>true</c> if the connection did not exist or was removed.</returns>
        public static bool Disconnect(
            Guid sourceGuid,
            Guid targetGuid,
            string? sourceParamName = null,
            string? targetParamName = null)
        {
            return CanvasConnector.Disconnect(sourceGuid, targetGuid, sourceParamName, targetParamName);
        }

        /// <summary>
        /// Disconnects two parameters on the active canvas by component GUID and parameter name,
        /// reporting whether a wire was actually removed.
        /// Executes on the UI thread and records a single undo event. Callers are responsible
        /// for triggering a canvas redraw or solution recompute after batch operations.
        /// </summary>
        /// <param name="sourceGuid">Instance GUID of the source component or parameter.</param>
        /// <param name="targetGuid">Instance GUID of the target component or parameter.</param>
        /// <param name="sourceParamName">NickName or Name of the source output parameter. If null or empty, the first output is used.</param>
        /// <param name="targetParamName">NickName or Name of the target input parameter. If null or empty, the first input is used.</param>
        /// <param name="removed"><c>true</c> when an existing wire was removed; <c>false</c> when the
        /// resolved endpoints were not wired (no-op) or the call failed.</param>
        /// <returns><c>true</c> if the connection did not exist or was removed.</returns>
        public static bool Disconnect(
            Guid sourceGuid,
            Guid targetGuid,
            string? sourceParamName,
            string? targetParamName,
            out bool removed)
        {
            return CanvasConnector.Disconnect(sourceGuid, targetGuid, sourceParamName, targetParamName, out removed);
        }

        /// <summary>
        /// Captures all wires that connect the given objects to objects outside the set.
        /// This is useful when replacing components: external connections can be restored
        /// after the new objects are placed.
        /// </summary>
        /// <param name="guids">Instance GUIDs of the objects whose external connections should be captured.</param>
        /// <returns>A list of external connections, each from source to target.</returns>
        public static IReadOnlyList<ConnectionInfo> CaptureExternalConnections(IEnumerable<Guid> guids)
        {
            return CanvasConnector.CaptureExternalConnections(guids);
        }

        #endregion

        #region Param Data (persistent values on live objects)

        /// <summary>
        /// Applies persistent (internalized) data to a live canvas parameter, replacing
        /// its current persistent data. Only <see cref="GhJsonParameterSettings.InternalizedData"/>
        /// is applied; other settings are ignored. Executes on the UI thread. Callers are
        /// responsible for recording undo, expiring downstream objects, and triggering a
        /// recompute or redraw afterwards.
        /// </summary>
        /// <param name="param">The parameter to mutate.</param>
        /// <param name="settings">The parameter settings carrying the internalized data tree.</param>
        /// <returns><c>true</c> if the persistent data was replaced; <c>false</c> if the parameter is not persistent or has no data to apply.</returns>
        public static bool ApplyParamData(IGH_Param param, GhJsonParameterSettings settings)
        {
            return InternalizedDataHandler.ApplyParamData(param, settings);
        }

        /// <summary>
        /// Applies persistent (internalized) data to a live canvas parameter,
        /// collecting the typed diagnostics produced while decoding (declared
        /// losses, unconvertible values, malformed tokens). Same contract as
        /// <see cref="ApplyParamData(IGH_Param, GhJsonParameterSettings)"/>.
        /// </summary>
        /// <param name="param">The parameter to mutate.</param>
        /// <param name="settings">The parameter settings carrying the internalized data tree.</param>
        /// <param name="diagnostics">The diagnostics from this operation.</param>
        /// <returns><c>true</c> if the persistent data was replaced; <c>false</c> if the parameter is not persistent or has no data to apply.</returns>
        public static bool ApplyParamData(
            IGH_Param param,
            GhJsonParameterSettings settings,
            out IReadOnlyList<GhJsonOperationDiagnostic> diagnostics)
        {
            var collected = new List<GhJsonOperationDiagnostic>();
            var applied = InternalizedDataHandler.ApplyParamData(param, settings, collected);
            diagnostics = collected.AsReadOnly();
            return applied;
        }

        #endregion

        #region Data Editing (surgical replacements inside live data trees)

        /// <summary>
        /// Applies surgical replacements inside a live parameter's persistent data tree.
        /// Each edit addresses a branch (<c>{a;b;c}</c>) or a single item
        /// (<c>{a;b;c}(i)</c>) and supplies the GhJSON-encoded value(s) to store there.
        /// All edits are parsed, validated, and decoded before anything mutates — a failed
        /// request leaves the parameter untouched. Values decode through the shared
        /// <see cref="DataTypeRegistry"/> contract, and untouched native data is preserved
        /// in place. Executes on the UI thread. Callers are responsible for recording undo,
        /// expiring downstream objects, and triggering a recompute or redraw afterwards.
        /// </summary>
        /// <param name="param">The persistent parameter to mutate.</param>
        /// <param name="edits">The replacement edits.</param>
        /// <returns>The operation outcome, including the resulting tree shape.</returns>
        public static GhJsonDataEditResult EditParamData(IGH_Param param, IReadOnlyList<GhJsonDataEdit> edits)
        {
            return EditOperations.DataTreeEditor.EditParamData(param, edits);
        }

        /// <summary>
        /// Applies surgical replacements to a live panel's text lines. In list mode
        /// (<c>Properties.Multiline == false</c>) each line is one item of the flat
        /// <c>{0}</c> branch; in item mode the whole text is a single item. Values must be
        /// <c>text:</c>-encoded; a list-mode replacement cannot contain line breaks.
        /// Executes on the UI thread. Callers are responsible for recording undo,
        /// expiring downstream objects, and triggering a recompute or redraw afterwards.
        /// </summary>
        /// <param name="panel">The panel to mutate.</param>
        /// <param name="edits">The replacement edits.</param>
        /// <returns>The operation outcome, including the resulting line count.</returns>
        public static GhJsonDataEditResult EditPanelData(GH_Panel panel, IReadOnlyList<GhJsonDataEdit> edits)
        {
            return EditOperations.DataTreeEditor.EditPanelData(panel, edits);
        }

        #endregion

        #region Data Type Extensibility

        /// <summary>
        /// Registers a custom data type serializer.
        /// </summary>
        /// <typeparam name="T">The type this serializer handles.</typeparam>
        /// <param name="serializer">The serializer to register.</param>
        public static void RegisterCustomDataTypeSerializer<T>(IDataTypeSerializer<T> serializer)
        {
            DataTypeRegistry.Register(serializer);
        }

        /// <summary>
        /// Unregisters a custom data type serializer.
        /// </summary>
        /// <typeparam name="T">The type to unregister.</typeparam>
        public static void UnregisterCustomDataTypeSerializer<T>()
        {
            DataTypeRegistry.Unregister<T>();
        }

        /// <summary>
        /// Gets all registered data type serializers.
        /// </summary>
        /// <returns>An enumerable of all registered serializers.</returns>
        public static IEnumerable<IDataTypeSerializer> GetRegisteredDataTypeSerializers()
        {
            return DataTypeRegistry.GetAll();
        }

        #endregion

        #region Query (filter & select from canvas)

        /// <summary>
        /// Creates a <see cref="Query.CanvasSelector"/> over all objects on the active canvas.
        /// </summary>
        /// <returns>A fluent selector for filtering canvas objects.</returns>
        public static Query.CanvasSelector Select()
        {
            return Query.CanvasSelector.FromActiveCanvas();
        }

        /// <summary>
        /// Creates a <see cref="Query.CanvasSelector"/> over a specific document.
        /// </summary>
        /// <param name="document">The Grasshopper document to query.</param>
        /// <returns>A fluent selector for filtering canvas objects.</returns>
        public static Query.CanvasSelector Select(GH_Document document)
        {
            return Query.CanvasSelector.From(document);
        }

        /// <summary>
        /// Creates a <see cref="Query.CanvasSelector"/> over an explicit set of objects.
        /// </summary>
        /// <param name="objects">The objects to query.</param>
        /// <returns>A fluent selector for filtering canvas objects.</returns>
        public static Query.CanvasSelector Select(IEnumerable<IGH_DocumentObject> objects)
        {
            return Query.CanvasSelector.From(objects);
        }

        /// <summary>
        /// Classifies a set of canvas objects into topological roles (start, end, middle, isolated)
        /// based on their connections to each other. This walks the live Grasshopper connection graph
        /// without serialization.
        /// </summary>
        /// <param name="objects">The objects to classify.</param>
        /// <returns>A <see cref="Query.TopologyClassification"/> containing the GUIDs in each role.</returns>
        public static Query.TopologyClassification ClassifyTopology(IEnumerable<IGH_DocumentObject> objects)
        {
            return Query.ConnectionWalker.Classify(objects);
        }

        #endregion

        #region Object Handler Extensibility

        /// <summary>
        /// Registers a custom object handler.
        /// </summary>
        /// <param name="handler">The handler to register.</param>
        public static void RegisterCustomObjectHandler(IObjectHandler handler)
        {
            ObjectHandlerRegistry.Register(handler);
        }

        /// <summary>
        /// Unregisters a custom object handler.
        /// </summary>
        /// <param name="handler">The handler to unregister.</param>
        public static void UnregisterCustomObjectHandler(IObjectHandler handler)
        {
            ObjectHandlerRegistry.Unregister(handler);
        }

        /// <summary>
        /// Gets all registered object handlers.
        /// </summary>
        /// <returns>An enumerable of all registered handlers.</returns>
        public static IEnumerable<IObjectHandler> GetRegisteredObjectHandlers()
        {
            return ObjectHandlerRegistry.GetAll();
        }

        #endregion
    }
}
