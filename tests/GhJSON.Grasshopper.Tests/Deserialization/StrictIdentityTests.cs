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
using GhJSON.Grasshopper.Deserialization;
using GhJSON.Grasshopper.Diagnostics;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Deserialization
{
    /// <summary>
    /// Verifies strict identity in <see cref="ComponentInstantiator.Resolve(GhJsonComponent, out bool)"/>:
    /// a declared <c>componentGuid</c> restricts resolution to explicit-GUID
    /// paths; when every explicit path misses, resolution refuses name
    /// substitution and flags the component as unresolved identity.
    /// </summary>
    [Collection("GhServerSeams")]
    public class StrictIdentityTests
    {
        /// <summary>The panel component GUID (<c>PanelHandler.PanelGuid</c>).</summary>
        private static readonly Guid PanelGuid = new Guid("59e0b89a-e487-49f8-bab8-b5bab16be14c");

        private sealed class FakeProxy : IGH_ObjectProxy
        {
            private readonly Guid _guid;

            internal FakeProxy(Guid guid)
            {
                _guid = guid;
            }

            public GH_ObjectType Kind => GH_ObjectType.CompiledObject;

            public Guid Guid => _guid;

            public Guid LibraryGuid => Guid.NewGuid();

            public IGH_InstanceDescription Desc => null!;

            public GH_Exposure Exposure { get; set; } = GH_Exposure.primary;

            public System.Drawing.Bitmap Icon => null!;

            public string Location => string.Empty;

            public bool Obsolete => false;

            public bool SDKCompliant => true;

            public Type Type => typeof(object);

            public IGH_DocumentObject CreateInstance() => null!;

            public IGH_ObjectProxy DuplicateProxy() => this;
        }

        /// <summary>A proxy stand-in whose instance factory yields a real object.</summary>
        private sealed class FakeInstantiatingProxy : IGH_ObjectProxy
        {
            private readonly Guid _guid;

            internal FakeInstantiatingProxy(Guid guid)
            {
                _guid = guid;
            }

            public GH_ObjectType Kind => GH_ObjectType.CompiledObject;

            public Guid Guid => _guid;

            public Guid LibraryGuid => Guid.NewGuid();

            public IGH_InstanceDescription Desc => null!;

            public GH_Exposure Exposure { get; set; } = GH_Exposure.primary;

            public System.Drawing.Bitmap Icon => null!;

            public string Location => string.Empty;

            public bool Obsolete => false;

            public bool SDKCompliant => true;

            public Type Type => typeof(object);

            public IGH_DocumentObject CreateInstance() => new Param_Number();

            public IGH_ObjectProxy DuplicateProxy() => this;
        }

        [Fact]
        public void Resolve_DeclaredGuidMiss_RefusesSubstitution()
        {
            var component = new GhJsonComponent
            {
                Name = "Addition",
                ComponentGuid = Guid.NewGuid(),
                Id = 1
            };

            WithEmitProxy(_ => null, () =>
            {
                var proxy = ComponentInstantiator.Resolve(component, out var unresolvedIdentity);

                Assert.Null(proxy);
                Assert.True(unresolvedIdentity);
            });
        }

        [Fact]
        public void Resolve_DeclaredGuidHits_ReturnsProxy()
        {
            var guid = Guid.NewGuid();
            var expected = new FakeProxy(guid);
            var component = new GhJsonComponent
            {
                ComponentGuid = guid,
                Id = 1
            };

            WithEmitProxy(g => g == guid ? expected : null, () =>
            {
                var proxy = ComponentInstantiator.Resolve(component, out var unresolvedIdentity);

                Assert.Same(expected, proxy);
                Assert.False(unresolvedIdentity);
            });
        }

        [Fact]
        public void Resolve_DeclaredGuidMiss_ExtensionGuidStillResolves()
        {
            // A registered extension key is another explicit identity claim:
            // when the declared componentGuid is not served but the extension
            // maps to a served GUID, resolution succeeds deterministically.
            var component = new GhJsonComponent
            {
                Name = "Addition",
                ComponentGuid = Guid.NewGuid(),
                Id = 1,
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        ["gh.panel"] = new { }
                    }
                }
            };

            WithEmitProxy(g => g == PanelGuid ? new FakeProxy(PanelGuid) : null, () =>
            {
                var proxy = ComponentInstantiator.Resolve(component, out var unresolvedIdentity);

                Assert.NotNull(proxy);
                Assert.Equal(PanelGuid, proxy!.Guid);
                Assert.False(unresolvedIdentity);
            });
        }

        [Fact]
        public void Resolve_NoIdentity_NotUnresolvedIdentity()
        {
            // A component with neither guid nor resolvable content returns no
            // proxy but is not an unresolved-identity case: nothing declared a
            // concrete type, so no substitution was refused.
            var component = new GhJsonComponent();

            var proxy = ComponentInstantiator.Resolve(component, out var unresolvedIdentity);

            Assert.Null(proxy);
            Assert.False(unresolvedIdentity);
        }

        [Fact]
        public void Create_DeclaredGuidMiss_ReportsUnresolvedIdentity()
        {
            var component = new GhJsonComponent
            {
                Name = "Addition",
                ComponentGuid = Guid.NewGuid(),
                Id = 7
            };
            var diagnostics = new List<GhJsonOperationDiagnostic>();

            WithEmitProxy(_ => null, () =>
            {
                var obj = ComponentInstantiator.Create(
                    component,
                    new DeserializationOptions { SkipInvalidComponents = true },
                    diagnostics);

                Assert.Null(obj);
                var diagnostic = Assert.Single(diagnostics);
                Assert.Equal("component.unresolved-identity", diagnostic.Code);
                Assert.Equal(GhJsonDiagnosticSeverity.Error, diagnostic.Severity);
                Assert.Equal(7, diagnostic.ComponentId);
                Assert.NotEmpty(component.Errors!);
            });
        }

        [Fact]
        public void Create_DeclaredGuidMiss_ExtensionFallback_ReportsIdentityFallback()
        {
            // A registered extension key is an explicit identity claim: when
            // the declared componentGuid is unserved but the extension's
            // canonical GUID resolves, the component is still placed — through
            // the base type's identity, surfaced as a warning diagnostic.
            var component = new GhJsonComponent
            {
                Name = "LB Hourly Plot",
                ComponentGuid = Guid.NewGuid(),
                Id = 3,
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        ["gh.panel"] = new { }
                    }
                }
            };
            var diagnostics = new List<GhJsonOperationDiagnostic>();

            WithEmitProxy(
                g => g == PanelGuid ? new FakeInstantiatingProxy(PanelGuid) : null,
                () =>
                {
                    ComponentInstantiator.Create(
                        component,
                        new DeserializationOptions { SkipInvalidComponents = true },
                        diagnostics);

                    var diagnostic = Assert.Single(
                        diagnostics,
                        d => d.Code == "component.identity-fallback");
                    Assert.Equal(GhJsonDiagnosticSeverity.Warning, diagnostic.Severity);
                    Assert.Equal(3, diagnostic.ComponentId);
                    Assert.Contains("gh.panel", diagnostic.Message);
                    Assert.DoesNotContain(diagnostics, d => d.Code == "component.unresolved-identity");
                });
        }

        [Fact]
        public void Create_DeclaredGuidHits_NoIdentityFallbackDiagnostic()
        {
            var guid = Guid.NewGuid();
            var component = new GhJsonComponent
            {
                ComponentGuid = guid,
                Id = 4
            };
            var diagnostics = new List<GhJsonOperationDiagnostic>();

            WithEmitProxy(
                g => g == guid ? new FakeInstantiatingProxy(guid) : null,
                () =>
                {
                    ComponentInstantiator.Create(
                        component,
                        new DeserializationOptions { SkipInvalidComponents = true },
                        diagnostics);

                    Assert.DoesNotContain(diagnostics, d => d.Code == "component.identity-fallback");
                });
        }

        private static void WithEmitProxy(Func<Guid, IGH_ObjectProxy?> emit, Action act)
        {
            var previous = ComponentInstantiator.EmitObjectProxyOverride;
            try
            {
                ComponentInstantiator.EmitObjectProxyOverride = emit;
                act();
            }
            finally
            {
                ComponentInstantiator.EmitObjectProxyOverride = previous;
            }
        }
    }
}
