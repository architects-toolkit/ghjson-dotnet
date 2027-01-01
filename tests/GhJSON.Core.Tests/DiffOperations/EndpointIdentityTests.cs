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
using GhJSON.Core.DiffOperations;
using GhJSON.Core.PatchModels;
using GhJSON.Core.SchemaModels;
using Xunit;

namespace GhJSON.Core.Tests.DiffOperations
{
    /// <summary>
    /// §4.4 endpoint-resolution semantics — nickname/case matching, parameter-list
    /// fallbacks, ambiguity, wire order and boundary preservation.
    /// </summary>
    public class EndpointIdentityTests
    {
        private static GhJsonComponent Source(int id, params string[] outs)
        {
            return new GhJsonComponent
            {
                Name = "S" + id,
                Id = id,
                OutputSettings = ToSettings(outs),
            };
        }

        private static GhJsonComponent Sink(int id, params string[] ins)
        {
            return new GhJsonComponent
            {
                Name = "D" + id,
                Id = id,
                InputSettings = ToSettings(ins),
            };
        }

        private static List<GhJsonParameterSettings> ToSettings(string[] names)
        {
            var list = new List<GhJsonParameterSettings>();
            foreach (var n in names)
            {
                list.Add(new GhJsonParameterSettings { ParameterName = n });
            }

            return list;
        }

        private static GhJsonConnection Wire(int fromId, object fromParam, int toId, object toParam)
        {
            return new GhJsonConnection
            {
                From = Endpoint(fromId, fromParam),
                To = Endpoint(toId, toParam),
            };
        }

        private static GhJsonConnectionEndpoint Endpoint(int id, object param)
        {
            return param is int i
                ? new GhJsonConnectionEndpoint { Id = id, ParamIndex = i }
                : new GhJsonConnectionEndpoint { Id = id, ParamName = (string)param };
        }

        private static GhPatchDocument ConnPatch(List<GhJsonConnection> add = null, List<GhJsonConnection> remove = null)
        {
            return new GhPatchDocument
            {
                Patch = new GhPatchBody
                {
                    Connections = new GhPatchConnectionsOp { Add = add, Remove = remove },
                },
            };
        }

        // ---- Resolution: nickname, case, list fallbacks ----

        [Fact]
        public void NickName_ResolvesNameOnlyEndpoint()
        {
            var sink = Sink(2, "in");
            sink.InputSettings[0].NickName = "custom";
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .AddComponent(sink)
                .AddConnection(Wire(1, 0, 2, 0))
                .Build();

            var apply = GhJson.ApplyPatch(doc, ConnPatch(remove: new List<GhJsonConnection>
            {
                Wire(1, 0, 2, "custom"),
            }));

            Assert.True(apply.Success);
            Assert.Equal(1, apply.ConnectionsRemoved);
        }

        [Fact]
        public void NameOnlyResolution_IsCaseInsensitive()
        {
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "Output"))
                .AddComponent(Sink(2, "Input"))
                .AddConnection(Wire(1, 0, 2, 0))
                .Build();

            var apply = GhJson.ApplyPatch(doc, ConnPatch(remove: new List<GhJsonConnection>
            {
                Wire(1, "output", 2, "INPUT"),
            }));

            Assert.True(apply.Success);
            Assert.Equal(1, apply.ConnectionsRemoved);
        }

        [Fact]
        public void FromEndpoint_PrefersOutputSettings_OverInputSettings()
        {
            // "out" exists only in inputSettings — a source endpoint must not resolve there.
            var odd = new GhJsonComponent
            {
                Name = "Odd",
                Id = 1,
                InputSettings = ToSettings(new[] { "out" }),
                OutputSettings = ToSettings(new[] { "result" }),
            };
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(odd)
                .AddComponent(Sink(2, "in"))
                .AddConnection(Wire(1, 0, 2, 0))
                .Build();

            // Remove spelled "result" resolves via outputSettings (index 0) → matches.
            var apply = GhJson.ApplyPatch(doc, ConnPatch(remove: new List<GhJsonConnection>
            {
                Wire(1, "result", 2, 0),
            }));
            Assert.Equal(1, apply.ConnectionsRemoved);

            // Remove spelled "out" (input-only name) must not resolve → conflict.
            var apply2 = GhJson.ApplyPatch(doc, ConnPatch(remove: new List<GhJsonConnection>
            {
                Wire(1, "out", 2, 0),
            }));
            Assert.Contains(apply2.Conflicts, c => c.Kind == PatchConflictKind.ConnectionNotFound);
        }

        [Fact]
        public void FromEndpoint_FallsBackToInputSettings_WhenOutputsEmpty()
        {
            var odd = new GhJsonComponent
            {
                Name = "Odd",
                Id = 1,
                InputSettings = ToSettings(new[] { "solo" }),
                OutputSettings = new List<GhJsonParameterSettings>(),
            };
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(odd)
                .AddComponent(Sink(2, "in"))
                .AddConnection(Wire(1, 0, 2, 0))
                .Build();

            var apply = GhJson.ApplyPatch(doc, ConnPatch(remove: new List<GhJsonConnection>
            {
                Wire(1, "solo", 2, 0),
            }));
            Assert.Equal(1, apply.ConnectionsRemoved);
        }

        // ---- Ambiguity / disagreement / unknown-list fallback ----

        [Fact]
        public void AmbiguousName_AddIsConflict()
        {
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .AddComponent(Sink(2, "dup", "dup"))
                .Build();

            var apply = GhJson.ApplyPatch(doc, ConnPatch(add: new List<GhJsonConnection>
            {
                Wire(1, 0, 2, "dup"),
            }));
            Assert.Contains(apply.Conflicts, c => c.Kind == PatchConflictKind.MatchNotFound);
        }

        [Fact]
        public void SameNameParams_OnDifferentComponents_ResolveIndependently()
        {
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "x"))
                .AddComponent(Sink(2, "in"))
                .AddComponent(Sink(3, "in"))
                .AddConnection(Wire(1, "x", 2, "in"))
                .AddConnection(Wire(1, "x", 3, "in"))
                .Build();

            var apply = GhJson.ApplyPatch(doc, ConnPatch(remove: new List<GhJsonConnection>
            {
                Wire(1, "x", 3, "in"),
            }));
            Assert.True(apply.Success);
            Assert.Equal(1, apply.ConnectionsRemoved);
            Assert.Single(apply.Document.Connections!);
            Assert.Equal(2, apply.Document.Connections![0].To.Id);
        }

        // NOTE: an endpoint carrying neither paramName nor paramIndex is rejected by
        // schema validation at DocumentBuilder.Build — the blank-key path in the
        // resolver is defensive and unreachable through the public API.

        [Fact]
        public void OutOfRangeIndex_StillIndexKeyed_AddSucceeds()
        {
            // Index beyond the settings list can't be disproved — stays index-keyed.
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .AddComponent(Sink(2, "in"))
                .Build();

            var apply = GhJson.ApplyPatch(doc, ConnPatch(add: new List<GhJsonConnection>
            {
                Wire(1, 0, 2, 7),
            }));
            Assert.True(apply.Success);
            Assert.Equal(1, apply.ConnectionsAdded);
        }

        // ---- Diff-side resolution ----

        [Fact]
        public void Diff_ParamRenamed_SamePortResolvesEqual()
        {
            // Both docs spell the wire by name; right renamed the param in settings —
            // the wire stayed on position 0, so no connection ops (rename surfaces
            // as a component modify).
            var left = GhJson.CreateDocumentBuilder()
                .AddComponent(Sink(2, "old"))
                .AddComponent(Source(1, "out"))
                .AddConnection(Wire(1, "out", 2, "old"))
                .Build();
            var right = GhJson.CreateDocumentBuilder()
                .AddComponent(Sink(2, "new"))
                .AddComponent(Source(1, "out"))
                .AddConnection(Wire(1, "out", 2, "new"))
                .Build();

            var diff = GhJson.Diff(left, right);
            Assert.Null(diff.Patch.Patch.Connections);
        }

        [Fact]
        public void Diff_ParamReordered_PortChangeIsAddRemove()
        {
            // Right doc moved "in" from position 0 to position 1 — the wire now
            // points at a different port → remove+add.
            var left = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .AddComponent(Sink(2, "in", "other"))
                .AddConnection(Wire(1, "out", 2, "in"))
                .Build();
            var right = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .AddComponent(Sink(2, "other", "in"))
                .AddConnection(Wire(1, "out", 2, "in"))
                .Build();

            var diff = GhJson.Diff(left, right);
            Assert.NotNull(diff.Patch.Patch.Connections);
            Assert.Single(diff.Patch.Patch.Connections!.Add!);
            Assert.Single(diff.Patch.Patch.Connections!.Remove!);
            Assert.Equal(1, diff.Patch.Patch.Connections.Add![0].To.ParamIndex);
            Assert.Equal(0, diff.Patch.Patch.Connections.Remove![0].To.ParamIndex);
        }

        [Fact]
        public void Diff_BoundaryFlag_PreservedOnEmittedOps()
        {
            var left = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .AddComponent(Sink(2, "in"))
                .Build();
            var right = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .AddComponent(Sink(2, "in"))
                .AddConnection(new GhJsonConnection
                {
                    From = new GhJsonConnectionEndpoint { Id = 1, ParamIndex = 0 },
                    To = new GhJsonConnectionEndpoint { Id = 99, ParamIndex = 0 },
                    Boundary = true,
                })
                .Build();

            var diff = GhJson.Diff(left, right);
            var added = Assert.Single(diff.Patch.Patch.Connections!.Add!);
            Assert.Equal(true, added.Boundary);
        }

        // ---- Apply: wire-order semantics (§4.6) ----

        [Fact]
        public void ApplyPatch_SameDestinationParam_WireOrderPreserved()
        {
            // Two wires into the same param; add a third — it must land last within
            // that destination parameter (stable append order).
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "a"))
                .AddComponent(Source(3, "b"))
                .AddComponent(Source(4, "c"))
                .AddComponent(Sink(2, "in"))
                .AddConnection(Wire(1, 0, 2, 0))
                .AddConnection(Wire(3, 0, 2, 0))
                .Build();

            var apply = GhJson.ApplyPatch(doc, ConnPatch(add: new List<GhJsonConnection>
            {
                Wire(4, 0, 2, 0),
            }));

            Assert.True(apply.Success);
            var conns = apply.Document.Connections!;
            Assert.Equal(3, conns.Count);
            Assert.Equal(1, conns[0].From.Id);
            Assert.Equal(3, conns[1].From.Id);
            Assert.Equal(4, conns[2].From.Id);
        }

        [Fact]
        public void ApplyPatch_SameDestinationComponent_ParamsOrderedByIndex()
        {
            // Insert wires to param 1 before param 0 — result orders by paramIndex.
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .AddComponent(Sink(2, "a", "b"))
                .AddConnection(Wire(1, 0, 2, 1))
                .AddConnection(Wire(1, 0, 2, 0))
                .Build();

            var apply = GhJson.ApplyPatch(doc, ConnPatch());
            var conns = apply.Document.Connections!;
            Assert.Equal(0, conns[0].To.ParamIndex);
            Assert.Equal(1, conns[1].To.ParamIndex);
        }

        [Fact]
        public void ApplyPatch_RemoveThenAdd_SameResolvedConnection_IsNoOp()
        {
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .AddComponent(Sink(2, "in"))
                .AddConnection(Wire(1, 0, 2, 0))
                .Build();

            // Remove by index, re-add by name — resolves to the same wire → net no-op.
            var apply = GhJson.ApplyPatch(doc, ConnPatch(
                add: new List<GhJsonConnection> { Wire(1, "out", 2, "in") },
                remove: new List<GhJsonConnection> { Wire(1, 0, 2, 0) }));

            Assert.True(apply.Success);
            Assert.Equal(1, apply.ConnectionsRemoved);
            Assert.Equal(1, apply.ConnectionsAdded);
            Assert.Single(apply.Document.Connections!);
        }

        [Fact]
        public void ApplyPatch_AddConnection_ToPatchAddedComponent_Resolves()
        {
            // components.add runs before connections — the new component's settings
            // must be visible to endpoint resolution.
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .Build();

            var patch = new GhPatchDocument
            {
                Patch = new GhPatchBody
                {
                    Components = new GhPatchComponentsOp
                    {
                        Add = new List<GhJsonComponent> { Sink(2, "in") },
                    },
                    Connections = new GhPatchConnectionsOp
                    {
                        Add = new List<GhJsonConnection> { Wire(1, "out", 2, "in") },
                    },
                },
            };

            var apply = GhJson.ApplyPatch(doc, patch);
            Assert.True(apply.Success);
            Assert.Equal(1, apply.ConnectionsAdded);
            Assert.Single(apply.Document.Connections!);
        }

        [Fact]
        public void ApplyPatch_AgreementByNickName_Succeeds()
        {
            // Both fields present; name agrees via nickname, not parameterName.
            var sink = Sink(2, "in");
            sink.InputSettings[0].NickName = "Alias";
            var doc = GhJson.CreateDocumentBuilder()
                .AddComponent(Source(1, "out"))
                .AddComponent(sink)
                .Build();

            var apply = GhJson.ApplyPatch(doc, ConnPatch(add: new List<GhJsonConnection>
            {
                new GhJsonConnection
                {
                    From = new GhJsonConnectionEndpoint { Id = 1, ParamIndex = 0 },
                    To = new GhJsonConnectionEndpoint { Id = 2, ParamIndex = 0, ParamName = "Alias" },
                },
            }));
            Assert.True(apply.Success);
            Assert.Equal(1, apply.ConnectionsAdded);
        }
    }
}
