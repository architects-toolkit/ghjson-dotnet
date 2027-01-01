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
using Rhino.Geometry;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Deserialization
{
    /// <summary>
    /// Verifies that <see cref="GenericStateHandler"/> round-trips captured
    /// component state through the typed codec: primitives, enums, and
    /// prefixed data values (e.g. <c>pointXYZ:</c>) restore onto writable
    /// public members.
    /// </summary>
    public class GenericStateTests
    {
        private static readonly GenericStateHandler Handler = new GenericStateHandler();

        [Fact]
        public void MdSlider_ValueAndMode_RoundTrip()
        {
            var source = new GH_MultiDimensionalSlider
            {
                Value = new Point3d(0.25, 0.75, 0.5),
                SliderMode = GH_MDSliderMode._3d,
            };

            var component = new GhJsonComponent
            {
                Name = "MD Slider",
                InputSettings = new System.Collections.Generic.List<GhJsonParameterSettings>(),
                OutputSettings = new System.Collections.Generic.List<GhJsonParameterSettings>(),
            };

            Handler.Serialize(source, component);

            Assert.NotNull(component.ComponentState?.Extensions);
            Assert.True(component.ComponentState.Extensions.ContainsKey("gh.generic.state"));

            var target = new GH_MultiDimensionalSlider();
            Handler.Deserialize(component, target);

            Assert.Equal(source.Value, target.Value);
            Assert.Equal(GH_MDSliderMode._3d, target.SliderMode);
        }

        [Fact]
        public void MdSlider_ParsedDocumentRoundTrip_RestoresRegisteredMembers()
        {
            var source = new GH_MultiDimensionalSlider
            {
                Value = new Point3d(0.25, 0.75, 0.5),
                SliderMode = GH_MDSliderMode._3d,
            };

            var component = new GhJsonComponent
            {
                Name = "MD Slider",
                InputSettings = new System.Collections.Generic.List<GhJsonParameterSettings>(),
                OutputSettings = new System.Collections.Generic.List<GhJsonParameterSettings>(),
            };

            Handler.Serialize(source, component);

            // Parsed documents materialize extension values as CLR dictionaries
            // and lists through ExtensionsDictionaryConverter, not JObject — the
            // handler must normalize them back before restoring members.
            var document = new GhJsonDocument(
                schema: null,
                metadata: null,
                components: new[] { component },
                connections: null,
                groups: null);
            var parsed = GhJson.FromJson(GhJson.ToJson(document)).Components.Single();

            var target = new GH_MultiDimensionalSlider();
            Handler.Deserialize(parsed, target);

            Assert.Equal(source.Value, target.Value);
            Assert.Equal(GH_MDSliderMode._3d, target.SliderMode);
        }

        [Fact]
        public void GeometricValues_SerializeWithPrefixCodec()
        {
            var source = new GH_MultiDimensionalSlider
            {
                Value = new Point3d(1.0, 2.0, 3.0),
            };

            var component = new GhJsonComponent
            {
                Name = "MD Slider",
                InputSettings = new System.Collections.Generic.List<GhJsonParameterSettings>(),
                OutputSettings = new System.Collections.Generic.List<GhJsonParameterSettings>(),
            };

            Handler.Serialize(source, component);

            var extension = component.ComponentState?.Extensions?["gh.generic.state"] as JObject;
            var properties = extension?["properties"] as JObject;
            Assert.NotNull(properties);

            // Point3d members must serialize via the shared prefix codec, not as
            // an opaque {"__type": ...} capture, so they can be restored.
            Assert.Equal("pointXYZ:1,2,3", properties?["Value"]?.ToString());
        }

        [Fact]
        public void Deserialize_UnknownKey_IgnoredWithWarning()
        {
            var target = new GH_MultiDimensionalSlider();
            var component = ComponentWithProperties(
                """{"SliderMode":"_3d","BogusMember":"text:x"}""");

            Handler.Deserialize(component, target);

            Assert.Equal(GH_MDSliderMode._3d, target.SliderMode);
            Assert.Contains(component.Warnings ?? new System.Collections.Generic.List<string>(),
                w => w.Contains("BogusMember"));
        }

        [Fact]
        public void Deserialize_ReadOnlyBaseKey_NotApplied()
        {
            var target = new GH_MultiDimensionalSlider();
            var originalName = target.Name;
            var originalLocked = target.Locked;
            var component = ComponentWithProperties(
                """{"Name":"Hacked","Locked":true,"Value":"pointXYZ:4,5,6"}""");

            Handler.Deserialize(component, target);

            // Only registered members may be written; base/read-only keys are
            // ignored with diagnostics, never applied through reflection.
            Assert.Equal(originalName, target.Name);
            Assert.Equal(originalLocked, target.Locked);
            Assert.Equal(new Point3d(4, 5, 6), target.Value);
            Assert.Contains(component.Warnings ?? new System.Collections.Generic.List<string>(),
                w => w.Contains("Name") || w.Contains("Locked"));
        }

        [Fact]
        public void Deserialize_ConversionFailure_Reported()
        {
            var target = new GH_MultiDimensionalSlider();
            var originalMode = target.SliderMode;
            var component = ComponentWithProperties(
                """{"SliderMode":"NotAMode"}""");

            Handler.Deserialize(component, target);

            Assert.Equal(originalMode, target.SliderMode);
            Assert.Contains(component.Warnings ?? new System.Collections.Generic.List<string>(),
                w => w.Contains("SliderMode"));
        }

        [Fact]
        public void Deserialize_NullForNonNullableMember_Reported()
        {
            var target = new GH_MultiDimensionalSlider();
            var originalValue = target.Value;
            var component = ComponentWithProperties(
                """{"Value":null}""");

            Handler.Deserialize(component, target);

            Assert.Equal(originalValue, target.Value);
            Assert.Contains(component.Warnings ?? new System.Collections.Generic.List<string>(),
                w => w.Contains("Value"));
        }

        [Fact]
        public void Deserialize_NoRegisteredContract_WarnsAndSkips()
        {
            var slider = new GH_NumberSlider();
            var component = ComponentWithProperties(
                """{"SliderMode":"_3d"}""");

            Handler.Deserialize(component, slider);

            Assert.Contains(component.Warnings ?? new System.Collections.Generic.List<string>(),
                w => w.Contains("no registered state contract"));
        }

        private static GhJsonComponent ComponentWithProperties(string propertiesJson)
        {
            return new GhJsonComponent
            {
                Name = "State Probe",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new System.Collections.Generic.Dictionary<string, object>
                    {
                        ["gh.generic.state"] = JObject.Parse($$"""{"properties":{{propertiesJson}}}"""),
                    },
                },
            };
        }
    }
}
