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
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Parameters;
using Grasshopper.Kernel.Types;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Deserialization
{
    /// <summary>
    /// Verifies the index-preserving persistent-data import in
    /// <see cref="InternalizedDataHandler"/>: explicit null slots, declared
    /// losses, sparse indexes, and malformed tokens all behave per the shared
    /// <c>GhJsonValueCodec</c> contract, and a failed import never leaves a
    /// shifted or partially applied tree.
    /// </summary>
    public class InternalizedDataTests
    {
        private static IGH_Structure? GetPersistentData(IGH_Param param)
        {
            var property = param.GetType().GetProperty(
                "PersistentData",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            return property?.GetValue(param) as IGH_Structure;
        }

        private static IList? GetBranch(IGH_Param param)
        {
            var data = GetPersistentData(param);
            if (data == null || data.IsEmpty)
            {
                return null;
            }

            return data.get_Branch(new GH_Path(0));
        }

        private static GhJsonParameterSettings SettingsWithData(Dictionary<string, Dictionary<string, string>> data)
        {
            return new GhJsonParameterSettings
            {
                ParameterName = "Integer",
                InternalizedData = data,
            };
        }

        [Fact]
        public void Import_MixedBranch_PreservesIndexesAndNulls()
        {
            var param = new Param_Integer();
            var component = new GhJsonComponent { Name = "Integer", Id = 7 };
            var settings = SettingsWithData(new Dictionary<string, Dictionary<string, string>>
            {
                ["{0}"] = new Dictionary<string, string>
                {
                    ["{0}(0)"] = "integer:5",
                    ["{0}(1)"] = "null:",
                    ["{0}(2)"] = "unhandled:Rhino.Geometry.Curve",
                    ["{0}(3)"] = "integer:9",
                },
            });

            var applied = InternalizedDataHandler.DeserializeParamData(settings, param, component);

            Assert.True(applied);
            var branch = GetBranch(param);
            Assert.NotNull(branch);
            Assert.Equal(4, branch!.Count);
            Assert.Equal(5, ScriptValue(branch[0]));
            Assert.Null(branch[1]);
            Assert.Null(branch[2]);
            Assert.Equal(9, ScriptValue(branch[3]));
        }

        [Fact]
        public void Import_SparseIndex_PadsGapsWithNulls()
        {
            var param = new Param_Integer();
            var settings = SettingsWithData(new Dictionary<string, Dictionary<string, string>>
            {
                ["{0}"] = new Dictionary<string, string>
                {
                    ["{0}(2)"] = "integer:7",
                },
            });

            var applied = InternalizedDataHandler.DeserializeParamData(settings, param, new GhJsonComponent { Name = "Integer" });

            Assert.True(applied);
            var branch = GetBranch(param);
            Assert.NotNull(branch);
            Assert.Equal(3, branch!.Count);
            Assert.Null(branch[0]);
            Assert.Null(branch[1]);
            Assert.Equal(7, ScriptValue(branch[2]));
        }

        [Fact]
        public void Import_MalformedToken_FailsWithoutApplying()
        {
            var param = new Param_Integer();
            var component = new GhJsonComponent { Name = "Integer", Id = 3 };
            var settings = SettingsWithData(new Dictionary<string, Dictionary<string, string>>
            {
                ["{0}"] = new Dictionary<string, string>
                {
                    ["{0}(0)"] = "integer:5",
                    ["{0}(1)"] = "bogus:not-a-value",
                },
            });

            var applied = InternalizedDataHandler.DeserializeParamData(settings, param, component);

            Assert.False(applied);
            var data = GetPersistentData(param);
            Assert.True(data == null || data.IsEmpty);

            // No ambient handler context: the fallback keeps the prose channel.
            Assert.Contains(component.Warnings ?? new List<string>(), w => w.Contains("was not applied"));
        }

        [Fact]
        public void Import_DeclaredLoss_RestoresEmptySlotWithWarning()
        {
            var param = new Param_Integer();
            var component = new GhJsonComponent { Name = "Integer" };
            var settings = SettingsWithData(new Dictionary<string, Dictionary<string, string>>
            {
                ["{0}"] = new Dictionary<string, string>
                {
                    ["{0}(0)"] = "unhandled:Grasshopper.Kernel.Types.GH_Curve",
                },
            });

            var applied = InternalizedDataHandler.DeserializeParamData(settings, param, component);

            Assert.True(applied);
            var branch = GetBranch(param);
            Assert.NotNull(branch);
            Assert.Single(branch!);
            Assert.Null(branch[0]);
            Assert.Contains(component.Warnings ?? new List<string>(), w => w.Contains("declared a lost value"));
        }

        [Fact]
        public void Import_GuidValue_UnconvertibleSlotKeepsIndex()
        {
            var param = new Param_Integer();
            var component = new GhJsonComponent { Name = "Integer" };
            var guid = Guid.NewGuid();
            var settings = SettingsWithData(new Dictionary<string, Dictionary<string, string>>
            {
                ["{0}"] = new Dictionary<string, string>
                {
                    ["{0}(0)"] = "integer:5",
                    ["{0}(1)"] = $"guid:{guid}",
                    ["{0}(2)"] = "integer:9",
                },
            });

            var applied = InternalizedDataHandler.DeserializeParamData(settings, param, component);

            Assert.True(applied);
            var branch = GetBranch(param);
            Assert.NotNull(branch);
            Assert.Equal(3, branch!.Count);
            Assert.Equal(5, ScriptValue(branch[0]));
            Assert.Null(branch[1]);
            Assert.Equal(9, ScriptValue(branch[2]));
            Assert.Contains(component.Warnings ?? new List<string>(), w => w.Contains("session-local"));
        }

        private static object? ScriptValue(object? goo)
        {
            return goo is IGH_Goo g ? g.ScriptVariable() : null;
        }
    }
}
