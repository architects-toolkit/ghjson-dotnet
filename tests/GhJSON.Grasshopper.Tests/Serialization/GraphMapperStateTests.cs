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
using System.Drawing;
using System.Linq;

using GhJSON.Core;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;

using GH_IO.Serialization;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Graphs;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    /// <summary>
    /// Verifies the <c>gh.graphmapper</c> extension contract across every
    /// native <see cref="IGH_Graph"/> implementation shipped in
    /// <c>Grasshopper.dll</c>: the graph kind, X/Y domains, the grip lock and
    /// the graph's own archive parameters survive a full <see
    /// cref="GhJson.ToJson"/>/<see cref="GhJson.FromJson"/> round-trip with
    /// bit-identical persisted state (asserted through the native
    /// <see cref="GH_IO.GH_ISerializable"/> chunk). Unsupported graph types are
    /// warned instead of captured, and malformed payloads are rejected with a
    /// typed diagnostic while the live container stays untouched. Uses
    /// standalone SDK objects only — no Rhino runtime activation.
    /// </summary>
    public class GraphMapperStateTests
    {
        private static readonly GraphMapperHandler Handler = new GraphMapperHandler();

        /// <summary>
        /// One case per native graph type: the JSON <c>graphType</c> key, a
        /// factory that perturbs the graph away from factory defaults by
        /// dragging grips (each <see cref="GH_GraphGrip.OnGripChanged"/> call
        /// regenerates dependent state exactly like the native editor does),
        /// and the <c>lockGrips</c> flag to round-trip.
        /// </summary>
        public static IEnumerable<object[]> GraphCases()
        {
            yield return Case(
                "linear",
                lockGrips: true,
                () =>
                {
                    var graph = new GH_LinearGraph();
                    graph.PrepareForUse();
                    Drag(graph, 0, 0.15, 0.25);
                    return graph;
                });
            yield return Case(
                "bezier",
                lockGrips: false,
                () =>
                {
                    var graph = new GH_BezierGraph();
                    graph.PrepareForUse();
                    Drag(graph, 1, 0.3, 0.6);
                    Drag(graph, 2, 0.7, 0.4);
                    return graph;
                });
            yield return Case(
                "sine",
                lockGrips: false,
                () =>
                {
                    var graph = new GH_SineGraph();
                    graph.PrepareForUse();
                    Drag(graph, 1, 0.8, 0.7);
                    return graph;
                });
            yield return Case(
                "double-sine",
                lockGrips: true,
                () =>
                {
                    var graph = new GH_DoubleSineGraph();
                    graph.PrepareForUse();
                    Drag(graph, 0, 0.15, 0.25);
                    Drag(graph, 3, 0.85, 0.6);
                    return graph;
                });
            yield return Case(
                "conic",
                lockGrips: false,
                () =>
                {
                    var graph = new GH_ConicGraph();
                    graph.PrepareForUse();
                    Drag(graph, 0, 0.6, 0.4);
                    return graph;
                });
            yield return Case(
                "gaussian",
                lockGrips: true,
                () =>
                {
                    var graph = new GH_GaussianGraph();
                    graph.PrepareForUse();
                    Drag(graph, 0, 0.65, 0.5);
                    Drag(graph, 1, 0.1, 0.4);
                    return graph;
                });
            yield return Case(
                "parabola",
                lockGrips: false,
                () =>
                {
                    var graph = new GH_ParabolaGraph();
                    graph.PrepareForUse();
                    Drag(graph, 1, 0.8, 0.4);
                    return graph;
                });
            yield return Case(
                "perlin",
                lockGrips: true,
                () =>
                {
                    var graph = new GH_PerlinGraph();
                    graph.PrepareForUse();
                    Drag(graph, 0, 0.35, 0.65);
                    Drag(graph, 5, 0.95, 0.45);
                    return graph;
                });
            yield return Case(
                "power",
                lockGrips: false,
                () =>
                {
                    var graph = new GH_PowerGraph();
                    graph.PrepareForUse();
                    Drag(graph, 0, 0.4, 0.7);
                    return graph;
                });
            yield return Case(
                "sinc",
                lockGrips: true,
                () =>
                {
                    var graph = new GH_SincGraph();
                    graph.PrepareForUse();
                    Drag(graph, 1, 0.7, 0.4);
                    return graph;
                });
            yield return Case(
                "square-root",
                lockGrips: false,
                () =>
                {
                    var graph = new GH_SquareRootGraph();
                    graph.PrepareForUse();
                    Drag(graph, 1, 0.6, 0.6);
                    return graph;
                });
        }

        private static object[] Case(string key, bool lockGrips, Func<IGH_Graph> makeGraph)
        {
            return new object[] { key, lockGrips, makeGraph };
        }

        /// <summary>
        /// Moves one grip to an absolute unit-domain position and lets the
        /// native graph recompute its derived state, mirroring an editor drag.
        /// </summary>
        private static void Drag(IGH_Graph graph, int gripIndex, double x, double y)
        {
            var grip = graph.Grips[gripIndex];
            grip.X = x;
            grip.Y = y;
            grip.OnGripChanged(false);
        }

        /// <summary>
        /// Serializes the graph through the same archive channel a
        /// <c>.gh</c> file uses; comparing these payloads is the strongest
        /// available check that two graphs persist identical state.
        /// </summary>
        private static string ArchiveXml(IGH_Graph graph)
        {
            var chunk = new GH_LooseChunk("graph");
            Assert.True(graph.Write(chunk));
            return chunk.Serialize_Xml();
        }

        private static GH_GraphMapper CreateMapper(IGH_Graph graph, double x0, double x1, double y0, double y1, bool lockGrips = false)
        {
            // GH_GraphMapper.Container dereferences the object's attributes;
            // standalone objects get the official attribute type assigned here
            // exactly as the handler does on restore.
            var mapper = new GH_GraphMapper();
            mapper.Attributes = new GH_GraphMapperAttributes(mapper);

            var container = new GH_GraphContainer(graph, x0, x1, y0, y1) { LockGrips = lockGrips };
            graph.PrepareForUse();
            mapper.Container = container;
            return mapper;
        }

        private static GhJsonComponent RoundTripComponent(GhJsonComponent component)
        {
            var document = new GhJsonDocument(
                schema: null,
                metadata: null,
                components: new[] { component },
                connections: null,
                groups: null);

            var json = GhJson.ToJson(document);
            var parsed = GhJson.FromJson(json);
            return parsed.Components.Single();
        }

        private static JObject GetPayload(GhJsonComponent component)
        {
            Assert.NotNull(component.ComponentState?.Extensions);
            Assert.True(component.ComponentState.Extensions.TryGetValue("gh.graphmapper", out var data));
            return Assert.IsType<JObject>(data);
        }

        private static GhJsonComponent ComponentWithPayload(string json)
        {
            var component = new GhJsonComponent { Name = "Graph Mapper", Id = 1 };
            component.ComponentState = new GhJsonComponentState
            {
                Extensions = new Dictionary<string, object>
                {
                    ["gh.graphmapper"] = JObject.Parse(json),
                },
            };
            return component;
        }

        private static GH_GraphContainer ContainerOf(GH_GraphMapper mapper)
        {
            Assert.NotNull(mapper.Container);
            return mapper.Container;
        }

        [Theory]
        [MemberData(nameof(GraphCases))]
        public void Serialize_SupportedGraph_CapturesTypeDomainsLockAndParameters(
            string graphType, bool lockGrips, Func<IGH_Graph> makeGraph)
        {
            var mapper = CreateMapper(makeGraph(), 0, 10, -1, 1, lockGrips);
            var component = new GhJsonComponent { Name = "Graph Mapper", Id = 1 };

            Handler.Serialize(mapper, component);

            var payload = GetPayload(component);
            Assert.Equal(graphType, payload["graphType"]!.Value<string>());
            Assert.Equal("interval:0<10", payload["xDomain"]!.Value<string>());
            Assert.Equal("interval:-1<1", payload["yDomain"]!.Value<string>());
            Assert.Equal(lockGrips, payload["lockGrips"]!.Value<bool>());

            var parameters = Assert.IsType<JObject>(payload["parameters"]);
            Assert.IsType<JObject>(parameters["items"]);
            Assert.IsType<JArray>(parameters["chunks"]);
            Assert.Null(component.Warnings);
        }

        [Theory]
        [MemberData(nameof(GraphCases))]
        public void Deserialize_RoundTrippedGraph_PreservesNativeArchiveState(
            string graphType, bool lockGrips, Func<IGH_Graph> makeGraph)
        {
            var sourceGraph = makeGraph();
            var sourceArchive = ArchiveXml(sourceGraph);
            var source = CreateMapper(sourceGraph, 0, 10, -1, 1, lockGrips);
            var component = new GhJsonComponent { Name = "Graph Mapper", Id = 1 };
            Handler.Serialize(source, component);

            var parsed = RoundTripComponent(component);

            var target = new GH_GraphMapper();
            Handler.Deserialize(parsed, target);

            var container = ContainerOf(target);
            Assert.Equal(sourceGraph.GetType(), container.Graph!.GetType());
            Assert.Equal(0, container.X0);
            Assert.Equal(10, container.X1);
            Assert.Equal(-1, container.Y0);
            Assert.Equal(1, container.Y1);
            Assert.Equal(lockGrips, container.LockGrips);
            Assert.True(container.Graph!.IsValid);
            Assert.NotNull(container.Graph.Grips);
            Assert.NotEmpty(container.Graph.Grips);

            // The native archive chunk is the authoritative state: persisting
            // back the identical chunk proves the restored graph kept every
            // parameter, including the redundant mirror-grip states (gaussian,
            // perlin) that position replay cannot express.
            Assert.Equal(sourceArchive, ArchiveXml(container.Graph!));
            Assert.Null(parsed.Warnings);
        }

        [Fact]
        public void Serialize_Linear_EmitsScalarParameters()
        {
            var graph = new GH_LinearGraph();
            graph.PrepareForUse();
            var mapper = CreateMapper(graph, 0, 1, 0, 1);
            var component = new GhJsonComponent { Name = "Graph Mapper", Id = 1 };

            Handler.Serialize(mapper, component);

            var items = Assert.IsType<JObject>(GetPayload(component)["parameters"]!["items"]);
            Assert.Equal(1.0, items["A"]!.Value<double>(), 10);
            Assert.Equal(0.0, items["B"]!.Value<double>(), 10);
            Assert.Equal(0.25, items["x0"]!.Value<double>(), 10);
            Assert.Equal(0.75, items["x1"]!.Value<double>(), 10);
            Assert.Empty(Assert.IsType<JArray>(GetPayload(component)["parameters"]!["chunks"]));
        }

        [Fact]
        public void Serialize_Sine_EmitsIndexedEquationChunk()
        {
            var graph = new GH_SineGraph();
            graph.PrepareForUse();
            var mapper = CreateMapper(graph, 0, 1, 0, 1);
            var component = new GhJsonComponent { Name = "Graph Mapper", Id = 1 };

            Handler.Serialize(mapper, component);

            var parameters = Assert.IsType<JObject>(GetPayload(component)["parameters"]);
            var chunks = Assert.IsType<JArray>(parameters["chunks"]);
            var equation = Assert.IsType<JObject>(Assert.Single(chunks));
            Assert.Equal("Equation", equation["name"]!.Value<string>());

            var items = Assert.IsType<JObject>(equation["items"]);
            var px = Assert.IsType<JArray>(items["px"]);
            Assert.Equal(2, px.Count);
            Assert.Equal(0.0, px[0]!.Value<double>(), 10);
            Assert.Equal(1.0, px[1]!.Value<double>(), 10);
        }

        [Fact]
        public void Serialize_Bezier_EmitsControlPointArrays()
        {
            var graph = new GH_BezierGraph();
            graph.PrepareForUse();
            var mapper = CreateMapper(graph, 0, 1, 0, 1);
            var component = new GhJsonComponent { Name = "Graph Mapper", Id = 1 };

            Handler.Serialize(mapper, component);

            var items = Assert.IsType<JObject>(GetPayload(component)["parameters"]!["items"]);
            var cpx = Assert.IsType<JArray>(items["cpx"]);
            var cpy = Assert.IsType<JArray>(items["cpy"]);
            Assert.Equal(4, cpx.Count);
            Assert.Equal(4, cpy.Count);
            Assert.Equal(0.0, cpx[0]!.Value<double>(), 10);
            Assert.Equal(1.0, cpx[3]!.Value<double>(), 10);
        }

        [Fact]
        public void Serialize_ReversedDomain_PreservesDirection()
        {
            var graph = new GH_LinearGraph();
            graph.PrepareForUse();
            var mapper = CreateMapper(graph, 10, 0, 1, -1);
            var component = new GhJsonComponent { Name = "Graph Mapper", Id = 1 };

            Handler.Serialize(mapper, component);

            var payload = GetPayload(component);
            Assert.Equal("interval:10<0", payload["xDomain"]!.Value<string>());
            Assert.Equal("interval:1<-1", payload["yDomain"]!.Value<string>());
        }

        [Fact]
        public void Serialize_UnsupportedGraph_WarnsAndEmitsNothing()
        {
            var unsupported = new UnsupportedGraph();
            var mapper = CreateMapper(unsupported, 0, 1, 0, 1);
            var component = new GhJsonComponent { Name = "Graph Mapper", Id = 1 };

            Handler.Serialize(mapper, component);

            Assert.Null(component.ComponentState?.Extensions);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("not supported"));
        }

        [Fact]
        public void Serialize_UnconfiguredMapper_EmitsNothing()
        {
            var mapper = new GH_GraphMapper();
            var component = new GhJsonComponent { Name = "Graph Mapper", Id = 1 };

            Handler.Serialize(mapper, component);

            Assert.Null(component.ComponentState?.Extensions);
            Assert.Null(component.Warnings);
        }

        [Fact]
        public void Deserialize_RoundTrippedReversedDomain_PreservesDirection()
        {
            var source = CreateMapper(new GH_LinearGraph(), 10, 0, 1, -1);
            var component = new GhJsonComponent { Name = "Graph Mapper", Id = 1 };
            Handler.Serialize(source, component);

            var parsed = RoundTripComponent(component);

            var target = new GH_GraphMapper();
            Handler.Deserialize(parsed, target);

            var container = ContainerOf(target);
            Assert.Equal(10, container.X0);
            Assert.Equal(0, container.X1);
            Assert.Equal(1, container.Y0);
            Assert.Equal(-1, container.Y1);
        }

        [Theory]
        [InlineData("{\"graphType\":\"bogus\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{},\"chunks\":[]}}")]
        [InlineData("{\"graphType\":42,\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{},\"chunks\":[]}}")]
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"bogus\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{},\"chunks\":[]}}")]
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:5<5\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{},\"chunks\":[]}}")]
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\"}")]
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":\"yes\",\"parameters\":{\"items\":{},\"chunks\":[]}}")]
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":[]}")]
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":[],\"chunks\":[]}}")]
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{\"A\":\"x\",\"B\":0,\"x0\":0.25,\"x1\":0.75,\"y0\":0.25,\"y1\":0.75},\"chunks\":[]}}")]
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{\"A\":[],\"B\":0,\"x0\":0.25,\"x1\":0.75,\"y0\":0.25,\"y1\":0.75},\"chunks\":[]}}")]
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{\"A\":1,\"B\":0,\"x0\":0.25,\"x1\":0.75,\"y0\":0.25,\"y1\":0.75},\"chunks\":[{\"name\":3,\"items\":{},\"chunks\":[]}]}}")]
        [InlineData("{\"graphType\":\"sine\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{},\"chunks\":[{\"name\":\"Equation\",\"index\":-1,\"items\":{\"px\":[0,1],\"py\":[0,1]},\"chunks\":[]}]}}")]
        public void Deserialize_MalformedPayload_PreservesStateAndWarns(string json)
        {
            var target = CreateMapper(new GH_LinearGraph(), 0, 5, 0, 5);
            var before = target.Container!.Graph!;
            var beforeArchive = ArchiveXml(before);
            var component = ComponentWithPayload(json);

            Handler.Deserialize(component, target);

            var container = ContainerOf(target);
            Assert.Same(before, container.Graph);
            Assert.Equal(0, container.X0);
            Assert.Equal(5, container.X1);
            Assert.Equal(beforeArchive, ArchiveXml(container.Graph!));
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("graph mapper"));
        }

        [Theory]
        // A parameter the native graph does not persist: the restored archive
        // echoes back a different parameter set than the document claims.
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{\"A\":1,\"B\":0,\"x0\":0.25,\"x1\":0.75,\"y0\":0.25,\"y1\":0.75,\"bogus\":1},\"chunks\":[]}}")]
        // Missing native parameter "y1".
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{\"A\":1,\"B\":0,\"x0\":0.25,\"x1\":0.75,\"y0\":0.25},\"chunks\":[]}}")]
        // The linear graph recomputes A/B from the grips on read; a document
        // claiming A=5 with inconsistent endpoints does not round-trip.
        [InlineData("{\"graphType\":\"linear\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{\"A\":5,\"B\":0,\"x0\":0.25,\"x1\":0.75,\"y0\":0.25,\"y1\":0.75},\"chunks\":[]}}")]
        // A chunk name the sine graph never writes.
        [InlineData("{\"graphType\":\"sine\",\"xDomain\":\"interval:0<1\",\"yDomain\":\"interval:0<1\",\"lockGrips\":false,\"parameters\":{\"items\":{},\"chunks\":[{\"name\":\"Wrong\",\"items\":{\"px\":[0,1],\"py\":[0,1]},\"chunks\":[]}]}}")]
        public void Deserialize_InconsistentPayload_IsRejectedAndPreservesState(string json)
        {
            var target = CreateMapper(new GH_LinearGraph(), 0, 5, 0, 5);
            var before = target.Container!.Graph!;
            var beforeArchive = ArchiveXml(before);
            var component = ComponentWithPayload(json);

            Handler.Deserialize(component, target);

            var container = ContainerOf(target);
            Assert.Same(before, container.Graph);
            Assert.Equal(beforeArchive, ArchiveXml(container.Graph!));
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("graph mapper"));
        }

        /// <summary>
        /// Minimal third-party <see cref="IGH_Graph"/> double: the handler must
        /// never capture graph types outside its allowlist, so the stub only
        /// needs to exist as a container payload.
        /// </summary>
        private sealed class UnsupportedGraph : IGH_Graph
        {
            public event IGH_Graph.GraphChangedEventHandler GraphChanged
            {
                add { }
                remove { }
            }

            public List<GH_GraphGrip> Grips { get; } = new List<GH_GraphGrip>();

            public Guid GraphTypeID => new Guid("11111111-1111-1111-1111-111111111111");

            public string Name => "Unsupported Stub";

            public string Description => string.Empty;

            public bool IsValid => true;

            public Image Icon_16x16 => throw new NotImplementedException();

            public void PrepareForUse()
            {
            }

            public void ClearCaches()
            {
            }

            public void OnGraphChanged(bool recompute)
            {
            }

            public double ValueAt(double t)
            {
                return 0;
            }

            public IGH_Graph Duplicate()
            {
                throw new NotImplementedException();
            }

            public IGH_GraphProxyObject EmitProxyObject()
            {
                throw new NotImplementedException();
            }

            public PointF[] GDI_GraphPath(RectangleF region)
            {
                throw new NotImplementedException();
            }

            public GH_GraphDrawInstruction Draw_PreRenderGraph(Graphics graphics, GH_GraphContainer container)
            {
                throw new NotImplementedException();
            }

            public GH_GraphDrawInstruction Draw_PreRenderGrid(Graphics graphics, GH_GraphContainer container)
            {
                throw new NotImplementedException();
            }

            public GH_GraphDrawInstruction Draw_PreRenderGrip(Graphics graphics, GH_GraphContainer container, int index)
            {
                throw new NotImplementedException();
            }

            public GH_GraphDrawInstruction Draw_PreRenderTags(Graphics graphics, GH_GraphContainer container)
            {
                throw new NotImplementedException();
            }

            public void Draw_PostRenderGraph(Graphics graphics, GH_GraphContainer container)
            {
                throw new NotImplementedException();
            }

            public void Draw_PostRenderGrid(Graphics graphics, GH_GraphContainer container)
            {
                throw new NotImplementedException();
            }

            public void Draw_PostRenderGrip(Graphics graphics, GH_GraphContainer container, int index)
            {
                throw new NotImplementedException();
            }

            public void Draw_PostRenderTags(Graphics graphics, GH_GraphContainer container)
            {
                throw new NotImplementedException();
            }

            public bool Write(GH_IWriter writer)
            {
                throw new NotImplementedException();
            }

            public bool Read(GH_IReader reader)
            {
                throw new NotImplementedException();
            }
        }
    }
}
