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
using GhJSON.Grasshopper.GetOperations;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Xunit;

namespace GhJSON.Grasshopper.Tests.GetOperations
{
    /// <summary>
    /// Verifies multi-source wire-order capture: emitted connections are
    /// sorted by destination endpoint and, within one destination parameter,
    /// by the source's index inside its <see cref="IGH_Param.Sources"/> list,
    /// so replaying the array via <see cref="IGH_Param.AddSource(IGH_Param)"/>
    /// rebuilds the captured order.
    /// </summary>
    public class ConnectionOrderingTests
    {
        [Fact]
        public void ExtractConnections_MultiSourceParam_EmitsSourceOrder()
        {
            var sourceA = new Param_Number();
            var sourceB = new Param_Number();
            var destination = new Param_Number();

            // Wire order on the destination is B first, then A — deliberately
            // different from the object list order.
            destination.AddSource(sourceB);
            destination.AddSource(sourceA);

            var objects = new List<IGH_DocumentObject> { sourceA, sourceB, destination };
            var guidToId = new Dictionary<System.Guid, int>
            {
                [sourceA.InstanceGuid] = 1,
                [sourceB.InstanceGuid] = 2,
                [destination.InstanceGuid] = 3
            };

            var connections = CanvasReader.ExtractConnections(objects, guidToId);

            Assert.Equal(2, connections.Count);

            // The B wire was added first, so it must appear first even though
            // A was serialized before B.
            Assert.Equal(2, connections[0].From.Id);
            Assert.Equal(1, connections[1].From.Id);
            foreach (var connection in connections)
            {
                Assert.Equal(3, connection.To.Id);
            }
        }

        [Fact]
        public void ExtractConnections_SingleSource_KeepsConnection()
        {
            var source = new Param_Number();
            var destination = new Param_Number();
            destination.AddSource(source);

            var objects = new List<IGH_DocumentObject> { source, destination };
            var guidToId = new Dictionary<System.Guid, int>
            {
                [source.InstanceGuid] = 1,
                [destination.InstanceGuid] = 2
            };

            var connections = CanvasReader.ExtractConnections(objects, guidToId);

            var connection = Assert.Single(connections);
            Assert.Equal(1, connection.From.Id);
            Assert.Equal(2, connection.To.Id);
        }

        [Fact]
        public void OrderByDestinationSourceOrder_GroupsByDestinationThenSourceOrder()
        {
            GhJsonConnection Conn(int from, int to, int toIndex = 0) =>
                new GhJsonConnection
                {
                    From = new GhJsonConnectionEndpoint { Id = from, ParamIndex = 0 },
                    To = new GhJsonConnectionEndpoint { Id = to, ParamIndex = toIndex }
                };

            // Interleaved destinations with shuffled source orders.
            var connections = new List<GhJsonConnection>
            {
                Conn(from: 1, to: 5, toIndex: 0),   // dest 5 src 1
                Conn(from: 2, to: 4, toIndex: 0),   // dest 4 src 0
                Conn(from: 3, to: 5, toIndex: 0),   // dest 5 src 0
                Conn(from: 9, to: 5, toIndex: 1),   // dest 5 src 0 (param 1)
            };
            var sourceOrders = new List<int> { 1, 0, 0, 0 };

            var ordered = CanvasReader.OrderByDestinationSourceOrder(connections, sourceOrders);

            // Grouped by (to.id, to.paramIndex); within dest 5 param 0 the
            // src-index ordering puts conn(3) before conn(1).
            Assert.Equal(new[] { 2, 3, 1, 9 }, new[]
            {
                ordered[0].From.Id,
                ordered[1].From.Id,
                ordered[2].From.Id,
                ordered[3].From.Id
            });
            Assert.Equal(4, ordered[0].To.Id);
            Assert.Equal(5, ordered[1].To.Id);
            Assert.Equal(0, ordered[1].To.ParamIndex);
            Assert.Equal(5, ordered[2].To.Id);
            Assert.Equal(0, ordered[2].To.ParamIndex);
            Assert.Equal(5, ordered[3].To.Id);
            Assert.Equal(1, ordered[3].To.ParamIndex);
        }

        [Fact]
        public void OrderByDestinationSourceOrder_UnknownSourceOrder_SortsLastWithinGroup()
        {
            GhJsonConnection Conn(int from, int to) =>
                new GhJsonConnection
                {
                    From = new GhJsonConnectionEndpoint { Id = from, ParamIndex = 0 },
                    To = new GhJsonConnectionEndpoint { Id = to, ParamIndex = 0 }
                };

            var connections = new List<GhJsonConnection>
            {
                Conn(from: 8, to: 5),  // unknown order
                Conn(from: 3, to: 5),  // src 0
                Conn(from: 7, to: 5),  // src 1
            };
            var sourceOrders = new List<int> { -1, 0, 1 };

            var ordered = CanvasReader.OrderByDestinationSourceOrder(connections, sourceOrders);

            Assert.Equal(new[] { 3, 7, 8 }, new[]
            {
                ordered[0].From.Id,
                ordered[1].From.Id,
                ordered[2].From.Id
            });
        }
    }
}
