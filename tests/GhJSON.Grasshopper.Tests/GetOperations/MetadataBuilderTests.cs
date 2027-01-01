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
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.GetOperations;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Xunit;

namespace GhJSON.Grasshopper.Tests.GetOperations
{
    /// <summary>
    /// Verifies dependency attribution in <see cref="MetadataBuilder"/>: the
    /// component-server path attributes objects to the Grasshopper library
    /// serving their component GUID (skipping core libraries and recording
    /// unserved GUIDs as unresolved markers), while the off-server fallback
    /// keeps the CLR-assembly heuristic.
    /// </summary>
    [Collection("GhServerSeams")]
    public class MetadataBuilderTests
    {
        /// <summary>One of the core library IDs hard-coded in GH_AssemblyInfo.IsCoreLibrary ("Maths").</summary>
        private static readonly Guid CoreMathsLibraryId = new Guid("886F2422-B93F-4134-99C4-8A87BBAD5FC4");

        /// <summary>A plugin object whose CLR assembly is this test assembly, not Grasshopper.</summary>
        private sealed class FakeExternalParam : Param_Number
        {
        }

        /// <summary>Minimal GH_AssemblyInfo stand-in: GH_AssemblyInfo is abstract with a protected constructor.</summary>
        private sealed class FakeAssemblyInfo : GH_AssemblyInfo
        {
            private readonly Guid _id;
            private readonly string _name;

            internal FakeAssemblyInfo(Guid id, string name)
            {
                _id = id;
                _name = name;
            }

            public override Guid Id => _id;

            public override string Name => _name;
        }

        /// <summary>Minimal IGH_ObjectProxy stand-in used to control the proxy Kind.</summary>
        private sealed class FakeProxy : IGH_ObjectProxy
        {
            private readonly GH_ObjectType _kind;

            internal FakeProxy(GH_ObjectType kind)
            {
                _kind = kind;
            }

            public GH_ObjectType Kind => _kind;

            public Guid Guid => Guid.NewGuid();

            public Guid LibraryGuid => Guid.NewGuid();

            public IGH_InstanceDescription Desc { get; set; } = null!;

            public GH_Exposure Exposure { get; set; } = GH_Exposure.primary;

            public System.Drawing.Bitmap Icon => null!;

            public string Location { get; set; } = string.Empty;

            public bool Obsolete => false;

            public bool SDKCompliant => true;

            public Type Type => typeof(FakeExternalParam);

            public IGH_DocumentObject CreateInstance() => null!;

            public IGH_ObjectProxy DuplicateProxy() => this;
        }

        /// <summary>Minimal IGH_InstanceDescription stand-in for the family hint.</summary>
        private sealed class FakeDesc : IGH_InstanceDescription
        {
            private string _category;

            internal FakeDesc(string category)
            {
                _category = category;
            }

            public string Name { get; set; } = "LB Test";

            public string NickName { get; set; } = "LBT";

            public string Description { get; set; } = string.Empty;

            public string InstanceDescription => string.Empty;

            public string Category { get => _category; set => _category = value; }

            public string SubCategory { get; set; } = string.Empty;

            public IEnumerable<string> Keywords => new List<string>();

            public bool HasCategory => !string.IsNullOrEmpty(_category);

            public bool HasSubCategory => false;

            public Guid InstanceGuid => Guid.NewGuid();

            public void NewInstanceGuid()
            {
            }

            public void NewInstanceGuid(Guid oldId)
            {
            }

            public bool Write(GH_IO.Serialization.GH_IWriter writer) => true;

            public bool Read(GH_IO.Serialization.GH_IReader reader) => true;
        }

        [Fact]
        public void ServerPath_ExternalLibrary_ReportedAsDependency()
        {
            var components = new List<IGH_DocumentObject> { new Param_Number() };
            var expected = new FakeAssemblyInfo(Guid.NewGuid(), "Wasp");

            WithOverrides(
                findAssembly: _ => expected,
                emitProxy: null,
                () =>
                {
                    var metadata = new GhJsonMetadata();
                    MetadataBuilder.ApplyDependenciesViaComponentServer(metadata, components);
                    Assert.Equal(new[] { "Wasp" }, metadata.Dependencies);
                    Assert.Null(metadata.UnresolvedDependencies);
                });
        }

        [Fact]
        public void ServerPath_CoreLibrary_Skipped()
        {
            var components = new List<IGH_DocumentObject> { new Param_Number() };
            var core = new FakeAssemblyInfo(CoreMathsLibraryId, "Maths");

            WithOverrides(
                findAssembly: _ => core,
                emitProxy: null,
                () =>
                {
                    var metadata = new GhJsonMetadata();
                    MetadataBuilder.ApplyDependenciesViaComponentServer(metadata, components);
                    Assert.Null(metadata.Dependencies);
                    Assert.Null(metadata.UnresolvedDependencies);
                });
        }

        [Fact]
        public void ServerPath_UnservedGuid_RecordedAsUnresolved()
        {
            var param = new Param_Number();
            var components = new List<IGH_DocumentObject> { param };

            WithOverrides(
                findAssembly: _ => null,
                emitProxy: _ => null,
                () =>
                {
                    var metadata = new GhJsonMetadata();
                    MetadataBuilder.ApplyDependenciesViaComponentServer(metadata, components);

                    Assert.Null(metadata.Dependencies);
                    var marker = Assert.Single(metadata.UnresolvedDependencies!);
                    Assert.Equal(param.ComponentGuid, marker.ComponentGuid);
                    Assert.Equal(param.Name, marker.Name);
                    Assert.Equal(GhJsonUnresolvedDependency.SourceUnresolved, marker.Source);
                });
        }

        [Fact]
        public void ServerPath_UserObjectProxy_MarkedAsUserObject()
        {
            var components = new List<IGH_DocumentObject> { new Param_Number() };

            WithOverrides(
                findAssembly: _ => null,
                emitProxy: _ => new FakeProxy(GH_ObjectType.UserObject),
                () =>
                {
                    var metadata = new GhJsonMetadata();
                    MetadataBuilder.ApplyDependenciesViaComponentServer(metadata, components);
                    var marker = Assert.Single(metadata.UnresolvedDependencies!);
                    Assert.Equal(GhJsonUnresolvedDependency.SourceUserObject, marker.Source);
                });
        }

        [Fact]
        public void ServerPath_UserObjectProxy_FamilyFromDeclaredCategory()
        {
            // Ladybug Tools user objects declare a product category — the
            // family hint uses it so consumers can name the package.
            var components = new List<IGH_DocumentObject> { new Param_Number() };
            var proxy = new FakeProxy(GH_ObjectType.UserObject) { Desc = new FakeDesc("Ladybug") };

            WithOverrides(
                findAssembly: _ => null,
                emitProxy: _ => proxy,
                () =>
                {
                    var metadata = new GhJsonMetadata();
                    MetadataBuilder.ApplyDependenciesViaComponentServer(metadata, components);
                    var marker = Assert.Single(metadata.UnresolvedDependencies!);
                    Assert.Equal(GhJsonUnresolvedDependency.SourceUserObject, marker.Source);
                    Assert.Equal("Ladybug", marker.Family);
                });
        }

        [Fact]
        public void ServerPath_UserObjectProxy_FamilyFromProductFolder()
        {
            // Without a declared category the hint falls back to the product
            // folder of the conventional <product>/user_objects/*.ghuser path.
            var components = new List<IGH_DocumentObject> { new Param_Number() };
            var proxy = new FakeProxy(GH_ObjectType.UserObject)
            {
                Desc = new FakeDesc(string.Empty),
                Location = @"C:\Program Files\ladybug_tools\grasshopper\ladybug_grasshopper\user_objects\LB Hourly Plot.ghuser"
            };

            WithOverrides(
                findAssembly: _ => null,
                emitProxy: _ => proxy,
                () =>
                {
                    var metadata = new GhJsonMetadata();
                    MetadataBuilder.ApplyDependenciesViaComponentServer(metadata, components);
                    var marker = Assert.Single(metadata.UnresolvedDependencies!);
                    Assert.Equal("ladybug_grasshopper", marker.Family);
                });
        }

        [Fact]
        public void ServerPath_UnresolvedMarker_HasNoFamily()
        {
            var components = new List<IGH_DocumentObject> { new Param_Number() };

            WithOverrides(
                findAssembly: _ => null,
                emitProxy: _ => null,
                () =>
                {
                    var metadata = new GhJsonMetadata();
                    MetadataBuilder.ApplyDependenciesViaComponentServer(metadata, components);
                    var marker = Assert.Single(metadata.UnresolvedDependencies!);
                    Assert.Equal(GhJsonUnresolvedDependency.SourceUnresolved, marker.Source);
                    Assert.Null(marker.Family);
                });
        }

        [Fact]
        public void ServerPath_SameUnservedGuid_Deduplicated()
        {
            // Two instances of the same type share one componentGuid and must
            // produce a single marker.
            var components = new List<IGH_DocumentObject> { new Param_Number(), new Param_Number() };

            WithOverrides(
                findAssembly: _ => null,
                emitProxy: _ => null,
                () =>
                {
                    var metadata = new GhJsonMetadata();
                    MetadataBuilder.ApplyDependenciesViaComponentServer(metadata, components);
                    Assert.Single(metadata.UnresolvedDependencies!);
                });
        }

        [Fact]
        public void ServerPath_DependenciesSortedDeterministically()
        {
            var components = new List<IGH_DocumentObject> { new Param_Number(), new Param_Number() };
            var libraries = new Dictionary<IGH_DocumentObject, GH_AssemblyInfo>
            {
                [components[0]] = new FakeAssemblyInfo(Guid.NewGuid(), "Zeta"),
                [components[1]] = new FakeAssemblyInfo(Guid.NewGuid(), "Alpha")
            };

            WithOverrides(
                findAssembly: obj => libraries[obj],
                emitProxy: null,
                () =>
                {
                    var metadata = new GhJsonMetadata();
                    MetadataBuilder.ApplyDependenciesViaComponentServer(metadata, components);
                    Assert.Equal(new[] { "Alpha", "Zeta" }, metadata.Dependencies);
                });
        }

        [Fact]
        public void FallbackPath_NativeObject_NoDependency()
        {
            var metadata = new GhJsonMetadata();
            MetadataBuilder.ApplyDependenciesViaAssemblies(
                metadata,
                new List<IGH_DocumentObject> { new Param_Number() });

            Assert.Null(metadata.Dependencies);
        }

        [Fact]
        public void FallbackPath_ExternalAssembly_Reported()
        {
            var metadata = new GhJsonMetadata();
            MetadataBuilder.ApplyDependenciesViaAssemblies(
                metadata,
                new List<IGH_DocumentObject> { new FakeExternalParam() });

            var dep = Assert.Single(metadata.Dependencies!);
            Assert.Equal(typeof(MetadataBuilderTests).Assembly.GetName().Name, dep);
        }

        private static void WithOverrides(
            Func<IGH_DocumentObject, GH_AssemblyInfo?>? findAssembly,
            Func<Guid, IGH_ObjectProxy?>? emitProxy,
            Action act)
        {
            var previousFind = MetadataBuilder.FindAssemblyByObjectOverride;
            var previousEmit = MetadataBuilder.EmitObjectProxyOverride;
            try
            {
                MetadataBuilder.FindAssemblyByObjectOverride = findAssembly ?? (Func<IGH_DocumentObject, GH_AssemblyInfo?>)(_ => null);
                MetadataBuilder.EmitObjectProxyOverride = emitProxy ?? (Func<Guid, IGH_ObjectProxy?>)(_ => null);
                act();
            }
            finally
            {
                MetadataBuilder.FindAssemblyByObjectOverride = previousFind;
                MetadataBuilder.EmitObjectProxyOverride = previousEmit;
            }
        }
    }
}
