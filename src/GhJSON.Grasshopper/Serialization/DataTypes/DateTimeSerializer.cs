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
using System.Globalization;

namespace GhJSON.Grasshopper.Serialization.DataTypes
{
    /// <summary>
    /// Serializer for DateTime values.
    /// Format: datetime:&lt;ISO-8601 roundtrip&gt; (e.g. datetime:2025-01-15T10:30:00.0000000+01:00)
    /// </summary>
    internal sealed class DateTimeSerializer : IDataTypeSerializer<DateTime>
    {
        /// <inheritdoc/>
        public string TypeName => "DateTime";

        /// <inheritdoc/>
        public Type TargetType => typeof(DateTime);

        /// <inheritdoc/>
        public string Prefix => "datetime";

        /// <inheritdoc/>
        public string Serialize(DateTime value)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}:{1}",
                this.Prefix,
                value.ToString("O", CultureInfo.InvariantCulture));
        }

        /// <inheritdoc/>
        string IDataTypeSerializer.Serialize(object value)
        {
            return this.Serialize((DateTime)value);
        }

        /// <inheritdoc/>
        public DateTime Deserialize(string value)
        {
            if (!this.IsValid(value))
            {
                throw new ArgumentException($"Invalid DateTime format: {value}");
            }

            return DateTime.Parse(
                value.Substring(this.Prefix.Length + 1),
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind);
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

            return DateTime.TryParse(
                value.Substring(this.Prefix.Length + 1),
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out _);
        }
    }
}
