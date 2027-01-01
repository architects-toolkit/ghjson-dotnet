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
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using GhJSON.Grasshopper.GetOperations;
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization
{
    /// <summary>
    /// Orchestrates the serialization and deserialization of Grasshopper objects
    /// using registered object handlers in priority order.
    /// </summary>
    internal static class ObjectHandlerOrchestrator
    {
        [ThreadStatic]
        private static GetOptions? _currentOptions;

        /// <summary>
        /// Gets the serialization options for the current thread during a <see cref="Serialize"/> call.
        /// Handlers can read this to respect flags such as <see cref="GetOptions.IncludeInternalizedData"/>.
        /// </summary>
        internal static GetOptions? CurrentOptions => _currentOptions;

        /// <summary>
        /// Serializes a Grasshopper document object to a GhJSON component.
        /// Applies all compatible handlers in priority order using shared state.
        /// Handlers build upon each other's work, enabling natural dependency chains.
        /// </summary>
        /// <param name="obj">The document object to serialize.</param>
        /// <returns>The serialized component.</returns>
        public static GhJsonComponent Serialize(IGH_DocumentObject obj)
        {
            return Serialize(obj, null);
        }

        /// <summary>
        /// Serializes a Grasshopper document object to a GhJSON component with options.
        /// </summary>
        /// <param name="obj">The document object to serialize.</param>
        /// <param name="options">Serialization options.</param>
        /// <returns>The serialized component.</returns>
        public static GhJsonComponent Serialize(IGH_DocumentObject obj, GetOptions? options)
        {
#if DEBUG
            Debug.WriteLine($"[ObjectHandlerOrchestrator.Serialize] Serializing object: {obj?.Name}, Type: {obj?.GetType().Name}");
#endif

            var previousOptions = _currentOptions;
            _currentOptions = options;

            try
            {
                var component = new GhJsonComponent();

                // Pre-initialize lists to ensure handlers only add to them, never overwrite
                component.InputSettings = new List<GhJsonParameterSettings>();
                component.OutputSettings = new List<GhJsonParameterSettings>();

                var handlerCount = 0;

                foreach (var handler in ObjectHandlerRegistry.GetAll())
                {
                    if (handler.CanHandle(obj))
                    {
                        // Sequential stateful execution: handlers build on shared component
                        handler.Serialize(obj, component);
                        handlerCount++;
                    }
                }

#if DEBUG
                Debug.WriteLine($"[ObjectHandlerOrchestrator.Serialize] Applied {handlerCount} handlers, ComponentName: {component.Name}");
#endif

                return component;
            }
            catch (Exception ex)
            {
                // A single misbehaving object (e.g., a corrupted scribble or third-party
                // component) should not break the whole-document serialization that tools
                // such as gh_get rely on. Return a thin placeholder so the caller can
                // continue and report the skipped object.
#if DEBUG
                Debug.WriteLine($"[ObjectHandlerOrchestrator.Serialize] Failed to serialize {obj?.Name}: {ex.Message}");
#endif
                var failedComponent = new GhJsonComponent
                {
                    InputSettings = new List<GhJsonParameterSettings>(),
                    OutputSettings = new List<GhJsonParameterSettings>(),
                    Warnings = new List<string> { $"Object '{obj?.Name ?? "unknown"}' could not be serialized: {ex.Message}" },
                };

                try
                {
                    failedComponent.Name = obj?.Name;
                    failedComponent.NickName = obj?.NickName != obj?.Name ? obj?.NickName : null;
                    failedComponent.ComponentGuid = obj?.ComponentGuid;
                    failedComponent.InstanceGuid = obj?.InstanceGuid;
                    if (obj?.Attributes?.Pivot != null)
                    {
                        failedComponent.Pivot = GhJsonPivot.FromPointF(obj.Attributes.Pivot);
                    }
                }
                catch
                {
                    // Best-effort identification; if even reading these properties throws,
                    // we still keep the placeholder with the warning above.
                }

                return failedComponent;
            }
            finally
            {
                _currentOptions = previousOptions;
            }
        }

        /// <summary>
        /// Serializes multiple Grasshopper document objects.
        /// </summary>
        /// <param name="objects">The objects to serialize.</param>
        /// <returns>List of serialized components.</returns>
        public static List<GhJsonComponent> Serialize(IEnumerable<IGH_DocumentObject> objects)
        {
            return Serialize(objects, null);
        }

        /// <summary>
        /// Serializes multiple Grasshopper document objects with options.
        /// </summary>
        /// <param name="objects">The objects to serialize.</param>
        /// <param name="options">Serialization options.</param>
        /// <returns>List of serialized components.</returns>
        public static List<GhJsonComponent> Serialize(IEnumerable<IGH_DocumentObject> objects, GetOptions? options)
        {
            var components = new List<GhJsonComponent>();

            foreach (var obj in objects)
            {
                components.Add(Serialize(obj, options));
            }

            return components;
        }

        /// <summary>
        /// Deserializes a GhJSON component to configure a Grasshopper document object.
        /// Applies all compatible handlers in priority order.
        /// Note: Deserialization reads from component, so no override protection needed.
        /// </summary>
        /// <remarks>
        /// A throwing handler is contained per-component: the failure is recorded on
        /// <see cref="GhJsonComponent.Errors"/> and the remaining handlers still run, so a
        /// single misbehaving handler cannot abort the whole-document deserialization.
        /// The returned diagnostics are newly generated during this pass only — warnings
        /// and errors already persisted on the component are never replayed.
        /// </remarks>
        /// <param name="component">The component to deserialize.</param>
        /// <param name="obj">The document object to configure.</param>
        /// <returns>The typed diagnostics produced while applying handlers.</returns>
        public static List<GhJsonOperationDiagnostic> Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
#if DEBUG
            Debug.WriteLine($"[ObjectHandlerOrchestrator.Deserialize] Deserializing component: {component.Name}, TargetType: {obj?.GetType().Name}");
#endif

            using var context = HandlerExecutionContext.Begin(component, obj);
            var handlerCount = 0;
            foreach (var handler in ObjectHandlerRegistry.GetAll())
            {
                var warningCount = component.Warnings?.Count ?? 0;
                var errorCount = component.Errors?.Count ?? 0;
                try
                {
                    if (handler.CanHandle(component))
                    {
                        handler.Deserialize(component, obj);
                        handlerCount++;
                    }
                }
                catch (Exception ex)
                {
                    RecordHandlerFailure(component, handler, "deserialization", ex);
                }

                CaptureProseDiagnostics(context, component, warningCount, errorCount);
            }

#if DEBUG
            Debug.WriteLine($"[ObjectHandlerOrchestrator.Deserialize] Applied {handlerCount} handlers");
#endif

            return context.Diagnostics;
        }

        /// <summary>
        /// Applies post-placement fixups for handlers that implement <see cref="IPostPlacementHandler"/>.
        /// Must be called after the object has been added to the Grasshopper document, because some
        /// properties (e.g., <c>IScriptComponent</c> marshalling options) are reset by <c>AddedToDocument</c>.
        /// </summary>
        /// <remarks>
        /// Like <see cref="Deserialize"/>, a throwing handler is contained per-component and
        /// recorded on <see cref="GhJsonComponent.Errors"/>.
        /// </remarks>
        /// <param name="component">The source GhJSON component definition.</param>
        /// <param name="obj">The placed document object (already in the document).</param>
        /// <returns>The typed diagnostics produced while applying post-placement handlers.</returns>
        public static List<GhJsonOperationDiagnostic> PostPlacement(GhJsonComponent component, IGH_DocumentObject obj)
        {
            using var context = HandlerExecutionContext.Begin(component, obj);
            foreach (var handler in ObjectHandlerRegistry.GetAll())
            {
                var warningCount = component.Warnings?.Count ?? 0;
                var errorCount = component.Errors?.Count ?? 0;
                try
                {
                    if (handler is IPostPlacementHandler postHandler && handler.CanHandle(component))
                    {
                        postHandler.PostPlacement(component, obj);
                    }
                }
                catch (Exception ex)
                {
                    RecordHandlerFailure(component, handler, "post-placement", ex);
                }

                CaptureProseDiagnostics(context, component, warningCount, errorCount);
            }

            return context.Diagnostics;
        }

        /// <summary>
        /// Rewrites live instance-GUID references stored inside extension
        /// payloads to document-local component ids. Runs once after a capture
        /// pass has assigned every component id, dispatching each component to
        /// the registered <see cref="IDocumentLinkHandler"/> implementations that
        /// claim it. A throwing handler is contained per-component: the failure
        /// is recorded on <see cref="GhJsonComponent.Errors"/> and the remaining
        /// handlers/components still run.
        /// </summary>
        /// <param name="components">The captured components.</param>
        /// <param name="guidToId">Instance GUID → document-local component id.</param>
        public static void ConvertDocumentLinkGuids(
            IReadOnlyList<GhJsonComponent> components,
            IReadOnlyDictionary<Guid, int> guidToId)
        {
            foreach (var handler in ObjectHandlerRegistry.GetAll())
            {
                if (handler is not IDocumentLinkHandler linkHandler)
                {
                    continue;
                }

                foreach (var component in components)
                {
                    try
                    {
                        if (handler.CanHandle(component))
                        {
                            linkHandler.ConvertLinkGuidsToIds(component, guidToId);
                        }
                    }
                    catch (Exception ex)
                    {
                        RecordHandlerFailure(component, handler, "link-id conversion", ex);
                    }
                }
            }
        }

        /// <summary>
        /// Applies document links for handlers that implement
        /// <see cref="IDocumentLinkHandler"/>. Must be called after every
        /// component has been placed so numeric component ids resolve to live
        /// objects.
        /// </summary>
        /// <remarks>
        /// Like <see cref="Deserialize"/>, a throwing handler is contained
        /// per-component and recorded on <see cref="GhJsonComponent.Errors"/>.
        /// </remarks>
        /// <param name="component">The source GhJSON component definition.</param>
        /// <param name="obj">The placed document object.</param>
        /// <param name="idToObject">Document-local component id → placed object.</param>
        /// <returns>The typed diagnostics produced while resolving links.</returns>
        public static List<GhJsonOperationDiagnostic> ApplyDocumentLinks(
            GhJsonComponent component,
            IGH_DocumentObject obj,
            IReadOnlyDictionary<int, IGH_DocumentObject> idToObject)
        {
            using var context = HandlerExecutionContext.Begin(component, obj);
            foreach (var handler in ObjectHandlerRegistry.GetAll())
            {
                var warningCount = component.Warnings?.Count ?? 0;
                var errorCount = component.Errors?.Count ?? 0;
                try
                {
                    if (handler is IDocumentLinkHandler linkHandler && handler.CanHandle(component))
                    {
                        linkHandler.ApplyDocumentLinks(component, obj, idToObject);
                    }
                }
                catch (Exception ex)
                {
                    RecordHandlerFailure(component, handler, "document-link resolution", ex);
                }

                CaptureProseDiagnostics(context, component, warningCount, errorCount);
            }

            return context.Diagnostics;
        }

        /// <summary>
        /// Converts warning/error entries a handler appended to the component's
        /// prose lists during its turn into typed diagnostics, so third-party
        /// handlers keep working through the mutable <see cref="IObjectHandler"/>
        /// signatures while consumers still get stable codes. Entries that were
        /// already on the component before the pass are never replayed.
        /// </summary>
        private static void CaptureProseDiagnostics(
            HandlerExecutionContext context,
            GhJsonComponent component,
            int warningCount,
            int errorCount)
        {
            if (component.Warnings != null)
            {
                for (var i = warningCount; i < component.Warnings.Count; i++)
                {
                    context.Report(GhJsonDiagnosticSeverity.Warning, "handler.warning", component.Warnings[i]);
                }
            }

            if (component.Errors != null)
            {
                for (var i = errorCount; i < component.Errors.Count; i++)
                {
                    context.Report(GhJsonDiagnosticSeverity.Error, "handler.error", component.Errors[i]);
                }
            }
        }

        /// <summary>
        /// Records a deserialization-time handler failure on the component's
        /// <see cref="GhJsonComponent.Errors"/> list so callers (results, telemetry) can
        /// detect partial failures that would otherwise be invisible.
        /// </summary>
        private static void RecordHandlerFailure(GhJsonComponent component, IObjectHandler handler, string operation, Exception ex)
        {
            var handlerName = handler?.GetType().Name ?? "unknown";
            var message = $"Handler '{handlerName}' failed during {operation} of '{component?.Name ?? "unknown"}': {ex.Message}";

#if DEBUG
            Debug.WriteLine($"[ObjectHandlerOrchestrator] {message}");
#endif

            if (component == null)
            {
                return;
            }

            component.Errors ??= new List<string>();
            component.Errors.Add(message);
        }
    }
}
