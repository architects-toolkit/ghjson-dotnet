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
using System.Drawing;
using System.Linq;

using GhJSON.Core;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;

using Grasshopper.Kernel.Special;
using Grasshopper.GUI.Gradient;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    /// <summary>
    /// Verifies the <c>gh.gradient</c> extension contract: grip state survives a
    /// full <see cref="GhJson.ToJson"/>/<see cref="GhJson.FromJson"/> round-trip,
    /// and malformed payloads are rejected with a typed diagnostic while the
    /// live gradient stays untouched. Uses standalone SDK objects only — no
    /// Rhino runtime activation.
    /// </summary>
    public class GradientStateTests
    {
        private static GH_GradientControl CreateControlWithCustomGradient()
        {
            var gradient = new GH_Gradient();
            while (gradient.GripCount > 0)
            {
                gradient.RemoveGrip(0);
            }

            gradient.AddGrip(new GH_Grip(0.0, Color.Black, Color.Black));
            gradient.AddGrip(new GH_Grip(0.5, Color.Red, Color.Blue));
            gradient.AddGrip(new GH_Grip(1.0, Color.White, Color.White));
            gradient.Linear = false;

            var control = new GH_GradientControl();
            control.Gradient = gradient;
            return control;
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
            Assert.True(component.ComponentState.Extensions.TryGetValue("gh.gradient", out var data));
            return Assert.IsType<JObject>(data);
        }

        [Fact]
        public void Serialize_CapturesLinearFlagAndEveryGrip()
        {
            var control = CreateControlWithCustomGradient();
            var component = new GhJsonComponent { Name = "Gradient", Id = 1 };

            new GradientHandler().Serialize(control, component);

            var payload = GetPayload(component);
            Assert.False(payload["linear"]!.Value<bool>());

            var grips = Assert.IsType<JArray>(payload["grips"]);
            Assert.Equal(3, grips.Count);

            Assert.Equal(0.0, grips[0]!["position"]!.Value<double>());
            Assert.Equal("argb:255,0,0,0", grips[0]!["left"]!.Value<string>());
            Assert.Equal("argb:255,0,0,0", grips[0]!["right"]!.Value<string>());

            Assert.Equal(0.5, grips[1]!["position"]!.Value<double>());
            Assert.Equal("argb:255,255,0,0", grips[1]!["left"]!.Value<string>());
            Assert.Equal("argb:255,0,0,255", grips[1]!["right"]!.Value<string>());

            Assert.Equal(1.0, grips[2]!["position"]!.Value<double>());
            Assert.Equal("argb:255,255,255,255", grips[2]!["left"]!.Value<string>());
        }

        [Fact]
        public void Deserialize_RoundTrippedPayload_RestoresExactGradient()
        {
            var source = CreateControlWithCustomGradient();
            var component = new GhJsonComponent { Name = "Gradient", Id = 1 };
            new GradientHandler().Serialize(source, component);

            var parsed = RoundTripComponent(component);

            var target = new GH_GradientControl();
            new GradientHandler().Deserialize(parsed, target);

            var restored = target.Gradient;
            Assert.NotNull(restored);
            Assert.False(restored.Linear);
            Assert.Equal(3, restored.GripCount);

            Assert.Equal(0.0, restored[0].Parameter, 10);
            Assert.Equal(Color.Black.ToArgb(), restored[0].ColourLeft.ToArgb());
            Assert.Equal(Color.Black.ToArgb(), restored[0].ColourRight.ToArgb());

            Assert.Equal(0.5, restored[1].Parameter, 10);
            Assert.Equal(Color.Red.ToArgb(), restored[1].ColourLeft.ToArgb());
            Assert.Equal(Color.Blue.ToArgb(), restored[1].ColourRight.ToArgb());

            Assert.Equal(1.0, restored[2].Parameter, 10);
            Assert.Equal(Color.White.ToArgb(), restored[2].ColourLeft.ToArgb());
            Assert.Equal(Color.White.ToArgb(), restored[2].ColourRight.ToArgb());
        }

        [Fact]
        public void Deserialize_MalformedPayload_PreservesStateAndWarns()
        {
            var target = new GH_GradientControl();
            var sentinel = new GH_Gradient();
            while (sentinel.GripCount > 0)
            {
                sentinel.RemoveGrip(0);
            }

            sentinel.AddGrip(new GH_Grip(0.25, Color.Green, Color.Green));
            sentinel.Linear = true;
            target.Gradient = sentinel;

            var component = new GhJsonComponent { Name = "Gradient", Id = 2 };
            component.ComponentState = new GhJsonComponentState
            {
                Extensions = new Dictionary<string, object>
                {
                    ["gh.gradient"] = JObject.Parse("{\"linear\":\"yes\",\"grips\":[]}"),
                },
            };

            new GradientHandler().Deserialize(component, target);

            Assert.Same(sentinel, target.Gradient);
            Assert.Equal(1, sentinel.GripCount);
            Assert.True(component.Warnings != null && component.Warnings.Count > 0);
        }

        [Fact]
        public void Deserialize_InvalidGripColor_PreservesStateAndWarns()
        {
            var target = new GH_GradientControl();
            var sentinel = target.Gradient;

            var component = new GhJsonComponent { Name = "Gradient", Id = 3 };
            component.ComponentState = new GhJsonComponentState
            {
                Extensions = new Dictionary<string, object>
                {
                    ["gh.gradient"] = JObject.Parse(
                        "{\"linear\":true,\"grips\":[{\"position\":0,\"left\":\"not-a-color\",\"right\":\"argb:255,0,0,0\"}]}"),
                },
            };

            new GradientHandler().Deserialize(component, target);

            Assert.Same(sentinel, target.Gradient);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("gradient"));
        }

        [Fact]
        public void Deserialize_MissingGripsArray_PreservesStateAndWarns()
        {
            var target = new GH_GradientControl();
            var sentinel = target.Gradient;

            var component = new GhJsonComponent { Name = "Gradient", Id = 4 };
            component.ComponentState = new GhJsonComponentState
            {
                Extensions = new Dictionary<string, object>
                {
                    ["gh.gradient"] = JObject.Parse("{\"linear\":true}"),
                },
            };

            new GradientHandler().Deserialize(component, target);

            Assert.Same(sentinel, target.Gradient);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("gradient"));
        }
    }
}
