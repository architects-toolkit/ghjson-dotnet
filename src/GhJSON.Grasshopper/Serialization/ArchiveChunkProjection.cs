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
using GH_IO.Serialization;
using GH_IO.Types;
using Newtonsoft.Json.Linq;

namespace GhJSON.Grasshopper.Serialization
{
    /// <summary>
    /// Shared projection between a native GH_IO archive chunk
    /// (<see cref="GH_IChunk"/>) and the JSON <c>{ items, chunks }</c> shape
    /// used by archive-driven extension payloads (<c>karamba.state</c>,
    /// <c>wallacei.solver</c>). Scalars encode by JSON type:
    /// <c>gh_string</c> → string, <c>gh_bool</c> → boolean,
    /// <c>gh_int32</c> → integer, <c>gh_int64</c> → <c>{"i64": n}</c> object
    /// and finite <c>gh_double</c> → number; an indexed item run becomes an
    /// array and a child chunk a <c>{name, index?, items, chunks}</c> object —
    /// the same shape <c>gh.graphmapper</c> uses for its double-only subset.
    /// <para>
    /// Both directions take name/entry filters: capture uses them to select
    /// the non-standard archive surface (the delta a component adds on top of
    /// <c>GH_DocumentObject</c>/<c>GH_Component</c>/<c>GH_ActiveObject</c>),
    /// restore uses them to stop a crafted payload from re-stamping fields the
    /// core pipeline owns. Entries the filters reject or the scalar codec
    /// cannot represent are collected in a <c>skipped</c> list so the caller
    /// can report one diagnostic instead of aborting the whole replay.
    /// </para>
    /// </summary>
    internal static class ArchiveChunkProjection
    {
        /// <summary>
        /// Projects one archive item to its JSON scalar encoding.
        /// <see langword="false"/> for any archive type outside the
        /// string/boolean/int32/int64/double set or for a non-finite double.
        /// </summary>
        /// <param name="item">The archive item to project.</param>
        /// <param name="token">The projected JSON value on success.</param>
        /// <returns>Whether the item is representable.</returns>
        internal static bool TryProjectItem(GH_Item item, out JToken token)
        {
            switch (item.Type)
            {
                case GH_Types.gh_string:
                    token = new JValue(item._string);
                    return true;
                case GH_Types.gh_bool:
                    token = new JValue(item._bool);
                    return true;
                case GH_Types.gh_int32:
                    token = new JValue(item._int32);
                    return true;
                case GH_Types.gh_int64:
                    token = new JObject { ["i64"] = item._int64 };
                    return true;
                case GH_Types.gh_double:
                    if (double.IsFinite(item._double))
                    {
                        token = new JValue(item._double);
                        return true;
                    }

                    token = JValue.CreateNull();
                    return false;
                default:
                    token = JValue.CreateNull();
                    return false;
            }
        }

        /// <summary>
        /// Applies one JSON scalar to an archive writer, picking the
        /// <c>Set*</c> overload by JSON type: string → <c>gh_string</c>,
        /// boolean → <c>gh_bool</c>, integer → <c>gh_int32</c>,
        /// <c>{"i64": n}</c> → <c>gh_int64</c>, number → <c>gh_double</c>.
        /// </summary>
        /// <param name="writer">The archive writer to apply to.</param>
        /// <param name="name">The item name.</param>
        /// <param name="index">The item index, or a negative value for an unindexed item.</param>
        /// <param name="token">The JSON value.</param>
        /// <param name="error">Why the value was rejected, when it returns <see langword="false"/>.</param>
        /// <returns>Whether the item was set.</returns>
        internal static bool TrySetItem(GH_IWriter writer, string name, int index, JToken token, out string? error)
        {
            error = null;
            switch (token)
            {
                case JValue { Type: JTokenType.String } text:
                {
                    var value = text.Value<string>() ?? string.Empty;
                    if (index < 0)
                    {
                        writer.SetString(name, value);
                    }
                    else
                    {
                        writer.SetString(name, index, value);
                    }

                    return true;
                }

                case JValue { Type: JTokenType.Boolean } boolean:
                {
                    var value = boolean.Value<bool>();
                    if (index < 0)
                    {
                        writer.SetBoolean(name, value);
                    }
                    else
                    {
                        writer.SetBoolean(name, index, value);
                    }

                    return true;
                }

                case JValue { Type: JTokenType.Integer } integer:
                {
                    var value = integer.Value<long>();
                    if (value < int.MinValue || value > int.MaxValue)
                    {
                        error = "integer is outside the Int32 range (use {\"i64\": n} for 64-bit values)";
                        return false;
                    }

                    if (index < 0)
                    {
                        writer.SetInt32(name, (int)value);
                    }
                    else
                    {
                        writer.SetInt32(name, index, (int)value);
                    }

                    return true;
                }

                case JValue { Type: JTokenType.Float } number:
                {
                    var value = number.Value<double>();
                    if (!double.IsFinite(value))
                    {
                        error = "must be a finite number";
                        return false;
                    }

                    if (index < 0)
                    {
                        writer.SetDouble(name, value);
                    }
                    else
                    {
                        writer.SetDouble(name, index, value);
                    }

                    return true;
                }

                case JObject wide when wide.Count == 1 &&
                    wide["i64"] is JValue { Type: JTokenType.Integer } i64:
                {
                    var value = i64.Value<long>();
                    if (index < 0)
                    {
                        writer.SetInt64(name, value);
                    }
                    else
                    {
                        writer.SetInt64(name, index, value);
                    }

                    return true;
                }

                default:
                    error = "must be a string, boolean, integer, finite number or {\"i64\": n} object";
                    return false;
            }
        }

        /// <summary>
        /// Projects an archive chunk into the <c>{ "items": {...}, "chunks": [...] }</c>
        /// JSON object in <paramref name="projected"/>. Entries excluded by the
        /// filters are ignored entirely; selected entries the codec cannot
        /// represent (unprojectable item types, empty names, mixed indexed/
        /// unindexed name collisions, non-contiguous index runs) are appended
        /// to <paramref name="skipped"/> by name.
        /// </summary>
        /// <param name="chunk">The source archive chunk.</param>
        /// <param name="itemFilter">Whether an item belongs to the captured surface; <see langword="null"/> selects all.</param>
        /// <param name="chunkFilter">Whether a child chunk belongs to the captured surface; <see langword="null"/> selects all.</param>
        /// <param name="projected">The JSON object to fill with <c>items</c> and <c>chunks</c>.</param>
        /// <param name="skipped">Collects the names of selected entries that could not be projected.</param>
        internal static void ProjectChunk(
            GH_IChunk chunk,
            Func<GH_Item, bool>? itemFilter,
            Func<GH_IChunk, bool>? chunkFilter,
            JObject projected,
            List<string> skipped)
        {
            var items = new JObject();
            var indexed = new Dictionary<string, List<(int Index, JToken Value)>>(StringComparer.Ordinal);

            foreach (var item in chunk.Items)
            {
                if (itemFilter != null && !itemFilter(item))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(item.Name) || !TryProjectItem(item, out var token))
                {
                    skipped.Add(string.IsNullOrEmpty(item.Name) ? "<unnamed item>" : item.Name!);
                    continue;
                }

                if (item.HasIndex)
                {
                    if (items.ContainsKey(item.Name!))
                    {
                        skipped.Add(item.Name!);
                        continue;
                    }

                    if (!indexed.TryGetValue(item.Name!, out var series))
                    {
                        series = new List<(int Index, JToken Value)>();
                        indexed[item.Name!] = series;
                    }

                    series.Add((item.Index, token));
                }
                else
                {
                    if (indexed.ContainsKey(item.Name!) || items.ContainsKey(item.Name!))
                    {
                        skipped.Add(item.Name!);
                        continue;
                    }

                    items[item.Name!] = token;
                }
            }

            foreach (var series in indexed)
            {
                var ordered = series.Value.OrderBy(entry => entry.Index).ToList();
                var values = new JArray();
                var contiguous = true;
                for (var i = 0; i < ordered.Count; i++)
                {
                    if (ordered[i].Index != i)
                    {
                        contiguous = false;
                        break;
                    }

                    values.Add(ordered[i].Value);
                }

                if (contiguous)
                {
                    items[series.Key] = values;
                }
                else
                {
                    skipped.Add(series.Key);
                }
            }

            var chunks = new JArray();
            foreach (var child in chunk.Chunks)
            {
                if (chunkFilter != null && !chunkFilter(child))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(child.Name))
                {
                    skipped.Add("<unnamed chunk>");
                    continue;
                }

                var childProjected = new JObject();
                ProjectChunk(child, itemFilter, chunkFilter, childProjected, skipped);

                var chunkObject = new JObject { ["name"] = child.Name };
                if (child.Index >= 0)
                {
                    chunkObject["index"] = child.Index;
                }

                chunkObject["items"] = childProjected["items"];
                chunkObject["chunks"] = childProjected["chunks"];
                chunks.Add(chunkObject);
            }

            projected["items"] = items;
            projected["chunks"] = chunks;
        }

        /// <summary>
        /// <see cref="TrySetItem"/> variant for overlay populates: GH_IO
        /// <c>Set*</c> throws on a name that already exists, so the matching
        /// item (unindexed by name, indexed by name+index) is removed first.
        /// A no-op on targets that do not already hold the name.
        /// </summary>
        private static bool TrySetItemOverlay(GH_IWriter writer, string name, int index, JToken token, out string? error)
        {
            try
            {
                if (index < 0)
                {
                    writer.RemoveItem(name);
                }
                else
                {
                    writer.RemoveItem(name, index);
                }
            }
            catch
            {
            }

            return TrySetItem(writer, name, index, token, out error);
        }

        /// <summary>
        /// Seeds <paramref name="target"/> with the object's own <c>Write()</c>
        /// output — a complete, identity-faithful archive (real
        /// <c>ParameterData</c>, GUIDs, unprojectable types) — then removes the
        /// child chunks <paramref name="source"/> re-supplies so a following
        /// <see cref="TryPopulateChunk"/> overlays the delta instead of
        /// duplicating chunks. Replaying on top of the live archive means a
        /// sparse payload can only override what it lists: it can never
        /// unregister or re-stamp parameters the way a bare payload chunk can
        /// (<c>GH_Component.Read</c> resolves <c>ParameterData</c> through
        /// <c>FindChunk</c>, which auto-creates an empty chunk on loose
        /// readers and lets <c>Params.Read</c> apply zero/default counts).
        /// </summary>
        /// <param name="obj">The live document object to seed from.</param>
        /// <param name="source">The JSON payload whose chunks will be overlaid.</param>
        /// <param name="target">The loose chunk to seed and prune.</param>
        internal static void SeedReplayChunk(
            global::Grasshopper.Kernel.IGH_DocumentObject obj,
            JObject source,
            GH_LooseChunk target)
        {
            try
            {
                obj.Write(target);
            }
            catch
            {
            }

            if (source["chunks"] is not JArray payloadChunks)
            {
                return;
            }

            foreach (var c in payloadChunks.OfType<JObject>())
            {
                if (c["name"] is not JValue { Type: JTokenType.String } nameToken ||
                    nameToken.Value is not string name || name.Length == 0)
                {
                    continue;
                }

                try
                {
                    if (c["index"] is JValue { Type: JTokenType.Integer } indexToken &&
                        indexToken.Value<long>() is >= 0 and <= int.MaxValue)
                    {
                        target.RemoveChunk(name, (int)indexToken.Value<long>());
                    }
                    else
                    {
                        while (target.RemoveChunk(name))
                        {
                        }
                    }
                }
                catch
                {
                }
            }
        }

        /// <summary>
        /// Rebuilds an archive chunk from a <c>{ items, chunks }</c> JSON
        /// object. Container-shape errors (an <c>items</c> member that is not
        /// an object or a <c>chunks</c> member that is not an array) fail the
        /// whole chunk; everything else is tolerated per entry — filtered-out
        /// names, malformed entries and values the codec rejects are appended
        /// to <paramref name="skipped"/> and the rest still applies.
        /// </summary>
        /// <param name="source">The JSON chunk object.</param>
        /// <param name="target">The archive writer to populate.</param>
        /// <param name="path">A dotted path used in skip/error messages (e.g. <c>chunks[0]</c>).</param>
        /// <param name="itemNameFilter">Whether a top-level or nested item name may be replayed; <see langword="null"/> allows all.</param>
        /// <param name="chunkNameFilter">Whether a nested chunk name may be replayed; <see langword="null"/> allows all.</param>
        /// <param name="skipped">Collects a short description for every entry that was not replayed.</param>
        /// <param name="error">The structural error that aborted the chunk, when it returns <see langword="false"/>.</param>
        /// <returns>Whether the chunk container shape was valid.</returns>
        internal static bool TryPopulateChunk(
            JObject source,
            GH_IWriter target,
            string path,
            Func<string, bool>? itemNameFilter,
            Func<string, bool>? chunkNameFilter,
            List<string> skipped,
            out string? error)
        {
            error = null;

            if (source["items"] is JToken itemsToken && itemsToken is not JObject)
            {
                error = $"'{path}.items' must be an object.";
                return false;
            }

            if (source["chunks"] is JToken chunksToken && chunksToken is not JArray)
            {
                error = $"'{path}.chunks' must be an array.";
                return false;
            }

            if (source["items"] is JObject items)
            {
                foreach (var property in items.Properties())
                {
                    if (itemNameFilter != null && !itemNameFilter(property.Name))
                    {
                        skipped.Add($"'{path}.items.{property.Name}' (filtered)");
                        continue;
                    }

                    if (property.Value is JArray series)
                    {
                        if (series.Count == 0)
                        {
                            skipped.Add($"'{path}.items.{property.Name}' (empty series)");
                            continue;
                        }

                        for (var i = 0; i < series.Count; i++)
                        {
                            if (series[i] == null)
                            {
                                skipped.Add($"'{path}.items.{property.Name}[{i}]' is null");
                            }
                            else if (!TrySetItemOverlay(target, property.Name, i, series[i]!, out var elementError))
                            {
                                skipped.Add($"'{path}.items.{property.Name}[{i}]' {elementError}");
                            }
                        }
                    }
                    else if (property.Value == null)
                    {
                        skipped.Add($"'{path}.items.{property.Name}' is null");
                    }
                    else if (!TrySetItemOverlay(target, property.Name, -1, property.Value, out var itemError))
                    {
                        skipped.Add($"'{path}.items.{property.Name}' {itemError}");
                    }
                }
            }

            if (source["chunks"] is JArray chunks)
            {
                for (var i = 0; i < chunks.Count; i++)
                {
                    var childPath = $"{path}.chunks[{i}]";

                    if (chunks[i] is not JObject chunkObject)
                    {
                        skipped.Add($"'{childPath}' is not an object");
                        continue;
                    }

                    if (chunkObject["name"] is not JValue { Type: JTokenType.String } nameToken ||
                        nameToken.Value is not string name ||
                        name.Length == 0)
                    {
                        skipped.Add($"'{childPath}' has no valid 'name'");
                        continue;
                    }

                    if (chunkNameFilter != null && !chunkNameFilter(name))
                    {
                        skipped.Add($"'{childPath}' '{name}' (filtered)");
                        continue;
                    }

                    GH_IWriter child;
                    if (chunkObject["index"] is JToken indexToken)
                    {
                        if (indexToken is not JValue { Type: JTokenType.Integer } indexValue ||
                            indexValue.Value<long>() < 0 ||
                            indexValue.Value<long>() > int.MaxValue)
                        {
                            skipped.Add($"'{childPath}.index' is not a non-negative integer");
                            continue;
                        }

                        child = target.CreateChunk(name, (int)indexValue.Value<long>());
                    }
                    else
                    {
                        child = target.CreateChunk(name);
                    }

                    if (!TryPopulateChunk(
                            chunkObject, child, childPath, itemNameFilter, chunkNameFilter, skipped, out error))
                    {
                        return false;
                    }
                }
            }

            return true;
        }
    }
}
