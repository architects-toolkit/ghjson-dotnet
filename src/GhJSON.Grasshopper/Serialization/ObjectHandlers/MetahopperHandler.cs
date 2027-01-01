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
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using Grasshopper.Kernel;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the MetaHopper select-button component family — every
    /// <c>MetaHopper.MH_SelectButtonComponent</c> descendant (Bake Object, Get
    /// Selected Objects, Enable/Disable, Hide/Show, Move, Rename, Set Group,
    /// Set Panel, Set Scribble, Set Sketch, Expire Object, Label Groups, Best
    /// Practicizer, Control Wire Display). The family's only persisted state is
    /// the ordered list of canvas objects the component acts on, which the
    /// native archive stores as <c>Object[i]</c>/<c>ObjectCount</c>/
    /// <c>AllObjects</c> GUID items; under <c>metahopper.selection</c> they become the
    /// <c>selection</c> document-link list — component ids like connections,
    /// resolved post-placement.
    /// <para>
    /// MetaHopper is not a compile-time reference, so dispatch matches the
    /// <c>MetaHopper.MH_SelectButtonComponent</c> full type name in the
    /// base-type chain — the family covers future members automatically — and
    /// the persistent surface is resolved reflectively: the internal
    /// <c>ActiveObjects</c>/<c>InactiveObjects</c>/<c>guidList</c> fields and
    /// the optional <c>processGuids</c> processing hook.
    /// </para>
    /// <para>
    /// Restore mirrors the native <c>Read()</c> exactly: resolved objects'
    /// instance GUIDs are appended to <c>guidList</c> (the pending list
    /// <c>Read()</c> fills) and <c>processGuids</c> — the same pass
    /// <c>BeforeSolveInstance</c> invokes — resolves them into the active/
    /// inactive sets through the plugin's own <c>isValidObject</c> filtering.
    /// When the processing pass cannot run (no ping document yet), the filled
    /// list is processed lazily by the next solve, matching native behavior.
    /// </para>
    /// </summary>
    internal sealed class MetahopperHandler : IObjectHandler, IDocumentLinkHandler
    {
        /// <summary>The verified base-type name that marks the component family.</summary>
        internal const string SelectButtonBaseTypeName = "MetaHopper.MH_SelectButtonComponent";

        private static readonly Dictionary<Type, Surface?> SurfaceCache = new Dictionary<Type, Surface?>();

        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/metahopper.selection.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "metahopper.selection";

        /// <inheritdoc/>
        public Guid ComponentGuid => Guid.Empty;

        /// <inheritdoc/>
        public string? ComponentName => null;

        /// <inheritdoc/>
        /// <remarks>
        /// Matches any document object whose base-type chain contains
        /// <see cref="SelectButtonBaseTypeName"/> — the 15 shipped members of
        /// the family plus any future ones.
        /// </remarks>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            for (var type = obj?.GetType(); type != null; type = type.BaseType)
            {
                if (type.FullName == SelectButtonBaseTypeName)
                {
                    return true;
                }
            }

            return false;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Emits the native union — <c>ActiveObjects</c> first, then
        /// <c>InactiveObjects</c> — as GUID strings inside
        /// <c>selection</c>; <see cref="ConvertLinkGuidsToIds"/> rewrites them
        /// to component ids once capture assigns ids.
        /// </remarks>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            var surface = ResolveSurface(obj);
            if (surface == null)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "metahopper.unverified-surface",
                    $"Component '{obj?.Name}' matches the MetaHopper select-button family but its reflection surface does not match the verified contract; the selection was not captured.");
                return;
            }

            var selection = new JArray();
            var seen = new HashSet<Guid>();
            AppendGuids(selection, seen, surface.ActiveObjects.GetValue(obj) as IEnumerable);
            AppendGuids(selection, seen, surface.InactiveObjects.GetValue(obj) as IEnumerable);

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[this.ExtensionKey] = new JObject
            {
                ["selection"] = selection,
            };
        }

        /// <inheritdoc/>
        /// <remarks>
        /// The selection is applied entirely in the late
        /// <see cref="ApplyDocumentLinks"/> pass — the referenced objects must
        /// exist before their GUIDs can be queued.
        /// </remarks>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Rewrites <c>selection</c> GUID strings to numeric component ids;
        /// references outside the captured document are dropped with a
        /// capture warning — never left as raw GUIDs.
        /// </remarks>
        public void ConvertLinkGuidsToIds(GhJsonComponent component, IReadOnlyDictionary<Guid, int> guidToId)
        {
            if (component.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData))
            {
                return;
            }

            if (ExtensionPayload.ToJToken(extData) is not JObject payload ||
                payload["selection"] is not JArray selection)
            {
                return;
            }

            var dropped = 0;
            var ids = new JArray();
            foreach (var token in selection)
            {
                if (token is JValue { Type: JTokenType.String } text &&
                    Guid.TryParse(text.Value as string, out var guid) &&
                    guidToId.TryGetValue(guid, out var id))
                {
                    ids.Add(id);
                }
                else
                {
                    dropped++;
                }
            }

            payload["selection"] = ids;
            if (dropped > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "metahopper.unresolved-link",
                    $"Component '{component.Name}' references {dropped} selected object(s) outside the captured set; the link(s) were dropped.");
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Appends each resolved object's <see cref="GH_InstanceDescription.InstanceGuid"/>
        /// to the component's pending <c>guidList</c> — exactly what the native
        /// <c>Read()</c> does — then invokes <c>processGuids</c> when the
        /// method resolves. If the processing pass cannot run (off-document),
        /// the filled list is processed by the plugin's next
        /// <c>BeforeSolveInstance</c>, identical to the native lazy path.
        /// </remarks>
        public void ApplyDocumentLinks(GhJsonComponent component, IGH_DocumentObject obj, IReadOnlyDictionary<int, IGH_DocumentObject> idToObject)
        {
            if (component?.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData))
            {
                return;
            }

            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                return;
            }

            var surface = ResolveSurface(obj);
            if (surface == null || surface.GuidList.GetValue(obj) is not IList guidList)
            {
                return;
            }

            var dropped = 0;
            if (payload["selection"] is JArray selection)
            {
                foreach (var token in selection)
                {
                    if (token is JValue { Type: JTokenType.Integer } idToken &&
                        idToObject.TryGetValue((int)idToken.Value<long>(), out var target))
                    {
                        guidList.Add(target.InstanceGuid);
                    }
                    else
                    {
                        dropped++;
                    }
                }
            }

            if (surface.ProcessGuids != null)
            {
                try
                {
                    surface.ProcessGuids.Invoke(obj, null);
                }
                catch
                {
                    // The processing pass needs the ping document; when it is
                    // unavailable the queued guidList is resolved lazily by the
                    // plugin's own BeforeSolveInstance — matching native Read.
                }
            }

            if (dropped > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "metahopper.unresolved-link",
                    $"Component '{obj.Name}' skipped {dropped} selection link(s) that did not resolve to placed objects.");
            }
        }

        private static void AppendGuids(JArray selection, HashSet<Guid> seen, IEnumerable? objects)
        {
            if (objects == null)
            {
                return;
            }

            foreach (var item in objects)
            {
                if (item is IGH_InstanceDescription description && seen.Add(description.InstanceGuid))
                {
                    selection.Add(description.InstanceGuid.ToString());
                }
            }
        }

        // ─────────────────────────── reflection surface ───────────────────────────

        /// <summary>
        /// Resolves and caches the verified reflection surface for the concrete
        /// object type. Returns <see langword="null"/> on any mismatch — never
        /// partial.
        /// </summary>
        internal static Surface? ResolveSurface(IGH_DocumentObject obj)
        {
            var type = obj.GetType();
            lock (SurfaceCache)
            {
                if (SurfaceCache.TryGetValue(type, out var cached))
                {
                    return cached;
                }
            }

            var surface = BuildSurface(type);
            lock (SurfaceCache)
            {
                SurfaceCache[type] = surface;
            }

            return surface;
        }

        /// <summary>
        /// Builds the surface against a resolved type: the three selection
        /// fields (<c>ActiveObjects</c>/<c>InactiveObjects</c>/<c>guidList</c>)
        /// are internal on <c>MH_SelectButtonComponent</c>, so the search walks
        /// the base-type chain — <c>GetField</c> with
        /// <see cref="BindingFlags.NonPublic"/> does not see inherited
        /// non-public members. <c>processGuids</c> is optional: the lazy
        /// <c>BeforeSolveInstance</c> path covers its absence. Internal for
        /// tests, which exercise it on a stand-in mirroring the real shape.
        /// </summary>
        internal static Surface? BuildSurface(Type type)
        {
            var active = FindInheritedField(type, "ActiveObjects");
            var inactive = FindInheritedField(type, "InactiveObjects");
            var guidList = FindInheritedField(type, "guidList");

            if (active == null || active.FieldType != typeof(List<IGH_ActiveObject>) ||
                inactive == null || inactive.FieldType != typeof(List<IGH_DocumentObject>) ||
                guidList == null || guidList.FieldType != typeof(List<Guid>))
            {
                return null;
            }

            return new Surface(active, inactive, guidList, FindInheritedMethod(type, "processGuids"));
        }

        private static FieldInfo? FindInheritedField(Type type, string name)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                var field = current.GetField(
                    name,
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
                if (field != null)
                {
                    return field;
                }
            }

            return null;
        }

        private static MethodInfo? FindInheritedMethod(Type type, string name)
        {
            for (var current = type; current != null; current = current.BaseType)
            {
                var method = current.GetMethod(
                    name,
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (method != null && method.GetParameters().Length == 0 && method.ReturnType == typeof(void))
                {
                    return method;
                }
            }

            return null;
        }

        /// <summary>The verified MetaHopper select-button member surface.</summary>
        internal sealed class Surface
        {
            internal Surface(FieldInfo activeObjects, FieldInfo inactiveObjects, FieldInfo guidList, MethodInfo? processGuids)
            {
                this.ActiveObjects = activeObjects;
                this.InactiveObjects = inactiveObjects;
                this.GuidList = guidList;
                this.ProcessGuids = processGuids;
            }

            internal FieldInfo ActiveObjects { get; }

            internal FieldInfo InactiveObjects { get; }

            internal FieldInfo GuidList { get; }

            internal MethodInfo? ProcessGuids { get; }
        }
    }
}
