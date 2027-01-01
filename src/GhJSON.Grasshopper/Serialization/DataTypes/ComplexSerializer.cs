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
using System.Linq;
using Grasshopper.Kernel.Types;

namespace GhJSON.Grasshopper.Serialization.DataTypes
{
    /// <summary>
    /// Serializer for Grasshopper complex number values
    /// (<see cref="Grasshopper.Kernel.Types.Complex"/>, the value wrapped by
    /// <see cref="GH_ComplexNumber"/>).
    /// Format: complex:&lt;real&gt;,&lt;imaginary&gt; (invariant culture).
    /// </summary>
    internal sealed class ComplexSerializer : IDataTypeSerializer<Complex>
    {
        /// <inheritdoc/>
        public string TypeName => "Complex";

        /// <inheritdoc/>
        public Type TargetType => typeof(Complex);

        /// <inheritdoc/>
        public string Prefix => "complex";

        /// <inheritdoc/>
        public string Serialize(Complex value)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}:{1},{2}",
                this.Prefix,
                value.Real.ToString("R", CultureInfo.InvariantCulture),
                value.Imaginary.ToString("R", CultureInfo.InvariantCulture));
        }

        /// <inheritdoc/>
        string IDataTypeSerializer.Serialize(object value)
        {
            return this.Serialize((Complex)value);
        }

        /// <inheritdoc/>
        public Complex Deserialize(string value)
        {
            if (!this.IsValid(value))
            {
                throw new ArgumentException($"Invalid Complex format: {value}");
            }

            var parts = value.Substring(this.Prefix.Length + 1).Split(',');
            return new Complex(
                double.Parse(parts[0], CultureInfo.InvariantCulture),
                double.Parse(parts[1], CultureInfo.InvariantCulture));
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

            var parts = value.Substring(this.Prefix.Length + 1).Split(',');
            return parts.Length == 2 &&
                   parts.All(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out _));
        }
    }
}
