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
using GhJSON.Grasshopper.ConnectionOperations;
using GhJSON.Grasshopper.Serialization;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Components;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Special;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Deserialization
{
    /// <summary>
    /// Verifies the shared <see cref="ParameterBinding"/> seam: ordered sides
    /// pair positionally after variable-parameter maintenance, sparse sides
    /// bind only through unique exact names, and repeated names never resolve
    /// through a first-match fallback.
    /// </summary>
    public class ParameterBindingTests
    {
        [Fact]
        public void Bind_Ordered_PairsByIndex()
        {
            var first = new Param_Number { Name = "Alpha" };
            var second = new Param_Number { Name = "Beta" };
            var live = new List<IGH_Param> { first, second };
            var settings = new List<GhJsonParameterSettings>
            {
                new GhJsonParameterSettings { ParameterName = "One" },
                new GhJsonParameterSettings { ParameterName = "Two" },
            };

            var pairs = ParameterBinding.Bind(settings, live, ordered: true);

            Assert.Equal(2, pairs.Count);
            Assert.Same(first, pairs[0].Parameter);
            Assert.Same(second, pairs[1].Parameter);
        }

        [Fact]
        public void Bind_Ordered_StopsAtShorterSide()
        {
            var live = new List<IGH_Param> { new Param_Number(), new Param_Number() };
            var settings = new List<GhJsonParameterSettings>
            {
                new GhJsonParameterSettings { ParameterName = "Only" },
            };

            var pairs = ParameterBinding.Bind(settings, live, ordered: true);

            Assert.Single(pairs);
            Assert.Same(live[0], pairs[0].Parameter);
        }

        [Fact]
        public void Bind_Sparse_UniqueNameResolves()
        {
            var first = new Param_Number { Name = "Alpha" };
            var second = new Param_Number { Name = "Beta" };
            var live = new List<IGH_Param> { first, second };
            var settings = new List<GhJsonParameterSettings>
            {
                new GhJsonParameterSettings { ParameterName = "Beta" },
            };

            var pairs = ParameterBinding.Bind(settings, live, ordered: false);

            var pair = Assert.Single(pairs);
            Assert.Same(second, pair.Parameter);
        }

        [Fact]
        public void Bind_Sparse_RepeatedNames_DoNotBind()
        {
            var first = new Param_Number { Name = "Dup" };
            var second = new Param_Number { Name = "Dup" };
            var live = new List<IGH_Param> { first, second };
            var settings = new List<GhJsonParameterSettings>
            {
                new GhJsonParameterSettings { ParameterName = "Dup" },
            };

            var pairs = ParameterBinding.Bind(settings, live, ordered: false);

            Assert.Empty(pairs);
        }

        [Fact]
        public void Bind_Sparse_UnknownName_DoesNotBind()
        {
            var live = new List<IGH_Param> { new Param_Number { Name = "Alpha" } };
            var settings = new List<GhJsonParameterSettings>
            {
                new GhJsonParameterSettings { ParameterName = "Missing" },
            };

            var pairs = ParameterBinding.Bind(settings, live, ordered: false);

            Assert.Empty(pairs);
        }

        [Fact]
        public void UsesOrderedBinding_VariableComponent_True()
        {
            var filter = new GH_StreamFilterComponent();
            var component = new GhJsonComponent { Name = "Stream Filter" };

            Assert.True(ParameterBinding.UsesOrderedBinding(component, filter));
        }

        [Fact]
        public void UsesOrderedBinding_NonVariableObject_False()
        {
            // GH_Panel has no variable-parameter contract, so its parameter
            // shape is never positionally authoritative.
            var panel = new GH_Panel();
            var component = new GhJsonComponent { Name = "Panel" };

            Assert.False(ParameterBinding.UsesOrderedBinding(component, panel));
        }

        [Fact]
        public void UsesOrderedBinding_NonComponent_False()
        {
            var param = new Param_Number();
            var component = new GhJsonComponent { Name = "Number" };

            Assert.False(ParameterBinding.UsesOrderedBinding(component, param));
        }

        [Fact]
        public void HigherPort_SettingsAndEndpoint_ResolveAfterGrowth()
        {
            var filter = new GH_StreamFilterComponent();
            var component = new GhJsonComponent
            {
                Name = "Stream Filter",
                InputSettings = Settings("Gate", "Stream 1", "Stream 2", "Stream 3", "Stream 4", "Stream 5"),
            };

            new VariableParametersHandler().Deserialize(component, filter);
            Assert.True(filter.Params.Input.Count >= 6);

            // Ordered binding pairs the sixth settings entry with the sixth live port.
            var pairs = HandlerExecutionContext.BindParameters(component, filter, GH_ParameterSide.Input);
            Assert.Equal(6, pairs.Count);
            Assert.Same(filter.Params.Input[5], pairs[5].Parameter);

            // An index-only endpoint resolves against the grown parameter list.
            var resolution = ConnectionHelper.TryResolveEndpointParam(
                filter, new GhJsonConnectionEndpoint { ParamIndex = 5 }, input: true);
            Assert.True(resolution.Resolved);
            Assert.Same(filter.Params.Input[5], resolution.Param);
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
