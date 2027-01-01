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
using System.Drawing;
using GhJSON.Grasshopper.PreviewOperations;
using Grasshopper.Kernel;
using Xunit;

namespace GhJSON.Grasshopper.Tests.PreviewOperations
{
    /// <summary>
    /// Verifies the document preview model layer: patch semantics on
    /// <see cref="PreviewMeshParameters"/>, <see cref="DocumentPreviewUpdate"/>
    /// validation, and the null-document contract of
    /// <see cref="GhJsonGrasshopper.GetPreviewState"/> /
    /// <see cref="GhJsonGrasshopper.SetPreviewState"/>. The live-document paths
    /// are not covered: <c>GH_Document</c> cannot be constructed outside Rhino
    /// and <see cref="Rhino.Geometry.MeshingParameters"/> needs the native
    /// RhinoCommon runtime.
    /// </summary>
    public class DocumentPreviewTests
    {
        [Fact]
        public void MeshParameters_Default_HasNoValues()
        {
            var parameters = new PreviewMeshParameters();

            Assert.False(parameters.HasAnyValue);
        }

        [Fact]
        public void MeshParameters_OneField_MarksHasAnyValue()
        {
            var parameters = new PreviewMeshParameters { JaggedSeams = true };

            Assert.True(parameters.HasAnyValue);
            Assert.True(parameters.JaggedSeams);
            Assert.Null(parameters.GridMaxCount);
        }

        [Fact]
        public void MeshParameters_EnumField_MarksHasAnyValue()
        {
            var parameters = new PreviewMeshParameters
            {
                TextureRange = Rhino.Geometry.MeshingParameterTextureRange.PackedScaledNormalized,
            };

            Assert.True(parameters.HasAnyValue);
        }

        [Fact]
        public void Update_Default_HasNoChanges()
        {
            var update = new DocumentPreviewUpdate();

            Assert.False(update.HasChanges);
            update.Validate();
        }

        [Fact]
        public void Update_Fields_MarkHasChanges()
        {
            Assert.True(new DocumentPreviewUpdate { Mode = GH_PreviewMode.Shaded }.HasChanges);
            Assert.True(new DocumentPreviewUpdate { Filter = GH_PreviewFilter.Selected }.HasChanges);
            Assert.True(new DocumentPreviewUpdate { MeshType = GH_PreviewMesh.Custom }.HasChanges);
            Assert.True(new DocumentPreviewUpdate { ClearBoundary = true }.HasChanges);
            Assert.True(
                new DocumentPreviewUpdate
                {
                    CustomMeshParameters = new PreviewMeshParameters { GridMaxCount = 500 },
                }.HasChanges);
            Assert.True(
                new DocumentPreviewUpdate
                {
                    BoundaryPoints = Triangle(),
                }.HasChanges);
        }

        [Fact]
        public void Update_EmptyMeshParametersPatch_CountsAsNoChange()
        {
            var update = new DocumentPreviewUpdate
            {
                CustomMeshParameters = new PreviewMeshParameters(),
            };

            Assert.False(update.HasChanges);
        }

        [Fact]
        public void Update_ShortBoundary_FailsValidation()
        {
            var update = new DocumentPreviewUpdate
            {
                BoundaryPoints = new[] { new PointF(0, 0), new PointF(10, 0) },
            };

            var exception = Assert.Throws<ArgumentException>(() => update.Validate());
            Assert.Contains("three points", exception.Message);
        }

        [Fact]
        public void Update_ValidBoundary_PassesValidation()
        {
            var update = new DocumentPreviewUpdate { BoundaryPoints = Triangle() };

            update.Validate();
        }

        [Fact]
        public void GetPreviewState_NullDocument_ReturnsNull()
        {
            Assert.Null(GhJsonGrasshopper.GetPreviewState(null));
        }

        [Fact]
        public void GetPreviewState_NoActiveDocument_ReturnsNull()
        {
            // Outside Rhino there is no canvas document; the facade degrades to null.
            Assert.Null(GhJsonGrasshopper.GetPreviewState());
        }

        [Fact]
        public void SetPreviewState_NullDocument_ReturnsNull()
        {
            Assert.Null(GhJsonGrasshopper.SetPreviewState(new DocumentPreviewUpdate(), null));
        }

        [Fact]
        public void SetPreviewState_NullUpdate_Throws()
        {
            Assert.Throws<ArgumentNullException>(
                () => GhJsonGrasshopper.SetPreviewState(null!));
        }

        private static PointF[] Triangle()
        {
            return new[] { new PointF(0, 0), new PointF(10, 0), new PointF(10, 10) };
        }
    }
}
