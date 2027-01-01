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
using System.Diagnostics;
using GhJSON.Core.NameResolution;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the legacy C# and VB Script components
    /// (<c>ComponentLegacyCsScript</c> / <c>ComponentLegacyVbScript</c>) — the
    /// script editors from pre-Rhino-8 definitions that Grasshopper still
    /// instantiates for backward compatibility. Their source lives in a
    /// private <c>m_script</c> field of type
    /// <c>ScriptComponents.Legacy.ScriptUserData</c>, a plain data object with
    /// public string fields <c>_source</c> (the code) and <c>_extra</c>
    /// (auxiliary code), plus a <c>_references</c> string list. Captured under
    /// the <c>gh.legacyscript</c> extension with a <c>language</c> marker that
    /// distinguishes the two component kinds.
    /// Both components implement the old <c>IGH_VarParamComponent</c>
    /// interface rather than <c>IGH_VariableParameterComponent</c>, so their
    /// fixed <c>Output</c>/<c>A</c> outputs and saved input parameters are
    /// matched by name from the serialized parameter settings.
    /// </summary>
    internal sealed class LegacyDotNetScriptHandler : IObjectHandler
    {
        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/gh.legacyscript.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "gh.legacyscript";

        /// <inheritdoc/>
        /// <remarks>
        /// No single canonical name: both legacy components reuse the modern
        /// "C# Script"/"VB Script" display names, so matching runs on the
        /// extension key and the live-object GUID set only.
        /// </remarks>
        string? IObjectHandler.ComponentName => null;

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is IGH_Component comp && IsLegacyScript(comp);
        }

        /// <inheritdoc/>
        public bool CanHandle(GhJsonComponent component)
        {
            return component?.ComponentState?.Extensions != null &&
                   component.ComponentState.Extensions.ContainsKey(ExtensionKey);
        }

        /// <inheritdoc/>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            if (obj is not IGH_Component comp)
            {
                return;
            }

            try
            {
                var userData = GetUserData(comp);
                if (userData == null)
                {
                    return;
                }

                var data = new Dictionary<string, object>
                {
                    ["language"] = LanguageKey(comp),
                };

                var source = ReadStringField(userData, "_source");
                if (!string.IsNullOrEmpty(source))
                {
                    data["source"] = source;
                }

                var extra = ReadStringField(userData, "_extra");
                if (!string.IsNullOrEmpty(extra))
                {
                    data["extra"] = extra;
                }

                var references = ReadStringList(userData, "_references");
                if (references.Count > 0)
                {
                    data["references"] = references;
                }

                component.ComponentState ??= new GhJsonComponentState();
                component.ComponentState.Extensions ??= new Dictionary<string, object>();
                component.ComponentState.Extensions[ExtensionKey] = data;
            }
            catch (Exception ex)
            {
#if DEBUG
                Debug.WriteLine($"[LegacyDotNetScriptHandler] Error extracting script data: {ex.Message}");
#endif
            }
        }

        /// <inheritdoc/>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (obj is not IGH_Component comp ||
                component?.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(ExtensionKey, out var extData) ||
                extData is not Dictionary<string, object> data)
            {
                return;
            }

            try
            {
                var userData = GetUserData(comp);
                if (userData == null)
                {
                    ReportInvalid(component, comp, "the component exposes no script user data");
                    return;
                }

                if (data.TryGetValue("language", out var langObj))
                {
                    var language = langObj?.ToString();
                    var expected = LanguageKey(comp);
                    if (!string.IsNullOrEmpty(language) &&
                        !string.Equals(language, expected, StringComparison.OrdinalIgnoreCase))
                    {
                        ReportInvalid(
                            component,
                            comp,
                            $"language '{language}' does not match the component language '{expected}'");
                        return;
                    }
                }

                if (data.TryGetValue("source", out var sourceObj) && sourceObj != null)
                {
                    WriteStringField(userData, "_source", sourceObj.ToString()!);
                }

                if (data.TryGetValue("extra", out var extraObj))
                {
                    WriteStringField(userData, "_extra", extraObj?.ToString());
                }

                if (data.TryGetValue("references", out var refsObj) &&
                    refsObj is IList refsList)
                {
                    WriteReferenceList(userData, "_references", refsList);
                }
            }
            catch (Exception ex)
            {
#if DEBUG
                Debug.WriteLine($"[LegacyDotNetScriptHandler] Error applying script data: {ex.Message}");
#endif
                ReportInvalid(component, comp, $"script data could not be applied ({ex.Message})");
            }
        }

        /// <summary>
        /// The two legacy script components keep their code-bearing object in
        /// a private <c>m_script</c> field of type
        /// <c>ScriptComponents.Legacy.ScriptUserData</c>.
        /// </summary>
        private static object? GetUserData(IGH_Component comp)
        {
            var field = comp.GetType().GetField(
                "m_script",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            return field?.GetValue(comp);
        }

        private static bool IsLegacyScript(IGH_Component comp)
        {
            var guid = comp.ComponentGuid;
            return guid == ScriptComponentRegistry.LegacyCSharp ||
                   guid == ScriptComponentRegistry.LegacyVB;
        }

        private static string LanguageKey(IGH_Component comp)
        {
            return comp.ComponentGuid == ScriptComponentRegistry.LegacyVB ? "vb" : "csharp";
        }

        private static string? ReadStringField(object target, string fieldName)
        {
            var field = target.GetType().GetField(fieldName);
            return field?.GetValue(target) as string;
        }

        private static List<string> ReadStringList(object target, string fieldName)
        {
            var result = new List<string>();
            var field = target.GetType().GetField(fieldName);
            if (field?.GetValue(target) is IEnumerable items)
            {
                foreach (var item in items)
                {
                    if (item is string s)
                    {
                        result.Add(s);
                    }
                }
            }

            return result;
        }

        private static void WriteStringField(object target, string fieldName, string? value)
        {
            var field = target.GetType().GetField(fieldName);
            if (field != null && field.FieldType == typeof(string))
            {
                field.SetValue(target, value);
            }
        }

        /// <summary>
        /// Rebuilds the <c>_references</c> list, instantiating the field's
        /// concrete list type so the assignment keeps the expected element
        /// type.
        /// </summary>
        private static void WriteReferenceList(object target, string fieldName, IList items)
        {
            var field = target.GetType().GetField(fieldName);
            if (field == null)
            {
                return;
            }

            var fieldType = field.FieldType;
            Type elementType = typeof(string);
            if (fieldType.IsGenericType)
            {
                elementType = fieldType.GetGenericArguments()[0];
            }

            var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(elementType))!;
            foreach (var item in items)
            {
                list.Add(item?.ToString());
            }

            field.SetValue(target, list);
        }

        private static void ReportInvalid(GhJsonComponent component, IGH_DocumentObject obj, string detail)
        {
            HandlerExecutionContext.Report(
                component,
                GhJsonDiagnosticSeverity.Warning,
                "legacyscript.invalid-state",
                $"Component '{obj.Name}' legacy script data was not applied: {detail}.");
        }
    }
}
