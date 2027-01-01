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
using System.Collections.Generic;
using GhJSON.Core.SchemaModels;

namespace GhJSON.Core.DependencyGraph
{
    public sealed class LayoutResult
    {
        public LayoutResult(
            IReadOnlyDictionary<Guid, GhJsonPivot> positions,
            IReadOnlyList<IReadOnlyList<Guid>> islands,
            IReadOnlyList<string> diagnostics)
        {
            this.Positions = positions;
            this.Islands = islands;
            this.Diagnostics = diagnostics;
        }

        public IReadOnlyDictionary<Guid, GhJsonPivot> Positions { get; }

        public IReadOnlyList<IReadOnlyList<Guid>> Islands { get; }

        public IReadOnlyList<string> Diagnostics { get; }
    }
}
