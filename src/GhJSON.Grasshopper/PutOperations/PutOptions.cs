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

using System.Drawing;

namespace GhJSON.Grasshopper.PutOperations
{
    /// <summary>
    /// Options for placing objects on the Grasshopper canvas.
    /// </summary>
    public sealed class PutOptions
    {
        /// <summary>
        /// Gets the default put options.
        /// </summary>
        public static PutOptions Default { get; } = new PutOptions();

        /// <summary>
        /// Gets or sets the offset to apply to component positions.
        /// </summary>
        public PointF Offset { get; set; } = new PointF(0, 0);

        /// <summary>
        /// Gets or sets a value indicating whether to create connections.
        /// </summary>
        public bool CreateConnections { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to create groups.
        /// </summary>
        public bool CreateGroups { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to select placed objects.
        /// </summary>
        public bool SelectPlacedObjects { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether to regenerate instance GUIDs.
        /// </summary>
        public bool RegenerateInstanceGuids { get; set; } = true;

        /// <summary>
        /// Gets or sets a value indicating whether components whose <c>instanceGuid</c>
        /// matches an object already on the canvas are updated in place instead of
        /// being placed as duplicates. The existing object keeps its identity and
        /// wiring; document properties are applied onto it (including <c>pivot</c>
        /// when present — omit <c>pivot</c> to preserve the current position).
        /// When the incoming component resolves to a different component type, the
        /// existing object is replaced in place preserving its instance GUID and,
        /// when the document omits <c>pivot</c>, its position.
        /// <c>Offset</c>/<c>AutoOffset</c> only apply to newly placed components.
        /// </summary>
        public bool UpdateExistingByInstanceGuid { get; set; } = false;

        /// <summary>
        /// Gets or sets a value indicating whether to skip invalid components.
        /// </summary>
        public bool SkipInvalidComponents { get; set; } = true;

        /// <summary>
        /// Gets or sets whether disconnected parts without fixed anchors are placed
        /// below existing canvas content. Connected pivotless components are laid out
        /// relative to their fixed neighbors. Supplied pivots are never changed.
        /// </summary>
        public bool AutoOffset { get; set; } = true;

        /// <summary>
        /// Gets or sets the vertical spacing (in pixels) between existing canvas content
        /// and new components when AutoOffset is enabled.
        /// </summary>
        public float AutoOffsetSpacing { get; set; } = 100f;

        /// <summary>
        /// Gets or sets a value indicating whether a document solution is requested
        /// after placement. When <c>true</c> (default) <c>NewSolution(true)</c> runs
        /// synchronously before the call returns — preserving standalone behavior.
        /// When <c>false</c>, no solution is requested: the caller owns scheduling
        /// (e.g. <c>GH_Document.ScheduleSolution</c>) so the placement acknowledgement
        /// does not wait for arbitrary downstream computation.
        /// </summary>
        public bool RequestSolution { get; set; } = true;
    }
}
