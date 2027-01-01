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

namespace GhJSON.Grasshopper.GetOperations
{
    /// <summary>
    /// Per-component serialization coverage finding produced while capturing a
    /// document. One entry exists for every serialized component, classified
    /// once at capture time; consumers filter by <see cref="Coverage"/> instead
    /// of parsing warning prose.
    /// </summary>
    /// <param name="ComponentId">The numeric id assigned to the component in the document.</param>
    /// <param name="Name">The object name at capture time, when available.</param>
    /// <param name="Library">The simple name of the assembly that provided the object type.</param>
    /// <param name="Coverage">The classified coverage level.</param>
    public sealed record GhJsonCaptureIssue(
        int ComponentId,
        string? Name,
        string? Library,
        SerializationCoverage Coverage);
}
