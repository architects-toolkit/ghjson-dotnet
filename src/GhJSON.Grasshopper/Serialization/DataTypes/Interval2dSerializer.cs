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
using Grasshopper.Kernel.Types;
using Rhino.Geometry;

namespace GhJSON.Grasshopper.Serialization.DataTypes
{
    /// <summary>
    /// Serializer for 2D interval (domain squared) values.
    /// Format: interval2d:uMin&lt;uMax;vMin&lt;vMax
    /// </summary>
    internal sealed class Interval2dSerializer : IDataTypeSerializer<UVInterval>
    {
        /// <inheritdoc/>
        public string TypeName => "Interval2d";

        /// <inheritdoc/>
        public Type TargetType => typeof(UVInterval);

        /// <inheritdoc/>
        public string Prefix => "interval2d";

        /// <inheritdoc/>
        public string Serialize(UVInterval value)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}:{1}<{2};{3}<{4}",
                this.Prefix,
                value.U.T0,
                value.U.T1,
                value.V.T0,
                value.V.T1);
        }

        /// <inheritdoc/>
        string IDataTypeSerializer.Serialize(object value)
        {
            return this.Serialize((UVInterval)value);
        }

        /// <inheritdoc/>
        public UVInterval Deserialize(string value)
        {
            if (!this.IsValid(value))
            {
                throw new ArgumentException($"Invalid Interval2d format: {value}");
            }

            var parts = value.Substring(this.Prefix.Length + 1).Split(';');
            var u = parts[0].Split('<');
            var v = parts[1].Split('<');

            return new UVInterval(
                new Interval(
                    double.Parse(u[0], CultureInfo.InvariantCulture),
                    double.Parse(u[1], CultureInfo.InvariantCulture)),
                new Interval(
                    double.Parse(v[0], CultureInfo.InvariantCulture),
                    double.Parse(v[1], CultureInfo.InvariantCulture)));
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

            var parts = value.Substring(this.Prefix.Length + 1).Split(';');
            if (parts.Length != 2)
            {
                return false;
            }

            return IsValidInterval(parts[0]) && IsValidInterval(parts[1]);
        }

        private static bool IsValidInterval(string text)
        {
            var parts = text.Split('<');
            return parts.Length == 2 &&
                   double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _) &&
                   double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        }
    }
}
