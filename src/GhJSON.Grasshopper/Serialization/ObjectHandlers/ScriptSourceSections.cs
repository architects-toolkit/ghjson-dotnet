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
using GhJSON.Grasshopper.Shared;
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Shared extraction/apply logic for the classic .NET script components
    /// (VB Script and the hidden classic C# Script) whose source lives in a
    /// <c>ScriptComponents.ScriptSource</c> object. The current components
    /// expose it through a public <c>ScriptSource</c> property; the superseded
    /// <c>*_OBSOLETE</c> variants keep the same object in a private
    /// <c>m_script</c> field. Both shapes resolve through
    /// <see cref="GetScriptSource"/>.
    /// </summary>
    internal static class ScriptSourceSections
    {
        /// <summary>
        /// Resolves the script-source object on <paramref name="component"/>:
        /// the public <c>ScriptSource</c> property when present, otherwise the
        /// private <c>m_script</c> field used by the obsolete script variants.
        /// </summary>
        /// <param name="component">The script component to inspect.</param>
        /// <returns>The live script-source object, or <see langword="null"/>.</returns>
        internal static object? GetScriptSource(IGH_Component component)
        {
            try
            {
                var componentType = component.GetType();
                var scriptSourceProp = ReflectionCache.GetProperty(componentType, "ScriptSource");
                if (scriptSourceProp != null && scriptSourceProp.CanRead)
                {
                    return scriptSourceProp.GetValue(component);
                }

                var scriptField = componentType.GetField(
                    "m_script",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                if (scriptField != null)
                {
                    return scriptField.GetValue(component);
                }
            }
            catch (Exception ex)
            {
#if DEBUG
                Debug.WriteLine($"[ScriptSourceSections] Error resolving script source: {ex.Message}");
#endif
            }

            return null;
        }

        /// <summary>
        /// Reads the three user-editable source sections
        /// (<c>UsingCode</c>/<c>ScriptCode</c>/<c>AdditionalCode</c>) into a
        /// dictionary keyed <c>imports</c>/<c>script</c>/<c>additional</c>.
        /// Empty sections are omitted; a wholly empty source returns
        /// <see langword="null"/>.
        /// </summary>
        /// <param name="component">The script component to read.</param>
        /// <returns>The section dictionary, or <see langword="null"/>.</returns>
        internal static Dictionary<string, object>? ExtractSections(IGH_Component component)
        {
            try
            {
                var scriptSourceObj = GetScriptSource(component);
                if (scriptSourceObj == null)
                {
                    return null;
                }

                var scriptSourceType = scriptSourceObj.GetType();
                var usingCodeProp = ReflectionCache.GetProperty(scriptSourceType, "UsingCode");
                var scriptCodeProp = ReflectionCache.GetProperty(scriptSourceType, "ScriptCode");
                var additionalCodeProp = ReflectionCache.GetProperty(scriptSourceType, "AdditionalCode");

                var sections = new Dictionary<string, object>();

                var imports = usingCodeProp?.GetValue(scriptSourceObj) as string;
                if (!string.IsNullOrEmpty(imports))
                {
                    sections["imports"] = imports;
                }

                var script = scriptCodeProp?.GetValue(scriptSourceObj) as string;
                if (!string.IsNullOrEmpty(script))
                {
                    sections["script"] = script;
                }

                var additional = additionalCodeProp?.GetValue(scriptSourceObj) as string;
                if (!string.IsNullOrEmpty(additional))
                {
                    sections["additional"] = additional;
                }

                return sections.Count > 0 ? sections : null;
            }
            catch (Exception ex)
            {
#if DEBUG
                Debug.WriteLine($"[ScriptSourceSections] Error extracting script sections: {ex.Message}");
#endif
                return null;
            }
        }

        /// <summary>
        /// Applies the captured source sections onto the component's live
        /// script-source object. Sections absent from
        /// <paramref name="sections"/> keep their current value; only writable
        /// section properties are touched.
        /// </summary>
        /// <param name="component">The script component to mutate.</param>
        /// <param name="sections">The section dictionary (<c>imports</c>,
        /// <c>script</c>, <c>additional</c> keys).</param>
        internal static void ApplySections(IGH_Component component, Dictionary<string, object> sections)
        {
            try
            {
                var scriptSourceObj = GetScriptSource(component);
                if (scriptSourceObj == null)
                {
                    return;
                }

                var scriptSourceType = scriptSourceObj.GetType();
                var usingCodeProp = ReflectionCache.GetProperty(scriptSourceType, "UsingCode");
                var scriptCodeProp = ReflectionCache.GetProperty(scriptSourceType, "ScriptCode");
                var additionalCodeProp = ReflectionCache.GetProperty(scriptSourceType, "AdditionalCode");

                if (usingCodeProp != null && usingCodeProp.CanWrite && sections.TryGetValue("imports", out var importsObj))
                {
                    usingCodeProp.SetValue(scriptSourceObj, importsObj?.ToString());
                }

                if (scriptCodeProp != null && scriptCodeProp.CanWrite && sections.TryGetValue("script", out var scriptObj))
                {
                    scriptCodeProp.SetValue(scriptSourceObj, scriptObj?.ToString());
                }

                if (additionalCodeProp != null && additionalCodeProp.CanWrite && sections.TryGetValue("additional", out var additionalObj))
                {
                    additionalCodeProp.SetValue(scriptSourceObj, additionalObj?.ToString());
                }
            }
            catch (Exception ex)
            {
#if DEBUG
                Debug.WriteLine($"[ScriptSourceSections] Error applying script sections: {ex.Message}");
#endif
            }
        }
    }
}
