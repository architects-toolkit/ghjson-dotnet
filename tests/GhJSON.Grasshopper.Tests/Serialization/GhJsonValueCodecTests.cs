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
using GhJSON.Grasshopper.Serialization;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    /// <summary>
    /// Verifies the shared <see cref="GhJsonValueCodec"/> contract: marker
    /// tokens classify explicitly, ordinary values (including
    /// <c>guid:</c>) decode through the data type registry, and malformed or
    /// unknown tokens report <see cref="GhJsonValueKind.Invalid"/> instead of
    /// throwing or guessing.
    /// </summary>
    public class GhJsonValueCodecTests
    {
        [Fact]
        public void Decode_NullMarker_ReturnsNull()
        {
            var decoded = GhJsonValueCodec.Decode("null:");

            Assert.Equal(GhJsonValueKind.Null, decoded.Kind);
            Assert.Null(decoded.Value);
        }

        [Fact]
        public void Decode_UnhandledMarker_ReturnsDeclaredLoss()
        {
            var decoded = GhJsonValueCodec.Decode("unhandled:Rhino.Geometry.Curve");

            Assert.Equal(GhJsonValueKind.DeclaredLoss, decoded.Kind);
            Assert.Null(decoded.Value);
            Assert.Equal("Rhino.Geometry.Curve", decoded.Detail);
        }

        [Fact]
        public void Decode_UnhandledMarkerWithSummary_KeepsTypeAndSummary()
        {
            var decoded = GhJsonValueCodec.Decode("unhandled:Foo.Bar:Baz summary");

            Assert.Equal(GhJsonValueKind.DeclaredLoss, decoded.Kind);
            Assert.Equal("Foo.Bar:Baz summary", decoded.Detail);
        }

        [Fact]
        public void Decode_UnhandledMarkerWithoutType_ReturnsInvalid()
        {
            var decoded = GhJsonValueCodec.Decode("unhandled:");

            Assert.Equal(GhJsonValueKind.Invalid, decoded.Kind);
            Assert.NotNull(decoded.Detail);
        }

        [Fact]
        public void Decode_GuidValue_ReturnsValue()
        {
            var guid = Guid.NewGuid();
            var decoded = GhJsonValueCodec.Decode($"guid:{guid}");

            Assert.Equal(GhJsonValueKind.Value, decoded.Kind);
            Assert.Equal(guid, Assert.IsType<Guid>(decoded.Value));
        }

        [Fact]
        public void Decode_NumberValue_ReturnsValue()
        {
            var decoded = GhJsonValueCodec.Decode("number:5");

            Assert.Equal(GhJsonValueKind.Value, decoded.Kind);
            Assert.Equal(5.0, Assert.IsType<double>(decoded.Value));
        }

        [Fact]
        public void Decode_UnknownPrefix_ReturnsInvalid()
        {
            var decoded = GhJsonValueCodec.Decode("bogus:1");

            Assert.Equal(GhJsonValueKind.Invalid, decoded.Kind);
            Assert.NotNull(decoded.Detail);
        }

        [Fact]
        public void Decode_MalformedValue_ReturnsInvalid()
        {
            var decoded = GhJsonValueCodec.Decode("number:not-a-number");

            Assert.Equal(GhJsonValueKind.Invalid, decoded.Kind);
        }

        [Fact]
        public void Decode_EmptyOrNull_ReturnsInvalid()
        {
            Assert.Equal(GhJsonValueKind.Invalid, GhJsonValueCodec.Decode("").Kind);
            Assert.Equal(GhJsonValueKind.Invalid, GhJsonValueCodec.Decode(null).Kind);
        }
    }
}
