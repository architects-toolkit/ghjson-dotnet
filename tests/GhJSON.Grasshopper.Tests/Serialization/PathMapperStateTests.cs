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

using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    /// <summary>
    /// Verifies the <c>gh.pathmapper</c> extension contract: ordered lexer rules
    /// survive a full <see cref="GhJson.ToJson"/>/<see cref="GhJson.FromJson"/>
    /// round-trip, an empty rules array clears the mapper, and malformed payloads
    /// are rejected with a typed diagnostic while existing rules are preserved.
    /// Uses standalone SDK objects only — no Rhino runtime activation.
    /// </summary>
    public class PathMapperStateTests
    {
        private static GH_PathMapper CreateMapper(params (string Source, string Target)[] rules)
        {
            var mapper = new GH_PathMapper();
            mapper.Lexers.Clear();
            foreach (var (source, target) in rules)
            {
                mapper.Lexers.Add(new GH_LexerCombo(source, target));
            }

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
            Assert.True(component.ComponentState.Extensions.TryGetValue("gh.pathmapper", out var data));
            return Assert.IsType<JObject>(data);
        }

        private static GhJsonComponent ComponentWithPayload(string json)
        {
            var component = new GhJsonComponent { Name = "Path Mapper", Id = 1 };
            component.ComponentState = new GhJsonComponentState
            {
                Extensions = new Dictionary<string, object>
                {
                    ["gh.pathmapper"] = JObject.Parse(json),
                },
            };
            return component;
        }

        [Fact]
        public void Serialize_CapturesRulesInLexerOrder()
        {
            var mapper = CreateMapper(("{A;B}", "{B;A}"), ("{C}", "{C}{i}"));
            var component = new GhJsonComponent { Name = "Path Mapper", Id = 1 };

            new PathMapperHandler().Serialize(mapper, component);

            var payload = GetPayload(component);
            var rules = Assert.IsType<JArray>(payload["rules"]);
            Assert.Equal(2, rules.Count);
            Assert.Equal("{A;B}", rules[0]!["source"]!.Value<string>());
            Assert.Equal("{B;A}", rules[0]!["target"]!.Value<string>());
            Assert.Equal("{C}", rules[1]!["source"]!.Value<string>());
            Assert.Equal("{C}{i}", rules[1]!["target"]!.Value<string>());
        }

        [Fact]
        public void Serialize_IncompleteRule_WarnsAndEmitsNothing()
        {
            // A rule whose source/target mask is missing must not produce a
            // payload the handler's own schema would reject.
            var mapper = new GH_PathMapper();
            mapper.Lexers.Clear();
            mapper.Lexers.Add(null!);
            var component = new GhJsonComponent { Name = "Path Mapper", Id = 1 };

            new PathMapperHandler().Serialize(mapper, component);

            Assert.False(component.ComponentState?.Extensions?.ContainsKey("gh.pathmapper") == true);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("incomplete path mapping rule"));
        }

        [Fact]
        public void Deserialize_RoundTrippedPayload_RestoresOrderedRules()
        {
            var source = CreateMapper(("{A;B}", "{B;A}"), ("{C}", "{C}{i}"));
            var component = new GhJsonComponent { Name = "Path Mapper", Id = 1 };
            new PathMapperHandler().Serialize(source, component);

            var parsed = RoundTripComponent(component);

            var target = CreateMapper(("{X}", "{X}"));
            new PathMapperHandler().Deserialize(parsed, target);

            Assert.Equal(2, target.Lexers.Count);
            Assert.Equal("{A;B}", target.Lexers[0].Source.Mask);
            Assert.Equal("{B;A}", target.Lexers[0].Target.Mask);
            Assert.Equal("{C}", target.Lexers[1].Source.Mask);
            Assert.Equal("{C}{i}", target.Lexers[1].Target.Mask);
        }

        [Fact]
        public void Deserialize_EmptyRules_ClearsLexers()
        {
            var target = CreateMapper(("{A;B}", "{B;A}"));

            new PathMapperHandler().Deserialize(ComponentWithPayload("{\"rules\":[]}"), target);

            Assert.Empty(target.Lexers);
        }

        [Fact]
        public void Deserialize_RulesNotArray_PreservesStateAndWarns()
        {
            var target = CreateMapper(("{A;B}", "{B;A}"));
            var component = ComponentWithPayload("{\"rules\":\"nope\"}");

            new PathMapperHandler().Deserialize(component, target);

            var rule = Assert.Single(target.Lexers);
            Assert.Equal("{A;B}", rule.Source.Mask);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("path mapper"));
        }

        [Fact]
        public void Deserialize_BlankMask_PreservesStateAndWarns()
        {
            var target = CreateMapper(("{A;B}", "{B;A}"));
            var component = ComponentWithPayload(
                "{\"rules\":[{\"source\":\"{A;B}\",\"target\":\"{B;A}\"},{\"source\":\"  \",\"target\":\"{A}\"}]}");

            new PathMapperHandler().Deserialize(component, target);

            var rule = Assert.Single(target.Lexers);
            Assert.Equal("{A;B}", rule.Source.Mask);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("path mapper"));
        }

        [Fact]
        public void Deserialize_MissingTarget_PreservesStateAndWarns()
        {
            var target = CreateMapper(("{A;B}", "{B;A}"));
            var component = ComponentWithPayload("{\"rules\":[{\"source\":\"{A;B}\"}]}");

            new PathMapperHandler().Deserialize(component, target);

            var rule = Assert.Single(target.Lexers);
            Assert.Equal("{A;B}", rule.Source.Mask);
            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("path mapper"));
        }
    }
}
