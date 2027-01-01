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
using GhJSON.Core;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using GhJSON.Grasshopper.PutOperations;
using Grasshopper.Kernel;
using Xunit;

namespace GhJSON.Grasshopper.Tests.PutOperations
{
    public class CanvasPlacerTests
    {
        [Fact]
        public void PutOptions_HasDefaultValues()
        {
            var options = new PutOptions();

            Assert.NotNull(options);
        }

        [Fact]
        public void PutOptions_SupportsStartPosition()
        {
            var options = new PutOptions
            {
                Offset = new System.Drawing.PointF(100, 200)
            };

            Assert.Equal(100, options.Offset.X);
            Assert.Equal(200, options.Offset.Y);
        }

        [Fact]
        public void PutOptions_SupportsValidationLevel()
        {
            var options = new PutOptions
            {
                SkipInvalidComponents = true
            };

            Assert.True(options.SkipInvalidComponents);
        }

        [Fact]
        public void Put_ValidatesDocument()
        {
            // API verification test
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(new GhJsonComponent { Name = "Addition", Id = 1 })
                .Build();

            Assert.NotNull(doc);
            Assert.Single(doc.Components);
        }

        [Fact]
        public void PutOptions_UpdateExistingByInstanceGuid_DefaultsToFalse()
        {
            var options = new PutOptions();

            Assert.False(options.UpdateExistingByInstanceGuid);
        }

        [Fact]
        public void CanvasPlacer_SupportsOptionsParameter()
        {
            var options = new PutOptions
            {
                Offset = new System.Drawing.PointF(0, 0),
                SkipInvalidComponents = false,
                SelectPlacedObjects = true,
                CreateConnections = true,
                CreateGroups = true,
                RegenerateInstanceGuids = true
            };

            Assert.Equal(0, options.Offset.X);
            Assert.Equal(0, options.Offset.Y);
            Assert.True(options.SelectPlacedObjects);
            Assert.True(options.CreateConnections);
            Assert.True(options.CreateGroups);
            Assert.True(options.RegenerateInstanceGuids);
        }

        // ─────────────── connection.unresolved diagnostics ───────────────

        [Fact]
        public void CreateConnection_UndeclaredEndpointIds_EmitsUnresolvedDiagnostic()
        {
            var document = new GhJsonDocument(
                schema: GhJson.CurrentVersion,
                metadata: null,
                components: new[] { new GhJsonComponent { Name = "A", Id = 1 } },
                connections: null,
                groups: null);
            var connection = new GhJsonConnection
            {
                From = new GhJsonConnectionEndpoint { Id = 1, ParamName = "Out" },
                To = new GhJsonConnectionEndpoint { Id = 99, ParamName = "In" },
            };
            var result = new PutResult();

            var created = CanvasPlacer.CreateConnection(
                connection,
                new Dictionary<int, IGH_DocumentObject>(),
                document,
                result);

            Assert.False(created);
            var diagnostic = Assert.Single(result.Diagnostics);
            Assert.Equal(GhJsonDiagnosticSeverity.Warning, diagnostic.Severity);
            Assert.Equal("connection.unresolved", diagnostic.Code);
            Assert.Contains("target id 99 is not declared in the document", diagnostic.Message);
            // Warning-severity diagnostics mirror into the prose Warnings list.
            Assert.Single(result.Warnings);
        }

        [Fact]
        public void CreateConnection_DeclaredButUnplacedEndpoint_NamesComponent()
        {
            var document = new GhJsonDocument(
                schema: GhJson.CurrentVersion,
                metadata: null,
                components: new[]
                {
                    new GhJsonComponent { Name = "A", Id = 1 },
                    new GhJsonComponent { Name = "B", Id = 2 },
                },
                connections: null,
                groups: null);
            var connection = new GhJsonConnection
            {
                From = new GhJsonConnectionEndpoint { Id = 1, ParamName = "Out" },
                To = new GhJsonConnectionEndpoint { Id = 2, ParamName = "In" },
            };
            var result = new PutResult();

            var created = CanvasPlacer.CreateConnection(
                connection,
                new Dictionary<int, IGH_DocumentObject>(),
                document,
                result);

            Assert.False(created);
            var diagnostic = Assert.Single(result.Diagnostics);
            Assert.Equal("connection.unresolved", diagnostic.Code);
            Assert.Contains("component 'A' was not placed", diagnostic.Message);
            Assert.Contains("component 'B' was not placed", diagnostic.Message);
        }

        [Fact]
        public void CreateConnection_BoundaryConnection_ReportsOtherPageEndpoint()
        {
            var document = new GhJsonDocument(
                schema: GhJson.CurrentVersion,
                metadata: null,
                components: new[] { new GhJsonComponent { Name = "A", Id = 1 } },
                connections: null,
                groups: null);
            var connection = new GhJsonConnection
            {
                From = new GhJsonConnectionEndpoint { Id = 1, ParamName = "Out" },
                To = new GhJsonConnectionEndpoint { Id = 42, ParamName = "In" },
                Boundary = true,
            };
            var result = new PutResult();

            var created = CanvasPlacer.CreateConnection(
                connection,
                new Dictionary<int, IGH_DocumentObject>(),
                document,
                result);

            Assert.False(created);
            var diagnostic = Assert.Single(result.Diagnostics);
            Assert.Equal("connection.unresolved", diagnostic.Code);
            Assert.Contains("boundary connection", diagnostic.Message);
        }
    }
}
