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

namespace GhJSON.Grasshopper.Serialization
{
    /// <summary>
    /// Classification of a decoded GhJSON value token.
    /// </summary>
    internal enum GhJsonValueKind
    {
        /// <summary>The token decoded to a real value via a registered data type serializer.</summary>
        Value,

        /// <summary>The token is the explicit <c>null:</c> marker; the slot is intentionally empty.</summary>
        Null,

        /// <summary>The token is an <c>unhandled:</c> marker; the value was declared lost at capture time.</summary>
        DeclaredLoss,

        /// <summary>The token is malformed or could not be decoded; importing it would be a guess.</summary>
        Invalid
    }

    /// <summary>
    /// Result of decoding a single GhJSON encoded value token.
    /// </summary>
    /// <param name="Kind">The classification of the token.</param>
    /// <param name="Value">The decoded value when <see cref="Kind"/> is <see cref="GhJsonValueKind.Value"/>; otherwise <see langword="null"/>.</param>
    /// <param name="Detail">Loss or failure detail (declared type/summary for <see cref="GhJsonValueKind.DeclaredLoss"/>, failure reason for <see cref="GhJsonValueKind.Invalid"/>).</param>
    internal readonly record struct GhJsonDecodedValue(GhJsonValueKind Kind, object? Value, string? Detail);

    /// <summary>
    /// Shared decoder for GhJSON encoded value tokens (<c>null:</c>, <c>unhandled:</c>,
    /// <c>guid:</c> and registered <see cref="DataTypeRegistry"/> prefixes).
    /// </summary>
    internal static class GhJsonValueCodec
    {
        private const string NullMarker = "null:";
        private const string UnhandledMarker = "unhandled:";

        /// <summary>
        /// Decodes an encoded value token without throwing.
        /// Marker tokens (<c>null:</c>, <c>unhandled:</c>) are classified explicitly;
        /// everything else goes through <see cref="DataTypeRegistry"/> and parse
        /// failures or unknown prefixes are reported as <see cref="GhJsonValueKind.Invalid"/>.
        /// </summary>
        /// <param name="encoded">The encoded token, or <see langword="null"/>.</param>
        /// <returns>The decoded value classification.</returns>
        internal static GhJsonDecodedValue Decode(string? encoded)
        {
            if (string.IsNullOrEmpty(encoded))
            {
                return new GhJsonDecodedValue(GhJsonValueKind.Invalid, null, "The encoded value is empty.");
            }

            if (string.Equals(encoded, NullMarker, StringComparison.Ordinal))
            {
                return new GhJsonDecodedValue(GhJsonValueKind.Null, null, null);
            }

            if (encoded.StartsWith(UnhandledMarker, StringComparison.Ordinal))
            {
                var rest = encoded.Substring(UnhandledMarker.Length);
                var separatorIndex = rest.IndexOf(':');
                var typeName = separatorIndex >= 0 ? rest.Substring(0, separatorIndex) : rest;
                if (typeName.Length == 0)
                {
                    return new GhJsonDecodedValue(GhJsonValueKind.Invalid, null, "The 'unhandled:' marker does not declare a type name.");
                }

                var summary = separatorIndex >= 0 ? rest.Substring(separatorIndex + 1) : null;
                var detail = string.IsNullOrEmpty(summary) ? typeName : typeName + ":" + summary;
                return new GhJsonDecodedValue(GhJsonValueKind.DeclaredLoss, null, detail);
            }

            object? value;
            try
            {
                value = DataTypeRegistry.Deserialize(encoded);
            }
            catch (Exception ex)
            {
                return new GhJsonDecodedValue(GhJsonValueKind.Invalid, null, $"The value '{encoded}' could not be parsed: {ex.Message}");
            }

            if (value == null)
            {
                return new GhJsonDecodedValue(GhJsonValueKind.Invalid, null, $"The value '{encoded}' uses an unknown prefix or produced no value.");
            }

            return new GhJsonDecodedValue(GhJsonValueKind.Value, value, null);
        }
    }
}
