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
using System.Drawing;
using System.Linq;
using GhJSON.Core;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.ConnectionOperations;
using GhJSON.Grasshopper.Deserialization;
using GhJSON.Grasshopper.Diagnostics;
using GhJSON.Grasshopper.GetOperations;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the Cluster component (<see cref="GH_Cluster"/>) state under the
    /// <c>gh.cluster</c> extension. The payload carries the cluster's embedded
    /// document as a complete nested GhJSON document — hook objects
    /// (<see cref="GH_ClusterInputHook"/>/<see cref="GH_ClusterOutputHook"/>) appear
    /// as ordinary components — plus ordered <c>inputs</c>/<c>outputs</c>
    /// declarations matching the outer parameters one-to-one.
    /// </summary>
    /// <remarks>
    /// Restore wraps the rebuilt document via <see cref="GH_Cluster.CreateFromDocument(GH_Document)"/>,
    /// which derives the outer parameters from the hooks sorted by pivot Y, then X,
    /// then document order — the same order the declarations are emitted in.
    /// Declared entries patch the matched hooks' display contract
    /// (<c>CustomName</c>/<c>CustomNickName</c>/<c>CustomDescription</c>) before the
    /// wrap and <c>access</c> on both the hook and the produced outer parameter
    /// (the outer parameter does not inherit hook access — it duplicates the
    /// recipient/source parameter). When <c>document</c> is absent the declared
    /// signature still materializes: <c>filePath</c> is tried as a file reference,
    /// otherwise one synthetic hook per entry is created. Password-protected
    /// content is never read or written.
    /// <para>
    /// Priority 1200 keeps this handler ahead of
    /// <see cref="VariableParametersHandler"/> (1100): the embedded document must
    /// be wrapped so the outer parameters exist before input/output settings
    /// reconcile by slot.
    /// </para>
    /// </remarks>
    internal sealed class ClusterHandler : IObjectHandler
    {
        /// <summary>The synthetic canvas X used for declared input hooks without a pivot.</summary>
        private const float InputHooksPivotX = 40f;

        /// <summary>The synthetic canvas X used for declared output hooks without a pivot.</summary>
        private const float OutputHooksPivotX = 480f;

        /// <summary>Vertical spacing between synthesized hooks.</summary>
        private const float HookSpacingY = 40f;

        /// <inheritdoc/>
        public int Priority => 1200;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/gh.cluster.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "gh.cluster";

        /// <inheritdoc/>
        string IObjectHandler.ComponentName => "Cluster";

        /// <inheritdoc/>
        Guid IObjectHandler.ComponentGuid => GH_Cluster.ClusterComponentId;

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is GH_Cluster;
        }

        /// <inheritdoc/>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            if (obj is not GH_Cluster cluster)
            {
                return;
            }

            var payload = new JObject();

            var innerDocument = cluster.ProtectionLevel == GH_ClusterProtection.Protected
                ? null
                : cluster.Document(string.Empty);

            List<IGH_DocumentObject>? innerObjects = null;
            GhJsonDocument? nestedModel = null;
            if (innerDocument != null)
            {
                // CaptureObjects assigns ids sequentially over the non-group
                // objects in iteration order; mirror that list so hook ids
                // resolve to the emitted component ids.
                innerObjects = innerDocument.Objects.Where(o => o is not GH_Group).ToList();
                var innerOptions = PropagateOptions(ObjectHandlerOrchestrator.CurrentOptions);
                var capture = CanvasReader.CaptureObjects(innerObjects, innerOptions, innerDocument);
                nestedModel = capture.Document;
            }

            payload["inputs"] = BuildEntries(
                cluster,
                innerDocument?.ClusterInputHooks(),
                innerObjects,
                isInput: true);
            payload["outputs"] = BuildEntries(
                cluster,
                innerDocument?.ClusterOutputHooks(),
                innerObjects,
                isInput: false);

            if (cluster.ProtectionLevel == GH_ClusterProtection.Protected)
            {
                payload["protected"] = true;
            }

            var filePath = cluster.FilePath;
            if (!string.IsNullOrEmpty(filePath))
            {
                payload["filePath"] = filePath;
            }

            if (nestedModel != null)
            {
                // Round-trip through the official writer so the nested payload is a
                // verbatim GhJSON document (schema, pivot converter, null elision).
                payload["document"] = JToken.Parse(GhJson.ToJson(nestedModel));
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[ExtensionKey] = payload;
        }

        /// <inheritdoc/>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (obj is not GH_Cluster cluster ||
                component?.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(ExtensionKey, out var extData))
            {
                return;
            }

            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                Report(component, "cluster.invalid-state",
                    $"Component '{obj.Name}' cluster state was not applied: payload is not an object.");
                return;
            }

            var signature = ClusterSignature.Parse(payload, component, obj.Name);
            if (signature == null)
            {
                return;
            }

            var isProtected = payload["protected"] is JValue { Type: JTokenType.Boolean } prot
                              && prot.Value<bool>();
            var filePath = payload["filePath"] is JValue { Type: JTokenType.String } fp
                ? fp.Value<string>()
                : null;

            if (isProtected)
            {
                Report(component, "cluster.protected",
                    $"Component '{obj.Name}' is password-protected: cluster content cannot be " +
                    "carried by GhJSON. Only the declared signature is restored.");
            }

            var wrapped = false;

            // Path 1: an embedded document rebuilds hooks and wiring verbatim.
            if (!isProtected && payload["document"] is JObject documentToken)
            {
                wrapped = TryWrapEmbeddedDocument(component, cluster, documentToken, signature);
            }

            // Path 2: a file reference loads the cluster's document from disk.
            if (!wrapped && !string.IsNullOrEmpty(filePath))
            {
                wrapped = TryWrapFileReference(component, cluster, filePath!, signature);
            }

            // Path 3: signature-only payload materializes one hook per entry.
            if (!wrapped && (signature.Inputs.Count > 0 || signature.Outputs.Count > 0))
            {
                wrapped = TrySynthesizeSignature(component, cluster, signature);
            }

            if (wrapped)
            {
                ApplyOuterAccess(component, cluster, signature);
            }

            VerifySignature(component, cluster, signature);
        }

        /// <summary>
        /// Builds the ordered <c>inputs</c>/<c>outputs</c> declaration array. The
        /// outer parameter list mirrors the hook sort order, so entries pair hook
        /// <c>id</c> (position of the hook in the serialized inner document) with
        /// the outer parameter's display contract; when the lists diverge the hook
        /// itself provides the contract values.
        /// </summary>
        private static JArray BuildEntries(
            GH_Cluster cluster,
            IReadOnlyList<GH_ClusterHook>? hooks,
            List<IGH_DocumentObject>? innerObjects,
            bool isInput)
        {
            var outerParams = isInput ? cluster.Params.Input : cluster.Params.Output;
            var entries = new JArray();
            var count = Math.Max(hooks?.Count ?? 0, outerParams.Count);

            for (var i = 0; i < count; i++)
            {
                var hook = hooks != null && i < hooks.Count ? hooks[i] : null;
                var outer = i < outerParams.Count ? outerParams[i] : null;

                // The outer parameter is the visible contract; fall back to the
                // hook's effective values when the pair is misaligned.
                var name = outer?.Name ?? hook?.Name;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                var entry = new JObject();
                var nickName = outer?.NickName ?? hook?.NickName;
                var description = outer?.Description ?? hook?.Description;
                var access = outer?.Access ?? hook?.Access ?? GH_ParamAccess.item;

                if (hook != null && innerObjects != null)
                {
                    var id = innerObjects.IndexOf(hook);
                    if (id >= 0)
                    {
                        // Ids are assigned sequentially over non-group objects.
                        entry["id"] = id + 1;
                    }
                }

                entry["name"] = name;
                if (!string.IsNullOrEmpty(nickName) && nickName != name)
                {
                    entry["nickName"] = nickName;
                }

                if (!string.IsNullOrEmpty(description))
                {
                    entry["description"] = description;
                }

                entry["access"] = access.ToString().ToLowerInvariant();
                entries.Add(entry);
            }

            return entries;
        }

        /// <summary>
        /// Derives the nested capture options from the ambient get options:
        /// connections, groups, internalized and runtime flags follow the outer
        /// capture while pagination, selection and metadata stay off — the nested
        /// document is always captured whole.
        /// </summary>
        private static GetOptions PropagateOptions(GetOptions? outer)
        {
            return new GetOptions
            {
                IncludeConnections = outer?.IncludeConnections ?? true,
                IncludeGroups = outer?.IncludeGroups ?? true,
                IncludeInternalizedData = outer?.IncludeInternalizedData ?? true,
                IncludeRuntimeData = outer?.IncludeRuntimeData ?? false,
                IncludeRuntimeMessages = outer?.IncludeRuntimeMessages ?? false,
                IncludeSelectedState = outer?.IncludeSelectedState ?? false,
                IncludeMetadata = false,
                SelectedOnly = false,
            };
        }

        /// <summary>
        /// Rebuilds the embedded document: instantiates every declared inner
        /// object off-document, adds it to a fresh <see cref="GH_Document"/>, wires
        /// the declared connections and patches the matched hooks with the
        /// declared display contract before wrapping the document.
        /// </summary>
        private static bool TryWrapEmbeddedDocument(
            GhJsonComponent component,
            GH_Cluster cluster,
            JObject documentToken,
            ClusterSignature signature)
        {
            GH_Document? ghDoc = null;
            try
            {
                var nested = GhJson.FromJson(documentToken.ToString(Formatting.None));
                ghDoc = BuildInnerDocument(component, nested, signature);
                cluster.CreateFromDocument(ghDoc);
                return true;
            }
            catch (Exception ex)
            {
                Report(component, "cluster.document-failed",
                    $"Component '{cluster.Name}' embedded document could not be wrapped: {ex.Message}");
                ghDoc?.Dispose();
                return false;
            }
        }

        /// <summary>
        /// Loads the cluster's referenced file through the native
        /// <see cref="GH_Cluster.CreateFromFilePath(string)"/> path. Hooks and the
        /// outer signature come from the file itself.
        /// </summary>
        private static bool TryWrapFileReference(
            GhJsonComponent component,
            GH_Cluster cluster,
            string filePath,
            ClusterSignature signature)
        {
            try
            {
                cluster.CreateFromFilePath(filePath);
                var doc = cluster.Document(string.Empty);
                if (doc == null)
                {
                    return false;
                }

                // The declared contract is authoritative: patch the loaded
                // hooks positionally (integer ids are document-scoped and do
                // not apply to a file-loaded document).
                PatchHooks(component, doc.ClusterInputHooks(), signature.Inputs, null);
                PatchHooks(component, doc.ClusterOutputHooks(), signature.Outputs, null);
                return true;
            }
            catch (Exception ex)
            {
                Report(component, "cluster.file-failed",
                    $"Component '{cluster.Name}' referenced cluster file '{filePath}' could not be loaded: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Materializes a signature-only payload: one synthetic hook per declared
        /// entry, stacked in declaration order so the outer parameters keep the
        /// declared sequence (hook sort is pivot Y, then X).
        /// </summary>
        private static bool TrySynthesizeSignature(
            GhJsonComponent component,
            GH_Cluster cluster,
            ClusterSignature signature)
        {
            GH_Document? ghDoc = null;
            try
            {
                ghDoc = new GH_Document();
                foreach (var hook in signature.Inputs.Select((e, i) => CreateHook(e, i, isInput: true)))
                {
                    ghDoc.AddObject(hook, false);
                }

                foreach (var hook in signature.Outputs.Select((e, i) => CreateHook(e, i, isInput: false)))
                {
                    ghDoc.AddObject(hook, false);
                }

                cluster.CreateFromDocument(ghDoc);
                return true;
            }
            catch (Exception ex)
            {
                Report(component, "cluster.document-failed",
                    $"Component '{cluster.Name}' signature could not be materialized: {ex.Message}");
                ghDoc?.Dispose();
                return false;
            }
        }

        /// <summary>
        /// Creates one hook object from a declared entry, assigning a synthetic
        /// pivot that encodes the declaration order.
        /// </summary>
        private static GH_ClusterHook CreateHook(HookEntry entry, int index, bool isInput)
        {
            GH_ClusterHook hook = isInput ? new GH_ClusterInputHook() : new GH_ClusterOutputHook();
            hook.CreateAttributes();
            hook.Attributes.Pivot = new PointF(
                isInput ? InputHooksPivotX : OutputHooksPivotX,
                HookSpacingY * index);
            ApplyEntry(hook, entry);
            return hook;
        }

        /// <summary>
        /// Instantiates every declared inner component, assigns synthetic pivots
        /// to declared hooks that carry none, wires the declared connections and
        /// patches matched hooks with their declared contract.
        /// </summary>
        private static GH_Document BuildInnerDocument(
            GhJsonComponent component,
            GhJsonDocument nested,
            ClusterSignature signature)
        {
            var ghDoc = new GH_Document();
            var idToObject = new Dictionary<int, IGH_DocumentObject>();
            var options = new DeserializationOptions
            {
                RegenerateInstanceGuids = true,
                SkipInvalidComponents = true,
            };

            foreach (var inner in nested.Components)
            {
                var diagnostics = new List<GhJsonOperationDiagnostic>();
                var obj = ComponentInstantiator.Create(inner, options, diagnostics);
                ForwardDiagnostics(component, inner, diagnostics);

                if (obj == null)
                {
                    Report(component, "cluster.inner-component",
                        $"Cluster content: component '{Describe(inner)}' could not be instantiated.");
                    continue;
                }

                AssignSyntheticPivot(inner, obj, signature);
                ghDoc.AddObject(obj, false);

                diagnostics = new List<GhJsonOperationDiagnostic>(ObjectHandlerOrchestrator.PostPlacement(inner, obj));
                ForwardDiagnostics(component, inner, diagnostics);

                if (inner.Id.HasValue)
                {
                    idToObject[inner.Id.Value] = obj;
                }
            }

            if (nested.Connections != null)
            {
                foreach (var connection in nested.Connections)
                {
                    WireInnerConnection(component, connection, idToObject);
                }
            }

            PatchHooks(component, ghDoc.ClusterInputHooks(), signature.Inputs, idToObject);
            PatchHooks(component, ghDoc.ClusterOutputHooks(), signature.Outputs, idToObject);
            return ghDoc;
        }

        /// <summary>
        /// When a declared hook component carries no pivot, assigns a synthetic
        /// position encoding the declaration order so the outer parameter
        /// sequence survives the pivot-based hook sort.
        /// </summary>
        private static void AssignSyntheticPivot(
            GhJsonComponent inner,
            IGH_DocumentObject obj,
            ClusterSignature signature)
        {
            if (inner.Pivot != null || !inner.Id.HasValue || obj.Attributes == null)
            {
                return;
            }

            var index = signature.Inputs.FindIndex(e => e.Id == inner.Id.Value);
            if (index >= 0 && obj is GH_ClusterInputHook)
            {
                obj.Attributes.Pivot = new PointF(InputHooksPivotX, HookSpacingY * index);
                return;
            }

            index = signature.Outputs.FindIndex(e => e.Id == inner.Id.Value);
            if (index >= 0 && obj is GH_ClusterOutputHook)
            {
                obj.Attributes.Pivot = new PointF(OutputHooksPivotX, HookSpacingY * index);
            }
        }

        /// <summary>
        /// Wires one inner connection through the shared endpoint resolution.
        /// Hook endpoints resolve to themselves (floating parameters), so
        /// <c>from</c> on an input hook and <c>to</c> on an output hook wire the
        /// hook into the inner graph exactly like a top-level document.
        /// </summary>
        private static void WireInnerConnection(
            GhJsonComponent component,
            GhJsonConnection connection,
            Dictionary<int, IGH_DocumentObject> idToObject)
        {
            if (!idToObject.TryGetValue(connection.From.Id, out var fromObj) ||
                !idToObject.TryGetValue(connection.To.Id, out var toObj))
            {
                Report(component, "cluster.inner-connection",
                    $"Cluster content: connection from 'id:{connection.From.Id}' to 'id:{connection.To.Id}' " +
                    "lost: endpoint component not placed.");
                return;
            }

            var sourceResolution = ConnectionHelper.TryResolveEndpointParam(fromObj, connection.From, input: false);
            var targetResolution = ConnectionHelper.TryResolveEndpointParam(toObj, connection.To, input: true);
            if (!sourceResolution.Resolved || !targetResolution.Resolved)
            {
                var reason = !sourceResolution.Resolved ? sourceResolution.Error : targetResolution.Error;
                Report(component, "cluster.inner-connection",
                    $"Cluster content: connection from '{fromObj.Name}' ({connection.From.ParamName}) " +
                    $"to '{toObj.Name}' ({connection.To.ParamName}) lost: {reason}");
                return;
            }

            var targetParam = targetResolution.Param!;
            var sourceParam = sourceResolution.Param!;
            if (!targetParam.Sources.Contains(sourceParam))
            {
                targetParam.AddSource(sourceParam);
            }
        }

        /// <summary>
        /// Patches the sorted hooks with the declared display contract. Matching
        /// is by declared <c>id</c> first, then by hook sort order for entries
        /// that carry no id or point at a component that is not a matching hook.
        /// </summary>
        private static void PatchHooks(
            GhJsonComponent component,
            IReadOnlyList<GH_ClusterHook> hooks,
            List<HookEntry> entries,
            Dictionary<int, IGH_DocumentObject>? idToObject)
        {
            var claimed = new HashSet<GH_ClusterHook>();
            var cursor = 0;

            foreach (var entry in entries)
            {
                GH_ClusterHook? hook = null;
                if (entry.Id.HasValue && idToObject != null &&
                    idToObject.TryGetValue(entry.Id.Value, out var declared))
                {
                    hook = declared as GH_ClusterHook;
                    if (hook == null)
                    {
                        Report(component, "cluster.hook-mismatch",
                            $"Cluster content: declared hook 'id:{entry.Id.Value}' resolves to " +
                            $"'{declared.Name}', not a cluster hook — falling back to hook order.");
                    }
                    else if (hooks.All(h => !ReferenceEquals(h, hook)))
                    {
                        Report(component, "cluster.hook-mismatch",
                            $"Cluster content: declared hook 'id:{entry.Id.Value}' is not part of the " +
                            "sorted hook set — falling back to hook order.");
                        hook = null;
                    }
                }

                if (hook == null)
                {
                    while (cursor < hooks.Count && claimed.Contains(hooks[cursor]))
                    {
                        cursor++;
                    }

                    if (cursor < hooks.Count)
                    {
                        hook = hooks[cursor++];
                    }
                }

                if (hook == null)
                {
                    Report(component, "cluster.hook-mismatch",
                        $"Cluster content: declared '{entry.Name}' has no matching hook — " +
                        "the declaration was ignored.");
                    continue;
                }

                claimed.Add(hook);
                ApplyEntry(hook, entry);
            }
        }

        /// <summary>
        /// Applies one declared entry to a hook: display contract lands on the
        /// persisted custom values so the produced outer parameter reports them.
        /// </summary>
        private static void ApplyEntry(GH_ClusterHook hook, HookEntry entry)
        {
            hook.CustomName = entry.Name ?? string.Empty;
            hook.CustomNickName = entry.NickName ?? string.Empty;
            hook.CustomDescription = entry.Description ?? string.Empty;
            if (entry.Access.HasValue)
            {
                hook.Access = entry.Access.Value;
            }
        }

        /// <summary>
        /// Applies the declared access modes to the produced outer parameters.
        /// Outer parameters do not inherit hook access — they duplicate the
        /// recipient/source parameter — so the declared contract is enforced
        /// after the wrap, in declaration order (the same hook sort order).
        /// </summary>
        private static void ApplyOuterAccess(GhJsonComponent component, GH_Cluster cluster, ClusterSignature signature)
        {
            ApplyOuterAccessSide(component, cluster.Params.Input, signature.Inputs, "input", cluster.Name);
            ApplyOuterAccessSide(component, cluster.Params.Output, signature.Outputs, "output", cluster.Name);
        }

        private static void ApplyOuterAccessSide(
            GhJsonComponent component,
            IList<IGH_Param> outerParams,
            List<HookEntry> entries,
            string side,
            string clusterName)
        {
            for (var i = 0; i < entries.Count && i < outerParams.Count; i++)
            {
                var entry = entries[i];
                if (entry.Access.HasValue)
                {
                    outerParams[i].Access = entry.Access.Value;
                }

                if (!string.IsNullOrEmpty(entry.Name))
                {
                    outerParams[i].Name = entry.Name;
                }

                if (!string.IsNullOrEmpty(entry.NickName))
                {
                    outerParams[i].NickName = entry.NickName;
                }

                if (!string.IsNullOrEmpty(entry.Description))
                {
                    outerParams[i].Description = entry.Description;
                }
            }
        }

        /// <summary>
        /// Verifies the produced outer parameters still match the declared
        /// signature counts; a divergence means hooks were lost or created
        /// unexpectedly and the downstream parameter binding would shift.
        /// </summary>
        private static void VerifySignature(GhJsonComponent component, GH_Cluster cluster, ClusterSignature signature)
        {
            if (signature.Inputs.Count != cluster.Params.Input.Count ||
                signature.Outputs.Count != cluster.Params.Output.Count)
            {
                Report(component, "cluster.signature-mismatch",
                    $"Component '{cluster.Name}' declares {signature.Inputs.Count} input(s) and " +
                    $"{signature.Outputs.Count} output(s) but exposes {cluster.Params.Input.Count}/" +
                    $"{cluster.Params.Output.Count}; declared connections to missing parameters will be dropped.");
            }
        }

        /// <summary>
        /// Re-emits diagnostics produced while building inner objects as findings
        /// on the outer cluster component, keeping the inner component name in
        /// the message so the location inside the embedded document is clear.
        /// </summary>
        private static void ForwardDiagnostics(
            GhJsonComponent component,
            GhJsonComponent inner,
            IEnumerable<GhJsonOperationDiagnostic> diagnostics)
        {
            foreach (var diagnostic in diagnostics)
            {
                Report(component, diagnostic.Severity, diagnostic.Code,
                    $"Cluster content [{Describe(inner)}]: {diagnostic.Message}");
            }
        }

        /// <summary>Describes an inner component for diagnostics.</summary>
        private static string Describe(GhJsonComponent inner)
        {
            return inner.Name ?? $"id:{inner.Id?.ToString() ?? "?"}";
        }

        private static void Report(GhJsonComponent component, string code, string message)
        {
            HandlerExecutionContext.Report(component, GhJsonDiagnosticSeverity.Warning, code, message);
        }

        private static void Report(GhJsonComponent component, GhJsonDiagnosticSeverity severity, string code, string message)
        {
            HandlerExecutionContext.Report(component, severity, code, message);
        }

        /// <summary>One declared <c>inputs</c>/<c>outputs</c> entry.</summary>
        private sealed class HookEntry
        {
            public int? Id { get; set; }

            public string? Name { get; set; }

            public string? NickName { get; set; }

            public string? Description { get; set; }

            public GH_ParamAccess? Access { get; set; }
        }

        /// <summary>The parsed <c>inputs</c>/<c>outputs</c> declaration.</summary>
        private sealed class ClusterSignature
        {
            public List<HookEntry> Inputs { get; } = new List<HookEntry>();

            public List<HookEntry> Outputs { get; } = new List<HookEntry>();

            /// <summary>
            /// Parses the signature arrays. Both must be arrays when present —
            /// a missing array degrades to an empty declaration while a
            /// non-array value rejects the whole payload (malformed input is
            /// rejected, never partially applied). Entries missing a usable
            /// <c>name</c> are skipped with a warning; the entry order is the
            /// outer parameter order.
            /// </summary>
            public static ClusterSignature? Parse(JObject payload, GhJsonComponent component, string clusterName)
            {
                var signature = new ClusterSignature();
                if (!ParseSide(payload["inputs"], signature.Inputs, "inputs", component, clusterName) ||
                    !ParseSide(payload["outputs"], signature.Outputs, "outputs", component, clusterName))
                {
                    return null;
                }

                return signature;
            }

            private static bool ParseSide(
                JToken? token,
                List<HookEntry> entries,
                string side,
                GhJsonComponent component,
                string clusterName)
            {
                if (token == null || token.Type == JTokenType.Null)
                {
                    return true;
                }

                if (token is not JArray array)
                {
                    Report(component, "cluster.invalid-state",
                        $"Component '{clusterName}' cluster state was not applied: '{side}' is not an array.");
                    return false;
                }

                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is not JObject entryObj)
                    {
                        Report(component, "cluster.invalid-state",
                            $"Component '{clusterName}' {side}[{i}] is not an object; entry ignored.");
                        continue;
                    }

                    var name = entryObj["name"] is JValue { Type: JTokenType.String } nameToken
                        ? nameToken.Value<string>()
                        : null;
                    if (string.IsNullOrEmpty(name))
                    {
                        Report(component, "cluster.invalid-state",
                            $"Component '{clusterName}' {side}[{i}] has no 'name'; entry ignored.");
                        continue;
                    }

                    var entry = new HookEntry { Name = name };
                    if (entryObj["id"] is JValue { Type: JTokenType.Integer } idToken)
                    {
                        entry.Id = idToken.Value<int>();
                    }

                    if (entryObj["nickName"] is JValue { Type: JTokenType.String } nickToken)
                    {
                        entry.NickName = nickToken.Value<string>();
                    }

                    if (entryObj["description"] is JValue { Type: JTokenType.String } descToken)
                    {
                        entry.Description = descToken.Value<string>();
                    }

                    if (entryObj["access"] is JValue { Type: JTokenType.String } accessToken &&
                        Enum.TryParse<GH_ParamAccess>(accessToken.Value<string>(), ignoreCase: true, out var access))
                    {
                        entry.Access = access;
                    }

                    entries.Add(entry);
                }

                return true;
            }
        }
    }
}
