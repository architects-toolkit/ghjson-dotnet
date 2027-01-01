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

using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.ConnectionOperations;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Components;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Special;
using Xunit;

namespace GhJSON.Grasshopper.Tests.ConnectionOperations
{
    /// <summary>
    /// Verifies <see cref="ConnectionHelper.TryResolveEndpointParam"/>: an
    /// explicit index is authoritative, index/name disagreements are reported
    /// as conflicts rather than silently resolved, name-only endpoints need a
    /// unique exact match, and unresolved endpoints carry a typed reason.
    /// </summary>
    public class EndpointResolutionTests
    {
        [Fact]
        public void Index_Alone_Resolves()
        {
            var filter = new GH_StreamFilterComponent();
            var inputs = filter.Params.Input;

            var resolution = ConnectionHelper.TryResolveEndpointParam(
                filter, new GhJsonConnectionEndpoint { ParamIndex = 1 }, input: true);

            Assert.True(resolution.Resolved);
            Assert.Same(inputs[1], resolution.Param);
        }

        [Fact]
        public void Index_WithMatchingName_Resolves()
        {
            var filter = new GH_StreamFilterComponent();
            var inputs = filter.Params.Input;
            var name = inputs[1].NickName ?? inputs[1].Name;

            var resolution = ConnectionHelper.TryResolveEndpointParam(
                filter, new GhJsonConnectionEndpoint { ParamIndex = 1, ParamName = name }, input: true);

            Assert.True(resolution.Resolved);
            Assert.Same(inputs[1], resolution.Param);
        }

        [Fact]
        public void Index_WithConflictingName_ReportsConflict()
        {
            var filter = new GH_StreamFilterComponent();

            var resolution = ConnectionHelper.TryResolveEndpointParam(
                filter,
                new GhJsonConnectionEndpoint { ParamIndex = 0, ParamName = "NoSuchPort" },
                input: true);

            Assert.False(resolution.Resolved);
            Assert.Contains("conflict", resolution.Error, System.StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Index_OutOfRange_ReportsUnresolved()
        {
            var filter = new GH_StreamFilterComponent();

            var resolution = ConnectionHelper.TryResolveEndpointParam(
                filter,
                new GhJsonConnectionEndpoint { ParamIndex = 999 },
                input: true);

            Assert.False(resolution.Resolved);
            Assert.NotNull(resolution.Error);
        }

        [Fact]
        public void NameOnly_UniqueMatch_Resolves()
        {
            var filter = new GH_StreamFilterComponent();
            var inputs = filter.Params.Input;
            var target = inputs[inputs.Count - 1];

            var resolution = ConnectionHelper.TryResolveEndpointParam(
                filter,
                new GhJsonConnectionEndpoint { ParamName = target.Name },
                input: true);

            Assert.True(resolution.Resolved);
            Assert.Same(target, resolution.Param);
        }

        [Fact]
        public void NameOnly_UnknownName_ReportsUnresolved()
        {
            var filter = new GH_StreamFilterComponent();

            var resolution = ConnectionHelper.TryResolveEndpointParam(
                filter,
                new GhJsonConnectionEndpoint { ParamName = "DefinitelyNotAPort" },
                input: true);

            Assert.False(resolution.Resolved);
            Assert.NotNull(resolution.Error);
        }

        [Fact]
        public void NoNameNoIndex_ReportsUnresolved()
        {
            var filter = new GH_StreamFilterComponent();

            var resolution = ConnectionHelper.TryResolveEndpointParam(
                filter, new GhJsonConnectionEndpoint(), input: true);

            Assert.False(resolution.Resolved);
            Assert.NotNull(resolution.Error);
        }

        [Fact]
        public void StandaloneParameter_ResolvesToItself()
        {
            var param = new Param_Number();

            var resolution = ConnectionHelper.TryResolveEndpointParam(
                param, new GhJsonConnectionEndpoint(), input: true);

            Assert.True(resolution.Resolved);
            Assert.Same(param, resolution.Param);
        }

        [Fact]
        public void NonComponentNonParameter_ReportsUnresolved()
        {
            var group = new GH_Group();

            var resolution = ConnectionHelper.TryResolveEndpointParam(
                group,
                new GhJsonConnectionEndpoint { ParamIndex = 0 },
                input: true);

            Assert.False(resolution.Resolved);
            Assert.NotNull(resolution.Error);
        }

        [Fact]
        public void Index_ResolvesOnHigherPortAfterGrowth()
        {
            var filter = new GH_StreamFilterComponent();
            var component = new GhJSON.Core.SchemaModels.GhJsonComponent
            {
                Name = "Stream Filter",
                InputSettings = Settings("Gate", "Stream 1", "Stream 2", "Stream 3", "Stream 4", "Stream 5"),
            };

            new VariableParametersHandler().Deserialize(component, filter);
            Assert.True(filter.Params.Input.Count >= 6);

            var resolution = ConnectionHelper.TryResolveEndpointParam(
                filter, new GhJsonConnectionEndpoint { ParamIndex = 5 }, input: true);

            Assert.True(resolution.Resolved);
            Assert.Same(filter.Params.Input[5], resolution.Param);
        }

        private static System.Collections.Generic.List<GhJSON.Core.SchemaModels.GhJsonParameterSettings> Settings(params string[] names)
        {
            var list = new System.Collections.Generic.List<GhJSON.Core.SchemaModels.GhJsonParameterSettings>();
            foreach (var name in names)
            {
                list.Add(new GhJSON.Core.SchemaModels.GhJsonParameterSettings { ParameterName = name });
            }

            return list;
        }
    }
}
