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

using System.Collections;
using System.Collections.Generic;

using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization
{
    /// <summary>
    /// Normalizes extension payload values to <see cref="JToken"/> so handlers can
    /// consume the same shape regardless of provenance: handlers emit
    /// <see cref="JObject"/>/<see cref="JArray"/> on capture, while parsed
    /// documents materialize extension values as
    /// <see cref="Dictionary{TKey, TValue}"/>/<see cref="List{T}"/> CLR objects
    /// through the core extensions converter.
    /// </summary>
    internal static class ExtensionPayload
    {
        /// <summary>
        /// Converts an extension value to its <see cref="JToken"/> equivalent.
        /// Returns <see langword="null"/> only for a <see langword="null"/> input.
        /// </summary>
        internal static JToken? ToJToken(object? value)
        {
            switch (value)
            {
                case null:
                    return null;
                case JToken token:
                    return token;
                case IDictionary<string, object> dict:
                {
                    var obj = new JObject();
                    foreach (var pair in dict)
                    {
                        obj[pair.Key] = ToJToken(pair.Value) ?? JValue.CreateNull();
                    }

                    return obj;
                }
                case string text:
                    return new JValue(text);
                case bool boolean:
                    return new JValue(boolean);
                case int number:
                    return new JValue(number);
                case long number:
                    return new JValue(number);
                case double number:
                    return new JValue(number);
                case float number:
                    return new JValue((double)number);
                case System.DateTime date:
                    return new JValue(date);
                case IEnumerable enumerable:
                {
                    var array = new JArray();
                    foreach (var item in enumerable)
                    {
                        array.Add(ToJToken(item) ?? JValue.CreateNull());
                    }

                    return array;
                }
                default:
                    return new JValue(value.ToString());
            }
        }
    }
}
