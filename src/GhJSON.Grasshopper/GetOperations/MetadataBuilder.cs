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
using System.IO;
using System.Linq;
using System.Reflection;
using GhJSON.Core.SchemaModels;
using Grasshopper;
using Grasshopper.Kernel;

namespace GhJSON.Grasshopper.GetOperations
{
    /// <summary>
    /// Builds GhJSON metadata from Grasshopper document information and user-provided options.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The metadata builder automatically populates the following properties:
    /// </para>
    /// <list type="table">
    ///   <listheader>
    ///     <term>Property</term>
    ///     <description>Source</description>
    ///   </listheader>
    ///   <item>
    ///     <term>title</term>
    ///     <description>User override → Document file name (without extension) → null</description>
    ///   </item>
    ///   <item>
    ///     <term>description</term>
    ///     <description>User override only</description>
    ///   </item>
    ///   <item>
    ///     <term>version</term>
    ///     <description>User override only</description>
    ///   </item>
    ///   <item>
    ///     <term>author</term>
    ///     <description>User override only</description>
    ///   </item>
    ///   <item>
    ///     <term>tags</term>
    ///     <description>User override only</description>
    ///   </item>
    ///   <item>
    ///     <term>modified</term>
    ///     <description>Current UTC timestamp</description>
    ///   </item>
    ///   <item>
    ///     <term>rhinoVersion</term>
    ///     <description>Rhino.RhinoApp.Version</description>
    ///   </item>
    ///   <item>
    ///     <term>grasshopperVersion</term>
    ///     <description>Grasshopper.Versioning.Version</description>
    ///   </item>
    ///   <item>
    ///     <term>componentCount</term>
    ///     <description>Count of serialized components</description>
    ///   </item>
    ///   <item>
    ///     <term>connectionCount</term>
    ///     <description>Count of extracted connections</description>
    ///   </item>
    ///   <item>
    ///     <term>groupCount</term>
    ///     <description>Count of extracted groups</description>
    ///   </item>
    ///   <item>
    ///     <term>dependencies</term>
    ///     <description>Grasshopper libraries serving the components, excluding core libraries</description>
    ///   </item>
    ///   <item>
    ///     <term>unresolvedDependencies</term>
    ///     <description>Component types no registered library serves (markers, not names)</description>
    ///   </item>
    ///   <item>
    ///     <term>generatorName</term>
    ///     <description>User override → "ghjson-dotnet"</description>
    ///   </item>
    ///   <item>
    ///     <term>generatorVersion</term>
    ///     <description>User override → ghjson-dotnet assembly version</description>
    ///   </item>
    /// </list>
    /// </remarks>
    internal static class MetadataBuilder
    {
        /// <summary>
        /// Default generator name used when not overridden.
        /// </summary>
        internal const string DefaultGeneratorName = "ghjson-dotnet";

        /// <summary>
        /// Builds metadata from the provided context.
        /// </summary>
        /// <param name="components">The serialized components.</param>
        /// <param name="connections">The extracted connections (optional).</param>
        /// <param name="groups">The extracted groups (optional).</param>
        /// <param name="ghDocument">The source Grasshopper document (optional).</param>
        /// <param name="options">The get options containing user overrides.</param>
        /// <returns>A populated <see cref="GhJsonMetadata"/> instance.</returns>
        public static GhJsonMetadata Build(
            List<IGH_DocumentObject> components,
            List<GhJsonConnection>? connections,
            List<GhJsonGroup>? groups,
            GH_Document? ghDocument,
            GetOptions options)
        {
            var metadata = new GhJsonMetadata
            {
                Modified = DateTime.UtcNow,
                ComponentCount = components.Count,
            };

            ApplyUserOverrides(metadata, options, ghDocument);
            ApplyVersionInfo(metadata);
            ApplyCounts(metadata, connections, groups);
            ApplyGeneratorInfo(metadata, options);
            ApplyDependencies(metadata, components);

            return metadata;
        }

        /// <summary>
        /// Applies user-provided metadata overrides from options.
        /// </summary>
        private static void ApplyUserOverrides(GhJsonMetadata metadata, GetOptions options, GH_Document? ghDocument)
        {
            // Title: user override → document file name → null
            if (!string.IsNullOrWhiteSpace(options.MetadataTitle))
            {
                metadata.Title = options.MetadataTitle;
            }
            else
            {
                try
                {
                    var filePath = ghDocument?.FilePath;
                    if (!string.IsNullOrWhiteSpace(filePath))
                    {
                        metadata.Title = Path.GetFileNameWithoutExtension(filePath);
                    }
                }
                catch
                {
                    // Ignore file path errors
                }
            }

            // Description: user override only
            if (!string.IsNullOrWhiteSpace(options.MetadataDescription))
            {
                metadata.Description = options.MetadataDescription;
            }

            // Version: user override only
            if (!string.IsNullOrWhiteSpace(options.MetadataVersion))
            {
                metadata.Version = options.MetadataVersion;
            }

            // Author: user override only
            if (!string.IsNullOrWhiteSpace(options.MetadataAuthor))
            {
                metadata.Author = options.MetadataAuthor;
            }

            // Tags: user override only
            if (options.MetadataTags != null && options.MetadataTags.Count > 0)
            {
                metadata.Tags = new List<string>(options.MetadataTags);
            }
        }

        /// <summary>
        /// Applies Rhino and Grasshopper version information.
        /// </summary>
        private static void ApplyVersionInfo(GhJsonMetadata metadata)
        {
            // Rhino version
            try
            {
                metadata.RhinoVersion = Rhino.RhinoApp.Version.ToString();
            }
            catch
            {
                // Rhino might not be available in all contexts
            }

            // Grasshopper version (use Versioning.Version, not the assembly version)
            try
            {
                metadata.GrasshopperVersion = Versioning.Version.ToString();
            }
            catch
            {
                // Ignore if Grasshopper versioning is unavailable
            }
        }

        /// <summary>
        /// Applies connection and group counts.
        /// </summary>
        private static void ApplyCounts(GhJsonMetadata metadata, List<GhJsonConnection>? connections, List<GhJsonGroup>? groups)
        {
            if (connections != null)
            {
                metadata.ConnectionCount = connections.Count;
            }

            if (groups != null)
            {
                metadata.GroupCount = groups.Count;
            }
        }

        /// <summary>
        /// Applies generator name and version.
        /// </summary>
        private static void ApplyGeneratorInfo(GhJsonMetadata metadata, GetOptions options)
        {
            // Generator name: user override → default
            metadata.GeneratorName = !string.IsNullOrWhiteSpace(options.MetadataGeneratorName)
                ? options.MetadataGeneratorName
                : DefaultGeneratorName;

            // Generator version: user override → assembly version
            if (!string.IsNullOrWhiteSpace(options.MetadataGeneratorVersion))
            {
                metadata.GeneratorVersion = options.MetadataGeneratorVersion;
            }
            else
            {
                try
                {
                    var asm = typeof(MetadataBuilder).Assembly;
                    var infoVersion = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
                    metadata.GeneratorVersion = infoVersion ?? asm.GetName().Version?.ToString();
                }
                catch
                {
                    // Ignore version retrieval errors
                }
            }
        }

        /// <summary>
        /// Component-server lookup seams. Production code resolves through
        /// <see cref="Instances.ComponentServer"/>; tests substitute these
        /// delegates because the component server cannot initialize off-Rhino.
        /// </summary>
        internal static Func<IGH_DocumentObject, GH_AssemblyInfo?>? FindAssemblyByObjectOverride { get; set; }

        /// <summary>
        /// Proxy lookup seam used to classify why a component GUID is not
        /// served by any library. See <see cref="FindAssemblyByObjectOverride"/>.
        /// </summary>
        internal static Func<Guid, IGH_ObjectProxy?>? EmitObjectProxyOverride { get; set; }

        /// <summary>
        /// Collects plugin dependencies for the captured objects.
        /// </summary>
        /// <remarks>
        /// Attribution follows the Grasshopper component/library registration,
        /// not the object's CLR assembly: a component hosted inside another
        /// framework (for example a script component configured by a
        /// user-object package) is attributed to the library that serves its
        /// <see cref="IGH_DocumentObject.ComponentGuid"/>. Objects whose GUID
        /// no registered library serves are recorded in
        /// <see cref="GhJsonMetadata.UnresolvedDependencies"/>.
        /// When the component server is not loaded (off-Rhino hosts), the
        /// legacy CLR-assembly heuristic applies instead.
        /// </remarks>
        private static void ApplyDependencies(GhJsonMetadata metadata, List<IGH_DocumentObject> components)
        {
            try
            {
                if (FindAssemblyByObjectOverride != null || Instances.IsComponentServer)
                {
                    ApplyDependenciesViaComponentServer(metadata, components);
                }
                else
                {
                    ApplyDependenciesViaAssemblies(metadata, components);
                }
            }
            catch
            {
                // Ignore dependency collection errors
            }
        }

        /// <summary>
        /// Attributes each object to the Grasshopper library serving its
        /// <see cref="IGH_DocumentObject.ComponentGuid"/> via
        /// <see cref="GH_ComponentServer.FindAssemblyByObject(IGH_DocumentObject)"/>.
        /// Core libraries are skipped; unserved component GUIDs become
        /// unresolved markers (deduplicated by GUID).
        /// </summary>
        internal static void ApplyDependenciesViaComponentServer(GhJsonMetadata metadata, List<IGH_DocumentObject> components)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var unresolved = new List<GhJsonUnresolvedDependency>();
            var seenUnresolved = new HashSet<Guid>();

            foreach (var obj in components)
            {
                GH_AssemblyInfo? info = null;
                try
                {
                    info = FindAssemblyByObject(obj);
                }
                catch
                {
                    // A library that fails to report is treated as unresolved.
                }

                if (info != null)
                {
                    if (info.IsCoreLibrary)
                    {
                        continue;
                    }

                    var name = !string.IsNullOrWhiteSpace(info.Name) ? info.Name : info.AssemblyName;
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        names.Add(name!);
                    }

                    continue;
                }

                var guid = obj.ComponentGuid;
                if (!seenUnresolved.Add(guid))
                {
                    continue;
                }

                var details = UnservedDetails(guid);
                unresolved.Add(new GhJsonUnresolvedDependency
                {
                    ComponentGuid = guid,
                    Name = SafeObjectName(obj),
                    Source = details.Source,
                    Family = details.Family
                });
            }

            if (names.Count > 0)
            {
                metadata.Dependencies = names
                    .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }

            if (unresolved.Count > 0)
            {
                metadata.UnresolvedDependencies = unresolved;
            }
        }

        /// <summary>
        /// Fallback attribution by CLR assembly name, used only when the
        /// Grasshopper component server is not loaded. Matches the pre-fix
        /// behavior; unlike the server path it cannot detect unserved GUIDs.
        /// </summary>
        internal static void ApplyDependenciesViaAssemblies(GhJsonMetadata metadata, List<IGH_DocumentObject> components)
        {
            var deps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var grasshopperAssembly = typeof(Instances).Assembly.GetName().Name;

            foreach (var obj in components)
            {
                var asmName = obj.GetType().Assembly.GetName().Name;
                if (asmName != null &&
                    !asmName.StartsWith("Grasshopper", StringComparison.OrdinalIgnoreCase) &&
                    !asmName.StartsWith("RhinoCommon", StringComparison.OrdinalIgnoreCase) &&
                    !asmName.StartsWith("GH_IO", StringComparison.OrdinalIgnoreCase) &&
                    !asmName.Equals(grasshopperAssembly, StringComparison.OrdinalIgnoreCase))
                {
                    deps.Add(asmName);
                }
            }

            if (deps.Count > 0)
            {
                metadata.Dependencies = deps
                    .OrderBy(value => value, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
        }

        /// <summary>
        /// Classifies why no library serves <paramref name="componentGuid"/>:
        /// <c>userobject</c> when a user-object proxy owns the GUID,
        /// otherwise <c>unresolved</c>. When the proxy reports a declared
        /// category or a user-object file location, it also yields a
        /// best-effort product-family hint so consumers can name the package
        /// to install (for example <c>"Ladybug"</c>).
        /// </summary>
        private static (string Source, string? Family) UnservedDetails(Guid componentGuid)
        {
            try
            {
                var proxy = EmitProxy(componentGuid);
                if (proxy != null && proxy.Kind == GH_ObjectType.UserObject)
                {
                    return (GhJsonUnresolvedDependency.SourceUserObject, UnservedFamily(proxy));
                }
            }
            catch
            {
                // Fall through to the generic marker.
            }

            return (GhJsonUnresolvedDependency.SourceUnresolved, null);
        }

        /// <summary>
        /// Best-effort product-family hint for an unserved user-object proxy:
        /// the declared component category when the proxy reports one
        /// (Ladybug Tools user objects declare <c>"Ladybug"</c>,
        /// <c>"Honeybee"</c>, <c>"Dragonfly"</c>, …), else the product folder
        /// containing the <c>.ghuser</c> file — the parent directory of a
        /// conventional <c>&lt;product&gt;/user_objects/*.ghuser</c> path.
        /// Returns <see langword="null"/> when neither source reports
        /// anything meaningful.
        /// </summary>
        private static string? UnservedFamily(IGH_ObjectProxy proxy)
        {
            try
            {
                var category = proxy.Desc?.Category;
                if (!string.IsNullOrWhiteSpace(category))
                {
                    return category;
                }
            }
            catch
            {
                // A proxy that cannot report its descriptor still gets a folder hint.
            }

            try
            {
                var location = proxy.Location;
                if (!string.IsNullOrWhiteSpace(location))
                {
                    var parentName = Path.GetFileName(Path.GetDirectoryName(location));
                    if (string.Equals(parentName, "user_objects", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(parentName, "UserObjects", StringComparison.OrdinalIgnoreCase))
                    {
                        // Conventional layout: <product>/user_objects/<file>.ghuser —
                        // the product folder is the grandparent directory.
                        parentName = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(location)));
                    }

                    return string.IsNullOrWhiteSpace(parentName) ? null : parentName;
                }
            }
            catch
            {
                // Location probing is a hint only — never fail metadata over it.
            }

            return null;
        }

        private static string? SafeObjectName(IGH_DocumentObject obj)
        {
            try
            {
                return obj.Name;
            }
            catch
            {
                return null;
            }
        }

        private static GH_AssemblyInfo? FindAssemblyByObject(IGH_DocumentObject obj)
        {
            return FindAssemblyByObjectOverride != null
                ? FindAssemblyByObjectOverride(obj)
                : Instances.ComponentServer.FindAssemblyByObject(obj);
        }

        private static IGH_ObjectProxy? EmitProxy(Guid guid)
        {
            return EmitObjectProxyOverride != null
                ? EmitObjectProxyOverride(guid)
                : Instances.ComponentServer.EmitObjectProxy(guid);
        }
    }
}
