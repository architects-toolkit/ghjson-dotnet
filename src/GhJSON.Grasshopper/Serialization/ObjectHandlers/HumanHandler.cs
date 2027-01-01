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
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the third-party Human plugin's own value-list parameter
    /// objects (human.gha): <c>Human.GH_ValueList</c> and the deprecated
    /// <c>Human.Deprecated.GH_ValueList_old</c>. Both are
    /// <c>GH_Param&lt;IGH_Goo&gt;</c> descendants whose persisted state is the
    /// list mode plus the ordered item list — the same conceptual surface as
    /// the native Value List (<c>gh.valuelist</c>), on plugin-owned types.
    /// <para>
    /// The current variant persists <c>ListMode</c> (a
    /// <see cref="GH_ValueListMode"/> int) plus one <c>ListItem</c> chunk per
    /// entry (<c>Name</c>/<c>Expression</c>/<c>Selected</c>) inside
    /// <c>m_userItems</c>, a <c>List&lt;GH_ValueListItem&gt;</c> — the item type
    /// is the shared SDK type, so capture and rebuild use the compile-time
    /// <see cref="GH_ValueListItem"/> surface.
    /// </para>
    /// <para>
    /// The deprecated variant persists <c>UIMode</c>, <c>ListIndex</c>
    /// (single-selection index into <c>m_values</c>) and <c>ListItem</c> chunks
    /// of the plugin-internal <c>AH_ValueListItem</c> type — resolved
    /// reflectively by shape ((string, string) ctor plus
    /// <c>Name</c>/<c>Expression</c> getters) because Human is not a
    /// compile-time reference.
    /// </para>
    /// <para>
    /// Every other Human component with persisted state rides late-bound
    /// <c>gh.generic.state</c> contracts — this extension is exclusively for
    /// the two value-list parameter types.
    /// </para>
    /// </summary>
    internal sealed class HumanHandler : IObjectHandler
    {
        /// <summary>The verified full type name of the current value-list variant.</summary>
        internal const string ValueListTypeName = "Human.GH_ValueList";

        /// <summary>The verified full type name of the deprecated value-list variant.</summary>
        internal const string ValueListOldTypeName = "Human.Deprecated.GH_ValueList_old";

        private static readonly Dictionary<Type, Surface?> SurfaceCache = new Dictionary<Type, Surface?>();

        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/human.valuelist.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "human.valuelist";

        /// <inheritdoc/>
        public Guid ComponentGuid => Guid.Empty;

        /// <inheritdoc/>
        public string? ComponentName => null;

        /// <inheritdoc/>
        /// <remarks>
        /// Matches the two verified Human value-list type names through the
        /// base-type chain so future subclasses are covered automatically.
        /// </remarks>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            for (var type = obj?.GetType(); type != null; type = type.BaseType)
            {
                if (type.FullName == ValueListTypeName || type.FullName == ValueListOldTypeName)
                {
                    return true;
                }
            }

            return false;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Emits <c>listMode</c> (enum name), the ordered <c>items</c> with
        /// <c>name</c>/<c>expression</c> — plus per-item <c>selected</c> on the
        /// current variant — and <c>selectedIndex</c> for the deprecated
        /// variant's single <c>ListIndex</c> selection.
        /// </remarks>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            var surface = ResolveSurface(obj);
            if (surface == null)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "human.unverified-surface",
                    $"Component '{obj?.Name}' matches a Human value-list type but its reflection surface does not match the verified contract; the list state was not captured.");
                return;
            }

            var items = new JArray();
            if (surface.Items.GetValue(obj) is IEnumerable list)
            {
                foreach (var item in list)
                {
                    if (item == null)
                    {
                        continue;
                    }

                    var entry = new JObject
                    {
                        ["name"] = surface.ItemName?.GetValue(item) as string ?? string.Empty,
                        ["expression"] = surface.ItemExpression?.GetValue(item) as string ?? string.Empty,
                    };
                    if (surface.ItemSelected != null)
                    {
                        entry["selected"] = surface.ItemSelected.GetValue(item) as bool? == true;
                    }

                    items.Add(entry);
                }
            }

            var payload = new JObject
            {
                ["listMode"] = surface.Mode.GetValue(obj)?.ToString(),
                ["items"] = items,
            };
            if (surface.Index != null)
            {
                payload["selectedIndex"] = surface.Index.GetValue(obj) as int? ?? -1;
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[this.ExtensionKey] = payload;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Restore mirrors each type's native <c>Read()</c>: the current
        /// variant assigns <c>ListMode</c>, clears <c>m_userItems</c> and
        /// appends rebuilt <see cref="GH_ValueListItem"/> objects with
        /// <c>Selected</c> applied; the deprecated variant assigns
        /// <c>UIMode</c> and <c>m_index</c>, clears <c>m_values</c> and appends
        /// reflectively constructed <c>AH_ValueListItem</c> objects. The list
        /// mode must parse and the payload must be well-formed before any
        /// mutation — malformed payloads report <c>human.invalid-state</c>
        /// and leave live state untouched; individual malformed items are
        /// skipped with the same diagnostic.
        /// </remarks>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (component?.ComponentState?.Extensions == null || obj == null)
            {
                return;
            }

            if (!component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData))
            {
                return;
            }

            var surface = ResolveSurface(obj);
            if (surface == null)
            {
                return;
            }

            if (ExtensionPayload.ToJToken(extData) is not JObject payload ||
                payload["items"] is not JArray items ||
                !Enum.TryParse<GH_ValueListMode>(payload["listMode"]?.Value<string>(), ignoreCase: true, out var mode))
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "human.invalid-state",
                    $"Component '{obj.Name}' has a malformed human.valuelist payload (missing items list or unknown listMode); the list state was not applied.");
                return;
            }

            // Parse and validate every item before mutating live state — the
            // extension applies atomically even though the native Read is not.
            var parsed = new List<(string Name, string Expression, bool Selected)>(items.Count);
            var skipped = 0;
            foreach (var token in items)
            {
                if (token is not JObject entry ||
                    entry["name"]?.Type != JTokenType.String ||
                    entry["expression"]?.Type != JTokenType.String)
                {
                    skipped++;
                    continue;
                }

                parsed.Add((
                    entry["name"]!.Value<string>()!,
                    entry["expression"]!.Value<string>()!,
                    entry["selected"]?.Type == JTokenType.Boolean && entry["selected"]!.Value<bool>()));
            }

            surface.Mode.SetValue(obj, mode);
            if (surface.Index != null &&
                payload["selectedIndex"]?.Type == JTokenType.Integer)
            {
                surface.Index.SetValue(obj, (int)payload["selectedIndex"]!.Value<long>());
            }

            if (surface.Items.GetValue(obj) is IList list)
            {
                list.Clear();
                foreach (var (name, expression, selected) in parsed)
                {
                    var item = surface.CreateItem(name, expression);
                    if (item == null)
                    {
                        skipped++;
                        continue;
                    }

                    if (surface.ItemSelected != null)
                    {
                        surface.ItemSelected.SetValue(item, selected);
                    }

                    list.Add(item);
                }
            }

            if (skipped > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "human.invalid-state",
                    $"Component '{obj.Name}' skipped {skipped} malformed human.valuelist item(s); valid items were applied.");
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
        /// Builds the surface against a resolved type. The current variant is
        /// verified by the <c>ListMode</c> property plus the
        /// <c>m_userItems</c> <c>List&lt;GH_ValueListItem&gt;</c> field (item
        /// surface is the compile-time SDK type); the deprecated variant by
        /// <c>UIMode</c>, the <c>m_index</c> int field and the
        /// <c>m_values</c> <c>List&lt;T&gt;</c> field whose element type must
        /// expose the <c>AH_ValueListItem</c> shape ((string, string) ctor,
        /// <c>Name</c>/<c>Expression</c> string getters). Internal for tests,
        /// which exercise it on stand-ins mirroring the real shapes.
        /// </summary>
        internal static Surface? BuildSurface(Type type)
        {
            // Current variant: ListMode property + m_userItems List<GH_ValueListItem>.
            var listMode = type.GetProperty("ListMode", BindingFlags.Public | BindingFlags.Instance);
            var userItems = FindInheritedField(type, "m_userItems");
            var itemName = typeof(GH_ValueListItem).GetProperty("Name");
            var itemExpression = typeof(GH_ValueListItem).GetProperty("Expression");
            var itemSelected = typeof(GH_ValueListItem).GetProperty("Selected");
            if (listMode != null && listMode.PropertyType == typeof(GH_ValueListMode) &&
                listMode.CanRead && listMode.GetSetMethod() != null &&
                userItems != null && userItems.FieldType == typeof(List<GH_ValueListItem>) &&
                itemName != null && itemName.CanRead && itemName.PropertyType == typeof(string) &&
                itemExpression != null && itemExpression.CanRead && itemExpression.PropertyType == typeof(string) &&
                itemSelected != null && itemSelected.CanWrite && itemSelected.PropertyType == typeof(bool))
            {
                return new Surface(
                    listMode,
                    index: null,
                    userItems,
                    itemName,
                    itemExpression,
                    itemSelected,
                    createItem: (name, expression) => new GH_ValueListItem(name, expression));
            }

            // Deprecated variant: UIMode property + m_index field + m_values List<AH_ValueListItem>.
            var uiMode = type.GetProperty("UIMode", BindingFlags.Public | BindingFlags.Instance);
            var index = FindInheritedField(type, "m_index");
            var values = FindInheritedField(type, "m_values");
            if (uiMode != null && uiMode.PropertyType == typeof(GH_ValueListMode) &&
                uiMode.CanRead && uiMode.GetSetMethod() != null &&
                index != null && index.FieldType == typeof(int) &&
                values != null && values.FieldType.IsGenericType &&
                values.FieldType.GetGenericTypeDefinition() == typeof(List<>))
            {
                var itemType = values.FieldType.GetGenericArguments()[0];
                var ctor = itemType.GetConstructor(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                    binder: null,
                    types: new[] { typeof(string), typeof(string) },
                    modifiers: null);
                var nameProp = itemType.GetProperty("Name", BindingFlags.Public | BindingFlags.Instance);
                var expressionProp = itemType.GetProperty("Expression", BindingFlags.Public | BindingFlags.Instance);
                if (ctor != null &&
                    nameProp != null && nameProp.CanRead && nameProp.PropertyType == typeof(string) &&
                    expressionProp != null && expressionProp.CanRead && expressionProp.PropertyType == typeof(string))
                {
                    return new Surface(
                        uiMode,
                        index,
                        values,
                        itemName: nameProp,
                        itemExpression: expressionProp,
                        itemSelected: null,
                        createItem: (name, expression) => ctor.Invoke(new object?[] { name, expression }));
                }
            }

            return null;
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

        /// <summary>The verified Human value-list member surface.</summary>
        internal sealed class Surface
        {
            internal Surface(
                PropertyInfo mode,
                FieldInfo? index,
                FieldInfo items,
                PropertyInfo? itemName,
                PropertyInfo? itemExpression,
                PropertyInfo? itemSelected,
                Func<string, string, object?> createItem)
            {
                this.Mode = mode;
                this.Index = index;
                this.Items = items;
                this.ItemName = itemName;
                this.ItemExpression = itemExpression;
                this.ItemSelected = itemSelected;
                this.CreateItem = createItem;
            }

            /// <summary>The <c>ListMode</c>/<c>UIMode</c> enum property.</summary>
            internal PropertyInfo Mode { get; }

            /// <summary>The deprecated variant's <c>m_index</c> selection field (null on the current variant).</summary>
            internal FieldInfo? Index { get; }

            /// <summary>The <c>m_userItems</c>/<c>m_values</c> item list field.</summary>
            internal FieldInfo Items { get; }

            internal PropertyInfo? ItemName { get; }

            internal PropertyInfo? ItemExpression { get; }

            /// <summary>The per-item <c>Selected</c> flag (null on the deprecated variant).</summary>
            internal PropertyInfo? ItemSelected { get; }

            /// <summary>Builds one item — typed for the current variant, reflective for the deprecated one.</summary>
            internal Func<string, string, object?> CreateItem { get; }
        }
    }
}
