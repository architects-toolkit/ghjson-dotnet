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
    /// Serializer for culture values (<see cref="CultureInfo"/>, the value
    /// wrapped by <see cref="Grasshopper.Kernel.Types.GH_Culture"/>).
    /// Format: culture:&lt;name&gt; — the BCP-47 culture name
    /// (<see cref="CultureInfo.Name"/>); the empty payload (<c>culture:</c>)
    /// denotes the invariant culture.
    /// </summary>
    internal sealed class CultureSerializer : IDataTypeSerializer<CultureInfo>
    {
        /// <inheritdoc/>
        public string TypeName => "Culture";

        /// <inheritdoc/>
        public Type TargetType => typeof(CultureInfo);

        /// <inheritdoc/>
        public string Prefix => "culture";

        /// <inheritdoc/>
        public string Serialize(CultureInfo value)
        {
            return $"{this.Prefix}:{value.Name}";
        }

        /// <inheritdoc/>
        string IDataTypeSerializer.Serialize(object value)
        {
            return this.Serialize((CultureInfo)value);
        }

        /// <inheritdoc/>
        public CultureInfo Deserialize(string value)
        {
            if (!this.IsValid(value))
            {
                throw new ArgumentException($"Invalid Culture format: {value}");
            }

            return CultureInfo.GetCultureInfo(value.Substring(this.Prefix.Length + 1));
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

            try
            {
                // GetCultureInfo validates the name and returns the invariant
                // culture for the empty payload.
                CultureInfo.GetCultureInfo(value.Substring(this.Prefix.Length + 1));
                return true;
            }
            catch (CultureNotFoundException)
            {
                return false;
            }
        }
    }
}
