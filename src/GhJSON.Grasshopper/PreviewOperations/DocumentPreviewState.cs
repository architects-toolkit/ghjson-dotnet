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
using System.Drawing;
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.PreviewOperations
{
    /// <summary>
    /// Runtime snapshot of a Grasshopper document's preview state — the settings
    /// Grasshopper shows under the Document ▸ Preview mesh quality and
    /// Boundary menus. This is a live-document view only; none of it is part of
    /// the GhJSON document schema.
    /// </summary>
    public sealed class DocumentPreviewState
    {
        /// <summary>Gets or sets how document geometry previews in the Rhino viewport (disabled, wireframe, shaded).</summary>
        public GH_PreviewMode Mode { get; set; }

        /// <summary>Gets or sets which objects the preview draws (all or only selected ones).</summary>
        public GH_PreviewFilter Filter { get; set; }

        /// <summary>Gets or sets where preview meshes come from (none, low or high quality presets, the Rhino document settings, or the document's custom parameters).</summary>
        public GH_PreviewMesh MeshType { get; set; }

        /// <summary>
        /// Gets or sets the document's stored custom meshing parameters. Only relevant
        /// while <see cref="MeshType"/> is <see cref="GH_PreviewMesh.Custom"/>; captured
        /// from <c>GH_Document.PreviewCustomMeshParameters</c> and <see langword="null"/>
        /// when the document carries no custom parameters.
        /// </summary>
        public PreviewMeshParameters? CustomMeshParameters { get; set; }

        /// <summary>
        /// Gets or sets the meshing parameters currently in force after resolving
        /// <see cref="MeshType"/> (captured through <c>GH_Document.PreviewCurrentMeshParameters()</c>).
        /// <see langword="null"/> when the resolution is unavailable.
        /// </summary>
        public PreviewMeshParameters? EffectiveMeshParameters { get; set; }

        /// <summary>
        /// Gets or sets the canvas-space polygon of the preview boundary, when one is
        /// set on the document. Only objects inside the boundary are previewed.
        /// <see langword="null"/> when the document has no boundary.
        /// </summary>
        public IReadOnlyList<PointF>? BoundaryPoints { get; set; }

        /// <summary>Gets or sets whether the document contains objects implementing custom preview logic.</summary>
        public bool ContainsCustomPreviewObjects { get; set; }
    }
}
