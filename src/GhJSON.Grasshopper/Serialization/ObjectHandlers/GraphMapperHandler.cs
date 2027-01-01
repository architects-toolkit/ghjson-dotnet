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
using System.Linq;

using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;

using GH_IO.Serialization;
using GH_IO.Types;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Graphs;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;
using Rhino.Geometry;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the Graph Mapper component (<see cref="GH_GraphMapper"/>)
    /// state. Captures the graph kind, the container's X/Y domains, the
    /// container's <see cref="GH_GraphContainer.LockGrips"/> flag, and the
    /// graph's own persisted parameter set under the <c>gh.graphmapper</c>
    /// extension.
    /// <para>
    /// Graph parameters travel through the same <see cref="IGH_Graph"/> archive
    /// chunk the graphs write for <c>.gh</c> files: <see
    /// cref="GH_IO.GH_ISerializable"/> output is projected to JSON verbatim
    /// (finite <c>gh_double</c> items only; indexed items become arrays, nested
    /// chunks become objects) and restore feeds the rebuilt chunk back to the
    /// native reader. The archive chunk — not the grip list — is the
    /// authoritative state: every native graph regenerates its <see
    /// cref="IGH_Graph.Grips"/> from those parameters, and several types (<see
    /// cref="GH_GaussianGraph"/>, <see cref="GH_PerlinGraph"/>) expose
    /// redundant mirror grips that cannot be replayed position-by-position
    /// without losing parameters.
    /// </para>
    /// <para>
    /// All eleven native <see cref="IGH_Graph"/> implementations shipped in
    /// <c>Grasshopper.dll</c> are supported through a fixed allowlist; unknown
    /// implementations are reported as capture warnings and never emit a
    /// payload. Restore is all-or-nothing: the rebuilt graph must persist back
    /// exactly the documented parameters (verified by re-writing its archive
    /// chunk) and report <see cref="IGH_Graph.IsValid"/>; otherwise a
    /// <c>graphmapper.invalid-state</c> diagnostic is reported and the live
    /// container stays untouched.
    /// </para>
    /// </summary>
    internal sealed class GraphMapperHandler : IObjectHandler
    {
        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/gh.graphmapper.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "gh.graphmapper";

        /// <inheritdoc/>
        string IObjectHandler.ComponentName => "Graph Mapper";

        /// <summary>
        /// Single allowlist shared by capture and restore: the JSON
        /// <c>graphType</c> key, the exact native CLR type, and the factory used
        /// to rebuild the graph. No CLR names or Activator use is derived from
        /// document data.
        /// </summary>
        private sealed record GraphContract(string Key, Type ClrType, Func<IGH_Graph> Create);

        private static readonly GraphContract[] SupportedGraphs =
        {
            new GraphContract("linear", typeof(GH_LinearGraph), static () => new GH_LinearGraph()),
            new GraphContract("bezier", typeof(GH_BezierGraph), static () => new GH_BezierGraph()),
            new GraphContract("sine", typeof(GH_SineGraph), static () => new GH_SineGraph()),
            new GraphContract("double-sine", typeof(GH_DoubleSineGraph), static () => new GH_DoubleSineGraph()),
            new GraphContract("conic", typeof(GH_ConicGraph), static () => new GH_ConicGraph()),
            new GraphContract("gaussian", typeof(GH_GaussianGraph), static () => new GH_GaussianGraph()),
            new GraphContract("parabola", typeof(GH_ParabolaGraph), static () => new GH_ParabolaGraph()),
            new GraphContract("perlin", typeof(GH_PerlinGraph), static () => new GH_PerlinGraph()),
            new GraphContract("power", typeof(GH_PowerGraph), static () => new GH_PowerGraph()),
            new GraphContract("sinc", typeof(GH_SincGraph), static () => new GH_SincGraph()),
            new GraphContract("square-root", typeof(GH_SquareRootGraph), static () => new GH_SquareRootGraph()),
        };

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is GH_GraphMapper;
        }

        /// <inheritdoc/>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            if (obj is not GH_GraphMapper mapper)
            {
                return;
            }

            var container = mapper.Container;
            var graph = container?.Graph;
            if (container == null || graph == null)
            {
                // Unconfigured mapper: there is no graph state to lose, so no
                // extension and no warning are emitted.
                return;
            }

            var contract = SupportedGraphs.FirstOrDefault(c => graph.GetType() == c.ClrType);
            if (contract == null)
            {
                component.Warnings ??= new List<string>();
                component.Warnings.Add(
                    $"Component '{obj.Name}' uses graph type '{graph.GetType().Name}' which is not supported by the gh.graphmapper extension; graph mapper state was not captured.");
                return;
            }

            JObject parameters;
            try
            {
                if (!TryCaptureParameters(graph, out parameters))
                {
                    component.Warnings ??= new List<string>();
                    component.Warnings.Add(
                        $"Component '{obj.Name}' graph type '{contract.Key}' persists state outside the supported archive shape; graph mapper state was not captured.");
                    return;
                }
            }
            catch (Exception ex)
            {
                component.Warnings ??= new List<string>();
                component.Warnings.Add(
                    $"Component '{obj.Name}' graph archive could not be captured ({ex.Message}); graph mapper state was not captured.");
                return;
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[ExtensionKey] = new JObject
            {
                ["graphType"] = contract.Key,
                ["xDomain"] = DataTypeRegistry.Serialize(new Interval(container.X0, container.X1)),
                ["yDomain"] = DataTypeRegistry.Serialize(new Interval(container.Y0, container.Y1)),
                ["lockGrips"] = container.LockGrips,
                ["parameters"] = parameters,
            };
        }

        /// <inheritdoc/>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (obj is not GH_GraphMapper mapper ||
                component?.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(ExtensionKey, out var extData))
            {
                return;
            }

            // Parsed documents materialize extension values as CLR dictionaries
            // and lists; normalize back to the JObject shape handlers emit.
            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                ReportInvalid(component, obj, "payload is not an object");
                return;
            }

            if (!TryBuildContainer(payload, out var replacement, out var error))
            {
                ReportInvalid(component, obj, error!);
                return;
            }

            // GH_GraphMapper.Container dereferences the object's attributes; on
            // not-yet-placed objects they are still null, so supply the official
            // attribute type before assigning (placement replaces it later).
            mapper.Attributes ??= new GH_GraphMapperAttributes(mapper);
            mapper.Container = replacement;
        }

        private static void ReportInvalid(GhJsonComponent component, IGH_DocumentObject obj, string detail)
        {
            HandlerExecutionContext.Report(
                component,
                GhJsonDiagnosticSeverity.Warning,
                "graphmapper.invalid-state",
                $"Component '{obj.Name}' graph mapper state was not applied: {detail}.");
        }

        /// <summary>
        /// Validates the payload and builds a detached
        /// <see cref="GH_GraphContainer"/> so a malformed document never leaves
        /// a half-applied graph behind. The archive chunk is rebuilt from
        /// <c>parameters</c>, fed to the factory graph's native <see
        /// cref="GH_IO.GH_ISerializable"/> reader, then verified by
        /// re-writing the chunk: the restored graph must persist back exactly
        /// the documented parameter set — nothing dropped, clamped or invented.
        /// </summary>
        private static bool TryBuildContainer(JObject payload, out GH_GraphContainer container, out string? error)
        {
            container = null!;
            error = null;

            if (payload["graphType"] is not JValue { Type: JTokenType.String } graphTypeToken ||
                graphTypeToken.Value is not string graphType)
            {
                error = "'graphType' must be a string.";
                return false;
            }

            var contract = SupportedGraphs.FirstOrDefault(c => c.Key == graphType);
            if (contract == null)
            {
                error = $"'graphType' '{graphType}' is not supported.";
                return false;
            }

            if (!TryDecodeDomain(payload["xDomain"], "xDomain", out var xDomain, out error) ||
                !TryDecodeDomain(payload["yDomain"], "yDomain", out var yDomain, out error))
            {
                return false;
            }

            if (!TryReadLockGrips(payload["lockGrips"], out var lockGrips, out error))
            {
                return false;
            }

            if (!TryBuildChunk(payload["parameters"], out var archive, out error))
            {
                return false;
            }

            var graph = contract.Create();
            try
            {
                if (!graph.Read(archive))
                {
                    error = $"the native '{contract.Key}' graph rejected the archive parameters.";
                    return false;
                }

                graph.PrepareForUse();
            }
            catch (Exception ex)
            {
                error = $"the native '{contract.Key}' graph could not load the archive parameters ({ex.Message}).";
                return false;
            }

            var echo = new GH_LooseChunk("graph");
            try
            {
                if (!graph.Write(echo) ||
                    !TryProjectChunk(echo, out var rewritten) ||
                    !JToken.DeepEquals(payload["parameters"], rewritten))
                {
                    error = $"the restored '{contract.Key}' graph does not persist back the documented parameters.";
                    return false;
                }
            }
            catch (Exception ex)
            {
                error = $"the restored '{contract.Key}' graph could not be verified ({ex.Message}).";
                return false;
            }

            if (!graph.IsValid)
            {
                error = $"the restored '{contract.Key}' graph is not valid.";
                return false;
            }

            var replacement = new GH_GraphContainer(graph, xDomain.T0, xDomain.T1, yDomain.T0, yDomain.T1)
            {
                LockGrips = lockGrips,
            };

            container = replacement;
            return true;
        }

        /// <summary>
        /// Writes the graph's native archive chunk and projects it to the JSON
        /// <c>parameters</c> shape; <see langword="false"/> means the graph
        /// either refused to serialize or persists state outside the
        /// representable shape.
        /// </summary>
        private static bool TryCaptureParameters(IGH_Graph graph, out JObject parameters)
        {
            parameters = null!;
            var chunk = new GH_LooseChunk("graph");
            return graph.Write(chunk) && TryProjectChunk(chunk, out parameters);
        }

        /// <summary>
        /// Projects an archive chunk onto the JSON <c>parameters</c> shape:
        /// <c>{ "items": { name: value|[values] }, "chunks": [ { "name", "index"?, "items", "chunks" } ] }</c>.
        /// Only finite <c>gh_double</c> items are representable; any other item
        /// type, unnamed item, name collision between indexed and unindexed
        /// series, or non-contiguous index run makes the chunk unprojectable
        /// and the capture is skipped instead of emitting a partial state.
        /// </summary>
        private static bool TryProjectChunk(GH_IChunk chunk, out JObject projected)
        {
            projected = null!;

            var items = new JObject();
            var indexed = new Dictionary<string, List<(int Index, double Value)>>(StringComparer.Ordinal);
            foreach (var item in chunk.Items)
            {
                if (item.Type != GH_Types.gh_double ||
                    string.IsNullOrEmpty(item.Name) ||
                    !double.IsFinite(item._double))
                {
                    return false;
                }

                if (item.HasIndex)
                {
                    if (items.ContainsKey(item.Name))
                    {
                        // Same name already captured as an unindexed item.
                        return false;
                    }

                    if (!indexed.TryGetValue(item.Name, out var series))
                    {
                        series = new List<(int Index, double Value)>();
                        indexed[item.Name] = series;
                    }

                    series.Add((item.Index, item._double));
                }
                else
                {
                    if (indexed.ContainsKey(item.Name) || items.ContainsKey(item.Name))
                    {
                        return false;
                    }

                    items[item.Name] = item._double;
                }
            }

            foreach (var series in indexed)
            {
                var ordered = series.Value.OrderBy(entry => entry.Index).ToList();
                var values = new JArray();
                for (var i = 0; i < ordered.Count; i++)
                {
                    if (ordered[i].Index != i)
                    {
                        // Index runs must be contiguous from zero.
                        return false;
                    }

                    values.Add(ordered[i].Value);
                }

                items[series.Key] = values;
            }

            var chunks = new JArray();
            foreach (var child in chunk.Chunks)
            {
                if (string.IsNullOrEmpty(child.Name) || !TryProjectChunk(child, out var childProjected))
                {
                    return false;
                }

                var chunkObject = new JObject { ["name"] = child.Name };
                if (child.Index >= 0)
                {
                    chunkObject["index"] = child.Index;
                }

                chunkObject["items"] = childProjected["items"];
                chunkObject["chunks"] = childProjected["chunks"];
                chunks.Add(chunkObject);
            }

            projected = new JObject
            {
                ["items"] = items,
                ["chunks"] = chunks,
            };
            return true;
        }

        /// <summary>
        /// Rebuilds an archive chunk from the JSON <c>parameters</c> shape.
        /// Every value must be a finite number; the item/chunk structure is
        /// taken verbatim so the native reader applies it exactly as a
        /// <c>.gh</c> file would.
        /// </summary>
        private static bool TryBuildChunk(JToken? token, out GH_LooseChunk chunk, out string? error)
        {
            chunk = null!;
            error = null;

            if (token is not JObject parameters)
            {
                error = "'parameters' must be an object.";
                return false;
            }

            var root = new GH_LooseChunk("graph");
            if (!TryPopulateChunk(parameters, root, "parameters", out error))
            {
                return false;
            }

            chunk = root;
            return true;
        }

        private static bool TryPopulateChunk(JObject source, GH_IWriter target, string path, out string? error)
        {
            error = null;

            if (source["items"] is not JObject items || source["chunks"] is not JArray chunks)
            {
                error = $"'{path}' must declare 'items' (object) and 'chunks' (array).";
                return false;
            }

            foreach (var property in items.Properties())
            {
                switch (property.Value)
                {
                    case JValue { Type: JTokenType.Float or JTokenType.Integer } scalar:
                        if (!TryReadFiniteNumber(scalar, out var scalarValue))
                        {
                            error = $"'{path}.items.{property.Name}' must be a finite number.";
                            return false;
                        }

                        target.SetDouble(property.Name, scalarValue);
                        break;
                    case JArray series:
                        if (series.Count == 0)
                        {
                            error = $"'{path}.items.{property.Name}' must contain at least one value.";
                            return false;
                        }

                        for (var i = 0; i < series.Count; i++)
                        {
                            if (series[i] is not JValue { Type: JTokenType.Float or JTokenType.Integer } element ||
                                !TryReadFiniteNumber(element, out var elementValue))
                            {
                                error = $"'{path}.items.{property.Name}[{i}]' must be a finite number.";
                                return false;
                            }

                            target.SetDouble(property.Name, i, elementValue);
                        }

                        break;
                    default:
                        error = $"'{path}.items.{property.Name}' must be a finite number or an array of finite numbers.";
                        return false;
                }
            }

            for (var i = 0; i < chunks.Count; i++)
            {
                var childPath = $"{path}.chunks[{i}]";
                if (chunks[i] is not JObject chunkObject)
                {
                    error = $"'{childPath}' must be an object.";
                    return false;
                }

                if (chunkObject["name"] is not JValue { Type: JTokenType.String } nameToken ||
                    nameToken.Value is not string name ||
                    string.IsNullOrWhiteSpace(name))
                {
                    error = $"'{childPath}.name' must be a non-empty string.";
                    return false;
                }

                GH_IWriter child;
                if (chunkObject["index"] is JToken indexToken)
                {
                    if (indexToken is not JValue { Type: JTokenType.Integer } indexValue ||
                        indexValue.Value<long>() < 0 ||
                        indexValue.Value<long>() > int.MaxValue)
                    {
                        error = $"'{childPath}.index' must be a non-negative integer.";
                        return false;
                    }

                    child = target.CreateChunk(name, (int)indexValue.Value<long>());
                }
                else
                {
                    child = target.CreateChunk(name);
                }

                if (!TryPopulateChunk(chunkObject, child, childPath, out error))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryReadLockGrips(JToken? token, out bool lockGrips, out string? error)
        {
            lockGrips = false;
            error = null;

            if (token == null)
            {
                return true;
            }

            if (token is not JValue { Type: JTokenType.Boolean } boolToken || boolToken.Value is not bool value)
            {
                error = "'lockGrips' must be a boolean.";
                return false;
            }

            lockGrips = value;
            return true;
        }

        private static bool TryDecodeDomain(JToken? token, string field, out Interval interval, out string? error)
        {
            interval = default;
            error = null;

            if (token is not JValue { Type: JTokenType.String } valueToken ||
                valueToken.Value is not string text)
            {
                error = $"'{field}' must be an 'interval:T0<T1' string.";
                return false;
            }

            var decoded = GhJsonValueCodec.Decode(text);
            if (decoded.Kind != GhJsonValueKind.Value || decoded.Value is not Interval decodedInterval)
            {
                error = $"'{field}' '{text}' is not a valid interval encoding.";
                return false;
            }

            if (!double.IsFinite(decodedInterval.T0) ||
                !double.IsFinite(decodedInterval.T1) ||
                decodedInterval.T0 == decodedInterval.T1)
            {
                error = $"'{field}' must be finite and non-degenerate.";
                return false;
            }

            interval = decodedInterval;
            return true;
        }

        private static bool TryReadFiniteNumber(JValue token, out double value)
        {
            value = double.NaN;
            try
            {
                value = token.Value<double>();
            }
            catch
            {
                return false;
            }

            return double.IsFinite(value);
        }
    }
}
