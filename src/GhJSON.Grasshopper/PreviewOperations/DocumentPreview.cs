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

using System.Linq;
using GhJSON.Grasshopper.Shared;
using Grasshopper.Kernel;
using Rhino.Geometry;

namespace GhJSON.Grasshopper.PreviewOperations
{
    /// <summary>
    /// Thread-safe helpers for reading and writing a Grasshopper document's
    /// runtime preview state (display mode, preview filter, mesh source and the
    /// custom meshing parameters, preview boundary). All document access runs
    /// on the Rhino UI thread via <see cref="UiThreadDispatcher"/>, matching the
    /// behaviour of <see cref="ConnectionOperations.CanvasConnector"/>.
    /// <para>
    /// Preview settings are document view settings: Grasshopper itself does not
    /// record undo events for them, so changes made here are not undoable and
    /// the caller gets the applied state back instead.
    /// </para>
    /// </summary>
    internal static class DocumentPreview
    {
        /// <summary>
        /// Captures the preview state of <paramref name="document"/>. Executes on the
        /// UI thread.
        /// </summary>
        /// <param name="document">The document to inspect.</param>
        /// <returns>The preview state, or <see langword="null"/> when there is no document.</returns>
        public static DocumentPreviewState? GetState(GH_Document? document)
        {
            if (document == null)
            {
                return null;
            }

            DocumentPreviewState? state = null;
            UiThreadDispatcher.RunAndWait(() => state = CaptureOnUiThread(document));
            return state;
        }

        /// <summary>
        /// Applies <paramref name="update"/> to <paramref name="document"/> and returns
        /// the resulting preview state. Executes on the UI thread in a single turn:
        /// the patch is applied, the document's preview caches are expired so the
        /// viewport reflects the new settings, and the post-state is captured.
        /// </summary>
        /// <param name="document">The document to update.</param>
        /// <param name="update">The partial update to apply.</param>
        /// <returns>The post-update preview state, or <see langword="null"/> when there is no document.</returns>
        public static DocumentPreviewState? SetState(GH_Document? document, DocumentPreviewUpdate update)
        {
            if (document == null)
            {
                return null;
            }

            update.Validate();

            DocumentPreviewState? state = null;
            UiThreadDispatcher.RunAndWait(() =>
            {
                ApplyOnUiThread(document, update);
                state = CaptureOnUiThread(document);
            });
            return state;
        }

        /// <summary>Reads the document's preview state. Must run on the UI thread.</summary>
        private static DocumentPreviewState CaptureOnUiThread(GH_Document document)
        {
            var state = new DocumentPreviewState
            {
                Mode = document.PreviewMode,
                Filter = document.PreviewFilter,
                MeshType = document.PreviewMeshType,
                BoundaryPoints = document.PreviewBoundary?.Points?.ToList(),
            };

            try
            {
                state.ContainsCustomPreviewObjects = document.ContainsCustomPreviewObjects;
            }
            catch
            {
                // Custom preview object inspection needs a fully initialised document.
            }

            var stored = document.PreviewCustomMeshParameters;
            if (stored != null)
            {
                state.CustomMeshParameters = PreviewMeshParameters.Capture(stored);
            }

            try
            {
                // PreviewCurrentMeshParameters may return a shared preset instance —
                // values are captured, never handed out for mutation.
                var effective = document.PreviewCurrentMeshParameters();
                if (effective != null)
                {
                    state.EffectiveMeshParameters = PreviewMeshParameters.Capture(effective);
                }
            }
            catch
            {
                // Resolving the effective parameters can require a Rhino document.
            }

            return state;
        }

        /// <summary>Applies a validated update to the document. Must run on the UI thread.</summary>
        private static void ApplyOnUiThread(GH_Document document, DocumentPreviewUpdate update)
        {
            var changed = false;

            // Custom parameters go first so a mesh-type switch in the same update
            // already sees the new values when preview caches are expired below.
            if (update.CustomMeshParameters != null && update.CustomMeshParameters.HasAnyValue)
            {
                // Patch on a private copy: the stored instance must never be mutated
                // in place (PreviewCurrentMeshParameters may hand out a shared one).
                var merged = document.PreviewCustomMeshParameters != null
                    ? new MeshingParameters(document.PreviewCustomMeshParameters)
                    : new MeshingParameters();
                update.CustomMeshParameters.ApplyTo(merged);
                document.PreviewCustomMeshParameters = merged;
                changed = true;
            }

            if (update.MeshType.HasValue)
            {
                document.PreviewMeshType = update.MeshType.Value;
                changed = true;
            }

            if (update.Filter.HasValue)
            {
                document.PreviewFilter = update.Filter.Value;
                changed = true;
            }

            if (update.BoundaryPoints != null)
            {
                document.PreviewBoundary = new GH_PreviewBoundary(update.BoundaryPoints.ToArray());
                changed = true;
            }
            else if (update.ClearBoundary)
            {
                document.PreviewBoundary = null;
                changed = true;
            }

            if (update.Mode.HasValue)
            {
                document.PreviewMode = update.Mode.Value;
                changed = true;
            }

            if (changed)
            {
                try
                {
                    document.ExpirePreview(redraw: true);
                }
                catch
                {
                    // Expiring needs a live preview conduit; a document that is not
                    // shown anywhere keeps the new settings for when it is shown.
                }
            }
        }
    }
}
