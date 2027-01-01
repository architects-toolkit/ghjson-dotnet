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
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.PreviewOperations
{
    /// <summary>
    /// Partial update for a Grasshopper document's preview state. Every field is
    /// optional — only supplied values are applied, so a caller can flip the
    /// preview mode without touching the mesh settings. Runtime-only: nothing
    /// here maps onto the GhJSON document schema.
    /// </summary>
    public sealed class DocumentPreviewUpdate
    {
        /// <summary>Gets or sets the preview display mode to apply.</summary>
        public GH_PreviewMode? Mode { get; set; }

        /// <summary>Gets or sets the preview filter to apply.</summary>
        public GH_PreviewFilter? Filter { get; set; }

        /// <summary>Gets or sets the preview mesh source to apply.</summary>
        public GH_PreviewMesh? MeshType { get; set; }

        /// <summary>
        /// Gets or sets a patch for the document's custom meshing parameters. Only the
        /// fields set on the instance are written, merged over the parameters the
        /// document already stores (or fresh defaults when it stores none). Whether
        /// they take effect depends on <see cref="MeshType"/> being
        /// <see cref="GH_PreviewMesh.Custom"/>.
        /// </summary>
        public PreviewMeshParameters? CustomMeshParameters { get; set; }

        /// <summary>
        /// Gets or sets the canvas-space polygon for the document's preview boundary.
        /// Must contain at least three points when supplied; takes precedence over
        /// <see cref="ClearBoundary"/>.
        /// </summary>
        public IReadOnlyList<PointF>? BoundaryPoints { get; set; }

        /// <summary>
        /// Gets or sets a value indicating whether to remove the document's preview
        /// boundary. Ignored when <see cref="BoundaryPoints"/> is supplied.
        /// </summary>
        public bool ClearBoundary { get; set; }

        /// <summary>
        /// Gets a value indicating whether the update carries any applicable value.
        /// </summary>
        public bool HasChanges
        {
            get
            {
                return this.Mode.HasValue ||
                       this.Filter.HasValue ||
                       this.MeshType.HasValue ||
                       (this.CustomMeshParameters != null && this.CustomMeshParameters.HasAnyValue) ||
                       this.BoundaryPoints != null ||
                       this.ClearBoundary;
            }
        }

        /// <summary>
        /// Validates the update before it is applied.
        /// </summary>
        /// <exception cref="ArgumentException">A boundary polygon was supplied with fewer than three points.</exception>
        public void Validate()
        {
            if (this.BoundaryPoints != null && this.BoundaryPoints.Count < 3)
            {
                throw new ArgumentException(
                    "A preview boundary polygon needs at least three points.",
                    nameof(this.BoundaryPoints));
            }
        }
    }
}
