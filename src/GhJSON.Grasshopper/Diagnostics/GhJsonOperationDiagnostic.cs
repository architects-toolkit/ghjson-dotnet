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

namespace GhJSON.Grasshopper.Diagnostics
{
    /// <summary>
    /// A typed diagnostic produced by a GhJSON operation boundary (capture, placement,
    /// apply, post-placement). <see cref="Code"/> is a stable machine-readable identifier;
    /// consumers must not parse <see cref="Message"/> for meaning.
    /// </summary>
    /// <param name="Severity">How severe the finding is.</param>
    /// <param name="Code">Stable diagnostic code (for example <c>data.declared-loss</c>).</param>
    /// <param name="Message">Human-readable description.</param>
    /// <param name="ComponentId">GhJSON component id when the diagnostic is component-scoped; otherwise <see langword="null"/>.</param>
    /// <param name="ComponentName">Component name when known; otherwise <see langword="null"/>.</param>
    public sealed record GhJsonOperationDiagnostic(
        GhJsonDiagnosticSeverity Severity,
        string Code,
        string Message,
        int? ComponentId,
        string? ComponentName);
}
