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
using System.Globalization;
using System.Linq;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using Grasshopper.Kernel;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler that captures and restores explicitly registered component state
    /// under the <c>gh.generic.state</c> extension. Only members declared in
    /// <see cref="GenericStateMemberRegistry"/> are read or written — there is no
    /// broad reflection over arbitrary public members, so a JSON payload cannot
    /// trigger setters that were never opted in, and unregistered custom state is
    /// never captured opaquely.
    /// Runs at low priority so specialized handlers run first.
    /// </summary>
    internal sealed class GenericStateHandler : IObjectHandler
    {
        /// <inheritdoc/>
        /// <remarks>
        /// Runs last (lowest priority) so the skip-when-specialized check can see
        /// extensions already written by higher-priority handlers.
        /// </remarks>
        public int Priority => 0;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl => null;

        /// <inheritdoc/>
        public string ExtensionKey => "gh.generic.state";

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return true; // Handles all objects, but only acts when no specialized handler captured state
        }

        /// <inheritdoc/>
        public bool CanHandle(GhJsonComponent component)
        {
            return component.ComponentState?.Extensions?.ContainsKey(this.ExtensionKey) == true;
        }

        /// <inheritdoc/>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
#if DEBUG
            Debug.WriteLine($"[GenericStateHandler.Serialize] Checking generic state for: {obj?.Name}, Type: {obj?.GetType().Name}");
#endif

            // Only capture generic state if no specialized extension handler already ran.
            // We detect this by checking if there are any extension keys registered by handlers.
            var existingHandlerKeys = ObjectHandlerRegistry.GetAll()
                .Where(h => h != this && !string.IsNullOrEmpty(h.ExtensionKey))
                .Select(h => h.ExtensionKey!)
                .ToHashSet();

            bool hasSpecializedExtension = component.ComponentState?.Extensions?.Keys
                .Any(k => existingHandlerKeys.Contains(k)) ?? false;

            if (hasSpecializedExtension)
            {
#if DEBUG
                Debug.WriteLine($"[GenericStateHandler.Serialize] SKIPPED {obj?.Name}: specialized handler already captured state");
#endif
                return;
            }

            if (!GenericStateMemberRegistry.TryGetMembers(obj.GetType(), out var members))
            {
#if DEBUG
                Debug.WriteLine($"[GenericStateHandler.Serialize] SKIPPED {obj?.Name}: no registered state contract for {obj.GetType().Name}");
#endif
                return;
            }

            var properties = new JObject();
            foreach (var member in members)
            {
                object? value;
                try
                {
                    value = member.Read(obj);
                }
                catch
                {
                    // A member that throws on read is skipped; the contract stays usable.
                    continue;
                }

                if (value == null)
                {
                    continue;
                }

                var serialized = SerializeMemberValue(value);
                if (serialized != null)
                {
                    properties[member.Name] = serialized;
                }
            }

            if (properties.Count == 0)
            {
#if DEBUG
                Debug.WriteLine($"[GenericStateHandler.Serialize] No registered members produced values for: {obj?.Name}");
#endif
                return;
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[this.ExtensionKey] = new JObject
            {
                ["properties"] = properties,
            };

#if DEBUG
            Debug.WriteLine($"[GenericStateHandler.Serialize] Captured {properties.Count} registered members for: {obj?.Name}");
#endif
        }

        /// <inheritdoc/>
        /// <remarks>
        /// Restores registered members in contract order. Unknown keys are
        /// ignored with a diagnostic, conversion failures are reported instead of
        /// silently dropped, and only registered write delegates ever run — no
        /// arbitrary JSON-triggered setters.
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

            // Parsed documents materialize extension values as CLR dictionaries
            // and lists; normalize back to the JObject shape capture emits.
            if (ExtensionPayload.ToJToken(extData) is not JObject extensionObj ||
                extensionObj["properties"] is not JObject properties)
            {
                return;
            }

            if (!GenericStateMemberRegistry.TryGetMembers(obj.GetType(), out var members))
            {
                if (properties.Count > 0)
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "generic-state.no-contract",
                        $"Component '{obj.Name}' ({obj.GetType().Name}) has no registered state contract; " +
                        $"{properties.Count} captured member(s) were ignored.");
                }

                return;
            }

            var consumed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var member in members)
            {
                if (!properties.TryGetValue(member.Name, out var token) || token == null)
                {
                    continue;
                }

                consumed.Add(member.Name);

                if (!TryConvertMemberValue(token, member.ValueType, out var value, out var error))
                {
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "generic-state.conversion-failed",
                        $"Component '{obj.Name}' member '{member.Name}' could not be restored: {error}.");
                    continue;
                }

                try
                {
                    member.Write(obj, value);
                }
                catch (Exception ex)
                {
#if DEBUG
                    Debug.WriteLine($"[GenericStateHandler.Deserialize] Failed to restore '{member.Name}' on {obj.GetType().Name}: {ex.Message}");
#endif
                    HandlerExecutionContext.Report(
                        component,
                        GhJsonDiagnosticSeverity.Warning,
                        "generic-state.write-failed",
                        $"Component '{obj.Name}' member '{member.Name}' rejected the restored value: {ex.Message}.");
                }
            }

            foreach (var entry in properties)
            {
                if (consumed.Contains(entry.Key))
                {
                    continue;
                }

                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "generic-state.unknown-member",
                    $"Component '{obj.Name}' member '{entry.Key}' has no registered state contract; ignored.");
            }
        }

        /// <summary>
        /// Converts a registered member value to its JSON form. Primitives,
        /// strings, enums (as names), and typed values reuse the shared
        /// <see cref="DataTypeRegistry"/> prefix codec; collections become JSON
        /// arrays. Values with no codec are skipped — members are never captured
        /// opaquely.
        /// </summary>
        private static JToken? SerializeMemberValue(object value)
        {
            var type = value.GetType();

            if (type.IsEnum)
            {
                return new JValue(value.ToString());
            }

            if (type.IsPrimitive || type == typeof(string) || type == typeof(decimal))
            {
                return JToken.FromObject(value);
            }

            if (Nullable.GetUnderlyingType(type) != null)
            {
                return JToken.FromObject(value);
            }

            var serialized = DataTypeRegistry.Serialize(value);
            if (serialized != null)
            {
                return new JValue(serialized);
            }

            if (value is System.Collections.IEnumerable enumerable && type != typeof(string))
            {
                var items = new JArray();
                foreach (var item in enumerable)
                {
                    items.Add(item == null ? JValue.CreateNull() : SerializeMemberValue(item) ?? JValue.CreateNull());
                }

                return items;
            }

            return null;
        }

        /// <summary>
        /// Converts a captured JSON token back to the registered member's value
        /// type. Handles explicit nulls, enum names, prefixed data-type strings
        /// through <see cref="GhJsonValueCodec"/>, GUIDs, dates, JSON primitives,
        /// and arrays of convertible elements. Marker tokens
        /// (<c>null:</c>/<c>unhandled:</c>) are never member values.
        /// </summary>
        private static bool TryConvertMemberValue(JToken token, Type targetType, out object? value, out string? error)
        {
            value = null;
            error = null;

            var effectiveType = Nullable.GetUnderlyingType(targetType) ?? targetType;

            if (token.Type == JTokenType.Null)
            {
                if (targetType.IsValueType && Nullable.GetUnderlyingType(targetType) == null)
                {
                    error = $"null is not valid for non-nullable type '{targetType.Name}'.";
                    return false;
                }

                return true;
            }

            if (token is not JValue jValue || jValue.Value == null)
            {
                if (token is JArray array)
                {
                    return TryConvertArray(array, effectiveType, out value, out error);
                }

                error = "expected a scalar or array value.";
                return false;
            }

            if (jValue.Value is string text)
            {
                if (text == "null:" || text.StartsWith("unhandled:", StringComparison.Ordinal))
                {
                    error = $"marker value '{text}' cannot be assigned to a state member.";
                    return false;
                }

                if (effectiveType.IsEnum)
                {
                    if (Enum.TryParse(effectiveType, text, ignoreCase: true, out var parsed))
                    {
                        value = parsed;
                        return true;
                    }

                    error = $"'{text}' is not a valid {effectiveType.Name} value.";
                    return false;
                }

                // Prefixed typed values decode through the shared codec so the
                // member receives the same CLR value serialization produced.
                if (DataTypeRegistry.TryGetSerializerForValue(text, out var serializer) && serializer != null)
                {
                    var decoded = GhJsonValueCodec.Decode(text);
                    if (decoded.Kind == GhJsonValueKind.Value && effectiveType.IsInstanceOfType(decoded.Value))
                    {
                        value = decoded.Value;
                        return true;
                    }

                    if (effectiveType == typeof(string))
                    {
                        value = text;
                        return true;
                    }

                    error = decoded.Kind == GhJsonValueKind.Value
                        ? $"value '{text}' does not match member type '{effectiveType.Name}'."
                        : decoded.Detail;
                    return false;
                }

                if (effectiveType == typeof(Guid) && Guid.TryParse(text, out var guid))
                {
                    value = guid;
                    return true;
                }

                if (effectiveType == typeof(DateTime) &&
                    DateTime.TryParse(text, CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var date))
                {
                    value = date;
                    return true;
                }

                if (effectiveType == typeof(string))
                {
                    value = text;
                    return true;
                }

                if (effectiveType.IsPrimitive || effectiveType == typeof(decimal))
                {
                    try
                    {
                        value = Convert.ChangeType(text, effectiveType, CultureInfo.InvariantCulture);
                        return true;
                    }
                    catch (Exception ex)
                    {
                        error = $"'{text}' is not a valid {effectiveType.Name} value ({ex.Message}).";
                        return false;
                    }
                }

                error = $"cannot convert '{text}' to {effectiveType.Name}.";
                return false;
            }

            if (jValue.Value is bool || jValue.Value is long || jValue.Value is double ||
                jValue.Value is DateTime || jValue.Value is Guid)
            {
                try
                {
                    var converted = Convert.ChangeType(jValue.Value, effectiveType, CultureInfo.InvariantCulture);
                    if (converted != null && effectiveType.IsInstanceOfType(converted))
                    {
                        value = converted;
                        return true;
                    }
                }
                catch
                {
                    // Fall through to the typed error below.
                }

                error = $"value '{jValue.Value}' cannot be converted to {effectiveType.Name}.";
                return false;
            }

            error = $"unsupported value kind '{jValue.Type}' for member type '{effectiveType.Name}'.";
            return false;
        }

        /// <summary>
        /// Converts a JSON array to a typed array when the member type is an
        /// array and every element converts.
        /// </summary>
        private static bool TryConvertArray(JArray array, Type elementTargetType, out object? value, out string? error)
        {
            value = null;
            error = null;

            if (!elementTargetType.IsArray)
            {
                error = "array values require an array-typed member.";
                return false;
            }

            var elementType = elementTargetType.GetElementType();
            if (elementType == null)
            {
                error = "the member array type has no element type.";
                return false;
            }

            var result = Array.CreateInstance(elementType, array.Count);
            for (var i = 0; i < array.Count; i++)
            {
                if (!TryConvertMemberValue(array[i], elementType, out var element, out error))
                {
                    error = $"element {i}: {error}";
                    return false;
                }

                result.SetValue(element, i);
            }

            value = result;
            return true;
        }
    }
}
