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

namespace GhJSON.Grasshopper.Serialization.DataTypes
{
    /// <summary>
    /// Serializer for Guid values.
    /// Format: guid:&lt;uuid&gt;
    /// </summary>
    /// <remarks>
    /// GUIDs that identify Rhino document objects (referenced geometry) are
    /// session-local: they describe which object was referenced at capture time
    /// and cannot be re-resolved in another document. The identifier is still
    /// preserved so consumers can report which reference was lost.
    /// </remarks>
    internal sealed class GuidSerializer : IDataTypeSerializer<Guid>
    {
        /// <inheritdoc/>
        public string TypeName => "Guid";

        /// <inheritdoc/>
        public Type TargetType => typeof(Guid);

        /// <inheritdoc/>
        public string Prefix => "guid";

        /// <inheritdoc/>
        public string Serialize(Guid value)
        {
            return $"{this.Prefix}:{value}";
        }

        /// <inheritdoc/>
        string IDataTypeSerializer.Serialize(object value)
        {
            return this.Serialize((Guid)value);
        }

        /// <inheritdoc/>
        public Guid Deserialize(string value)
        {
            if (!this.IsValid(value))
            {
                throw new ArgumentException($"Invalid Guid format: {value}");
            }

            return Guid.Parse(value.Substring(this.Prefix.Length + 1));
        }

        /// <inheritdoc/>
        object IDataTypeSerializer.Deserialize(string value)
        {
            return this.Deserialize(value);
        }

        /// <inheritdoc/>
        public bool IsValid(string value)
        {
            if (string.IsNullOrEmpty(value) ||
                !value.StartsWith($"{this.Prefix}:", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return Guid.TryParse(value.Substring(this.Prefix.Length + 1), out _);
        }
    }
}
