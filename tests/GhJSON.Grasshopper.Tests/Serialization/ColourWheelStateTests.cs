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
using System.Linq;
using GhJSON.Core;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    /// <summary>
    /// Verifies the <c>gh.colourwheel</c> extension contract for
    /// <see cref="GH_ColourWheel"/>: the wheel style plus the ordered grip,
    /// luminance, saturation and per-grip range arrays survive a full
    /// <see cref="GhJson.ToJson"/>/<see cref="GhJson.FromJson"/> round-trip,
    /// and malformed payloads are rejected with a typed diagnostic while the
    /// live wheel state stays untouched. Uses standalone SDK objects only —
    /// no Rhino runtime activation.
    /// </summary>
    public class ColourWheelStateTests
    {
        private static readonly ColourWheelHandler Handler = new ColourWheelHandler();

        private static GhJsonComponent Serialize(GH_ColourWheel wheel)
        {
            var component = new GhJsonComponent { Name = "Colour Wheel", Id = 1 };
            Handler.Serialize(wheel, component);
            return component;
        }

        private static JObject GetPayload(GhJsonComponent component)
        {
            Assert.NotNull(component.ComponentState?.Extensions);
            Assert.True(component.ComponentState.Extensions.TryGetValue("gh.colourwheel", out var data));
            return Assert.IsType<JObject>(data);
        }

        private static GhJsonComponent RoundTrip(GhJsonComponent component)
        {
            var document = new GhJsonDocument(
                schema: null,
                metadata: null,
                components: new[] { component },
                connections: null,
                groups: null);
            return GhJson.FromJson(GhJson.ToJson(document)).Components.Single();
        }

        private static GhJsonComponent ComponentWithPayload(string json)
        {
            return new GhJsonComponent
            {
                Name = "Colour Wheel",
                Id = 1,
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        ["gh.colourwheel"] = JObject.Parse(json),
                    },
                },
            };
        }

        [Fact]
        public void Serialize_CapturesStyleAndGripArrays()
        {
            var wheel = new GH_ColourWheel();
            var component = Serialize(wheel);

            var payload = GetPayload(component);
            Assert.Equal(wheel.State!.Style.ToString(), payload["style"]!.Value<string>());

            foreach (var key in new[] { "grips", "luminance", "saturation", "ranges" })
            {
                var array = Assert.IsType<JArray>(payload[key]);
                Assert.True(array.Count > 0, $"'{key}' must carry at least one value");
            }
        }

        [Fact]
        public void Deserialize_RoundTrip_PreservesStyleAndPalettes()
        {
            var source = new GH_ColourWheel();
            source.State!.Style = GH_ColourWheelStyle.Triad;
            var component = Serialize(source);

            var parsed = RoundTrip(component);

            var target = new GH_ColourWheel();
            Handler.Deserialize(parsed, target);

            Assert.Equal(GH_ColourWheelStyle.Triad, target.State!.Style);

            // Re-serialize the restored wheel and compare the native chunk
            // surface — grip angles and ranges must match the source.
            var restored = GetPayload(Serialize(target));
            var original = GetPayload(component);
            foreach (var key in new[] { "grips", "luminance", "saturation", "ranges" })
            {
                Assert.Equal(
                    original[key]!.ToObject<double[]>(),
                    restored[key]!.ToObject<double[]>());
            }
        }

        [Theory]
        [InlineData("{}")]
        [InlineData("{\"style\":\"Bogus\",\"grips\":[0.1],\"luminance\":[0.0,1.0],\"saturation\":[0.0,1.0],\"ranges\":[0.0]}")]
        [InlineData("{\"style\":\"Triad\",\"grips\":\"not-an-array\",\"luminance\":[0.0,1.0],\"saturation\":[0.0,1.0],\"ranges\":[0.0]}")]
        [InlineData("{\"style\":\"Triad\",\"grips\":[0.1],\"luminance\":[0.0,1.0],\"saturation\":[0.0,1.0],\"ranges\":[1e999]}")]
        public void Deserialize_MalformedPayload_PreservesStateAndWarns(string json)
        {
            var target = new GH_ColourWheel();
            target.State!.Style = GH_ColourWheelStyle.Complementary;
            var component = ComponentWithPayload(json);

            Handler.Deserialize(component, target);

            Assert.Equal(GH_ColourWheelStyle.Complementary, target.State.Style);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("colour wheel"));
        }
    }
}
