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
using GhJSON.Grasshopper.Diagnostics;
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization
{
    /// <summary>
    /// Scoped execution context for one handler pass (deserialize or post-placement).
    /// Owns the operation's typed diagnostic list and the cached per-side
    /// <see cref="ParameterBinding"/> so every built-in handler shares one binding
    /// computed after variable-parameter maintenance and before script shape changes.
    /// The ambient instance is thread-static and strictly scoped to the
    /// orchestrator call; nested scopes restore their parent on dispose.
    /// </summary>
    internal sealed class HandlerExecutionContext : IDisposable
    {
        [ThreadStatic]
        private static HandlerExecutionContext? _current;

        /// <summary>
        /// Gets the ambient context for the current handler pass, or
        /// <see langword="null"/> when handlers run outside the orchestrator
        /// (for example direct unit-test invocation).
        /// </summary>
        internal static HandlerExecutionContext? Current => _current;

        private readonly HandlerExecutionContext? _parent;
        private readonly List<GhJsonOperationDiagnostic> _diagnostics = new List<GhJsonOperationDiagnostic>();
        private IReadOnlyList<(GhJsonParameterSettings Settings, IGH_Param Parameter)>? _inputBinding;
        private IReadOnlyList<(GhJsonParameterSettings Settings, IGH_Param Parameter)>? _outputBinding;

        private HandlerExecutionContext(GhJsonComponent? component, IGH_DocumentObject? obj)
        {
            this.Component = component;
            this.Object = obj;
            this._parent = _current;
            _current = this;
        }

        /// <summary>The serialized component being applied, when the pass is component-scoped.</summary>
        internal GhJsonComponent? Component { get; }

        /// <summary>The live document object being configured, when the pass is object-scoped.</summary>
        internal IGH_DocumentObject? Object { get; }

        /// <summary>Diagnostics collected during this pass, in emission order.</summary>
        internal List<GhJsonOperationDiagnostic> Diagnostics => this._diagnostics;

        /// <summary>
        /// Opens a new scoped context and makes it ambient for the current thread.
        /// </summary>
        /// <param name="component">The serialized component, or <see langword="null"/> for operation-level passes.</param>
        /// <param name="obj">The live document object, or <see langword="null"/>.</param>
        /// <returns>The context to dispose when the pass ends.</returns>
        internal static HandlerExecutionContext Begin(GhJsonComponent? component, IGH_DocumentObject? obj)
        {
            return new HandlerExecutionContext(component, obj);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            _current = this._parent;
        }

        /// <summary>
        /// Records a typed diagnostic on this context.
        /// </summary>
        internal void Report(GhJsonDiagnosticSeverity severity, string code, string message)
        {
            this._diagnostics.Add(new GhJsonOperationDiagnostic(
                severity,
                code,
                message,
                this.Component?.Id,
                this.Component?.Name));
        }

        /// <summary>
        /// Reports a diagnostic through the ambient context when one covers
        /// <paramref name="component"/>; otherwise falls back to appending the
        /// message to <see cref="GhJsonComponent.Warnings"/> so direct handler
        /// invocation keeps the historical prose channel.
        /// </summary>
        /// <param name="component">The component the diagnostic belongs to, or <see langword="null"/> for operation-level findings.</param>
        /// <param name="severity">The diagnostic severity.</param>
        /// <param name="code">The stable diagnostic code.</param>
        /// <param name="message">The human-readable message.</param>
        internal static void Report(GhJsonComponent? component, GhJsonDiagnosticSeverity severity, string code, string message)
        {
            var context = _current;
            if (context != null && (component == null || ReferenceEquals(context.Component, component)))
            {
                context.Report(severity, code, message);
                return;
            }

            if (component != null && severity >= GhJsonDiagnosticSeverity.Warning)
            {
                component.Warnings ??= new List<string>();
                component.Warnings.Add(message);
            }
        }

        /// <summary>
        /// Returns the bound (settings, parameter) pairs for one side of the
        /// ambient component, computing and caching the binding on first use.
        /// Script shape changes invalidate the cache via
        /// <see cref="InvalidateParameterBindings"/>.
        /// </summary>
        /// <param name="side">The parameter side to bind.</param>
        /// <returns>The bound pairs in settings order.</returns>
        internal IReadOnlyList<(GhJsonParameterSettings Settings, IGH_Param Parameter)> GetParameters(GH_ParameterSide side)
        {
            if (this.Component == null || this.Object is not IGH_Component comp)
            {
                return Array.Empty<(GhJsonParameterSettings, IGH_Param)>();
            }

            var settings = side == GH_ParameterSide.Input ? this.Component.InputSettings : this.Component.OutputSettings;
            var live = side == GH_ParameterSide.Input ? comp.Params.Input : comp.Params.Output;
            var ordered = ParameterBinding.UsesOrderedBinding(this.Component, this.Object);

            if (side == GH_ParameterSide.Input)
            {
                return this._inputBinding ??= ParameterBinding.Bind(settings, live, ordered);
            }

            return this._outputBinding ??= ParameterBinding.Bind(settings, live, ordered);
        }

        /// <summary>
        /// Drops cached bindings after a handler rebuilt the parameter shape so
        /// later consumers rebind against the new lists.
        /// </summary>
        internal void InvalidateParameterBindings()
        {
            this._inputBinding = null;
            this._outputBinding = null;
        }

        /// <summary>
        /// Resolves the bound pairs for one side of a component, preferring the
        /// ambient scoped context when it covers the same component/object pair
        /// and falling back to a direct binding for out-of-orchestrator calls.
        /// </summary>
        /// <param name="component">The serialized component definition.</param>
        /// <param name="obj">The live document object.</param>
        /// <param name="side">The parameter side to bind.</param>
        /// <returns>The bound pairs in settings order.</returns>
        internal static IReadOnlyList<(GhJsonParameterSettings Settings, IGH_Param Parameter)> BindParameters(
            GhJsonComponent component,
            IGH_DocumentObject obj,
            GH_ParameterSide side)
        {
            var context = _current;
            if (context != null &&
                ReferenceEquals(context.Component, component) &&
                ReferenceEquals(context.Object, obj))
            {
                return context.GetParameters(side);
            }

            if (obj is not IGH_Component comp)
            {
                return Array.Empty<(GhJsonParameterSettings, IGH_Param)>();
            }

            var settings = side == GH_ParameterSide.Input ? component.InputSettings : component.OutputSettings;
            var live = side == GH_ParameterSide.Input ? comp.Params.Input : comp.Params.Output;
            return ParameterBinding.Bind(settings, live, ParameterBinding.UsesOrderedBinding(component, obj));
        }
    }
}
