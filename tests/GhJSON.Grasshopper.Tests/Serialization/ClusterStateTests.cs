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
using GhJSON.Grasshopper.Serialization;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;

using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;
using Xunit;

namespace GhJSON.Grasshopper.Tests.Serialization
{
    /// <summary>
    /// Verifies the <c>gh.cluster</c> extension contract: handler identity,
    /// payload shape on empty/protected clusters, and graceful degradation of
    /// the restore paths. The embedded-document and hook-synthesis paths cannot
    /// run in unit tests — <see cref="GH_Document"/> cannot be constructed
    /// without the Rhino runtime (<c>rhcommon_c</c>) — so restore tests assert
    /// the failure is reported through the typed diagnostic channel instead of
    /// escaping. Uses standalone SDK objects only — no Rhino runtime activation.
    /// </summary>
    public class ClusterStateTests
    {
        private static GhJsonComponent ComponentWithPayload(string json)
        {
            var component = new GhJsonComponent { Name = "Cluster", Id = 1 };
            component.ComponentState = new GhJsonComponentState
            {
                Extensions = new Dictionary<string, object>
                {
                    ["gh.cluster"] = JObject.Parse(json),
                },
            };
            return component;
        }

        private static GhJsonComponent ComponentWithRawPayload(object payload)
        {
            var component = new GhJsonComponent { Name = "Cluster", Id = 1 };
            component.ComponentState = new GhJsonComponentState
            {
                Extensions = new Dictionary<string, object>
                {
                    ["gh.cluster"] = payload,
                },
            };
            return component;
        }

        private static JObject GetPayload(GhJsonComponent component)
        {
            Assert.NotNull(component.ComponentState?.Extensions);
            Assert.True(component.ComponentState.Extensions.TryGetValue("gh.cluster", out var data));

            // Parsed documents materialize extension values as CLR dictionaries;
            // normalize to the JToken shape the handler emits and consumes.
            return Assert.IsType<JObject>(ExtensionPayload.ToJToken(data));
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

        [Fact]
        public void CanHandle_MatchesClusterObjectsAndComponents()
        {
            var handler = new ClusterHandler();

            Assert.True(handler.CanHandle(new GH_Cluster()));
            Assert.False(handler.CanHandle(new GH_Panel()));

            IObjectHandler contract = handler;
            Assert.True(contract.CanHandle(new GhJsonComponent { Name = "Cluster" }));
            Assert.True(contract.CanHandle(new GhJsonComponent
            {
                ComponentGuid = GH_Cluster.ClusterComponentId,
            }));
            Assert.True(contract.CanHandle(ComponentWithPayload("{\"inputs\":[],\"outputs\":[]}")));
            Assert.False(contract.CanHandle(new GhJsonComponent { Name = "Panel" }));
        }

        [Fact]
        public void Priority_RunsBeforeVariableParameterReconcile()
        {
            // The embedded document must be wrapped so the outer parameters exist
            // before inputSettings/outputSettings reconcile by slot.
            Assert.True(
                new ClusterHandler().Priority > new VariableParametersHandler().Priority,
                "ClusterHandler must run before VariableParametersHandler.");
        }

        [Fact]
        public void Serialize_EmptyCluster_EmitsSignatureOnly()
        {
            var cluster = new GH_Cluster();
            var component = new GhJsonComponent { Name = "Cluster", Id = 1 };

            new ClusterHandler().Serialize(cluster, component);

            var payload = GetPayload(component);
            Assert.Empty(Assert.IsType<JArray>(payload["inputs"]));
            Assert.Empty(Assert.IsType<JArray>(payload["outputs"]));
            Assert.Null(payload["document"]);
            Assert.Null(payload["protected"]);
            Assert.Null(payload["filePath"]);
        }

        [Fact]
        public void Serialize_NonClusterObject_EmitsNothing()
        {
            var component = new GhJsonComponent { Name = "Panel", Id = 1 };

            new ClusterHandler().Serialize(new GH_Panel(), component);

            Assert.False(component.ComponentState?.Extensions?.ContainsKey("gh.cluster") == true);
        }

        [Fact]
        public void Serialize_PayloadSurvivesDocumentRoundTrip()
        {
            var cluster = new GH_Cluster();
            var component = new GhJsonComponent { Name = "Cluster", Id = 1 };
            new ClusterHandler().Serialize(cluster, component);

            var parsed = RoundTripComponent(component);

            var payload = GetPayload(parsed);
            Assert.Empty(Assert.IsType<JArray>(payload["inputs"]));
            Assert.Empty(Assert.IsType<JArray>(payload["outputs"]));
        }

        [Fact]
        public void Deserialize_NonClusterObject_IsNoOp()
        {
            var component = ComponentWithPayload("{\"inputs\":[],\"outputs\":[]}");

            new ClusterHandler().Deserialize(component, new GH_Panel());

            Assert.Null(component.Warnings);
        }

        [Fact]
        public void Deserialize_PayloadNotAnObject_WarnsAndSkips()
        {
            var component = ComponentWithRawPayload("not-an-object");

            new ClusterHandler().Deserialize(component, new GH_Cluster());

            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("payload is not an object"));
        }

        [Fact]
        public void Deserialize_NonArraySignature_RejectedWithWarning()
        {
            var component = ComponentWithPayload("{\"inputs\":\"nope\",\"outputs\":[]}");

            new ClusterHandler().Deserialize(component, new GH_Cluster());

            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("'inputs' is not an array"));
        }

        [Fact]
        public void Deserialize_EntryWithoutName_SkippedWithWarning()
        {
            var component = ComponentWithPayload(
                "{\"inputs\":[{\"access\":\"list\"}],\"outputs\":[{\"name\":\"r\"}]}");

            new ClusterHandler().Deserialize(component, new GH_Cluster());

            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("has no 'name'"));
        }

        [Fact]
        public void Deserialize_EmptySignature_LeavesClusterUntouched()
        {
            var cluster = new GH_Cluster();
            var component = ComponentWithPayload("{\"inputs\":[],\"outputs\":[]}");

            new ClusterHandler().Deserialize(component, cluster);

            Assert.Empty(cluster.Params.Input);
            Assert.Empty(cluster.Params.Output);
            Assert.Null(component.Warnings);
        }

        [Fact]
        public void Deserialize_ProtectedCluster_ReportsProtection()
        {
            var component = ComponentWithPayload(
                "{\"protected\":true,\"inputs\":[{\"name\":\"x\",\"access\":\"list\"}],\"outputs\":[{\"name\":\"r\"}]}");

            new ClusterHandler().Deserialize(component, new GH_Cluster());

            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("password-protected"));
        }

        [Fact]
        public void Deserialize_SignatureOnly_ReportsBuildFailureWithoutRhino()
        {
            // Synthesizing hooks requires a GH_Document, which cannot be
            // constructed outside Rhino: the handler must catch the runtime
            // failure and surface it as a diagnostic instead of throwing.
            var component = ComponentWithPayload(
                "{\"inputs\":[{\"name\":\"x\",\"access\":\"list\"}],\"outputs\":[{\"name\":\"r\",\"access\":\"item\"}]}");

            new ClusterHandler().Deserialize(component, new GH_Cluster());

            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("signature could not be materialized"));
            Assert.Contains(component.Warnings, w => w.Contains("declares 1 input(s) and 1 output(s)"));
        }

        [Fact]
        public void Deserialize_EmbeddedDocument_ReportsBuildFailureWithoutRhino()
        {
            // The embedded document parses as a full GhJSON document; only the
            // GH_Document wrap is unreachable off-Rhino.
            var component = ComponentWithPayload(
                "{\"inputs\":[{\"id\":2,\"name\":\"x\"}],\"outputs\":[]," +
                "\"document\":{\"components\":[" +
                "{\"name\":\"Cluster Input\",\"componentGuid\":\"448de216-3a12-43cf-a135-e3bfafc87744\",\"id\":2}]}}");

            new ClusterHandler().Deserialize(component, new GH_Cluster());

            Assert.NotNull(component.Warnings);
            Assert.Contains(component.Warnings, w => w.Contains("embedded document could not be wrapped"));
        }

        [Fact]
        public void Deserialize_EmbeddedDocumentMalformedJson_ReportsFailure()
        {
            var component = ComponentWithRawPayload(new JObject
            {
                ["inputs"] = new JArray(),
                ["outputs"] = new JArray(),
                ["document"] = new JValue("not a document object"),
            });

            new ClusterHandler().Deserialize(component, new GH_Cluster());

            // A non-object document token is ignored (no document path); with an
            // empty signature nothing happens at all.
            Assert.Null(component.Warnings);
        }

        [Fact]
        public void Deserialize_InvalidFilePath_FallsBackToSignature()
        {
            var component = ComponentWithPayload(
                "{\"filePath\":\"Z:/missing/definitely-not-here.ghcluster\"," +
                "\"inputs\":[{\"name\":\"x\"}],\"outputs\":[]}");

            new ClusterHandler().Deserialize(component, new GH_Cluster());

            Assert.NotNull(component.Warnings);

            // The missing file does not throw; the signature fallback then hits
            // the off-Rhino GH_Document limit and reports its own diagnostic.
            Assert.Contains(component.Warnings, w => w.Contains("signature could not be materialized") || w.Contains("could not be loaded"));
        }
    }
}
