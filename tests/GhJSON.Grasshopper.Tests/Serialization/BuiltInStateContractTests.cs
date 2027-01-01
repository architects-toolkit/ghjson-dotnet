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
using System.Drawing.Drawing2D;
using System.Linq;
using System.Reflection;
using GhJSON.Core;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using GhJSON.Grasshopper.Serialization;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Grasshopper.Kernel.Types;
using Newtonsoft.Json.Linq;
using Rhino.DocObjects;
using Rhino.Geometry;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    /// <summary>
    /// Verifies the built-in <see cref="GenericStateMemberRegistry"/> contracts
    /// for native Grasshopper.dll objects — control knob, digit scroller,
    /// geometry pipeline and trigger — capture their verified writable members
    /// under <c>gh.generic.state</c> and restore them onto fresh instances.
    /// Uses standalone SDK objects only — no Rhino runtime activation.
    /// </summary>
    public class BuiltInStateContractTests
    {
        private static readonly GenericStateHandler Handler = new GenericStateHandler();

        private static GhJsonComponent Serialize(IGH_DocumentObject obj, string name)
        {
            var component = new GhJsonComponent { Name = name };
            Handler.Serialize(obj, component);
            return component;
        }

        private static JObject GetProperties(GhJsonComponent component)
        {
            Assert.NotNull(component.ComponentState?.Extensions);
            Assert.True(component.ComponentState.Extensions.TryGetValue("gh.generic.state", out var data));
            var extension = Assert.IsType<JObject>(data);
            return Assert.IsType<JObject>(extension["properties"]);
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

        [Fact]
        public void DialKnob_CapturesAllDialDataMembers()
        {
            var source = new GH_DialKnob
            {
                Minimum = 10m,
                Maximum = 500m,
                Range = 100m,
                Decimals = 3,
                Limit = true,
                Value = 250m,
            };

            var component = Serialize(source, "Control Knob");

            var properties = GetProperties(component);
            Assert.Equal(10m, properties["Minimum"]!.Value<decimal>());
            Assert.Equal(500m, properties["Maximum"]!.Value<decimal>());
            Assert.Equal(100m, properties["Range"]!.Value<decimal>());
            Assert.Equal(3, properties["Decimals"]!.Value<int>());
            Assert.True(properties["Limit"]!.Value<bool>());
            Assert.Equal(250m, properties["Value"]!.Value<decimal>());
        }

        [Fact]
        public void DialKnob_ParsedDocumentRoundTrip_RestoresMembers()
        {
            var source = new GH_DialKnob
            {
                Minimum = 10m,
                Maximum = 500m,
                Range = 100m,
                Decimals = 3,
                Limit = true,
                Value = 250m,
            };

            var component = RoundTrip(Serialize(source, "Control Knob"));

            var target = new GH_DialKnob();
            Handler.Deserialize(component, target);

            Assert.Equal(10m, target.Minimum);
            Assert.Equal(500m, target.Maximum);
            Assert.Equal(100m, target.Range);
            Assert.Equal(3, target.Decimals);
            Assert.True(target.Limit);
            Assert.Equal(250m, target.Value);
        }

        [Fact]
        public void DigitScroller_CapturesScrollerMembers()
        {
            // Radix is the index of the decimal-point digit, constrained to
            // [0, Digits-1] — not the numeric base. Scroller.Value is the raw
            // digit buffer (display * 10^DecimalPlaces), matching the native
            // archive item.
            var source = new GH_DigitScroller();
            source.Scroller.Digits = 8;
            source.Scroller.Radix = 4;
            source.Scroller.Prefix = "0x";
            source.Scroller.Suffix = "h";
            source.Scroller.Value = 1024.5m;

            var component = Serialize(source, "Digit Scroller");

            var properties = GetProperties(component);
            Assert.Equal(8, properties["Digits"]!.Value<int>());
            Assert.Equal(4, properties["Radix"]!.Value<int>());
            Assert.Equal("0x", properties["Prefix"]!.Value<string>());
            Assert.Equal("h", properties["Suffix"]!.Value<string>());
            // Raw digit buffer: display 1024.5 with 4 decimal places
            // (Digits 8 - Radix 4) → cells "10245000".
            Assert.Equal(10245000m, properties["Value"]!.Value<decimal>());
        }

        [Fact]
        public void DigitScroller_ParsedDocumentRoundTrip_RestoresValueAndInternals()
        {
            // Keep the default 12 digits / 9 radix / 3 decimal places so the
            // display value 77.5 produces the deterministic raw buffer 77500.
            // The raw buffer must be asserted culture-independently — the
            // Scroller.Value getter itself parses it via CurrentCulture.
            var source = new GH_DigitScroller();
            source.Scroller.Prefix = "$";
            source.Scroller.Suffix = "ea";
            source.Scroller.Value = 77.5m;
            const decimal expectedRaw = 77500m;

            var component = RoundTrip(Serialize(source, "Digit Scroller"));

            var target = new GH_DigitScroller();
            Handler.Deserialize(component, target);

            Assert.Equal("$", target.Scroller.Prefix);
            Assert.Equal("ea", target.Scroller.Suffix);

            // The restore path writes the digit cells through the
            // display-symmetric GH_DigitNumber setter, so the raw buffer —
            // and therefore the emitted number — survives verbatim.
            // m_currentValue carries the emitted raw buffer after restore
            // (assigned directly, not read through the culture-sensitive
            // Scroller.Value getter).
            var field = typeof(GH_DigitScroller).GetField(
                "m_currentValue",
                BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.NotNull(field);
            Assert.Equal(expectedRaw, field!.GetValue(target));

            // Re-capturing exercises the culture-free digit-cell read:
            // the same raw buffer must serialize identically in any locale.
            var recaptured = GetProperties(Serialize(target, "Digit Scroller"));
            Assert.Equal(expectedRaw, recaptured["Value"]!.Value<decimal>());
        }

        [Fact]
        public void GeometryPipeline_CapturesFilterMembers()
        {
            var source = new GH_GeometryPipeline
            {
                LayerFilter = "Building",
                NameFilter = "*wall*",
                TypeFilter = ObjectType.Point | ObjectType.Curve,
                IncludeLocked = true,
                IncludeHidden = true,
                GroupByLayer = true,
                GroupByType = true,
            };

            var component = Serialize(source, "Pipeline");

            var properties = GetProperties(component);
            Assert.Equal("Building", properties["LayerFilter"]!.Value<string>());
            Assert.Equal("*wall*", properties["NameFilter"]!.Value<string>());
            Assert.Equal("Point, Curve", properties["TypeFilter"]!.Value<string>());
            Assert.True(properties["IncludeLocked"]!.Value<bool>());
            Assert.True(properties["IncludeHidden"]!.Value<bool>());
            Assert.True(properties["GroupByLayer"]!.Value<bool>());
            Assert.True(properties["GroupByType"]!.Value<bool>());
        }

        [Fact]
        public void GeometryPipeline_ParsedDocumentRoundTrip_RestoresMembers()
        {
            var source = new GH_GeometryPipeline
            {
                LayerFilter = "Building",
                NameFilter = "*wall*",
                TypeFilter = ObjectType.Point | ObjectType.Curve,
                IncludeLocked = true,
                IncludeHidden = true,
                GroupByLayer = true,
                GroupByType = true,
            };

            var component = RoundTrip(Serialize(source, "Pipeline"));

            var target = new GH_GeometryPipeline();
            Handler.Deserialize(component, target);

            Assert.Equal("Building", target.LayerFilter);
            Assert.Equal("*wall*", target.NameFilter);
            Assert.Equal(ObjectType.Point | ObjectType.Curve, target.TypeFilter);
            Assert.True(target.IncludeLocked);
            Assert.True(target.IncludeHidden);
            Assert.True(target.GroupByLayer);
            Assert.True(target.GroupByType);
        }

        [Fact]
        public void Timer_CapturesIntervalAndLockTargets()
        {
            var source = new GH_Timer
            {
                Interval = 2500,
                LockTargets = true,
            };

            var component = Serialize(source, "Trigger");

            var properties = GetProperties(component);
            Assert.Equal(2500, properties["Interval"]!.Value<int>());
            Assert.True(properties["LockTargets"]!.Value<bool>());
        }

        [Fact]
        public void Timer_ManualMode_NegativeIntervalSurvives()
        {
            // Interval at or below zero is the manual-trigger state; it must
            // survive verbatim instead of being clamped.
            var source = new GH_Timer { Interval = -1 };

            var component = RoundTrip(Serialize(source, "Trigger"));

            var target = new GH_Timer { Interval = 1000 };
            Handler.Deserialize(component, target);

            Assert.Equal(-1, target.Interval);
        }

        [Fact]
        public void Timer_ParsedDocumentRoundTrip_RestoresMembers()
        {
            var source = new GH_Timer
            {
                Interval = 2500,
                LockTargets = true,
            };

            var component = RoundTrip(Serialize(source, "Trigger"));

            var target = new GH_Timer();
            Handler.Deserialize(component, target);

            Assert.Equal(2500, target.Interval);
            Assert.True(target.LockTargets);
        }

        [Fact]
        public void ImageSampler_CapturesVerifiedMembers()
        {
            // ImageFilePath and ImageAutoUpdate are left at their defaults
            // ("" and true): their property setters rebuild the file watcher
            // through rhcommon_c, which is not available off-Rhino — capture
            // only ever needs the pure getters.
            var source = new GH_ImageSampler
            {
                ImageSaveInFile = false,
                SamplerInterpolate = true,
                SamplerWrapMode = WrapMode.Clamp,
                SamplerFilter = GH_SamplingFilter.R,
                SamplerDomain = new UVInterval(new Interval(-1, 1), new Interval(0, 2)),
            };

            var component = Serialize(source, "Image Sampler");

            var properties = GetProperties(component);
            Assert.Equal(string.Empty, properties["ImageFilePath"]!.Value<string>());
            Assert.False(properties["ImageSaveInFile"]!.Value<bool>());
            Assert.True(properties["ImageAutoUpdate"]!.Value<bool>());
            Assert.True(properties["SamplerInterpolate"]!.Value<bool>());
            Assert.Equal("interval2d:-1<1;0<2", properties["SamplerDomain"]!.Value<string>());
            Assert.Equal("Clamp", properties["SamplerWrapMode"]!.Value<string>());
            Assert.Equal("R", properties["SamplerFilter"]!.Value<string>());
        }

        [Fact]
        public void ImageSampler_ParsedDocumentRoundTrip_RestoresMembers()
        {
            var source = new GH_ImageSampler
            {
                ImageSaveInFile = false,
                SamplerInterpolate = true,
                SamplerWrapMode = WrapMode.Clamp,
                SamplerFilter = GH_SamplingFilter.R,
                SamplerDomain = new UVInterval(new Interval(-1, 1), new Interval(0, 2)),
            };

            var component = RoundTrip(Serialize(source, "Image Sampler"));

            var target = new GH_ImageSampler();
            Handler.Deserialize(component, target);

            Assert.Equal(string.Empty, target.ImageFilePath);
            Assert.False(target.ImageSaveInFile);
            Assert.True(target.ImageAutoUpdate);
            Assert.True(target.SamplerInterpolate);
            Assert.Equal(WrapMode.Clamp, target.SamplerWrapMode);
            Assert.Equal(GH_SamplingFilter.R, target.SamplerFilter);
            Assert.Equal(-1, target.SamplerDomain.U.T0);
            Assert.Equal(1, target.SamplerDomain.U.T1);
            Assert.Equal(0, target.SamplerDomain.V.T0);
            Assert.Equal(2, target.SamplerDomain.V.T1);
        }

        [Fact]
        public void ImageSampler_AutoUpdateRestore_WritesNativeFieldSink()
        {
            // The native Read() writes m_autoUpdate directly, bypassing the
            // watcher's rhcommon_c dependency — restore a false value onto a
            // default-true sampler to prove the field sink is exercised.
            var component = new GhJsonComponent
            {
                Name = "Image Sampler",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        ["gh.generic.state"] = new JObject
                        {
                            ["properties"] = new JObject
                            {
                                ["ImageAutoUpdate"] = false,
                            },
                        },
                    },
                },
            };

            var target = new GH_ImageSampler();
            Assert.True(target.ImageAutoUpdate);

            Handler.Deserialize(component, target);

            Assert.False(target.ImageAutoUpdate);
        }

        [Fact]
        public void ImageSampler_MissingFilePath_ReportsWriteFailed()
        {
            // Mirroring the native Read() guard: a non-empty path that does
            // not resolve fails the member write with a diagnostic instead of
            // silently dropping the reference — and does not block the other
            // members.
            var component = new GhJsonComponent
            {
                Name = "Image Sampler",
                ComponentState = new GhJsonComponentState
                {
                    Extensions = new Dictionary<string, object>
                    {
                        ["gh.generic.state"] = new JObject
                        {
                            ["properties"] = new JObject
                            {
                                ["ImageFilePath"] = @"C:\definitely\missing\image-sampler.png",
                                ["SamplerInterpolate"] = true,
                            },
                        },
                    },
                },
            };

            var target = new GH_ImageSampler();
            using (var context = HandlerExecutionContext.Begin(component, target))
            {
                Handler.Deserialize(component, target);

                Assert.Contains(context.Diagnostics, d =>
                    d.Code == "generic-state.write-failed" &&
                    d.Severity == GhJsonDiagnosticSeverity.Warning &&
                    d.Message.Contains("image-sampler.png"));
            }

            Assert.Equal(string.Empty, target.ImageFilePath);
            Assert.True(target.SamplerInterpolate);
        }

        /// <summary>
        /// Stand-in for <c>IOComponents.DataIO.DataInputComponent</c>, which
        /// lives in IOComponents.gha and is not a compile-time reference. The
        /// contract is built by the same <c>BuildDataInputMembers</c> the
        /// late-bound registration uses, so the read/write delegates — the
        /// <c>SourceFile</c> property mapping and the
        /// <c>TimeSpan</c>-as-ticks <c>DelayOnSourceChange</c> encoding — are
        /// exercised verbatim.
        /// </summary>
        private sealed class DataInputDouble : GH_DialKnob
        {
            public string? SourceFile { get; set; }

            public TimeSpan DelayOnSourceChange { get; set; }
        }

        [Fact]
        public void DataInputContract_BuildMembers_RequiresVerifiedShape()
        {
            // A type without the verified SourceFile/DelayOnSourceChange
            // surface yields no contract — never a partial one.
            Assert.Null(GenericStateMemberRegistry.BuildDataInputMembers(typeof(GH_DialKnob)));

            var members = GenericStateMemberRegistry.BuildDataInputMembers(typeof(DataInputDouble));
            Assert.NotNull(members);
            Assert.Equal(
                new[] { "SourceFile", "DelayOnSourceChangeTicks" },
                members!.Select(m => m.Name).ToArray());
        }

        [Fact]
        public void DataInputContract_ParsedDocumentRoundTrip_RestoresMembers()
        {
            var members = GenericStateMemberRegistry.BuildDataInputMembers(typeof(DataInputDouble));
            Assert.NotNull(members);
            GenericStateMemberRegistry.Register(typeof(DataInputDouble), members!);

            var source = new DataInputDouble
            {
                SourceFile = "shared/output.ghdata",
                DelayOnSourceChange = TimeSpan.FromSeconds(2),
            };

            var component = Serialize(source, "Data Input");

            var properties = GetProperties(component);
            Assert.Equal("shared/output.ghdata", properties["SourceFile"]!.Value<string>());
            Assert.Equal(
                TimeSpan.FromSeconds(2).Ticks,
                properties["DelayOnSourceChangeTicks"]!.Value<long>());

            var target = new DataInputDouble();
            Handler.Deserialize(RoundTrip(component), target);

            Assert.Equal("shared/output.ghdata", target.SourceFile);
            Assert.Equal(TimeSpan.FromSeconds(2), target.DelayOnSourceChange);
        }
    }
}
