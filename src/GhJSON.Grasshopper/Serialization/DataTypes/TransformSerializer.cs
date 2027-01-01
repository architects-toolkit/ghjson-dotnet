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
using Rhino.Geometry;

namespace GhJSON.Grasshopper.Serialization.DataTypes
{
    /// <summary>
    /// Serializer for Transform (4x4 matrix) values.
    /// Format: transform:m00,m01,m02,m03,m10,m11,m12,m13,m20,m21,m22,m23,m30,m31,m32,m33
    /// (row-major, invariant culture).
    /// </summary>
    internal sealed class TransformSerializer : IDataTypeSerializer<Transform>
    {
        /// <inheritdoc/>
        public string TypeName => "Transform";

        /// <inheritdoc/>
        public Type TargetType => typeof(Transform);

        /// <inheritdoc/>
        public string Prefix => "transform";

        /// <inheritdoc/>
        public string Serialize(Transform value)
        {
            var components = new[]
            {
                value.M00, value.M01, value.M02, value.M03,
                value.M10, value.M11, value.M12, value.M13,
                value.M20, value.M21, value.M22, value.M23,
                value.M30, value.M31, value.M32, value.M33,
            };

            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}:{1}",
                this.Prefix,
                string.Join(",", components.Select(c => c.ToString("R", CultureInfo.InvariantCulture))));
        }

        /// <inheritdoc/>
        string IDataTypeSerializer.Serialize(object value)
        {
            return this.Serialize((Transform)value);
        }

        /// <inheritdoc/>
        public Transform Deserialize(string value)
        {
            if (!this.IsValid(value))
            {
                throw new ArgumentException($"Invalid Transform format: {value}");
            }

            var parts = value.Substring(this.Prefix.Length + 1).Split(',');
            var m = parts.Select(p => double.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            var transform = new Transform(1.0)
            {
                M00 = m[0], M01 = m[1], M02 = m[2], M03 = m[3],
                M10 = m[4], M11 = m[5], M12 = m[6], M13 = m[7],
                M20 = m[8], M21 = m[9], M22 = m[10], M23 = m[11],
                M30 = m[12], M31 = m[13], M32 = m[14], M33 = m[15],
            };

            return transform;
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
            if (parts.Length != 16)
            {
                return false;
            }

            return parts.All(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out _));
        }
    }
}
