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
using GH_IO.Serialization;
using GH_IO.Types;
using Grasshopper.Kernel;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the Urbano urban-analytics plugin (an obfuscated .NET
    /// assembly — member names are obfuscation artifacts of the installed
    /// build, so the persistent surface is verified by field <em>shape</em>).
    /// Captures two surfaces under <c>urbano.state</c>:
    /// <list type="bullet">
    /// <item><description>
    /// <c>items</c> — the top-level archive string items the component's own
    /// <c>Write()</c> emits (<c>Persona</c> on <c>ADPAbstractComponent</c>
    /// descendants, <c>AmenityCapacityData</c> on <c>AmenityCapacityComponent</c>).
    /// Restore feeds exactly these items back through the native
    /// <c>Read()</c>, overlaid on the object's own live archive (see
    /// <see cref="ArchiveChunkProjection.SeedReplayChunk"/>) — the
    /// component's <c>TryGet</c> semantics leave every other field
    /// (NickName, parameters, etc.) untouched. The whitelist also prevents
    /// a crafted payload from injecting standard fields through the replay.
    /// </description></item>
    /// <item><description>
    /// <c>parameters</c> — the custom <c>Value</c> item Urbano input
    /// parameters persist, keyed by parameter name. A comma-separated list of
    /// selected option keys marks a multi-select param (restored onto its
    /// <c>Dictionary&lt;string,bool&gt;</c> option field, whole-set replace);
    /// a boolean marks a toggle param (restored onto its <c>Boolean</c>
    /// field, the adjacent <c>Action&lt;bool&gt;</c> callback invoked when
    /// present — mirroring the native <c>Read()</c>).
    /// </description></item>
    /// </list>
    /// </summary>
    internal sealed class UrbanoHandler : IObjectHandler
    {
        /// <summary>The verified assembly name of the Urbano plugin.</summary>
        internal const string UrbanoAssemblyName = "Urbano";

        /// <summary>
        /// The verified top-level archive items Urbano components persist —
        /// the only keys <c>items</c> may carry back into a native
        /// <c>Read()</c>.
        /// </summary>
        private static readonly HashSet<string> ComponentItemWhitelist = new HashSet<string>(StringComparer.Ordinal)
        {
            "Persona",
            "AmenityCapacityData",
        };

        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/urbano.state.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "urbano.state";

        /// <inheritdoc/>
        public Guid ComponentGuid => Guid.Empty;

        /// <inheritdoc/>
        public string? ComponentName => null;

        /// <inheritdoc/>
        /// <remarks>
        /// Claims Urbano components: a <see cref="IGH_Component"/> whose
        /// declaring assembly is named <c>Urbano</c>.
        /// </remarks>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is IGH_Component &&
                string.Equals(obj.GetType().Assembly.GetName().Name, UrbanoAssemblyName, StringComparison.Ordinal);
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Capture is archive-driven on both surfaces: the component's own
        /// <c>Write()</c> produces the <c>items</c> strings, and each Urbano
        /// input parameter's <c>Write()</c> produces its <c>Value</c> item —
        /// no member-name guessing is needed on the write path. A component
        /// that yields neither emits no extension (and stays honestly
        /// uncovered).
        /// </remarks>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            if (obj is not IGH_Component ghComponent)
            {
                return;
            }

            var extension = new JObject();

            var items = CaptureComponentItems(obj);
            if (items.Count > 0)
            {
                extension["items"] = items;
            }

            var parameters = CaptureParameterValues(ghComponent);
            if (parameters.Count > 0)
            {
                extension["parameters"] = parameters;
            }

            if (extension.Count == 0)
            {
                return;
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[this.ExtensionKey] = extension;
        }

        /// <inheritdoc/>
        /// <remarks>
        /// <c>items</c> replays through <c>Read()</c> overlaid on the
        /// object's live archive; <c>parameters</c> applies by field shape —
        /// both per-entry with diagnostics so a single bad entry cannot
        /// abort the rest.
        /// </remarks>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (component?.ComponentState?.Extensions == null || obj == null ||
                !component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData))
            {
                return;
            }

            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                return;
            }

            if (payload["items"] is JObject items)
            {
                ApplyComponentItems(component, obj, items);
            }

            if (payload["parameters"] is JObject parameters && obj is IGH_Component ghComponent)
            {
                ApplyParameterValues(component, ghComponent, parameters);
            }
        }

        // ─────────────────────────── capture ───────────────────────────

        /// <summary>
        /// Runs the component's own <c>Write()</c> into a loose chunk and
        /// extracts the whitelisted string items verbatim — the same values a
        /// <c>.gh</c> file would persist.
        /// </summary>
        private static JObject CaptureComponentItems(IGH_DocumentObject obj)
        {
            var items = new JObject();
            var chunk = new GH_LooseChunk("root");
            try
            {
                if (!obj.Write(chunk))
                {
                    return items;
                }
            }
            catch
            {
                return items;
            }

            foreach (var item in chunk.Items)
            {
                if (!item.HasIndex &&
                    ComponentItemWhitelist.Contains(item.Name) &&
                    item.Type == GH_Types.gh_string)
                {
                    items[item.Name] = item._string;
                }
            }

            return items;
        }

        /// <summary>
        /// Extracts the persisted <c>Value</c> item from each input
        /// parameter's own <c>Write()</c> chunk — a string for the
        /// multi-select family, a boolean for the toggle family. Detection is
        /// purely archive-driven: the handler only ever sees Urbano
        /// components (<see cref="CanHandle(IGH_DocumentObject)"/>), so any
        /// input whose <c>Write()</c> persists a top-level <c>Value</c> item
        /// is part of the verified surface.
        /// </summary>
        private static JObject CaptureParameterValues(IGH_Component component)
        {
            var parameters = new JObject();
            foreach (var param in component.Params.Input)
            {
                var chunk = new GH_LooseChunk("root");
                try
                {
                    if (!param.Write(chunk))
                    {
                        continue;
                    }
                }
                catch
                {
                    continue;
                }

                foreach (var item in chunk.Items)
                {
                    if (item.HasIndex || item.Name != "Value")
                    {
                        continue;
                    }

                    if (item.Type == GH_Types.gh_string)
                    {
                        parameters[param.Name] = new JValue(item._string);
                    }
                    else if (item.Type == GH_Types.gh_bool)
                    {
                        parameters[param.Name] = new JValue(item._bool);
                    }

                    break;
                }
            }

            return parameters;
        }

        // ─────────────────────────── restore ───────────────────────────

        /// <summary>
        /// Replays the whitelisted items through the component's own
        /// <c>Read()</c>, overlaid on its live archive — its <c>TryGet</c>
        /// reads restore the custom state without touching standard
        /// fields or the parameter list.
        /// </summary>
        private void ApplyComponentItems(GhJsonComponent component, IGH_DocumentObject obj, JObject items)
        {
            var whitelisted = new List<KeyValuePair<string, string>>();
            var skipped = 0;
            foreach (var entry in items)
            {
                if (ComponentItemWhitelist.Contains(entry.Key) &&
                    entry.Value is JValue { Type: JTokenType.String } text)
                {
                    whitelisted.Add(new KeyValuePair<string, string>(entry.Key, text.Value<string>() ?? string.Empty));
                }
                else
                {
                    skipped++;
                }
            }

            if (skipped > 0)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "urbano.unknown-item",
                    $"Component '{obj.Name}' ignored {skipped} 'urbano.state' item(s) outside the verified whitelist.");
            }

            if (whitelisted.Count == 0)
            {
                return;
            }

            var chunk = new GH_LooseChunk("root");

            // Seed from the object's own Write() archive so a sparse
            // payload cannot unregister or re-stamp parameters through
            // Params.Read on a missing ParameterData (see karamba.state).
            ArchiveChunkProjection.SeedReplayChunk(obj, items, chunk);
            foreach (var entry in whitelisted)
            {
                // GH_IO Set* throws on a duplicate name — remove the live
                // item first so the overlay replaces it.
                chunk.RemoveItem(entry.Key);
                chunk.SetString(entry.Key, entry.Value);
            }

            try
            {
                obj.Read(chunk);
            }
            catch (Exception ex)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "urbano.read-failed",
                    $"Component '{obj.Name}' rejected the replayed archive items ({ex.Message}).");
            }
        }

        /// <summary>
        /// Applies each named <c>parameters</c> entry to the input parameter
        /// with the matching name. The JSON value type picks the restore
        /// path: string → multi-select option dictionary, boolean → toggle
        /// field + callback.
        /// </summary>
        private void ApplyParameterValues(GhJsonComponent component, IGH_Component ghComponent, JObject parameters)
        {
            foreach (var entry in parameters)
            {
                var param = FindInputParam(ghComponent, entry.Key);
                if (param == null)
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "urbano.unmatched-parameter",
                        $"Component '{ghComponent.Name}' has no input parameter named '{entry.Key}'; the value was skipped.");
                    continue;
                }

                if (!TryApplyParameterValue(param, entry.Value, out var error))
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "urbano.parameter-failed",
                        $"Component '{ghComponent.Name}' parameter '{entry.Key}' could not be restored: {error}.");
                }
            }
        }

        private static IGH_Param? FindInputParam(IGH_Component component, string name)
        {
            foreach (var param in component.Params.Input)
            {
                if (param.Name == name)
                {
                    return param;
                }
            }

            return null;
        }

        /// <summary>
        /// Applies one parameter value by member shape. A string marks the
        /// multi-select family — the option dictionary is reset then each CSV
        /// key is marked selected (the native whole-set replace); a boolean
        /// marks the toggle family — the boolean field is assigned and the
        /// adjacent <c>Action&lt;bool&gt;</c> callback invoked when present,
        /// exactly like the native <c>Read()</c>.
        /// </summary>
        internal static bool TryApplyParameterValue(IGH_Param param, JToken? token, out string error)
        {
            error = string.Empty;

            if (token is JValue { Type: JTokenType.String } text)
            {
                var optionsField = FindField(param.GetType(), typeof(Dictionary<string, bool>), "a");
                if (optionsField == null || optionsField.GetValue(param) is not IDictionary options)
                {
                    error = "no Dictionary<string,bool> option field found.";
                    return false;
                }

                var keys = new List<object>();
                foreach (var key in options.Keys)
                {
                    keys.Add(key);
                }

                foreach (var key in keys)
                {
                    options[key] = false;
                }

                var csv = text.Value<string>();
                if (!string.IsNullOrEmpty(csv))
                {
                    foreach (var key in csv.Split(','))
                    {
                        if (key.Length > 0)
                        {
                            options[key] = true;
                        }
                    }
                }

                InvokeRefreshHook(param);
                return true;
            }

            if (token is JValue { Type: JTokenType.Boolean } boolean)
            {
                var value = boolean.Value<bool>();
                var toggleField = FindField(param.GetType(), typeof(bool), "a");
                if (toggleField == null)
                {
                    error = "no Boolean toggle field found.";
                    return false;
                }

                toggleField.SetValue(param, value);

                var callbackField = FindField(param.GetType(), typeof(Action<bool>), "b");
                if (callbackField?.GetValue(param) is Delegate callback)
                {
                    try
                    {
                        callback.DynamicInvoke(value);
                    }
                    catch
                    {
                        // The callback is a UI/state hook — its failure must
                        // not undo the restored field value.
                    }
                }

                return true;
            }

            error = "expected a string (option list) or boolean (toggle) value.";
            return false;
        }

        /// <summary>
        /// Invokes the parameter's private refresh hook when it resolves —
        /// the native <c>Read()</c> calls it after marking the selection.
        /// Absent or throwing hooks are ignored: the option dictionary is the
        /// persisted state regardless.
        /// </summary>
        private static void InvokeRefreshHook(IGH_Param param)
        {
            var refresh = FindMethod(param.GetType(), "n");
            if (refresh == null)
            {
                return;
            }

            try
            {
                refresh.Invoke(param, null);
            }
            catch
            {
                // See header: hook failures never undo the applied selection.
            }
        }

        /// <summary>
        /// Finds an instance field of <paramref name="fieldType"/> on the type
        /// chain — first by the preferred (obfuscated) name, then by unique
        /// type match. Urbano member names are obfuscation artifacts; the
        /// shape is the contract.
        /// </summary>
        internal static FieldInfo? FindField(Type type, Type fieldType, string preferredName)
        {
            FieldInfo? candidate = null;
            var matches = 0;
            for (var current = type; current != null; current = current.BaseType)
            {
                foreach (var field in current.GetFields(
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType != fieldType)
                    {
                        continue;
                    }

                    if (field.Name == preferredName)
                    {
                        return field;
                    }

                    candidate ??= field;
                    matches++;
                }
            }

            return matches == 1 ? candidate : null;
        }

        private static MethodInfo? FindMethod(Type type, string name)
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
    }
}
