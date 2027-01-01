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
    /// Classifies how completely a component's live state was captured during
    /// serialization. Assigned once, centrally, while the live object is
    /// available; consumers must not infer coverage by parsing warning text.
    /// </summary>
    public enum SerializationCoverage
    {
        /// <summary>
        /// No dedicated contract applied and no loss evidence exists: the
        /// component's standard fields are covered by the core handlers, but
        /// whether it carries custom state was not assessed.
        /// </summary>
        NotAssessed = 0,

        /// <summary>
        /// A specialized handler extension was captured for the component.
        /// This is handler evidence, not a guarantee that every state aspect
        /// round-trips.
        /// </summary>
        Dedicated = 1,

        /// <summary>
        /// Only the generic-state contract captured the component's state.
        /// Registered members restore exactly; unregistered custom state is
        /// not captured.
        /// </summary>
        Partial = 2,

        /// <summary>
        /// Advisory heuristic: an object from a non-Grasshopper assembly was
        /// serialized without any handler extension, so custom state is very
        /// likely lost. This is a best-effort signal, not a proven loss.
        /// </summary>
        Uncovered = 3,
    }
}
