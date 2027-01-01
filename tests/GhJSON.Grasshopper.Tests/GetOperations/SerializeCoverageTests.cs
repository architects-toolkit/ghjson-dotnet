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
using GhJSON.Grasshopper;
using GhJSON.Grasshopper.GetOperations;
using GhJSON.Grasshopper.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Xunit;

namespace GhJSON.Grasshopper.Tests.GetOperations
{
    /// <summary>
    /// Verifies the coverage-reporting facade contract:
    /// <see cref="GhJsonGrasshopper.Serialize(System.Collections.Generic.IEnumerable{IGH_DocumentObject}, SerializationOptions, out System.Collections.Generic.IReadOnlyList{GhJsonCaptureIssue})"/>
    /// classifies each returned component once during capture and scopes the
    /// coverage list to the returned page.
    /// </summary>
    public class SerializeCoverageTests
    {
        [Fact]
        public void Serialize_PagedDocument_ReturnsCoverageForReturnedPageOnly()
        {
            var objects = new IGH_DocumentObject[]
            {
                new GH_MultiDimensionalSlider(),
                new GH_MultiDimensionalSlider(),
            };

            var document = GhJsonGrasshopper.Serialize(
                objects,
                new SerializationOptions { Page = 2, PageSize = 1 },
                out var coverage);

            var component = Assert.Single(document.Components);
            var issue = Assert.Single(coverage);
            Assert.Equal(SerializationCoverage.Partial, issue.Coverage);
            Assert.Equal<int?>(component.Id, issue.ComponentId);
        }

        [Fact]
        public void Serialize_MultiDimensionalSlider_ClassifiedPartial()
        {
            var document = GhJsonGrasshopper.Serialize(
                new IGH_DocumentObject[] { new GH_MultiDimensionalSlider() },
                new SerializationOptions(),
                out var coverage);

            var issue = Assert.Single(coverage);
            Assert.Equal(SerializationCoverage.Partial, issue.Coverage);
            Assert.Single(document.Components);
        }
    }
}
