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

using Rhino.Geometry;

namespace GhJSON.Grasshopper.PreviewOperations
{
    /// <summary>
    /// Runtime view of <see cref="MeshingParameters"/> for document preview control.
    /// Every field is nullable: <see cref="Capture"/> populates all of them for
    /// inspection, while <see cref="ApplyTo"/> writes only the non-<see langword="null"/>
    /// fields so a caller can patch a few values without supplying the rest.
    /// <see cref="MeshingParameters.RefineAngleInDegrees"/> is intentionally not
    /// mirrored — it is a derived view of <see cref="RefineAngle"/> and carrying both
    /// would make apply order ambiguous.
    /// </summary>
    public sealed class PreviewMeshParameters
    {
        /// <summary>Gets or sets whether objects that are almost planar are meshed as planes.</summary>
        public bool? SimplePlanes { get; set; }

        /// <summary>Gets or sets whether meshes are allowed to have jagged seams (faster, lower quality).</summary>
        public bool? JaggedSeams { get; set; }

        /// <summary>Gets or sets whether the initial grid is refined until it meets the tolerances.</summary>
        public bool? RefineGrid { get; set; }

        /// <summary>Gets or sets whether double-precision vertex coordinates are used.</summary>
        public bool? DoublePrecision { get; set; }

        /// <summary>Gets or sets whether surface curvature data is computed for the mesh.</summary>
        public bool? ComputeCurvature { get; set; }

        /// <summary>Gets or sets whether closed objects get a post-processing pass that welds seam vertices.</summary>
        public bool? ClosedObjectPostProcess { get; set; }

        /// <summary>Gets or sets the minimum number of grid quads per face.</summary>
        public int? GridMinCount { get; set; }

        /// <summary>Gets or sets the maximum number of grid quads per face (0 = no cap).</summary>
        public int? GridMaxCount { get; set; }

        /// <summary>Gets or sets the maximum angle in radians between surface normals at adjacent grid vertices.</summary>
        public double? GridAngle { get; set; }

        /// <summary>Gets or sets the maximum aspect ratio of grid quads.</summary>
        public double? GridAspectRatio { get; set; }

        /// <summary>Gets or sets the grid amplification factor (density slider; 0–2, values above 1 raise density).</summary>
        public double? GridAmplification { get; set; }

        /// <summary>Gets or sets the maximum permitted distance between mesh and surface (the planar tolerance).</summary>
        public double? Tolerance { get; set; }

        /// <summary>Gets or sets the minimum permitted tolerance.</summary>
        public double? MinimumTolerance { get; set; }

        /// <summary>Gets or sets the relative tolerance applied to the object bounding box.</summary>
        public double? RelativeTolerance { get; set; }

        /// <summary>Gets or sets the minimum permitted mesh edge length.</summary>
        public double? MinimumEdgeLength { get; set; }

        /// <summary>Gets or sets the maximum permitted mesh edge length.</summary>
        public double? MaximumEdgeLength { get; set; }

        /// <summary>Gets or sets the refinement angle threshold in radians; faces whose curvature exceeds it are subdivided.</summary>
        public double? RefineAngle { get; set; }

        /// <summary>Gets or sets how texture coordinates are packed into the mesh.</summary>
        public MeshingParameterTextureRange? TextureRange { get; set; }

        /// <summary>
        /// Gets a value indicating whether at least one field carries a value.
        /// An empty instance applies nothing.
        /// </summary>
        public bool HasAnyValue
        {
            get
            {
                return this.SimplePlanes.HasValue ||
                       this.JaggedSeams.HasValue ||
                       this.RefineGrid.HasValue ||
                       this.DoublePrecision.HasValue ||
                       this.ComputeCurvature.HasValue ||
                       this.ClosedObjectPostProcess.HasValue ||
                       this.GridMinCount.HasValue ||
                       this.GridMaxCount.HasValue ||
                       this.GridAngle.HasValue ||
                       this.GridAspectRatio.HasValue ||
                       this.GridAmplification.HasValue ||
                       this.Tolerance.HasValue ||
                       this.MinimumTolerance.HasValue ||
                       this.RelativeTolerance.HasValue ||
                       this.MinimumEdgeLength.HasValue ||
                       this.MaximumEdgeLength.HasValue ||
                       this.RefineAngle.HasValue ||
                       this.TextureRange.HasValue;
            }
        }

        /// <summary>
        /// Captures every field from a native <see cref="MeshingParameters"/> instance.
        /// </summary>
        /// <param name="source">The native parameters to read.</param>
        /// <returns>A fully populated instance.</returns>
        public static PreviewMeshParameters Capture(MeshingParameters source)
        {
            if (source == null)
            {
                throw new System.ArgumentNullException(nameof(source));
            }

            return new PreviewMeshParameters
            {
                SimplePlanes = source.SimplePlanes,
                JaggedSeams = source.JaggedSeams,
                RefineGrid = source.RefineGrid,
                DoublePrecision = source.DoublePrecision,
                ComputeCurvature = source.ComputeCurvature,
                ClosedObjectPostProcess = source.ClosedObjectPostProcess,
                GridMinCount = source.GridMinCount,
                GridMaxCount = source.GridMaxCount,
                GridAngle = source.GridAngle,
                GridAspectRatio = source.GridAspectRatio,
                GridAmplification = source.GridAmplification,
                Tolerance = source.Tolerance,
                MinimumTolerance = source.MinimumTolerance,
                RelativeTolerance = source.RelativeTolerance,
                MinimumEdgeLength = source.MinimumEdgeLength,
                MaximumEdgeLength = source.MaximumEdgeLength,
                RefineAngle = source.RefineAngle,
                TextureRange = source.TextureRange,
            };
        }

        /// <summary>
        /// Writes the non-<see langword="null"/> fields onto <paramref name="target"/>.
        /// Callers own the target instance — this never mutates a shared object.
        /// </summary>
        /// <param name="target">The native parameters to patch.</param>
        public void ApplyTo(MeshingParameters target)
        {
            if (target == null)
            {
                throw new System.ArgumentNullException(nameof(target));
            }

            if (this.SimplePlanes.HasValue)
            {
                target.SimplePlanes = this.SimplePlanes.Value;
            }

            if (this.JaggedSeams.HasValue)
            {
                target.JaggedSeams = this.JaggedSeams.Value;
            }

            if (this.RefineGrid.HasValue)
            {
                target.RefineGrid = this.RefineGrid.Value;
            }

            if (this.DoublePrecision.HasValue)
            {
                target.DoublePrecision = this.DoublePrecision.Value;
            }

            if (this.ComputeCurvature.HasValue)
            {
                target.ComputeCurvature = this.ComputeCurvature.Value;
            }

            if (this.ClosedObjectPostProcess.HasValue)
            {
                target.ClosedObjectPostProcess = this.ClosedObjectPostProcess.Value;
            }

            if (this.GridMinCount.HasValue)
            {
                target.GridMinCount = this.GridMinCount.Value;
            }

            if (this.GridMaxCount.HasValue)
            {
                target.GridMaxCount = this.GridMaxCount.Value;
            }

            if (this.GridAngle.HasValue)
            {
                target.GridAngle = this.GridAngle.Value;
            }

            if (this.GridAspectRatio.HasValue)
            {
                target.GridAspectRatio = this.GridAspectRatio.Value;
            }

            if (this.GridAmplification.HasValue)
            {
                target.GridAmplification = this.GridAmplification.Value;
            }

            if (this.Tolerance.HasValue)
            {
                target.Tolerance = this.Tolerance.Value;
            }

            if (this.MinimumTolerance.HasValue)
            {
                target.MinimumTolerance = this.MinimumTolerance.Value;
            }

            if (this.RelativeTolerance.HasValue)
            {
                target.RelativeTolerance = this.RelativeTolerance.Value;
            }

            if (this.MinimumEdgeLength.HasValue)
            {
                target.MinimumEdgeLength = this.MinimumEdgeLength.Value;
            }

            if (this.MaximumEdgeLength.HasValue)
            {
                target.MaximumEdgeLength = this.MaximumEdgeLength.Value;
            }

            if (this.RefineAngle.HasValue)
            {
                target.RefineAngle = this.RefineAngle.Value;
            }

            if (this.TextureRange.HasValue)
            {
                target.TextureRange = this.TextureRange.Value;
            }
        }
    }
}
