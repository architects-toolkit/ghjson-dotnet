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
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Special;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization.ObjectHandlers
{
    /// <summary>
    /// Handler for the Path Mapper component (<see cref="GH_PathMapper"/>) state.
    /// Captures the ordered lexer rules under the <c>gh.pathmapper</c> extension.
    /// Restore is all-or-nothing: a malformed payload reports
    /// <c>pathmapper.invalid-state</c> and preserves the existing rules. An empty
    /// <c>rules</c> array explicitly clears the mapper. Lexer expressions are
    /// stored verbatim — they are never evaluated, and no scripts or data files
    /// are loaded.
    /// </summary>
    internal sealed class PathMapperHandler : IObjectHandler
    {
        /// <inheritdoc/>
        public int Priority => 100;

        /// <inheritdoc/>
        public string? SchemaExtensionUrl =>
            "https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/extensions/gh.pathmapper.schema.json";

        /// <inheritdoc/>
        public string ExtensionKey => "gh.pathmapper";

        /// <inheritdoc/>
        string IObjectHandler.ComponentName => "Path Mapper";

        /// <inheritdoc/>
        public bool CanHandle(IGH_DocumentObject obj)
        {
            return obj is GH_PathMapper;
        }

        /// <inheritdoc/>
        public void Serialize(IGH_DocumentObject obj, GhJsonComponent component)
        {
            if (obj is not GH_PathMapper mapper || mapper.Lexers == null)
            {
                return;
            }

            var rules = new JArray();
            foreach (var combo in mapper.Lexers)
            {
                var source = combo?.Source?.Mask;
                var target = combo?.Target?.Mask;
                if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target))
                {
                    component.Warnings ??= new List<string>();
                    component.Warnings.Add($"Component '{obj.Name}' contains an incomplete path mapping rule; path mapper state was not captured.");
                    return;
                }

                rules.Add(new JObject
                {
                    ["source"] = source,
                    ["target"] = target,
                });
            }

            component.ComponentState ??= new GhJsonComponentState();
            component.ComponentState.Extensions ??= new Dictionary<string, object>();
            component.ComponentState.Extensions[ExtensionKey] = new JObject
            {
                ["rules"] = rules,
            };
        }

        /// <inheritdoc/>
        public void Deserialize(GhJsonComponent component, IGH_DocumentObject obj)
        {
            if (obj is not GH_PathMapper mapper ||
                component?.ComponentState?.Extensions == null ||
                !component.ComponentState.Extensions.TryGetValue(ExtensionKey, out var extData))
            {
                return;
            }

            // Parsed documents materialize extension values as CLR dictionaries
            // and lists; normalize back to the JObject shape handlers emit.
            if (ExtensionPayload.ToJToken(extData) is not JObject payload)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "pathmapper.invalid-state",
                    $"Component '{obj.Name}' path mapper state was not applied: payload is not an object.");
                return;
            }

            if (!TryBuildRules(payload, out var rules, out var error))
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "pathmapper.invalid-state",
                    $"Component '{obj.Name}' path mapper state was not applied: {error}.");
                return;
            }

            if (mapper.Lexers == null)
            {
                HandlerExecutionContext.Report(
                    component,
                    GhJsonDiagnosticSeverity.Warning,
                    "pathmapper.invalid-state",
                    $"Component '{obj.Name}' path mapper has no lexer list; state was not applied.");
                return;
            }

            mapper.Lexers.Clear();
            mapper.Lexers.AddRange(rules);
        }

        /// <summary>
        /// Validates every rule and builds detached
        /// <see cref="GH_LexerCombo"/> instances so a malformed document never
        /// leaves a half-applied rule set behind. Grasshopper parses each mask
        /// into <see cref="GH_Lexer.Path"/>; combos whose masks do not parse are
        /// rejected without altering Grasshopper's expression semantics.
        /// </summary>
        private static bool TryBuildRules(JObject payload, out List<GH_LexerCombo> rules, out string? error)
        {
            rules = new List<GH_LexerCombo>();
            error = null;

            if (payload["rules"] is not JArray ruleTokens)
            {
                error = "'rules' must be an array.";
                return false;
            }

            for (var i = 0; i < ruleTokens.Count; i++)
            {
                if (ruleTokens[i] is not JObject ruleObj)
                {
                    error = $"rule {i} must be an object.";
                    return false;
                }

                var source = ruleObj["source"] is JValue { Type: JTokenType.String } sourceToken
                    ? sourceToken.Value<string>()
                    : null;
                var target = ruleObj["target"] is JValue { Type: JTokenType.String } targetToken
                    ? targetToken.Value<string>()
                    : null;

                if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target))
                {
                    error = $"rule {i} requires non-empty 'source' and 'target' strings.";
                    return false;
                }

                GH_LexerCombo rule;
                try
                {
                    rule = new GH_LexerCombo(source!, target!);
                }
                catch (Exception ex)
                {
                    error = $"rule {i} could not be parsed ({ex.Message}).";
                    return false;
                }

                if (rule.Source?.Path == null || rule.Target?.Path == null)
                {
                    error = $"rule {i} masks do not resolve to valid lexer paths.";
                    return false;
                }

                rules.Add(rule);
            }

            return true;
        }
    }
}
