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
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using GhJSON.Core.FixOperations;
using GhJSON.Core.MergeOperations;
using GhJSON.Core.NameResolution;
using GhJSON.Core.SchemaModels;
using GhJSON.Core.SchemaMigration;
using GhJSON.Core.Serialization;
using GhJSON.Core.Validation;

namespace GhJSON.Core
{
    /// <summary>
    /// Main entry point for GhJSON document operations.
    /// Provides a unified API for reading, writing, validating, fixing, and migrating GhJSON documents.
    /// </summary>
    public static partial class GhJson
    {
        /// <summary>
        /// Gets the current schema version.
        /// </summary>
        public static string CurrentVersion => SchemaMigrator.CurrentVersion;

        #region Document Creation

        /// <summary>
        /// Creates a new fluent builder for immutable GhJSON document creation.
        /// </summary>
        /// <returns>A new builder instance.</returns>
        public static DocumentBuilder CreateDocumentBuilder()
        {
            return DocumentBuilder.Create();
        }

        /// <summary>
        /// Creates a new fluent builder initialized from an existing document.
        /// </summary>
        /// <param name="document">Source document to copy data from.</param>
        /// <returns>A new builder instance initialized from the given document.</returns>
        public static DocumentBuilder CreateDocumentBuilder(GhJsonDocument document)
        {
            return DocumentBuilder.FromImmutable(document);
        }

        /// <summary>
        /// Creates a new metadata builder.
        /// </summary>
        /// <returns>A new metadata instance.</returns>
        public static GhJsonMetadata CreateMetadataProperty()
        {
            return new GhJsonMetadata();
        }

        /// <summary>
        /// Creates a new component builder.
        /// </summary>
        /// <returns>A new component instance.</returns>
        public static GhJsonComponent CreateComponentObject()
        {
            return new GhJsonComponent();
        }

        /// <summary>
        /// Creates a new parameter settings builder.
        /// </summary>
        /// <returns>A new parameter settings instance.</returns>
        public static GhJsonParameterSettings CreateComponentParameterObject()
        {
            return new GhJsonParameterSettings();
        }

        /// <summary>
        /// Creates a new component state builder.
        /// </summary>
        /// <returns>A new component state instance.</returns>
        public static GhJsonComponentState CreateComponentStateObject()
        {
            return new GhJsonComponentState();
        }

        /// <summary>
        /// Creates a new connection builder.
        /// </summary>
        /// <returns>A new connection instance.</returns>
        public static GhJsonConnection CreateConnectionObject()
        {
            return new GhJsonConnection();
        }

        /// <summary>
        /// Creates a new connection endpoint builder.
        /// </summary>
        /// <returns>A new connection endpoint instance.</returns>
        public static GhJsonConnectionEndpoint CreateConnectionEndpointObject()
        {
            return new GhJsonConnectionEndpoint();
        }

        /// <summary>
        /// Creates a new group builder.
        /// </summary>
        /// <returns>A new group instance.</returns>
        public static GhJsonGroup CreateGroupObject()
        {
            return new GhJsonGroup();
        }

        #endregion

        #region Input/Output

        /// <summary>
        /// Reads a GhJSON document from a file path.
        /// </summary>
        /// <param name="path">The file path to read from.</param>
        /// <returns>The deserialized GhJSON document.</returns>
        public static GhJsonDocument FromFile(string path)
        {
            var json = File.ReadAllText(path);
            return FromJson(json);
        }

        /// <summary>
        /// Reads a GhJSON document from a stream.
        /// </summary>
        /// <param name="stream">The stream to read from.</param>
        /// <returns>The deserialized GhJSON document.</returns>
        public static GhJsonDocument FromStream(Stream stream)
        {
            using var reader = new StreamReader(stream);
            var json = reader.ReadToEnd();
            return FromJson(json);
        }

        /// <summary>
        /// Parses a JSON string into a GhJSON document.
        /// </summary>
        /// <param name="json">The JSON string to parse.</param>
        /// <returns>The deserialized GhJSON document.</returns>
        public static GhJsonDocument FromJson(string json)
        {
#if DEBUG
            Debug.WriteLine($"[GhJson.FromJson] Deserializing JSON, length: {json?.Length ?? 0}");
#endif
            var result = Serialization.GhJsonSerializer.Deserialize(json);
#if DEBUG
            Debug.WriteLine($"[GhJson.FromJson] Deserialized document with {result.Components?.Count ?? 0} components");
#endif
            return result;
        }

        /// <summary>
        /// Writes a GhJSON document to a file path.
        /// </summary>
        /// <param name="doc">The document to write.</param>
        /// <param name="path">The file path to write to.</param>
        /// <param name="options">Optional write options.</param>
        public static void ToFile(GhJsonDocument doc, string path, WriteOptions? options = null)
        {
            var json = ToJson(doc, options);
            File.WriteAllText(path, json);
        }

        /// <summary>
        /// Serializes a GhJSON document to a JSON string.
        /// </summary>
        /// <param name="doc">The document to serialize.</param>
        /// <param name="options">Optional write options.</param>
        /// <returns>The serialized JSON string.</returns>
        public static string ToJson(GhJsonDocument doc, WriteOptions? options = null)
        {
#if DEBUG
            Debug.WriteLine($"[GhJson.ToJson] Serializing document with {doc?.Components?.Count ?? 0} components");
#endif
            var result = Serialization.GhJsonSerializer.Serialize(doc, options);
#if DEBUG
            Debug.WriteLine($"[GhJson.ToJson] Serialized JSON, length: {result?.Length ?? 0}");
#endif
            return result;
        }

        #endregion

        #region Validation

        /// <summary>
        /// Validates a GhJSON document.
        /// </summary>
        /// <param name="doc">The document to validate.</param>
        /// <param name="level">The validation level.</param>
        /// <param name="schemaVersion">The schema version to validate against. Defaults to the current version.</param>
        /// <param name="preferOnline">When <c>true</c>, attempts to download the schema from the official online repository first, falling back to embedded resources on failure.</param>
        /// <returns>A validation result containing errors, warnings, and info messages.</returns>
        public static ValidationResult Validate(GhJsonDocument doc, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false)
        {
            return GhJsonValidator.Validate(doc, level, schemaVersion, preferOnline);
        }

        /// <summary>
        /// Validates a JSON string as a GhJSON document.
        /// </summary>
        /// <param name="json">The JSON string to validate.</param>
        /// <param name="level">The validation level.</param>
        /// <param name="schemaVersion">The schema version to validate against. Defaults to the current version.</param>
        /// <param name="preferOnline">When <c>true</c>, attempts to download the schema from the official online repository first, falling back to embedded resources on failure.</param>
        /// <returns>A validation result containing errors, warnings, and info messages.</returns>
        public static ValidationResult Validate(string json, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false)
        {
            return GhJsonValidator.Validate(json, level, schemaVersion, preferOnline);
        }

        /// <summary>
        /// Checks if a GhJSON document is valid.
        /// </summary>
        /// <param name="doc">The document to check.</param>
        /// <param name="level">The validation level.</param>
        /// <param name="schemaVersion">The schema version to validate against. Defaults to the current version.</param>
        /// <param name="preferOnline">When <c>true</c>, attempts to download the schema from the official online repository first, falling back to embedded resources on failure.</param>
        /// <returns>True if valid, false otherwise.</returns>
        public static bool IsValid(GhJsonDocument doc, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false)
        {
            return Validate(doc, level, schemaVersion, preferOnline).IsValid;
        }

        /// <summary>
        /// Checks if a JSON string is a valid GhJSON document.
        /// </summary>
        /// <param name="json">The JSON string to check.</param>
        /// <param name="level">The validation level.</param>
        /// <param name="schemaVersion">The schema version to validate against. Defaults to the current version.</param>
        /// <param name="preferOnline">When <c>true</c>, attempts to download the schema from the official online repository first, falling back to embedded resources on failure.</param>
        /// <returns>True if valid, false otherwise.</returns>
        public static bool IsValid(string json, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false)
        {
            return Validate(json, level, schemaVersion, preferOnline).IsValid;
        }

        /// <summary>
        /// Checks if a JSON string is a valid GhJSON document, returning a human-readable message.
        /// </summary>
        /// <param name="json">The JSON string to check.</param>
        /// <param name="message">A human-readable message describing validation errors, if any.</param>
        /// <param name="level">The validation level.</param>
        /// <param name="schemaVersion">The schema version to validate against. Defaults to the current version.</param>
        /// <param name="preferOnline">When <c>true</c>, attempts to download the schema from the official online repository first, falling back to embedded resources on failure.</param>
        /// <returns>True if valid, false otherwise.</returns>
        public static bool IsValid(string json, out string? message, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false)
        {
            message = null;

            try
            {
                var result = Validate(json, level, schemaVersion, preferOnline);
                if (result.IsValid)
                {
                    return true;
                }

                message = string.Join("; ", result.Errors.Select(e => e.ToString()));
                return false;
            }
            catch (Exception ex)
            {
                message = ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Validates a GhJSON document, preferring the online schema repository.
        /// </summary>
        public static ValidationResult ValidateOnline(GhJsonDocument doc, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null)
        {
            return Validate(doc, level, schemaVersion, preferOnline: true);
        }

        /// <summary>
        /// Validates a JSON string as a GhJSON document, preferring the online schema repository.
        /// </summary>
        public static ValidationResult ValidateOnline(string json, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null)
        {
            return Validate(json, level, schemaVersion, preferOnline: true);
        }

        /// <summary>
        /// Validates a GhJSON document asynchronously.
        /// </summary>
        public static Task<ValidationResult> ValidateAsync(GhJsonDocument doc, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false, CancellationToken cancellationToken = default)
        {
            return GhJsonValidator.ValidateAsync(doc, level, schemaVersion, preferOnline, cancellationToken);
        }

        /// <summary>
        /// Validates a JSON string as a GhJSON document asynchronously.
        /// </summary>
        public static Task<ValidationResult> ValidateAsync(string json, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false, CancellationToken cancellationToken = default)
        {
            return GhJsonValidator.ValidateAsync(json, level, schemaVersion, preferOnline, cancellationToken);
        }

        /// <summary>
        /// Checks if a GhJSON document is valid asynchronously.
        /// </summary>
        public static async Task<bool> IsValidAsync(GhJsonDocument doc, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false, CancellationToken cancellationToken = default)
        {
            var result = await ValidateAsync(doc, level, schemaVersion, preferOnline, cancellationToken).ConfigureAwait(false);
            return result.IsValid;
        }

        /// <summary>
        /// Checks if a JSON string is a valid GhJSON document asynchronously.
        /// </summary>
        public static async Task<bool> IsValidAsync(string json, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false, CancellationToken cancellationToken = default)
        {
            var result = await ValidateAsync(json, level, schemaVersion, preferOnline, cancellationToken).ConfigureAwait(false);
            return result.IsValid;
        }

        #endregion

        #region Fix Operations

        /// <summary>
        /// Fixes a GhJSON document by applying all default fix operations.
        /// </summary>
        /// <param name="doc">The document to fix.</param>
        /// <param name="options">Optional fix options.</param>
        /// <returns>A fix result containing the fixed document and applied actions.</returns>
        public static FixResult Fix(GhJsonDocument doc, FixOptions? options = null)
        {
            return DocumentFixer.Fix(doc, options);
        }

        /// <summary>
        /// Fixes document metadata (counts, timestamps).
        /// </summary>
        /// <param name="doc">The document to fix.</param>
        /// <returns>A fix result containing the fixed document and applied actions.</returns>
        public static FixResult FixMetadata(GhJsonDocument doc)
        {
            return DocumentFixer.FixMetadata(doc);
        }

        /// <summary>
        /// Assigns missing IDs to components.
        /// </summary>
        /// <param name="doc">The document to fix.</param>
        /// <returns>A fix result containing the fixed document and applied actions.</returns>
        public static FixResult AssignMissingIds(GhJsonDocument doc)
        {
            return DocumentFixer.AssignMissingIds(doc);
        }

        /// <summary>
        /// Reassigns all component IDs sequentially.
        /// </summary>
        /// <param name="doc">The document to fix.</param>
        /// <returns>A fix result containing the fixed document and applied actions.</returns>
        public static FixResult ReassignIds(GhJsonDocument doc)
        {
            return DocumentFixer.ReassignIds(doc);
        }

        /// <summary>
        /// Generates missing instance GUIDs for components.
        /// </summary>
        /// <param name="doc">The document to fix.</param>
        /// <returns>A fix result containing the fixed document and applied actions.</returns>
        public static FixResult GenerateMissingInstanceGuids(GhJsonDocument doc)
        {
            return DocumentFixer.GenerateMissingInstanceGuids(doc);
        }

        /// <summary>
        /// Regenerates all instance GUIDs.
        /// </summary>
        /// <param name="doc">The document to fix.</param>
        /// <returns>A fix result containing the fixed document and applied actions.</returns>
        public static FixResult RegenerateInstanceGuids(GhJsonDocument doc)
        {
            return DocumentFixer.RegenerateInstanceGuids(doc);
        }

        /// <summary>
        /// Normalizes enum casing (e.g. "Flatten" to "flatten") in parameter settings and extensions.
        /// </summary>
        /// <param name="doc">The document to fix.</param>
        /// <returns>A fix result containing the fixed document and applied actions.</returns>
        public static FixResult NormalizeEnumCasing(GhJsonDocument doc)
        {
            return DocumentFixer.NormalizeEnumCasing(doc);
        }

        #endregion

        #region Merge Operations

        /// <summary>
        /// Merges two GhJSON documents.
        /// </summary>
        /// <param name="baseDoc">The base document to merge into.</param>
        /// <param name="incomingDoc">The incoming document to merge from.</param>
        /// <param name="options">Optional merge options.</param>
        /// <returns>A merge result containing the merged document.</returns>
        public static MergeResult Merge(GhJsonDocument baseDoc, GhJsonDocument incomingDoc, MergeOptions? options = null)
        {
            return DocumentMerger.Merge(baseDoc, incomingDoc, options);
        }

        /// <summary>
        /// Joins multiple paginated GhJSON documents into a single document.
        /// Preserves IDs and instance GUIDs, deduplicates overlapping components,
        /// resolves boundary connections, and strips pagination metadata.
        /// </summary>
        /// <param name="pages">The paginated documents to join.</param>
        /// <returns>A page join result containing the joined document.</returns>
        public static PageJoinResult JoinPages(IEnumerable<GhJsonDocument> pages)
        {
            return PageJoiner.JoinPages(pages);
        }

        #endregion

        #region Schema Migration

        /// <summary>
        /// Migrates a GhJSON document to the target schema version.
        /// </summary>
        /// <param name="doc">The document to migrate.</param>
        /// <param name="targetVersion">The target schema version (default: current version).</param>
        /// <returns>A migration result with the migrated document.</returns>
        public static MigrationResult MigrateSchema(GhJsonDocument doc, string? targetVersion = null)
        {
            return SchemaMigrator.Migrate(doc, targetVersion);
        }

        /// <summary>
        /// Checks if a document needs migration to the target version.
        /// </summary>
        /// <param name="doc">The document to check.</param>
        /// <param name="targetVersion">The target schema version (default: current version).</param>
        /// <returns>True if migration is needed.</returns>
        public static bool NeedsMigration(GhJsonDocument doc, string? targetVersion = null)
        {
            return SchemaMigrator.NeedsMigration(doc, targetVersion);
        }

        #endregion

        #region Name Resolution

        /// <summary>
        /// Resolves a component name using the built-in alias dictionary.
        /// </summary>
        /// <param name="input">The component name or alias to resolve.</param>
        /// <returns>The canonical component name, or null if no alias matches.</returns>
        public static string? ResolveComponentAlias(string input)
        {
            return NameResolver.ResolveComponentAlias(input);
        }

        /// <summary>
        /// Resolves a component name by checking aliases first, then fuzzy matching
        /// against the provided list of known component names.
        /// </summary>
        /// <param name="input">The component name or alias to resolve.</param>
        /// <param name="knownComponentNames">The set of known canonical component names.</param>
        /// <param name="maxLevenshteinDistance">Maximum edit distance for fuzzy matching. Defaults to 3.</param>
        /// <returns>The resolved component name, or null if no match is found.</returns>
        public static string? ResolveComponentName(string input, IEnumerable<string> knownComponentNames, int maxLevenshteinDistance = 3)
        {
            return NameResolver.ResolveComponentName(input, knownComponentNames, maxLevenshteinDistance);
        }

        /// <summary>
        /// Resolves a parameter name using the built-in alias dictionary.
        /// </summary>
        /// <param name="input">The parameter name or alias to resolve.</param>
        /// <returns>The canonical parameter name, or null if no alias matches.</returns>
        public static string? ResolveParameterAlias(string input)
        {
            return NameResolver.ResolveParameterAlias(input);
        }

        /// <summary>
        /// Resolves a parameter name by checking aliases first, then fuzzy matching
        /// against the provided list of known parameter names.
        /// </summary>
        /// <param name="input">The parameter name or alias to resolve.</param>
        /// <param name="knownParameterNames">The set of known canonical parameter names.</param>
        /// <param name="maxLevenshteinDistance">Maximum edit distance for fuzzy matching. Defaults to 2.</param>
        /// <returns>The resolved parameter name, or null if no match is found.</returns>
        public static string? ResolveParameterName(string input, IEnumerable<string> knownParameterNames, int maxLevenshteinDistance = 2)
        {
            return NameResolver.ResolveParameterName(input, knownParameterNames, maxLevenshteinDistance);
        }

        #endregion
    }
}
