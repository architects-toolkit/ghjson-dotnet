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

namespace GhJSON.Core.LayoutRefinements
{
    /// <summary>
    /// Options for the measurement-aware refinement passes that run after the core
    /// dependency-graph layout: bounds-aware spacing, wire corridors, port alignment,
    /// and collision resolution. Each pass can be toggled independently.
    /// </summary>
    /// <remarks>
    /// The options are host-independent: every measurement-based pass resolves node
    /// geometry through <see cref="NodeMetricsProvider"/>. Hosts supply the provider —
    /// GhJSON.Grasshopper composes one from canvas objects; headless callers can feed
    /// metrics computed by any other means. With no provider set, measurement-based
    /// passes are no-ops; optional anchor fitting can still use default node sizes.
    /// </remarks>
    public class LayoutRefinementOptions
    {
        /// <summary>
        /// Optional fixed bounds centers for placement. Connected pivotless nodes are
        /// positioned relative to these anchors; explicit tidy-up leaves this unset.
        /// </summary>
        public IReadOnlyDictionary<Guid, PointF>? FixedPositions { get; set; }

        /// <summary>
        /// Placement origin for disconnected subgraphs without a fixed anchor.
        /// Never translates fixed objects or their connected neighbors. The offset is
        /// additive: the X component shifts every unanchored node while the Y
        /// component is the target top edge of the whole unanchored pack.
        /// </summary>
        public PointF UnanchoredOffset { get; set; }

        /// <summary>
        /// Optional rendered top-left corner for the whole unanchored pack. When set,
        /// every disconnected unanchored node is translated so the pack's rendered
        /// left edge lands on <c>X</c> and its rendered top edge on <c>Y</c>; all
        /// islands keep their internal spacing and move as one compact pack. When
        /// <c>null</c>, the additive <see cref="UnanchoredOffset"/> semantics apply.
        /// </summary>
        public PointF? UnanchoredTargetTopLeft { get; set; }

        /// <summary>
        /// Enables the per-island re-spacing pass that sizes each column and row from
        /// its members' measured bounds.
        /// </summary>
        public bool ApplyBoundsAwareSpacing { get; set; } = true;

        /// <summary>
        /// Optional metrics lookup resolving a layout key to measured node geometry
        /// (bounds size, node kind, port deltas). This is the single measurement path
        /// for every refinement pass; when unset, measurement-based passes skip.
        /// </summary>
        public Func<Guid, LayoutNodeMetrics?>? NodeMetricsProvider { get; set; }

        /// <summary>
        /// Aligns measured input/output leaves and compatible chains. Final alignment
        /// groups preserve authored anchors, node separation and horizontal wire corridors.
        /// </summary>
        public bool AlignToPorts { get; set; } = true;

        /// <summary>
        /// Enables the collision-resolution pass that pushes overlapping column members
        /// apart vertically until their measured bounds no longer intersect.
        /// </summary>
        public bool AvoidCollisions { get; set; } = true;

        /// <summary>
        /// Horizontal gap between a column's right edge and the next column's left edge.
        /// Mirrors <see cref="GhJSON.Core.DependencyGraph.LayoutOptions.SpacingX"/>.
        /// </summary>
        public float SpacingX { get; set; } = DependencyGraph.LayoutOptions.DefaultSpacingX;

        /// <summary>
        /// Vertical gap between consecutive rows: the bottom edge of a row's tallest node
        /// to the top edge of the next row's nodes.
        /// </summary>
        public float SpacingY { get; set; } = DependencyGraph.LayoutOptions.DefaultSpacingY;

        /// <summary>
        /// Reserves a clear corridor around wires that skip one or more columns so they
        /// do not run through unrelated component bounds. Intermediate nodes are nudged
        /// toward their nearer edge and skip-edge targets are lifted part-way, matching
        /// the manual tidy-up corrections users otherwise apply by hand.
        /// </summary>
        public bool EnsureWireClearance { get; set; } = true;

        /// <summary>
        /// Minimum required distance in pixels between a wire and the bounds of any
        /// component that is not one of its endpoints.
        /// </summary>
        public float WireClearance { get; set; } = 20f;

        /// <summary>Default refinement options with every pass enabled.</summary>
        public static LayoutRefinementOptions Default => new LayoutRefinementOptions();

        /// <summary>Refinement options with every pass disabled.</summary>
        public static LayoutRefinementOptions None => new LayoutRefinementOptions
        {
            ApplyBoundsAwareSpacing = false,
            AlignToPorts = false,
            AvoidCollisions = false,
            EnsureWireClearance = false,
        };
    }
}
