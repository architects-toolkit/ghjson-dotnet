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
using System.Linq;
using GhJSON.Grasshopper.Serialization.ObjectHandlers;

namespace GhJSON.Grasshopper.Serialization
{
    /// <summary>
    /// Registry for object handlers.
    /// Manages handlers for serializing and deserializing specific Grasshopper objects.
    /// </summary>
    public static class ObjectHandlerRegistry
    {
        private static readonly List<IObjectHandler> Handlers = new List<IObjectHandler>();
        private static bool _initialized = false;

        /// <summary>
        /// Ensures the registry is initialized with built-in handlers.
        /// </summary>
        public static void EnsureInitialized()
        {
            if (_initialized)
            {
                return;
            }

            lock (Handlers)
            {
                if (_initialized)
                {
                    return;
                }

                // Register built-in handlers in priority order
                RegisterBuiltInHandlers();
                _initialized = true;
            }
        }

        /// <summary>
        /// Registers an object handler.
        /// </summary>
        /// <param name="handler">The handler to register.</param>
        public static void Register(IObjectHandler handler)
        {
            lock (Handlers)
            {
                Handlers.Add(handler);

                // Sort by priority (higher values first)
                Handlers.Sort((a, b) => b.Priority.CompareTo(a.Priority));
            }
        }

        /// <summary>
        /// Unregisters an object handler.
        /// </summary>
        /// <param name="handler">The handler to unregister.</param>
        public static void Unregister(IObjectHandler handler)
        {
            lock (Handlers)
            {
                Handlers.Remove(handler);
            }
        }

        /// <summary>
        /// Gets all registered handlers in priority order.
        /// </summary>
        /// <returns>An enumerable of all registered handlers.</returns>
        public static IEnumerable<IObjectHandler> GetAll()
        {
            EnsureInitialized();
            lock (Handlers)
            {
                return Handlers.ToList();
            }
        }

        /// <summary>
        /// Gets all schema extension URLs from registered handlers.
        /// </summary>
        /// <returns>An enumerable of schema extension URLs.</returns>
        public static IEnumerable<string> GetSchemaExtensionUrls()
        {
            EnsureInitialized();
            lock (Handlers)
            {
                return Handlers
                    .Where(h => !string.IsNullOrEmpty(h.SchemaExtensionUrl))
                    .Select(h => h.SchemaExtensionUrl!)
                    .Distinct()
                    .ToList();
            }
        }

        /// <summary>
        /// Resolves an extension key to a component GUID by querying registered handlers.
        /// Returns <c>null</c> if no handler matches or the matching handler has no known GUID.
        /// </summary>
        /// <param name="extensionKey">The extension key to resolve (e.g., "gh.python", "gh.panel").</param>
        /// <returns>The component GUID, or null.</returns>
        internal static Guid? ResolveExtensionKeyToGuid(string extensionKey)
        {
            EnsureInitialized();
            lock (Handlers)
            {
                foreach (var handler in Handlers)
                {
                    if (string.Equals(handler.ExtensionKey, extensionKey, StringComparison.Ordinal))
                    {
                        var guid = handler.ComponentGuid;
                        if (guid != Guid.Empty)
                        {
                            return guid;
                        }
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Resolves an extension key to a canonical component name by querying registered handlers.
        /// Returns <c>null</c> if no handler matches.
        /// </summary>
        /// <param name="extensionKey">The extension key to resolve (e.g., "gh.python", "gh.panel").</param>
        /// <returns>The component name, or null.</returns>
        internal static string? ResolveExtensionKeyToComponentName(string extensionKey)
        {
            EnsureInitialized();
            lock (Handlers)
            {
                foreach (var handler in Handlers)
                {
                    if (string.Equals(handler.ExtensionKey, extensionKey, StringComparison.Ordinal))
                    {
                        return handler.ComponentName;
                    }
                }
            }

            return null;
        }

        private static void RegisterBuiltInHandlers()
        {
            // Pre-variable handlers (priority 1200) - the cluster's embedded
            // document must be wrapped (producing its outer parameters) before
            // variable-parameter reconciliation binds input/output settings
            Register(new ClusterHandler());

            // Pre-core handlers (priority 1100) - variable parameters must exist
            // before names, modifiers, data and connections are applied
            Register(new VariableParametersHandler());

            // Core handlers (priority 1000) - process first, establish base component structure
            Register(new IdentificationHandler());
            Register(new PivotHandler());
            Register(new SelectedPropertyHandler());
            Register(new LockedPropertyHandler());
            Register(new HiddenPropertyHandler());
            Register(new RuntimeMessagesHandler());
            Register(new IOIdentificationHandler());
            Register(new IOModifiersHandler());
            Register(new InternalizedDataHandler());

            // Extension handlers (priority 100) - component-specific, run after core
            Register(new NumberSliderHandler());
            Register(new PanelHandler());
            Register(new FilePathHandler());
            Register(new ScribbleHandler());
            Register(new ValueListHandler());
            Register(new ButtonHandler());
            Register(new ToggleHandler());
            Register(new ColorSwatchHandler());
            Register(new ScriptIOHandler());
            Register(new CSharpScriptHandler());
            Register(new PythonScriptHandler());
            Register(new IronPythonScriptHandler());
            Register(new VBScriptHandler());
            Register(new CSharpScriptSourceHandler());
            Register(new LegacyDotNetScriptHandler());
            Register(new GhPythonScriptHandler());
            Register(new ColourWheelHandler());
            Register(new GradientHandler());
            Register(new PathMapperHandler());
            Register(new GraphMapperHandler());
            Register(new GenePoolHandler());
            Register(new GalapagosHandler());
            Register(new OctopusHandler());
            Register(new MetahopperHandler());
            Register(new UrbanoHandler());
            Register(new WallaceiHandler());
            Register(new KarambaHandler());
            Register(new IronbugHandler());
            Register(new HumanHandler());
            Register(new SmartHopperStateHandler());

            // Generic state handler (priority 0) - fallback for any unhandled extensions
            Register(new GenericStateHandler());
        }
    }
}
