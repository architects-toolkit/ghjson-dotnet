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
using GhJSON.Core.NameResolution;
using GhJSON.Core.SchemaModels;
using GhJSON.Grasshopper.Diagnostics;
using GhJSON.Grasshopper.Serialization;
using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Special;

namespace GhJSON.Grasshopper.Deserialization
{
    /// <summary>
    /// Creates Grasshopper document objects from GhJSON components.
    /// </summary>
    internal static class ComponentInstantiator
    {
        /// <summary>
        /// Proxy lookup seam: production code resolves through
        /// <see cref="Instances.ComponentServer"/>; tests substitute this
        /// delegate because the component server cannot initialize off-Rhino.
        /// </summary>
        internal static Func<Guid, IGH_ObjectProxy?>? EmitObjectProxyOverride { get; set; }

        private static IGH_ObjectProxy? EmitProxy(Guid guid)
        {
            return EmitObjectProxyOverride != null
                ? EmitObjectProxyOverride(guid)
                : Instances.ComponentServer.EmitObjectProxy(guid);
        }

        /// <summary>
        /// Creates a document object from a GhJSON component definition.
        /// <para>Resolution order (first match wins):</para>
        /// <list type="number">
        ///   <item>Explicit <c>ComponentGuid</c>.</item>
        ///   <item>Exact component name match (only when no <c>componentGuid</c> is declared).</item>
        ///   <item>Alias resolution (<see cref="ComponentNameResolver.ResolveAlias"/> — deterministic; only without <c>componentGuid</c>).</item>
        ///   <item>Extension key → GUID (deterministic, via registered handlers).</item>
        ///   <item>Extension key → handler's canonical name → fuzzy match (first source of truth; only without <c>componentGuid</c>).</item>
        ///   <item>Original name → fuzzy match (second source of truth; only without <c>componentGuid</c>).</item>
        /// </list>
        /// <para>
        /// A declared <c>componentGuid</c> makes identity strict: when neither it
        /// nor any extension-key GUID resolves, creation fails with a
        /// <c>component.unresolved-identity</c> diagnostic instead of falling
        /// back to name substitution, which would silently instantiate a
        /// different component type.
        /// </para>
        /// </summary>
        /// <param name="component">The component definition.</param>
        /// <param name="options">Deserialization options.</param>
        /// <param name="diagnostics">Optional collection that receives the typed
        /// diagnostics produced while instantiating and configuring the object.</param>
        /// <returns>The created document object, or null if creation failed. When creation
        /// throws, the component's <see cref="GhJsonComponent.Errors"/> list records the
        /// failure so callers can report it, and null is returned.</returns>
        public static IGH_DocumentObject? Create(
            GhJsonComponent component,
            DeserializationOptions options,
            ICollection<GhJsonOperationDiagnostic>? diagnostics = null)
        {
#if DEBUG
            Debug.WriteLine($"[ComponentInstantiator.Create] Creating component: {component.Name ?? "unknown"}, GUID: {component.ComponentGuid}");
#endif

            try
            {
                var proxy = Resolve(component, out var unresolvedIdentity);

                IGH_DocumentObject? obj;

                if (proxy == null)
                {
#if DEBUG
                    Debug.WriteLine($"[ComponentInstantiator.Create] Failed to resolve component: {component.Name ?? component.ComponentGuid?.ToString()}");
#endif
                    if (unresolvedIdentity)
                    {
                        var message =
                            $"Component '{component.Name ?? component.ComponentGuid?.ToString() ?? "unknown"}' " +
                            $"declares componentGuid '{component.ComponentGuid}' but no installed plugin serves " +
                            "that component type. The component was skipped instead of being substituted by name.";
                        component.Errors ??= new List<string>();
                        component.Errors.Add(message);
                        diagnostics?.Add(new GhJsonOperationDiagnostic(
                            GhJsonDiagnosticSeverity.Error,
                            "component.unresolved-identity",
                            message,
                            component.Id,
                            component.Name));
                    }

                    return null;
                }

                obj = proxy.CreateInstance();
                if (obj == null)
                {
#if DEBUG
                    Debug.WriteLine($"[ComponentInstantiator.Create] Proxy resolved but CreateInstance() returned null for: {proxy.Desc.Name}");
#endif
                    return null;
                }

                // Identity fallback: the declared componentGuid was unserved and
                // an extension key's canonical GUID resolved instead. The placed
                // object works (the captured extension carries the inner state)
                // but carries the base type's identity — a re-capture would emit
                // that base type's componentGuid. Surface this honestly.
                if (component.ComponentGuid.HasValue &&
                    component.ComponentGuid != Guid.Empty &&
                    proxy.Guid != component.ComponentGuid.Value &&
                    EmitProxy(component.ComponentGuid.Value) == null)
                {
                    var claim = ResolveFallbackClaim(component, proxy);
                    var placedName = proxy.Desc?.Name ?? proxy.Guid.ToString();
                    var message =
                        $"Component '{component.Name ?? component.ComponentGuid?.ToString() ?? "unknown"}' " +
                        $"declares componentGuid '{component.ComponentGuid}' which no installed plugin serves; " +
                        $"it was rebuilt through the '{claim}' extension identity as '{placedName}' " +
                        "instead. The placed component works but carries the base type's identity — " +
                        "a later re-capture emits the base type's componentGuid.";
                    diagnostics?.Add(new GhJsonOperationDiagnostic(
                        GhJsonDiagnosticSeverity.Warning,
                        "component.identity-fallback",
                        message,
                        component.Id,
                        component.Name));
                }

#if DEBUG
                Debug.WriteLine($"[ComponentInstantiator.Create] Created object: {obj.Name}, Type: {obj.GetType().Name}");
#endif

                // Preserve instance GUID when not regenerating
                if (!options.RegenerateInstanceGuids &&
                    component.InstanceGuid.HasValue &&
                    component.InstanceGuid.Value != Guid.Empty)
                {
                    obj.NewInstanceGuid(component.InstanceGuid.Value);
#if DEBUG
                    Debug.WriteLine($"[ComponentInstantiator.Create] Preserved InstanceGuid: {component.InstanceGuid.Value}");
#endif
                }

                // Create default attributes
                obj.CreateAttributes();

                // Apply properties using handlers
                var handlerDiagnostics = ObjectHandlerOrchestrator.Deserialize(component, obj);
                if (diagnostics != null)
                {
                    foreach (var diagnostic in handlerDiagnostics)
                    {
                        diagnostics.Add(diagnostic);
                    }
                }

#if DEBUG
                Debug.WriteLine($"[ComponentInstantiator.Create] Finished deserializing properties for: {obj.Name}");
#endif

                return obj;
            }
            catch (Exception ex)
            {
                // A single misbehaving component (proxy creation, attribute or handler
                // failure) must not abort deserialization of the remaining document.
                // Record the failure on the component so callers can report it.
#if DEBUG
                Debug.WriteLine($"[ComponentInstantiator.Create] Failed to create '{component.Name ?? "unknown"}': {ex.Message}");
#endif
                component.Errors ??= new List<string>();
                component.Errors.Add($"Component '{component.Name ?? "unknown"}' failed to instantiate: {ex.Message}");
                diagnostics?.Add(new GhJsonOperationDiagnostic(
                    GhJsonDiagnosticSeverity.Error,
                    "component.instantiate-failed",
                    component.Errors[^1],
                    component.Id,
                    component.Name));
                return null;
            }
        }

        /// <summary>
        /// Resolves a <see cref="GhJsonComponent"/> to an <see cref="IGH_ObjectProxy"/>
        /// using the 6-step resolution chain. <see cref="Create"/>,
        /// <see cref="CanInstantiate"/>, and the canvas placer's update-matching
        /// delegate to this method to avoid duplication.
        /// </summary>
        internal static IGH_ObjectProxy? Resolve(GhJsonComponent component)
        {
            return Resolve(component, out _);
        }

        /// <summary>
        /// Resolves a <see cref="GhJsonComponent"/> to an <see cref="IGH_ObjectProxy"/>.
        /// </summary>
        /// <remarks>
        /// When the component carries a real <see cref="GhJsonComponent.ComponentGuid"/>
        /// (captured documents always do), resolution is <strong>strict</strong>: only
        /// explicit-GUID paths are tried — the declared GUID itself, then the
        /// deterministic GUIDs behind any registered extension keys. When every
        /// explicit path misses, the serving plugin is absent; rather than
        /// silently instantiating a different type by name, resolution fails and
        /// <paramref name="unresolvedIdentity"/> is set so the caller can emit a
        /// <c>component.unresolved-identity</c> diagnostic. Components without a
        /// GUID (authored documents) keep the full name/alias/fuzzy chain.
        /// </remarks>
        internal static IGH_ObjectProxy? Resolve(GhJsonComponent component, out bool unresolvedIdentity)
        {
            unresolvedIdentity = false;
            IGH_ObjectProxy? proxy = null;
            var extensions = component.ComponentState?.Extensions;

            var hasExplicitGuid = component.ComponentGuid.HasValue && component.ComponentGuid != Guid.Empty;

            // 1. Explicit GUID
            if (hasExplicitGuid)
            {
#if DEBUG
                Debug.WriteLine($"[Resolve] Trying GUID: {component.ComponentGuid}");
#endif
                proxy = EmitProxy(component.ComponentGuid!.Value);
                if (proxy != null) return proxy;
            }
            else
            {
                // 2. Exact name match
                if (!string.IsNullOrEmpty(component.Name))
                {
#if DEBUG
                    Debug.WriteLine($"[Resolve] Trying exact name: {component.Name}");
#endif
                    proxy = FindProxyByName(component.Name, component.Library);
                    if (proxy != null) return proxy;
                }

                // 3. Alias resolution (deterministic, no fuzzy)
                if (!string.IsNullOrEmpty(component.Name))
                {
                    var canonical = ComponentNameResolver.ResolveAlias(component.Name);
                    if (canonical != null)
                    {
#if DEBUG
                        Debug.WriteLine($"[Resolve] Alias resolved '{component.Name}' → '{canonical}'");
#endif
                        proxy = FindProxyByName(canonical, component.Library);
                        if (proxy != null) return proxy;
                    }
                }
            }

            // 4. Extension key → GUID (deterministic, via registered handlers).
            // Allowed under strict identity too: a registered extension key is
            // another explicit identity claim, never a name substitute.
            if (extensions != null)
            {
                foreach (var key in extensions.Keys)
                {
                    var guid = ObjectHandlerRegistry.ResolveExtensionKeyToGuid(key);
                    if (guid.HasValue)
                    {
#if DEBUG
                        Debug.WriteLine($"[Resolve] Extension key '{key}' → GUID {guid.Value}");
#endif
                        proxy = EmitProxy(guid.Value);
                        if (proxy != null) return proxy;
                    }
                }
            }

            if (hasExplicitGuid)
            {
                // Strict identity: every explicit-GUID path missed, so the
                // plugin that serves this type is absent. Name substitution
                // would corrupt semantics by creating a different component.
                unresolvedIdentity = true;
                return null;
            }

            // 5. Extension key → handler's canonical name → fuzzy match
            if (extensions != null)
            {
                foreach (var key in extensions.Keys)
                {
                    var handlerName = ObjectHandlerRegistry.ResolveExtensionKeyToComponentName(key);
                    if (handlerName != null)
                    {
#if DEBUG
                        Debug.WriteLine($"[Resolve] Extension key '{key}' → handler name '{handlerName}', trying fuzzy");
#endif
                        proxy = FindProxyByFuzzyName(handlerName, null);
                        if (proxy != null) return proxy;
                    }
                }
            }

            // 6. Original name → fuzzy match
            if (!string.IsNullOrEmpty(component.Name))
            {
#if DEBUG
                Debug.WriteLine($"[Resolve] Trying fuzzy name resolution: {component.Name}");
#endif
                proxy = FindProxyByFuzzyName(component.Name, component.Library);
            }

            return proxy;
        }

        /// <summary>
        /// Finds which extension key's canonical GUID produced
        /// <paramref name="proxy"/> — the identity claim the fallback path
        /// used. Falls back to the extension list's first key when the lookup
        /// cannot pinpoint one.
        /// </summary>
        private static string ResolveFallbackClaim(GhJsonComponent component, IGH_ObjectProxy proxy)
        {
            var extensions = component.ComponentState?.Extensions;
            if (extensions != null)
            {
                foreach (var key in extensions.Keys)
                {
                    var guid = ObjectHandlerRegistry.ResolveExtensionKeyToGuid(key);
                    if (guid.HasValue && guid.Value == proxy.Guid)
                    {
                        return key;
                    }
                }
            }

            return "extension";
        }

        /// <summary>
        /// Checks if a component can be instantiated using the same resolution
        /// chain as <see cref="Create"/>.
        /// </summary>
        public static bool CanInstantiate(GhJsonComponent component)
        {
            var proxy = Resolve(component);
#if DEBUG
            Debug.WriteLine(proxy != null
                ? $"[CanInstantiate] Can instantiate: {component.Name ?? "unknown"} → {proxy.Desc.Name}"
                : $"[CanInstantiate] Cannot instantiate: {component.Name ?? component.ComponentGuid?.ToString() ?? "unknown"}");
#endif
            return proxy != null;
        }

        #region Proxy Lookup Helpers

        /// <summary>
        /// Finds the best matching proxy by exact name, optionally filtered by library.
        /// Obsolete proxies (<see cref="IGH_ObjectProxy.Obsolete"/>) are never returned:
        /// name-based resolution requires a current implementation. When multiple
        /// non-obsolete proxies match, the highest type priority score wins.
        /// </summary>
        private static IGH_ObjectProxy? FindProxyByName(string name, string? library)
        {
            try
            {
                var matches = new List<IGH_ObjectProxy>();

                foreach (var proxy in Instances.ComponentServer.ObjectProxies)
                {
                    if (proxy.Desc.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!string.IsNullOrEmpty(library) &&
                            !proxy.Desc.Category.Equals(library, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        matches.Add(proxy);
                    }
                }

                if (matches.Count == 0)
                {
#if DEBUG
                    Debug.WriteLine($"[FindProxyByName] No matches for '{name}'");
#endif
                    return null;
                }

                // Obsolete proxies never win by name: only an explicit ComponentGuid
                // (EmitObjectProxy) may instantiate a deprecated component, so files that
                // reference one by name fail resolution rather than silently degrading.
                var candidates = matches.Where(m => !IsObsolete(m)).ToList();
                if (candidates.Count == 0)
                {
#if DEBUG
                    Debug.WriteLine($"[FindProxyByName] '{name}' matched only obsolete proxies; refusing.");
#endif
                    return null;
                }

#if DEBUG
                var scored = candidates.Select(m => new
                {
                    Proxy = m,
                    Score = ComponentTypeResolver.CalculateTypePriorityScore(m.Type),
                    TypeName = m.Type?.Name ?? "unknown"
                }).OrderByDescending(x => x.Score).ToList();

                Debug.WriteLine($"[FindProxyByName] Found {candidates.Count} candidate(s) for '{name}':");
                foreach (var s in scored)
                {
                    Debug.WriteLine($"  - {s.Proxy.Desc.Name} (Lib: {s.Proxy.Desc.Category}, Type: {s.TypeName}, Score: {s.Score})");
                }
#endif

                return candidates
                    .OrderByDescending(m => ComponentTypeResolver.CalculateTypePriorityScore(m.Type))
                    .First();
            }
            catch (Exception ex)
            {
#if DEBUG
                Debug.WriteLine($"[FindProxyByName] Exception for '{name}': {ex.Message}");
#endif
                return null;
            }
        }

        /// <summary>
        /// Checks proxy metadata for the obsolete flag. Guarded: a proxy that fails to
        /// report is treated as non-obsolete so resolution still proceeds.
        /// </summary>
        private static bool IsObsolete(IGH_ObjectProxy proxy)
        {
            try
            {
                return proxy.Obsolete;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Resolves a component name using alias lookup and fuzzy matching, then finds the proxy.
        /// </summary>
        private static IGH_ObjectProxy? FindProxyByFuzzyName(string name, string? library)
        {
            var resolvedName = ResolveComponentName(name, library);
            if (resolvedName == null)
            {
                return null;
            }

#if DEBUG
            Debug.WriteLine($"[FindProxyByFuzzyName] Resolved '{name}' → '{resolvedName}'");
#endif

            return FindProxyByName(resolvedName, library);
        }

        /// <summary>
        /// Resolves a component name using alias lookup and fuzzy matching against
        /// all components registered in the Grasshopper component server. Obsolete
        /// proxies are excluded from the candidate pool so a fuzzy match can never
        /// resolve to a deprecated implementation.
        /// </summary>
        private static string? ResolveComponentName(string name, string? library)
        {
            var knownNames = Instances.ComponentServer.ObjectProxies
                .Where(p => !IsObsolete(p))
                .Where(p => string.IsNullOrEmpty(library) ||
                            p.Desc.Category.Equals(library, StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Desc.Name)
                .Distinct(StringComparer.OrdinalIgnoreCase);

            return ComponentNameResolver.Resolve(name, knownNames);
        }

        #endregion
    }
}
