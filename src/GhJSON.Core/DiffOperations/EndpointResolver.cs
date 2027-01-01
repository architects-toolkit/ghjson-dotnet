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
using System.Globalization;
using System.Linq;
using GhJSON.Core.SchemaModels;

namespace GhJSON.Core.DiffOperations
{
    /// <summary>
    /// Resolves a connection endpoint to a parameter on the referenced component
    /// following the endpoint-resolution rules of the specification §4.4:
    /// an explicit <c>paramIndex</c> is authoritative, a supplied <c>paramName</c>
    /// must agree with the parameter at that position, and a name-only endpoint
    /// must resolve uniquely by exact name or nickname (case-insensitive).
    /// </summary>
    internal static class EndpointResolver
    {
        /// <summary>
        /// The resolved identity of an endpoint's parameter: an index when the
        /// endpoint could be pinned to a parameter position, the supplied name
        /// otherwise, plus a flag for endpoints that are explicitly unresolvable
        /// (name/index disagreement, or a non-unique name against a known list).
        /// </summary>
        internal readonly struct ResolvedParam
        {
            public ResolvedParam(int? index, string? name, bool unresolved)
            {
                this.Index = index;
                this.Name = name;
                this.Unresolved = unresolved;
            }

            /// <summary>The parameter index the endpoint resolves to (explicit or looked up).</summary>
            public int? Index { get; }

            /// <summary>The parameter name carried by the endpoint, if any.</summary>
            public string? Name { get; }

            /// <summary>
            /// Whether the endpoint is unresolvable under specification §4.4
            /// (name/index disagreement, or a name with zero/multiple matches on a
            /// known parameter list). Such endpoints never match a real connection.
            /// </summary>
            public bool Unresolved { get; }

            /// <summary>
            /// A stable string identity for the resolved parameter. Index-resolved
            /// endpoints key as <c>i:&lt;index&gt;</c> so different spellings of the same
            /// port compare equal; name-only endpoints keep <c>n:&lt;name&gt;</c>;
            /// unresolvable endpoints get a collision-free <c>u:</c> form.
            /// </summary>
            public string Key
            {
                get
                {
                    if (this.Unresolved)
                    {
                        return "u:"
                            + (this.Index?.ToString(CultureInfo.InvariantCulture) ?? "_")
                            + ":"
                            + (this.Name ?? "_");
                    }

                    if (this.Index.HasValue)
                    {
                        return "i:" + this.Index.Value.ToString(CultureInfo.InvariantCulture);
                    }

                    return "n:" + (this.Name ?? "_");
                }
            }

            /// <summary>
            /// A sortable key ordering index-resolved parameters numerically first,
            /// then name-only parameters lexically, then unresolved endpoints last.
            /// </summary>
            public (int Rank, int Index, string Name) SortKey => this.Unresolved
                ? (2, this.Index ?? -1, this.Name ?? string.Empty)
                : this.Index.HasValue
                    ? (0, this.Index.Value, string.Empty)
                    : (1, -1, this.Name ?? string.Empty);
        }

        /// <summary>
        /// Indexes components by their integer <c>id</c> for endpoint lookup.
        /// Duplicate ids keep the first occurrence (endpoints are document-scoped).
        /// </summary>
        public static IReadOnlyDictionary<int, GhJsonComponent> BuildComponentMap(
            IEnumerable<GhJsonComponent>? components)
        {
            var map = new Dictionary<int, GhJsonComponent>();
            if (components == null)
            {
                return map;
            }

            foreach (var component in components)
            {
                if (component.Id.HasValue && !map.ContainsKey(component.Id.Value))
                {
                    map[component.Id.Value] = component;
                }
            }

            return map;
        }

        /// <summary>
        /// Resolves an endpoint's parameter using the referenced component's
        /// <c>outputSettings</c> for source (<c>from</c>) endpoints and
        /// <c>inputSettings</c> for destination (<c>to</c>) endpoints — the lists
        /// bind to parameters positionally, so an entry's index is the
        /// <c>paramIndex</c>. When the primary list is absent or empty the other
        /// list is consulted (standalone parameters may carry either side).
        /// </summary>
        /// <param name="endpoint">The endpoint to resolve.</param>
        /// <param name="isSource">True for <c>from</c> (output) endpoints, false for <c>to</c> (input).</param>
        /// <param name="componentsById">Components of the document the connection lives in, keyed by id.</param>
        /// <returns>The resolved parameter identity.</returns>
        public static ResolvedParam Resolve(
            GhJsonConnectionEndpoint endpoint,
            bool isSource,
            IReadOnlyDictionary<int, GhJsonComponent>? componentsById)
        {
            List<GhJsonParameterSettings>? settings = null;
            if (componentsById != null && componentsById.TryGetValue(endpoint.Id, out var component))
            {
                var primary = isSource ? component.OutputSettings : component.InputSettings;
                var secondary = isSource ? component.InputSettings : component.OutputSettings;
                settings = primary == null || primary.Count == 0 ? secondary : primary;
            }

            if (endpoint.ParamIndex.HasValue)
            {
                // Index is authoritative; a supplied name must agree when the
                // parameter list is known and covers that position.
                if (!string.IsNullOrEmpty(endpoint.ParamName)
                    && settings != null
                    && endpoint.ParamIndex.Value >= 0
                    && endpoint.ParamIndex.Value < settings.Count
                    && !Matches(settings[endpoint.ParamIndex.Value], endpoint.ParamName!))
                {
                    return new ResolvedParam(endpoint.ParamIndex, endpoint.ParamName, unresolved: true);
                }

                return new ResolvedParam(endpoint.ParamIndex, endpoint.ParamName, unresolved: false);
            }

            if (!string.IsNullOrEmpty(endpoint.ParamName))
            {
                if (settings != null)
                {
                    var found = settings
                        .Select((entry, index) => new { entry, index })
                        .Where(x => Matches(x.entry, endpoint.ParamName!))
                        .ToList();
                    return found.Count == 1
                        ? new ResolvedParam(found[0].index, endpoint.ParamName, unresolved: false)
                        : new ResolvedParam(null, endpoint.ParamName, unresolved: true);
                }

                // The parameter list is unknown — the name cannot be disproved,
                // so keep it as the identity key rather than flagging.
                return new ResolvedParam(null, endpoint.ParamName, unresolved: false);
            }

            return new ResolvedParam(null, null, unresolved: false);
        }

        private static bool Matches(GhJsonParameterSettings entry, string name)
        {
            return string.Equals(entry.ParameterName, name, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.NickName, name, StringComparison.OrdinalIgnoreCase);
        }
    }
}
