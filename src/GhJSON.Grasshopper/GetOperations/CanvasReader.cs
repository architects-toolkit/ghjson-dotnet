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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Serialization;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;

namespace GhJSON.Grasshopper.GetOperations
{
    /// <summary>
    /// Reads objects from the Grasshopper canvas and converts them to GhJSON format.
    /// </summary>
    internal static class CanvasReader
    {
        /// <summary>
        /// Gets all objects from the current Grasshopper document.
        /// </summary>
        /// <param name="options">Get options.</param>
        /// <returns>A GhJSON document containing the objects.</returns>
        public static GhJsonDocument GetAll(GetOptions? options = null)
        {
            var doc = GetActiveDocument();
            if (doc == null)
            {
                return GhJSON.Core.GhJson.CreateDocumentBuilder().Build();
            }

            return GetFromDocument(doc, options);
        }

        /// <summary>
        /// Gets selected objects from the current Grasshopper document.
        /// </summary>
        /// <returns>A GhJSON document containing the selected objects.</returns>
        public static GhJsonDocument GetSelected()
        {
            var options = new GetOptions { SelectedOnly = true };
            return GetAll(options);
        }

        /// <summary>
        /// Gets objects by their GUIDs.
        /// </summary>
        /// <param name="guids">The GUIDs of objects to get.</param>
        /// <returns>A GhJSON document containing the specified objects.</returns>
        public static GhJsonDocument GetByGuids(IEnumerable<Guid> guids)
        {
            var doc = GetActiveDocument();
            if (doc == null)
            {
                return GhJSON.Core.GhJson.CreateDocumentBuilder().Build();
            }

            var guidSet = new HashSet<Guid>(guids);
            var objects = doc.Objects.Where(obj => guidSet.Contains(obj.InstanceGuid)).ToList();

            return CreateDocument(objects, new GetOptions());
        }

        /// <summary>
        /// Gets the active Grasshopper document, swallowing any access exceptions.
        /// </summary>
        /// <returns>The active document, or null if none is available.</returns>
        internal static GH_Document? GetActiveDocument()
        {
            try
            {
                return Instances.ActiveCanvas?.Document;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// The extension key emitted by <see cref="GenericStateHandler"/>.
        /// Generic state is a best-effort capture: a component carrying only this
        /// extension is still flagged as thin by the coverage audit.
        /// </summary>
        private const string GenericStateExtensionKey = "gh.generic.state";

        /// <summary>
        /// Extension keys owned by registered handlers other than the generic
        /// state handler. Their presence marks a component as covered by a
        /// dedicated serialization contract.
        /// </summary>
        private static HashSet<string> SpecializedExtensionKeys =>
            new HashSet<string>(
                ObjectHandlerRegistry.GetAll()
                    .Select(h => h.ExtensionKey)
                    .Where(k => !string.IsNullOrEmpty(k) && k != GenericStateExtensionKey)
                    .Select(k => k!),
                StringComparer.Ordinal);

        /// <summary>
        /// Finds a canvas object by its instance GUID.
        /// </summary>
        /// <param name="doc">The Grasshopper document to search.</param>
        /// <param name="guid">The instance GUID to match.</param>
        /// <returns>The matching object, or null if not found.</returns>
        internal static IGH_DocumentObject? FindObject(GH_Document doc, Guid guid)
        {
            return doc.Objects.FirstOrDefault(o => o.InstanceGuid == guid);
        }

        private static GhJsonDocument GetFromDocument(GH_Document doc, GetOptions? options)
        {
            options ??= GetOptions.Default;

            var objects = options.SelectedOnly
                ? doc.SelectedObjects().ToList()
                : doc.Objects.ToList();

#if DEBUG
            Debug.WriteLine($"[CanvasReader.GetFromDocument] SelectedOnly={options.SelectedOnly}, Objects={objects.Count}");
#endif

            return CreateDocument(objects, options, doc);
        }

        /// <summary>
        /// Captures the given objects into a GhJSON document plus the typed
        /// per-component coverage classification produced during the same pass.
        /// </summary>
        /// <param name="objects">The live objects to serialize.</param>
        /// <param name="options">Capture options.</param>
        /// <param name="ghDocument">Optional owning document for metadata/group discovery.</param>
        /// <returns>The capture result: document plus per-component coverage.</returns>
        internal static GhJsonCaptureResult CaptureObjects(List<IGH_DocumentObject> objects, GetOptions options, GH_Document? ghDocument = null)
        {
            var builder = GhJSON.Core.GhJson.CreateDocumentBuilder();

            // Filter out groups for separate handling
            var components = objects.Where(obj => !(obj is GH_Group)).ToList();
            var groups = objects.OfType<GH_Group>().ToList();

#if DEBUG
            Debug.WriteLine($"[CanvasReader.CreateDocument] Components={components.Count}, Groups={groups.Count}, IncludeConnections={options.IncludeConnections}");
#endif

            // Create ID mappings
            var guidToId = new Dictionary<Guid, int>();
            var nextId = 1;
            var coverageIssues = new List<GhJsonCaptureIssue>();

            // Serialize components
            foreach (var obj in components)
            {
                var component = ObjectHandlerOrchestrator.Serialize(obj, options);
                component.Id = nextId;
                guidToId[obj.InstanceGuid] = nextId;
                nextId++;

                // Classify coverage once, centrally, while the live object is
                // available: dedicated handler evidence marks Dedicated; generic
                // state alone is Partial; a non-Grasshopper object without any
                // extension is advisory Uncovered; everything else is NotAssessed.
                var coverage = ClassifyCoverage(obj, component);
                coverageIssues.Add(new GhJsonCaptureIssue(
                    component.Id.Value,
                    obj.Name,
                    obj.GetType().Assembly.GetName().Name,
                    coverage));

                builder = builder.AddComponent(component);
            }

#if DEBUG
            Debug.WriteLine($"[CanvasReader.CreateDocument] Serialized {components.Count} components");
#endif

            // Post-process document links (SmartHopper selectedObjects, solver
            // genome/fitness references, …) from GUIDs to numeric component IDs
            ObjectHandlerOrchestrator.ConvertDocumentLinkGuids(
                builder.Components?.ToList() ?? new List<GhJsonComponent>(),
                guidToId);

            // Extract connections
            List<GhJsonConnection>? extractedConnections = null;
            if (options.IncludeConnections)
            {
                extractedConnections = ExtractConnections(components, guidToId);
#if DEBUG
                Debug.WriteLine($"[CanvasReader.CreateDocument] Extracted {extractedConnections.Count} connections");
#endif
                builder = builder.AddConnections(extractedConnections);
            }

            // Extract groups — include any groups whose members overlap with serialized components,
            // even if the group itself was not in the original object list.
            List<GhJsonGroup>? extractedGroups = null;
            if (options.IncludeGroups)
            {
                var effectiveGroups = groups;
                if (!effectiveGroups.Any())
                {
                    // Auto-discover groups from the active document that contain serialized components
                    var doc = ghDocument ?? GetActiveDocument();
                    if (doc != null)
                    {
                        effectiveGroups = doc.Objects
                            .OfType<GH_Group>()
                            .Where(g => g.ObjectIDs.Any(id => guidToId.ContainsKey(id)))
                            .ToList();
#if DEBUG
                        if (effectiveGroups.Any())
                        {
                            Debug.WriteLine($"[CanvasReader.CreateDocument] Auto-discovered {effectiveGroups.Count} groups from active document");
                        }
#endif
                    }
                }

                if (effectiveGroups.Any())
                {
                    extractedGroups = ExtractGroups(effectiveGroups, guidToId, ref nextId);
                    builder = builder.AddGroups(extractedGroups);
                }
            }

            // Generate metadata when requested (after connections/groups so counts are available)
            if (options.IncludeMetadata)
            {
                builder = builder.WithMetadata(MetadataBuilder.Build(
                    components,
                    extractedConnections,
                    extractedGroups,
                    ghDocument,
                    options));
            }

            var fullDocument = builder.Build();

            // Apply pagination after the full document has been serialized.
            // This keeps IDs stable and ensures the caller receives only the requested page.
            // GetOptions uses one-based pages; SegmentDocument expects zero-based.
            var document = fullDocument;
            if (options.PageSize.HasValue && options.PageSize.Value > 0)
            {
                var oneBasedPage = options.Page ?? 1;
                var zeroBasedPage = Math.Max(0, oneBasedPage - 1);
                document = GhJSON.Core.GhJson.SegmentDocument(
                    fullDocument,
                    zeroBasedPage,
                    options.PageSize.Value,
                    options.IncludeMetadata);
                var returnedIds = document.Components.Select(c => c.Id).ToHashSet();
                coverageIssues.RemoveAll(issue => !returnedIds.Contains(issue.ComponentId));
            }

            return new GhJsonCaptureResult(document, coverageIssues.AsReadOnly());
        }

        /// <summary>
        /// Creates a GhJSON document from the given objects, discarding the
        /// typed coverage classification. Kept for callers that only need the
        /// document; coverage-aware consumers use <see cref="CaptureObjects"/>.
        /// </summary>
        internal static GhJsonDocument CreateDocument(List<IGH_DocumentObject> objects, GetOptions options, GH_Document? ghDocument = null)
        {
            return CaptureObjects(objects, options, ghDocument).Document;
        }

        /// <summary>
        /// Classifies how completely a live object's state was captured, once,
        /// while serializing. A specialized handler extension is Dedicated
        /// evidence (not a completeness guarantee); <c>gh.generic.state</c>
        /// alone is Partial; an object from a non-Grasshopper assembly with no
        /// extension is advisory Uncovered (heuristic — absence of evidence is
        /// not proof of loss); everything else is NotAssessed.
        /// </summary>
        private static SerializationCoverage ClassifyCoverage(IGH_DocumentObject obj, GhJsonComponent component)
        {
            var extensionKeys = component.ComponentState?.Extensions?.Keys;
            bool hasSpecializedHandler =
                extensionKeys != null && SpecializedExtensionKeys.Any(extensionKeys.Contains);
            bool hasGenericStateOnly =
                !hasSpecializedHandler &&
                extensionKeys != null &&
                extensionKeys.Contains(GenericStateExtensionKey);

            if (hasSpecializedHandler)
            {
                return SerializationCoverage.Dedicated;
            }

            if (hasGenericStateOnly)
            {
                component.Warnings ??= new List<string>();
                component.Warnings.Add(
                    $"Component '{obj.Name}' was serialized with generic state capture only. " +
                    "Registered members restore exactly; unregistered custom state is not captured.");
                return SerializationCoverage.Partial;
            }

            var objType = obj.GetType();
            if (objType.Assembly != typeof(IGH_DocumentObject).Assembly &&
                !(obj is GH_Group) &&
                DeclaresCustomSerialization(objType))
            {
                component.Warnings ??= new List<string>();
                component.Warnings.Add(
                    $"Component '{obj.Name}' from '{objType.Assembly.GetName().Name}' " +
                    "was serialized without a specialized handler. Custom state may be missing.");
                return SerializationCoverage.Uncovered;
            }

            return SerializationCoverage.NotAssessed;
        }

        /// <summary>
        /// Determines whether the object or any base type below the
        /// Grasshopper assembly declares its own <c>Write</c>/<c>Read</c>
        /// override — evidence that plugin-specific persistent state exists
        /// which the baseline capture does not cover. Grasshopper's own base
        /// implementations do not count.
        /// </summary>
        private static bool DeclaresCustomSerialization(Type type)
        {
            var ghAssembly = typeof(IGH_DocumentObject).Assembly;
            for (var t = type; t != null && t != typeof(object); t = t.BaseType)
            {
                if (t.Assembly == ghAssembly)
                {
                    break;
                }

                const BindingFlags flags =
                    BindingFlags.Instance | BindingFlags.NonPublic |
                    BindingFlags.Public | BindingFlags.DeclaredOnly;
                if (t.GetMethod("Write", flags) != null || t.GetMethod("Read", flags) != null)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Extracts the document wiring between serialized objects.
        /// </summary>
        /// <remarks>
        /// Multi-source wire order is semantic — Grasshopper merges a
        /// parameter's sources in <see cref="IGH_Param.Sources"/> order — so
        /// the emitted list is ordered by destination endpoint
        /// (<c>to.id</c>, <c>to.paramIndex</c>) and, within each destination,
        /// by the source's index inside that parameter's Sources list.
        /// <see cref="IGH_Param.AddSource(IGH_Param)"/> appends, so consumers
        /// replaying connections in document order rebuild the same order.
        /// </remarks>
        internal static List<GhJsonConnection> ExtractConnections(
            List<IGH_DocumentObject> objects,
            Dictionary<Guid, int> guidToId)
        {
            var connections = new List<GhJsonConnection>();
            var sourceOrders = new List<int>();
            var processedConnections = new HashSet<string>();

            // Map each destination-capable parameter to its owning document
            // object. This avoids IGH_Param.Attributes — which is null until
            // CreateAttributes runs — so extraction also works for objects
            // that have not been added to a document.
            var recipientOwners = new Dictionary<IGH_Param, IGH_DocumentObject>();
            foreach (var obj in objects)
            {
                if (obj is IGH_Component inputComp)
                {
                    foreach (var input in inputComp.Params.Input)
                    {
                        recipientOwners[input] = inputComp;
                    }
                }
                else if (obj is IGH_Param floatingParam)
                {
                    recipientOwners[floatingParam] = floatingParam;
                }
            }

            foreach (var obj in objects)
            {
                IList<IGH_Param>? outputParams = null;

                if (obj is IGH_Component comp)
                {
                    outputParams = comp.Params.Output;
                }
                else if (obj is IGH_Param param)
                {
                    // Floating parameters have their own recipients
                    outputParams = new List<IGH_Param> { param };
                }

                if (outputParams == null)
                {
                    continue;
                }

                foreach (var output in outputParams)
                {
                    if (!guidToId.TryGetValue(obj.InstanceGuid, out var fromId))
                    {
                        continue;
                    }

                    var fromIndex = outputParams.IndexOf(output);

                    foreach (var recipient in output.Recipients)
                    {
                        if (!recipientOwners.TryGetValue(recipient, out var recipientOwner))
                        {
                            continue;
                        }

                        if (!guidToId.TryGetValue(recipientOwner.InstanceGuid, out var toId))
                        {
                            continue;
                        }

                        var toIndex = GetParameterIndex(recipientOwner, recipient, isInput: true);

                        // Create connection key to avoid duplicates
                        var connKey = $"{fromId}:{fromIndex}-{toId}:{toIndex}";
                        if (!processedConnections.Add(connKey))
                        {
                            continue;
                        }

                        connections.Add(new GhJsonConnection
                        {
                            From = new GhJsonConnectionEndpoint
                            {
                                Id = fromId,
                                ParamName = output.Name,
                                ParamIndex = fromIndex
                            },
                            To = new GhJsonConnectionEndpoint
                            {
                                Id = toId,
                                ParamName = recipient.Name,
                                ParamIndex = toIndex
                            }
                        });
                        sourceOrders.Add(SourceIndexOf(recipient, output));
                    }
                }
            }

            return OrderByDestinationSourceOrder(connections, sourceOrders);
        }

        /// <summary>
        /// The position of <paramref name="source"/> inside the destination
        /// parameter's <see cref="IGH_Param.Sources"/> list, or -1 when it
        /// cannot be determined. Drives <see cref="OrderByDestinationSourceOrder"/>.
        /// </summary>
        private static int SourceIndexOf(IGH_Param destination, IGH_Param source)
        {
            try
            {
                return destination.Sources?.IndexOf(source) ?? -1;
            }
            catch
            {
                return -1;
            }
        }

        /// <summary>
        /// Orders connections by destination endpoint so all wires into one
        /// parameter are contiguous and in the destination's Sources order.
        /// Entries with an unknown source order sort last within their group,
        /// keeping extraction order between themselves (the sort is stable).
        /// </summary>
        /// <param name="connections">Connections in extraction order.</param>
        /// <param name="sourceOrders">
        /// Per-connection source index produced by <see cref="SourceIndexOf"/>,
        /// aligned by position with <paramref name="connections"/>.
        /// </param>
        internal static List<GhJsonConnection> OrderByDestinationSourceOrder(
            List<GhJsonConnection> connections,
            List<int> sourceOrders)
        {
            if (connections.Count <= 1)
            {
                return connections;
            }

            var order = Enumerable.Range(0, connections.Count)
                .OrderBy(i => connections[i].To.Id)
                .ThenBy(i => connections[i].To.ParamIndex ?? int.MaxValue)
                .ThenBy(i => sourceOrders[i] < 0 ? int.MaxValue : sourceOrders[i])
                .ThenBy(i => connections[i].From.Id)
                .ThenBy(i => connections[i].From.ParamIndex ?? int.MaxValue)
                .ToList();

            return order.Select(i => connections[i]).ToList();
        }

        private static int GetParameterIndex(IGH_DocumentObject obj, IGH_Param param, bool isInput)
        {
            if (obj is IGH_Component comp)
            {
                var list = isInput ? comp.Params.Input : comp.Params.Output;
                return list.IndexOf(param);
            }

            return 0;
        }

        private static List<GhJsonGroup> ExtractGroups(
            List<GH_Group> groups,
            Dictionary<Guid, int> guidToId,
            ref int nextId)
        {
            var result = new List<GhJsonGroup>();

            foreach (var group in groups)
            {
                var members = new List<int>();

                foreach (var memberGuid in group.ObjectIDs)
                {
                    if (guidToId.TryGetValue(memberGuid, out var memberId))
                    {
                        members.Add(memberId);
                    }
                }

                if (members.Count == 0)
                {
                    continue;
                }

                result.Add(new GhJsonGroup
                {
                    Id = nextId++,
                    InstanceGuid = group.InstanceGuid,
                    Name = group.NickName,
                    Color = $"argb:{group.Colour.A},{group.Colour.R},{group.Colour.G},{group.Colour.B}",
                    Members = members
                });
            }

            return result;
        }
    }
}
