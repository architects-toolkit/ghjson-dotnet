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
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.Serialization
{
    /// <summary>
    /// Optional contract for <see cref="IObjectHandler"/> implementations whose
    /// captured state references other document objects (solver genome lists,
    /// object selections, etc.). Such references are stored inside the handler's
    /// extension payload as live <see cref="Grasshopper.Kernel.GH_InstanceDescription.InstanceGuid"/>
    /// values during <see cref="IObjectHandler.Serialize"/>, rewritten to
    /// document-local numeric ids by <see cref="ConvertLinkGuidsToIds"/> once the
    /// capture pass has assigned component ids, and resolved back to live objects
    /// by <see cref="ApplyDocumentLinks"/> after all objects have been placed.
    /// </summary>
    /// <remarks>
    /// Dispatch is keyed through <see cref="IObjectHandler.CanHandle(GhJsonComponent)"/>:
    /// the link passes only run for components the handler claims.
    /// </remarks>
    public interface IDocumentLinkHandler
    {
        /// <summary>
        /// Rewrites live instance-GUID references inside the component's
        /// extension payload to numeric component ids. Called once per captured
        /// document, after every component id has been assigned. Links whose
        /// target was not captured SHOULD be dropped (or nulled) — never left as
        /// raw GUIDs in the emitted document.
        /// </summary>
        /// <param name="component">The serialized component carrying the extension payload.</param>
        /// <param name="guidToId">Instance GUID → document-local component id.</param>
        void ConvertLinkGuidsToIds(GhJsonComponent component, IReadOnlyDictionary<System.Guid, int> guidToId);

        /// <summary>
        /// Resolves numeric component ids inside the component's extension
        /// payload back to live objects and applies them onto
        /// <paramref name="obj"/>. Called once per placed/updated object, after
        /// every component has been placed and <paramref name="idToObject"/> is
        /// complete.
        /// </summary>
        /// <param name="component">The source component definition.</param>
        /// <param name="obj">The placed document object.</param>
        /// <param name="idToObject">Document-local component id → placed object.</param>
        void ApplyDocumentLinks(GhJsonComponent component, IGH_DocumentObject obj, IReadOnlyDictionary<int, IGH_DocumentObject> idToObject);
    }
}
