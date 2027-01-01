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
    /// Serializer for single-character values (<see cref="char"/>).
    /// Format: char:&lt;c&gt; — a single UTF-16 character, e.g. <c>char:x</c>.
    /// </summary>
    internal sealed class CharSerializer : IDataTypeSerializer<char>
    {
        /// <inheritdoc/>
        public string TypeName => "Char";

        /// <inheritdoc/>
        public Type TargetType => typeof(char);

        /// <inheritdoc/>
        public string Prefix => "char";

        /// <inheritdoc/>
        public string Serialize(char value)
        {
            return $"{this.Prefix}:{value}";
        }

        /// <inheritdoc/>
        string IDataTypeSerializer.Serialize(object value)
        {
            return this.Serialize((char)value);
        }

        /// <inheritdoc/>
        public char Deserialize(string value)
        {
            if (!this.IsValid(value))
            {
                throw new ArgumentException($"Invalid Char format: {value}");
            }

            return value[this.Prefix.Length + 1];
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

            return value.Length == this.Prefix.Length + 2;
        }
    }
}
