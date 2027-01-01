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
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using Grasshopper.Kernel.Components;
using Grasshopper.Kernel.Parameters;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Deserialization
{
    /// <summary>
    /// Verifies that <see cref="VariableParametersHandler"/> grows variable-parameter
    /// components to the parameter counts declared by the document (grow-only), so
    /// connections targeting the extra indexes remain resolvable.
    /// </summary>
    public class VariableParametersTests
    {
        private static readonly VariableParametersHandler Handler = new VariableParametersHandler();

        [Fact]
        public void StreamFilter_GrowsInputsToDeclaredCount()
        {
            var filter = new GH_StreamFilterComponent();
            var initial = filter.Params.Input.Count;

            var component = new GhJsonComponent
            {
                Name = "Stream Filter",
                InputSettings = Settings(
                    "Gate", "Stream 1", "Stream 2", "Stream 3", "Stream 4"),
            };

            Handler.Deserialize(component, filter);

            Assert.True(filter.Params.Input.Count > initial);
            Assert.Equal(5, filter.Params.Input.Count);
        }

        [Fact]
        public void ExplodeTree_GrowsOutputsToDeclaredCount()
        {
            var explode = new GH_ExplodeTreeComponent();
            var initial = explode.Params.Output.Count;

            var component = new GhJsonComponent
            {
                Name = "Explode Tree",
                InputSettings = Settings("Data", "Mask"),
                OutputSettings = Settings("Branch 0", "Branch 1", "Branch 2", "Branch 3"),
            };

            Handler.Deserialize(component, explode);

            Assert.True(explode.Params.Output.Count > initial);
            Assert.Equal(4, explode.Params.Output.Count);
        }

        [Fact]
        public void Reconcile_NeverShrinksParameters()
        {
            var filter = new GH_StreamFilterComponent();
            var initial = filter.Params.Input.Count;

            var component = new GhJsonComponent
            {
                Name = "Stream Filter",
                InputSettings = Settings("Gate"),
            };

            Handler.Deserialize(component, filter);

            Assert.Equal(initial, filter.Params.Input.Count);
        }

        [Fact]
        public void Reconcile_SkipsNonComponentObjects()
        {
            var param = new Param_Number();
            var component = new GhJsonComponent
            {
                Name = "Number",
                OutputSettings = Settings("Number", "Extra"),
            };

            Handler.Deserialize(component, param);
        }

        private static List<GhJsonParameterSettings> Settings(params string[] names)
        {
            var list = new List<GhJsonParameterSettings>();
            foreach (var name in names)
            {
                list.Add(new GhJsonParameterSettings { ParameterName = name });
            }

            return list;
        }
    }
}
