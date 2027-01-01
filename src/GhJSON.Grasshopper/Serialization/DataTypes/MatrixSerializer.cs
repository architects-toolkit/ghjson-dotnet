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
    /// Serializer for arbitrary N×M matrix values (<see cref="Matrix"/>, the
    /// value wrapped by <see cref="Grasshopper.Kernel.Types.GH_Matrix"/>).
    /// Format: matrix:RxC;v00,v01,… — the <c>RxC</c> header declares the row
    /// and column counts (<c>x</c>-separated, like <c>bounds:</c>), followed by
    /// <c>;</c> and exactly R×C elements in row-major order (invariant culture).
    /// </summary>
    /// <remarks>
    /// <see cref="Matrix"/> construction and element access marshal into
    /// <c>rhcommon_c</c>: serialization and deserialization run inside Rhino
    /// only. <see cref="IsValid"/> is string-level validation and stays
    /// host-independent.
    /// </remarks>
    internal sealed class MatrixSerializer : IDataTypeSerializer<Matrix>
    {
        /// <inheritdoc/>
        public string TypeName => "Matrix";

        /// <inheritdoc/>
        public Type TargetType => typeof(Matrix);

        /// <inheritdoc/>
        public string Prefix => "matrix";

        /// <inheritdoc/>
        public string Serialize(Matrix value)
        {
            var rows = value.RowCount;
            var columns = value.ColumnCount;
            var elements = new string[rows * columns];
            var i = 0;
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < columns; c++)
                {
                    elements[i++] = value[r, c].ToString("R", CultureInfo.InvariantCulture);
                }
            }

            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}:{1}x{2};{3}",
                this.Prefix,
                rows,
                columns,
                string.Join(",", elements));
        }

        /// <inheritdoc/>
        string IDataTypeSerializer.Serialize(object value)
        {
            return this.Serialize((Matrix)value);
        }

        /// <inheritdoc/>
        public Matrix Deserialize(string value)
        {
            if (!this.IsValid(value))
            {
                throw new ArgumentException($"Invalid Matrix format: {value}");
            }

            var payload = value.Substring(this.Prefix.Length + 1);
            var split = payload.Split(';');
            var dims = split[0].Split('x');
            var rows = int.Parse(dims[0], CultureInfo.InvariantCulture);
            var columns = int.Parse(dims[1], CultureInfo.InvariantCulture);
            var elements = split[1]
                .Split(',')
                .Select(p => double.Parse(p, CultureInfo.InvariantCulture))
                .ToArray();

            var matrix = new Matrix(rows, columns);
            var i = 0;
            for (var r = 0; r < rows; r++)
            {
                for (var c = 0; c < columns; c++)
                {
                    matrix[r, c] = elements[i++];
                }
            }

            return matrix;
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

            var payload = value.Substring(this.Prefix.Length + 1);
            var split = payload.Split(';');
            if (split.Length != 2)
            {
                return false;
            }

            var dims = split[0].Split('x');
            if (dims.Length != 2 ||
                !int.TryParse(dims[0], NumberStyles.None, CultureInfo.InvariantCulture, out var rows) ||
                !int.TryParse(dims[1], NumberStyles.None, CultureInfo.InvariantCulture, out var columns) ||
                rows < 1 || columns < 1)
            {
                return false;
            }

            var elements = split[1].Split(',');
            return elements.Length == rows * columns &&
                   elements.All(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out _));
        }
    }
}
