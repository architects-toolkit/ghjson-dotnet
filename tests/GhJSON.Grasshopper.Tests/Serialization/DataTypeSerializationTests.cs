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

using GhJSON.Grasshopper.Serialization;
using GhJSON.Grasshopper.Serialization.DataTypes;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    public class DataTypeSerializationTests
    {
        public DataTypeSerializationTests()
        {
            DataTypeRegistry.EnsureInitialized();
        }

        [Theory]
        [InlineData("text:Hello World", "Hello World")]
        [InlineData("text:Test", "Test")]
        [InlineData("text:", "")]
        public void TextSerializer_SerializesAndDeserializes(string serialized, string expected)
        {
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.Equal(expected, deserialized);
        }

        [Theory]
        [InlineData("number:3.14159", 3.14159)]
        [InlineData("number:0", 0.0)]
        [InlineData("number:-5.5", -5.5)]
        public void NumberSerializer_SerializesAndDeserializes(string serialized, double expected)
        {
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.Equal(expected, (double)deserialized, 5);
        }

        [Theory]
        [InlineData("integer:42", 42)]
        [InlineData("integer:0", 0)]
        [InlineData("integer:-10", -10)]
        public void IntegerSerializer_SerializesAndDeserializes(string serialized, int expected)
        {
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.Equal(expected, deserialized);
        }

        [Theory]
        [InlineData("boolean:true", true)]
        [InlineData("boolean:false", false)]
        public void BooleanSerializer_SerializesAndDeserializes(string serialized, bool expected)
        {
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.Equal(expected, deserialized);
        }

        [Fact]
        public void ColorSerializer_SerializesAndDeserializes()
        {
            var serialized = "argb:255,128,64,32";
            
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.NotNull(deserialized);
        }

        [Fact]
        public void Point3dSerializer_SerializesAndDeserializes()
        {
            var serialized = "pointXYZ:10.5,20.0,30.5";
            
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.NotNull(deserialized);
        }

        [Fact]
        public void Vector3dSerializer_SerializesAndDeserializes()
        {
            var serialized = "vectorXYZ:1.0,0.0,0.0";
            
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.NotNull(deserialized);
        }

        [Fact]
        public void LineSerializer_SerializesAndDeserializes()
        {
            var serialized = "line2p:0,0,0;10,10,10";
            
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.NotNull(deserialized);
        }

        [Fact]
        public void IntervalSerializer_SerializesAndDeserializes()
        {
            var serialized = "interval:0.0<10.0";
            
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.NotNull(deserialized);
        }

        [Fact]
        public void BoundsSerializer_SerializesAndDeserializes()
        {
            var serialized = "bounds:100x200";
            
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.NotNull(deserialized);
        }

        [Fact]
        public void RectangleSerializer_AcceptsWellFormedPayload()
        {
            var serializer = new RectangleSerializer();
            var serialized = "rectangleCXY:0,0,0;1,0,0;0,1,0;10,5";

            Assert.True(serializer.IsValid(serialized));
        }

        [Theory]
        [InlineData("rectangleCXY:0,0;1,0,0;0,1,0;10,5")]
        [InlineData("rectangleCXY:0,0,0;1,0,0;0,1,0;5")]
        [InlineData("rectangleCXY:0,0,0;1,invalid,0;0,1,0;10,5")]
        public void RectangleSerializer_RejectsMalformedPayloads(string serialized)
        {
            var serializer = new RectangleSerializer();

            Assert.False(serializer.IsValid(serialized));
            Assert.Throws<System.ArgumentException>(() => serializer.Deserialize(serialized));
        }

        [Fact]
        public void TransformSerializer_RoundTrips()
        {
            var serializer = new TransformSerializer();
            var value = new global::Rhino.Geometry.Transform(1.0)
            {
                M03 = 10.5,
                M13 = -2.25,
                M23 = 7.0,
            };

            var serialized = serializer.Serialize(value);
            Assert.True(serializer.IsValid(serialized));

            var deserialized = serializer.Deserialize(serialized);
            Assert.Equal(value.M03, deserialized.M03);
            Assert.Equal(value.M13, deserialized.M13);
            Assert.Equal(value.M23, deserialized.M23);
            Assert.Equal(value.M00, deserialized.M00);
        }

        [Fact]
        public void TransformSerializer_RejectsWrongComponentCount()
        {
            var serializer = new TransformSerializer();

            Assert.False(serializer.IsValid("transform:1,0,0"));
            Assert.Throws<System.ArgumentException>(() => serializer.Deserialize("transform:1,0,0"));
        }

        [Fact]
        public void Interval2dSerializer_RoundTrips()
        {
            var serializer = new Interval2dSerializer();
            var value = new global::Grasshopper.Kernel.Types.UVInterval(
                new global::Rhino.Geometry.Interval(0.0, 10.0),
                new global::Rhino.Geometry.Interval(-5.0, 5.0));

            var serialized = serializer.Serialize(value);
            Assert.Equal("interval2d:0<10;-5<5", serialized);
            Assert.True(serializer.IsValid(serialized));

            var deserialized = serializer.Deserialize(serialized);
            Assert.Equal(value.U, deserialized.U);
            Assert.Equal(value.V, deserialized.V);
        }

        [Fact]
        public void DateTimeSerializer_RoundTrips()
        {
            var serializer = new DateTimeSerializer();
            var value = new System.DateTime(2025, 1, 15, 10, 30, 45, System.DateTimeKind.Utc);

            var serialized = serializer.Serialize(value);
            Assert.StartsWith("datetime:", serialized);
            Assert.True(serializer.IsValid(serialized));

            var deserialized = serializer.Deserialize(serialized);
            Assert.Equal(value, deserialized);
        }

        [Fact]
        public void GuidSerializer_RoundTrips()
        {
            var serializer = new GuidSerializer();
            var value = System.Guid.NewGuid();

            var serialized = serializer.Serialize(value);
            Assert.Equal($"guid:{value}", serialized);
            Assert.True(serializer.IsValid(serialized));

            var deserialized = serializer.Deserialize(serialized);
            Assert.Equal(value, deserialized);
        }

        [Fact]
        public void ComplexSerializer_RoundTrips()
        {
            var serializer = new ComplexSerializer();
            var value = new global::Grasshopper.Kernel.Types.Complex(1.5, -2.25);

            var serialized = serializer.Serialize(value);
            Assert.Equal("complex:1.5,-2.25", serialized);
            Assert.True(serializer.IsValid(serialized));

            var deserialized = serializer.Deserialize(serialized);
            Assert.Equal(1.5, deserialized.Real);
            Assert.Equal(-2.25, deserialized.Imaginary);
        }

        [Theory]
        [InlineData("complex:1")]
        [InlineData("complex:a,b")]
        [InlineData("complex:1,2,3")]
        [InlineData("complex:")]
        public void ComplexSerializer_RejectsMalformedPayloads(string serialized)
        {
            var serializer = new ComplexSerializer();

            Assert.False(serializer.IsValid(serialized));
            Assert.Throws<System.ArgumentException>(() => serializer.Deserialize(serialized));
        }

        [Theory]
        [InlineData("matrix:2x3;1,2,3,4,5,6")]
        [InlineData("matrix:1x1;0")]
        [InlineData("matrix:4x4;1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1")]
        public void MatrixSerializer_AcceptsWellFormedPayloads(string serialized)
        {
            // Rhino.Geometry.Matrix construction marshals into rhcommon_c, so
            // only the string-level IsValid surface is host-independent.
            var serializer = new MatrixSerializer();

            Assert.True(serializer.IsValid(serialized));
        }

        [Theory]
        [InlineData("matrix:2x3;1,2,3")]          // fewer elements than R*C
        [InlineData("matrix:2x2;1,2,3,4,5")]      // more elements than R*C
        [InlineData("matrix:0x3;1,2,3")]          // zero rows
        [InlineData("matrix:2x0;")]               // zero columns
        [InlineData("matrix:2x3")]                // missing element list
        [InlineData("matrix:axb;1")]              // non-integer dimensions
        [InlineData("matrix:2x3;1,2,x,4,5,6")]    // non-numeric element
        public void MatrixSerializer_RejectsMalformedPayloads(string serialized)
        {
            var serializer = new MatrixSerializer();

            Assert.False(serializer.IsValid(serialized));
            Assert.Throws<System.ArgumentException>(() => serializer.Deserialize(serialized));
        }

        [Fact]
        public void PathSerializer_RoundTrips()
        {
            var serializer = new PathSerializer();
            var value = new global::Grasshopper.Kernel.Data.GH_Path(0, 1, 2);

            var serialized = serializer.Serialize(value);
            Assert.Equal("path:{0;1;2}", serialized);
            Assert.True(serializer.IsValid(serialized));

            var deserialized = serializer.Deserialize(serialized);
            Assert.Equal(new[] { 0, 1, 2 }, deserialized.Indices);
        }

        [Theory]
        [InlineData("path:0;1;2")]     // unbraced equivalent
        [InlineData("path:")]          // the empty path
        [InlineData("path:{5}")]       // single index
        public void PathSerializer_AcceptsFromStringForms(string serialized)
        {
            var serializer = new PathSerializer();

            Assert.True(serializer.IsValid(serialized));
        }

        [Fact]
        public void PathSerializer_EmptyPath_EmitsBarePrefix()
        {
            // GH_Path.FromString rejects "{}" — an index-less path can only
            // round-trip through the bare "path:" payload.
            var serializer = new PathSerializer();
            var value = new global::Grasshopper.Kernel.Data.GH_Path();

            var serialized = serializer.Serialize(value);
            Assert.Equal("path:", serialized);
            Assert.True(serializer.IsValid(serialized));

            var deserialized = serializer.Deserialize(serialized);
            Assert.Empty(deserialized.Indices);
        }

        [Theory]
        [InlineData("path:{a;b}")]
        [InlineData("path:{}")]        // empty brace pair is not a valid payload
        [InlineData("path:abc")]
        [InlineData("path:{0;;1}")]
        public void PathSerializer_RejectsMalformedPayloads(string serialized)
        {
            var serializer = new PathSerializer();

            Assert.False(serializer.IsValid(serialized));
            Assert.Throws<System.ArgumentException>(() => serializer.Deserialize(serialized));
        }

        [Fact]
        public void CultureSerializer_RoundTrips()
        {
            var serializer = new CultureSerializer();
            var value = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

            var serialized = serializer.Serialize(value);
            Assert.Equal("culture:fr-FR", serialized);
            Assert.True(serializer.IsValid(serialized));

            var deserialized = serializer.Deserialize(serialized);
            Assert.Equal("fr-FR", deserialized.Name);
        }

        [Fact]
        public void CultureSerializer_EmptyPayload_IsInvariantCulture()
        {
            var serializer = new CultureSerializer();

            Assert.True(serializer.IsValid("culture:"));

            var deserialized = serializer.Deserialize("culture:");
            Assert.Equal(System.Globalization.CultureInfo.InvariantCulture.Name, deserialized.Name);
        }

        [Fact]
        public void CultureSerializer_RejectsUnknownNames()
        {
            var serializer = new CultureSerializer();

            Assert.False(serializer.IsValid("culture:xx-INVALID-99"));
            Assert.Throws<System.ArgumentException>(() => serializer.Deserialize("culture:xx-INVALID-99"));
        }

        [Fact]
        public void CharSerializer_RoundTrips()
        {
            var serializer = new CharSerializer();

            var serialized = serializer.Serialize('x');
            Assert.Equal("char:x", serialized);
            Assert.True(serializer.IsValid(serialized));

            var deserialized = serializer.Deserialize(serialized);
            Assert.Equal('x', deserialized);
        }

        [Theory]
        [InlineData("char:")]
        [InlineData("char:ab")]
        public void CharSerializer_RejectsMalformedPayloads(string serialized)
        {
            var serializer = new CharSerializer();

            Assert.False(serializer.IsValid(serialized));
            Assert.Throws<System.ArgumentException>(() => serializer.Deserialize(serialized));
        }

        [Fact]
        public void NewSerializers_AreReachableThroughRegistry()
        {
            Assert.IsType<System.DateTime>(DataTypeRegistry.Deserialize("datetime:2025-01-15T10:30:45.0000000Z"));
            Assert.IsType<System.Guid>(DataTypeRegistry.Deserialize($"guid:{System.Guid.NewGuid()}"));
            Assert.IsType<global::Grasshopper.Kernel.Types.UVInterval>(DataTypeRegistry.Deserialize("interval2d:0<10;-5<5"));
            Assert.IsType<global::Rhino.Geometry.Transform>(DataTypeRegistry.Deserialize(
                "transform:1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1"));
            Assert.IsType<global::Grasshopper.Kernel.Types.Complex>(DataTypeRegistry.Deserialize("complex:1.5,-2.25"));
            Assert.IsType<global::Grasshopper.Kernel.Data.GH_Path>(DataTypeRegistry.Deserialize("path:{0;1}"));
            Assert.IsType<System.Globalization.CultureInfo>(DataTypeRegistry.Deserialize("culture:en-US"));
            Assert.IsType<char>(DataTypeRegistry.Deserialize("char:x"));

            // Rhino.Geometry.Matrix construction is Rhino-gated (rhcommon_c),
            // so the matrix serializer is verified by prefix lookup instead
            // of a deserialize call.
            Assert.NotNull(DataTypeRegistry.GetSerializerByPrefix("matrix"));
        }

        [Fact]
        public void UnknownPrefix_ReturnsFalse()
        {
            var serialized = "unknown:value";
            
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.Null(deserialized);
        }

        [Fact]
        public void InvalidFormat_ReturnsFalse()
        {
            var serialized = "noprefix";
            
            var deserialized = DataTypeRegistry.Deserialize(serialized);

            Assert.Null(deserialized);
        }

        [Fact]
        public void DataTypeRegistry_SupportsCustomSerializers()
        {
            var serializers = DataTypeRegistry.GetAll();

            Assert.NotNull(serializers);
            Assert.NotEmpty(serializers);
        }
    }
}
