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

using System.Collections.Generic;
using GhJSON.Core.SchemaModels;

namespace GhJSON.Grasshopper.GetOperations
{
    /// <summary>
    /// Result of capturing Grasshopper objects into a GhJSON document: the
    /// document itself plus the typed per-component coverage classification
    /// produced during the same pass.
    /// </summary>
    /// <param name="Document">The serialized document (post-pagination when page options apply).</param>
    /// <param name="Coverage">
    /// One entry per component in the returned document.
    /// </param>
    internal sealed record GhJsonCaptureResult(
        GhJsonDocument Document,
        IReadOnlyList<GhJsonCaptureIssue> Coverage);
}
