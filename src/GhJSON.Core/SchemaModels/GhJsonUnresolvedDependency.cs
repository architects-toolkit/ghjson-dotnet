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
using Newtonsoft.Json;

namespace GhJSON.Core.SchemaModels
{
    /// <summary>
    /// Marks a component type whose owning Grasshopper library could not be
    /// resolved during capture. The document still needs a plugin to provide
    /// the type, but the producing environment could not name it — typically
    /// because the component GUID is not served by any library registered with
    /// the Grasshopper component server.
    /// </summary>
    public sealed class GhJsonUnresolvedDependency
    {
        /// <summary>
        /// Source marker recorded when a component's owning library cannot be
        /// resolved: no installed library serves the component GUID.
        /// </summary>
        public const string SourceUnresolved = "unresolved";

        /// <summary>
        /// Source marker recorded when the component GUID resolves to a
        /// Grasshopper user-object proxy rather than a compiled library.
        /// </summary>
        public const string SourceUserObject = "userobject";

        /// <summary>
        /// Gets or sets the component type GUID that could not be attributed
        /// to a library.
        /// </summary>
        [JsonProperty("componentGuid")]
        public Guid ComponentGuid { get; set; }

        /// <summary>
        /// Gets or sets the display name of one component instance carrying
        /// the unresolved GUID, for human context only.
        /// </summary>
        [JsonProperty("name", NullValueHandling = NullValueHandling.Ignore)]
        public string? Name { get; set; }

        /// <summary>
        /// Gets or sets why attribution failed: <see cref="SourceUnresolved"/>
        /// when no registered proxy serves the GUID, or
        /// <see cref="SourceUserObject"/> when a user-object proxy does.
        /// </summary>
        [JsonProperty("source", NullValueHandling = NullValueHandling.Ignore)]
        public string? Source { get; set; }

        /// <summary>
        /// Gets or sets a best-effort product-family hint for the missing
        /// dependency, derived from the unserved proxy — a user object's
        /// declared category (<c>"Ladybug"</c>, <c>"Honeybee"</c>, …) or,
        /// failing that, its containing product folder. Lets consumers tell
        /// the user which package to install. A hint only: consumers must not
        /// treat it as a resolvable name.
        /// </summary>
        [JsonProperty("family", NullValueHandling = NullValueHandling.Ignore)]
        public string? Family { get; set; }
    }
}
