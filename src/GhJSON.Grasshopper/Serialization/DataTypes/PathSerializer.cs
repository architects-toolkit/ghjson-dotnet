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
using Grasshopper.Kernel.Data;

namespace GhJSON.Grasshopper.Serialization.DataTypes
{
    /// <summary>
    /// Serializer for data-tree path values (<see cref="GH_Path"/>).
    /// Format: path:{i0;i1;…} — the canonical brace-delimited form emitted by
    /// <see cref="GH_Path.ToString()"/>, e.g. <c>path:{0;1;2}</c>.
    /// </summary>
    /// <remarks>
    /// Deserialization delegates to <see cref="GH_Path.FromString"/>, so the
    /// equivalent unbraced form (<c>path:0;1;2</c>) and the empty payload
    /// (<c>path:</c>, the empty path) are accepted on read. Emission always
    /// uses the canonical braced form.
    /// </remarks>
    internal sealed class PathSerializer : IDataTypeSerializer<GH_Path>
    {
        /// <inheritdoc/>
        public string TypeName => "Path";

        /// <inheritdoc/>
        public Type TargetType => typeof(GH_Path);

        /// <inheritdoc/>
        public string Prefix => "path";

        /// <inheritdoc/>
        /// <remarks>
        /// An index-less path emits the bare <c>path:</c> marker rather than
        /// <c>path:{}</c> — <see cref="GH_Path.FromString"/> rejects the empty
        /// brace pair, so the bare payload is the only form an empty path can
        /// round-trip through.
        /// </remarks>
        public string Serialize(GH_Path value)
        {
            return value.Indices.Length == 0 ? $"{this.Prefix}:" : $"{this.Prefix}:{value}";
        }

        /// <inheritdoc/>
        string IDataTypeSerializer.Serialize(object value)
        {
            return this.Serialize((GH_Path)value);
        }

        /// <inheritdoc/>
        public GH_Path Deserialize(string value)
        {
            if (!this.IsValid(value))
            {
                throw new ArgumentException($"Invalid Path format: {value}");
            }

            var path = new GH_Path();
            path.FromString(value.Substring(this.Prefix.Length + 1));
            return path;
        }

        /// <inheritdoc/>
        object IDataTypeSerializer.Deserialize(string value)
        {
            return this.Deserialize(value);
        }

        /// <inheritdoc/>
        public bool IsValid(string value)
        {
            if (value == null ||
                !value.StartsWith($"{this.Prefix}:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // GH_Path.FromString mutates the instance even on failure, so
            // validation always runs on a scratch path.
            var scratch = new GH_Path();
            return scratch.FromString(value.Substring(this.Prefix.Length + 1));
        }
    }
}
