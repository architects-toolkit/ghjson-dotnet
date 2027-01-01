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
using System.Reflection;

using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Shared;
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for old GhPython script components (<c>ZuiPythonComponent</c> from GhPython.dll).
    /// This covers:
    /// <list type="bullet">
    ///   <item>The generic GhPython Script component available in the Grasshopper toolbar.</item>
    ///   <item>Ladybug Tools components, which are pre-configured <c>ZuiPythonComponent</c> instances
    ///         registered with unique GUIDs.</item>
    ///   <item>Any other third-party plugin that bundles <c>ZuiPythonComponent</c>-based components
    ///         (e.g., Honeybee, Dragonfly).</item>
    /// </list>
    /// <para>
    /// Unlike Rhino 8 script components (C#, Python 3, IronPython 2) which implement
    /// <c>IScriptComponent</c>, old GhPython components do not expose that interface.
    /// Detection is therefore done by <b>type name</b> rather than by a single component GUID.
    /// </para>
    /// <para>
    /// The <c>IScriptComponent</c> marshalling options (<c>MarshGuids</c>, <c>MarshOutputs</c>,
    /// <c>MarshInputs</c>) are <b>not applicable</b> to old GhPython components;
    /// <c>marshalOutGuids</c> is the ZuiPython-specific output-GUID marshalling flag the
    /// component persists privately (native archive item <c>MarshalOutGuids</c>).
    /// </para>
    /// <para>
    /// The extension key is also an explicit identity claim: its canonical
    /// <see cref="ComponentGuid"/> is the <c>ZuiPythonComponent</c> type GUID, so a
    /// Ladybug-style user object whose own GUID is unserved can still be rebuilt
    /// through the extension resolution path when GhPython itself is installed
    /// (the deserializer reports a <c>component.identity-fallback</c> diagnostic).
    /// </para>
    /// </summary>
    internal sealed class GhPythonScriptHandler : BaseScriptHandler
    {
        /// <summary>
        /// The type name of the old GhPython component from <c>GhPython.dll</c>.
        /// </summary>
        private const string GhPythonTypeName = "ZuiPythonComponent";

        /// <summary>
        /// The component GUID of <c>ZuiPythonComponent</c> — the <c>BaseID</c>
        /// every Ladybug-style user object records. Also serves as the
        /// extension's canonical identity for the fallback resolution path.
        /// </summary>
        private static readonly Guid ZuiPythonComponentGuid =
            new Guid("410755b1-224a-4c1e-a407-bf32fb45ea7e");

        /// <summary>
        /// Public ZuiPython flags mapped to their GhJSON extension keys.
        /// Captured through property getters and restored through the setters,
        /// mirroring the fields the native archive persists.
        /// </summary>
        private static readonly (string JsonKey, string PropName)[] FlagProperties =
        {
            ("hideCodeInput", "HiddenCodeInput"),
            ("hideOutput", "HiddenOutOutput"),
            ("isAdvancedMode", "IsAdvancedMode"),
            ("inputIsPath", "InputIsPath"),
        };

        /// <summary>
        /// The private output-GUID marshalling field declared on
        /// <c>ScriptingAncestorComponent</c> (base of <c>ZuiPythonComponent</c>);
        /// the native archive persists it as <c>MarshalOutGuids</c>.
        /// </summary>
        private const string MarshalOutGuidsFieldName = "m_marshalOutputGuids";

        /// <inheritdoc/>
        public override string ExtensionKey => "gh.ghpython";

        /// <summary>
        /// The <c>ZuiPythonComponent</c> type GUID — the extension's canonical
        /// identity claim. <see cref="CanHandle(IGH_DocumentObject)"/> still
        /// matches by type name so every pre-configured instance (Ladybug
        /// Tools, Honeybee, Dragonfly, …) is covered.
        /// </summary>
        public override Guid ComponentGuid => ZuiPythonComponentGuid;

        /// <summary>
        /// The canonical component name — used only for name-based extension
        /// resolution; detection itself is by type name.
        /// </summary>
        public override string ComponentName => "GhPython Script";

        /// <summary>
        /// Matches any <c>ZuiPythonComponent</c> instance by type name.
        /// This covers the generic GhPython Script as well as Ladybug/Honeybee/Dragonfly
        /// components that are pre-configured <c>ZuiPythonComponent</c> instances.
        /// </summary>
        public override bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is IGH_Component && obj.GetType().Name == GhPythonTypeName;
        }

        /// <inheritdoc/>
        public override void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            base.Serialize(obj, component);

            if (obj is not IGH_Component scriptComp ||
                component.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData) ||
                extData is not Dictionary<string, object> data)
            {
                return;
            }

            var type = scriptComp.GetType();
            foreach (var (jsonKey, propName) in FlagProperties)
            {
                var prop = ReflectionCache.GetProperty(type, propName);
                if (prop != null && prop.CanRead && prop.PropertyType == typeof(bool))
                {
                    try
                    {
                        var value = prop.GetValue(scriptComp);
                        if (value is bool flag)
                        {
                            data[jsonKey] = flag;
                        }
                    }
                    catch
                    {
                        // A flag that cannot be read is simply not captured.
                    }
                }
            }

            var marshalField = FindInstanceField(type, MarshalOutGuidsFieldName);
            if (marshalField != null && marshalField.FieldType == typeof(bool))
            {
                try
                {
                    var value = marshalField.GetValue(scriptComp);
                    if (value is bool flag)
                    {
                        data["marshalOutGuids"] = flag;
                    }
                }
                catch
                {
                    // A flag that cannot be read is simply not captured.
                }
            }
        }

        /// <inheritdoc/>
        public override void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            base.Deserialize(component, obj);

            if (obj is not IGH_Component scriptComp ||
                component.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(this.ExtensionKey, out var extData) ||
                extData is not Dictionary<string, object> data)
            {
                return;
            }

            var type = scriptComp.GetType();
            var flagsApplied = false;

            foreach (var (jsonKey, propName) in FlagProperties)
            {
                if (!data.TryGetValue(jsonKey, out var flagObj) ||
                    !bool.TryParse(flagObj?.ToString(), out var flag))
                {
                    continue;
                }

                var prop = ReflectionCache.GetProperty(type, propName);
                if (prop != null && prop.CanWrite && prop.PropertyType == typeof(bool))
                {
                    try
                    {
                        prop.SetValue(scriptComp, flag);
                        flagsApplied = true;
                    }
                    catch
                    {
                        // A flag that refuses the write is skipped, never fatal.
                    }
                }
            }

            if (data.TryGetValue("marshalOutGuids", out var marshalObj) &&
                bool.TryParse(marshalObj?.ToString(), out var marshalFlag))
            {
                var marshalField = FindInstanceField(type, MarshalOutGuidsFieldName);
                if (marshalField != null && marshalField.FieldType == typeof(bool) && !marshalField.IsInitOnly)
                {
                    try
                    {
                        marshalField.SetValue(scriptComp, marshalFlag);
                    }
                    catch
                    {
                        // A flag that refuses the write is skipped, never fatal.
                    }
                }
            }

            if (flagsApplied)
            {
                // The hidden-code/out flags decide which built-in parameters
                // exist; ScriptIOHandler already ran VariableParameterMaintenance
                // for the declared signature, so reconcile the built-ins now.
                TryInvokeParameterless(type, scriptComp, "VariableParameterMaintenance");
            }
        }

        /// <summary>
        /// No-op: old GhPython components do not implement <c>IScriptComponent</c>,
        /// so IScriptComponent marshalling options are not applicable; the
        /// ZuiPython flags are applied during <see cref="Deserialize"/>.
        /// </summary>
        public override void PostPlacement(GhJsonComponent component, IGH_DocumentObject obj)
        {
            // Intentionally empty — IScriptComponent marshalling is not available on ZuiPythonComponent.
        }

        /// <summary>
        /// Finds an instance field anywhere in the base-type chain —
        /// <see cref="Type.GetField(string, BindingFlags)"/> does not surface
        /// private fields declared on base types such as
        /// <c>ScriptingAncestorComponent</c>.
        /// </summary>
        private static FieldInfo? FindInstanceField(Type type, string name)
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

        /// <summary>
        /// Invokes a public parameterless instance method, guarded — a missing
        /// or throwing method never fails the flag restore.
        /// </summary>
        private static void TryInvokeParameterless(Type type, object target, string name)
        {
            try
            {
                var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.Instance);
                if (method != null && method.GetParameters().Length == 0)
                {
                    method.Invoke(target, null);
                }
            }
            catch (Exception ex)
            {
#if DEBUG
                Debug.WriteLine($"[GhPythonScriptHandler] {name} failed: {ex.Message}");
#endif
            }
        }
    }
}
