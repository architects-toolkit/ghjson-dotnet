# Changelog

All notable changes to the GhJSON project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Fixed
- `GhJSON.Core` now compiles for its declared `netstandard2.0` target by avoiding the newer `string.Contains(string, StringComparison)` overload in legacy component-name detection.
- AI-assisted release workflows now parse newer Mistral typed content blocks correctly, using top-level text output and omitting reasoning blocks instead of treating the response array as changelog JSON.
- Release preparation now preserves a valid release boundary when AI changelog output contains an accidental `## [Unreleased]` heading, instead of producing duplicate headings without a numbered release section.

## [1.4.0] - 2026-11-30

### Changed
- GhPatch `DiffOperations` now implement index-authoritative connection-endpoint identity per specification §4.4: a new `EndpointResolver` resolves every endpoint through the referenced component's positional `inputSettings`/`outputSettings` — explicit `paramIndex` is authoritative (a supplied `paramName` must agree with that parameter's name or nickname, disagreement leaves the endpoint unresolved), and a name-only endpoint must match exactly one parameter by name or nickname (zero/multiple matches are unresolved). `ConnectionKey`/`DocumentDiffer`/`PatchApplier` compare resolved identities so the same wire spelled by index on one side and by name on the other still compares equal; diff-emitted connections gain the canonical `paramIndex` (name kept as a review aid); unresolved endpoints in `connections.add`/`remove` report `MatchNotFound`/`ConnectionNotFound` conflicts instead of matching nothing; result documents emit `connections` ordered by destination endpoint (`to.id`, then `to.paramIndex`) with per-destination wire order preserved (specification §4.6); and `DocumentNormalizer` sorts connections index-first for checksums (§2.2 normalisation)
- Archive-delta extensions (`karamba.state`, `ironbug.state`): `ParameterData` is now excluded from the captured delta as standard surface — its contents (param counts, identity GUIDs, access/optional/wire-display settings, source wiring) are owned by `inputSettings`/`outputSettings`/`connections` and the variable-param reconcile; this also silences the `InputId`/`OutputId` unprojected-item warnings on capture
- `InputId`/`OutputId` (param instance identity inside `ParameterData`) added to the standard-surface item filter on the archive-delta handlers

### Fixed
- `GH_DigitScroller` generic-state `Value` is now culture-invariant: `GH_DigitNumber`/`Scroller.Value` format and parse the digit buffer through `CurrentCulture`, so the same cells read back as different values under different locales (a buffer for display `77.500` round-trips as `77500` where `.` groups thousands and as `77.5` where `.` is the decimal point) — captured payloads and the restored `m_currentValue` diverged by machine locale. Capture now reconstructs the raw buffer directly from the `PrimaryDigits`/`PrimaryPositive` digit cells (culture-free), and restore pins `InvariantCulture` around the display-symmetric setter and assigns `m_currentValue` the emitted raw value directly instead of re-reading it through the culture-sensitive getter
- Archive-delta `Read()` replay (`karamba.state`, `ironbug.state`, `wallacei.solver`, `urbano.state`) could unregister or re-stamp the target component's parameters when the payload's `ParameterData` chunk was absent or sparse: `GH_Component.Read` resolves `ParameterData` through `FindChunk`, which auto-creates an empty chunk on `GH_LooseChunk`, and `Params.Read` then applies zero/default param counts. The replay chunk is now seeded from the target object's own `Write()` output — a complete, identity-faithful live archive including the real `ParameterData` — and the payload delta is overlaid on it (shared `ArchiveChunkProjection.SeedReplayChunk`): chunks/items the payload re-supplies are removed first (`RemoveChunk`/`RemoveItem`, required because GH_IO `Set*` throws on duplicate names), then `TryPopulateChunk` applies the delta. A sparse payload can now only override what it lists — it can never unregister or re-stamp parameters (live-verified: an items-only `ironbug.state` previously stripped `IB_OutputParams`' `OutputVariables` output)

### Added
- `ironbug.state` extension handler for Ironbug components (`Ironbug.Grasshopper.gha` 1.22.0.0 — the Ladybug Tools family OpenStudio/EnergyPlus HVAC plugin, ~266 document objects whose `Write()` surface lives on shared base classes): captures the archive delta — `InstanceVersion`/`IconDisplayMode` (`Ironbug_Component`), `_dupNum` (`Ironbug_HVACComponent`), `DataFieldSetType` (`Ironbug_ObjParams`), `_outputFrequency` (`Ironbug_OutputParams`), `OverrideMode`/`_writeMode` (`Ironbug_SaveOSModel`), `IsAirTerminalPriorToZoneEquipments`/`_allowMultiAirloops` (`Ironbug_ThermalZone`), `mapBranchToLoop` (`Ironbug_PlantBranches`), `_airloop` (VRF terminals) — verbatim under `{items, chunks}` and replays it overlaid on the object's own live archive through the native `Read()`, same contract as `karamba.state`/`urbano.state`. Dispatch matches any `IGH_Component` from the `Ironbug.Grasshopper` assembly or with an `Ironbug.Grasshopper.Component.Ironbug_Component` base-type ancestor
- Ironbug variable-input reconcile: `Ironbug_ObjParams`/`Ironbug_OutputParams` implement `IGH_VariableParameterComponent` but `CanInsertParameter` always returns false (`ObjParams.CreateParameter` throws; `OutputParams.CreateParameter` returns null), so the generic reconcile now skips them (`IronbugHandler.OwnsParameterShape`, same pattern as `ScriptIOHandler`) and the handler recreates declared `inputSettings` through the components' own APIs reached by reflection — `AddFieldToParam(IB_Field)` resolved against the replay-rebuilt `FieldSet` (matched by `FullName`/`FULLNAME`) for ObjParams, `AddVariableToParam(string)` for OutputParams; `Ironbug_PlantBranches`/`Ironbug_AirLoopBranches` keep the generic path. Missing `DataFieldSetType`, unresolved field names and per-field failures report `ironbug.missing-fieldset`/`ironbug.unresolved-fields`/`ironbug.addfield-failed`
- `README.md` plugin compatibility section: tested-plugins table (extensions, verification level, verdict per installed plugin) linking to the ghjson-spec §5 survey; refreshed the extension-handler capability bullet to list the full built-in surface
- New data type serializers: `complex:` (`Grasshopper.Kernel.Types.Complex` — `complex:re,im`), `matrix:` (`Rhino.Geometry.Matrix` — `matrix:RxC;v00,v01,…` row-major; serialization/deserialization is Rhino-gated through `rhcommon_c`), `path:` (`Grasshopper.Kernel.Data.GH_Path` — canonical `path:{i;j;…}` form, unbraced and empty payloads accepted on read), `culture:` (`CultureInfo` — `culture:<name>`, empty payload = invariant culture) and `char:` (`char:<c>`) — spec-first, matching ghjson-spec §6
- New built-in `gh.generic.state` member contract for the Image Sampler (`GH_ImageSampler`, verified against the installed assembly's native `Write`/`Read` IL): captures `ImageFilePath` (restored through the `set_ImageFilePath` sink under the native `File.Exists` guard — a missing file reports `generic-state.write-failed` instead of silently dropping the reference), `ImageSaveInFile`, `ImageAutoUpdate` (restored through the private `m_autoUpdate` field — the native `Read()` sink — so no file-watcher/`rhcommon_c` dependency is engaged), `SamplerInterpolate`, `SamplerWrapMode` (enum name), `SamplerDomain` (as `interval2d:`) and `SamplerFilter` (enum name); the embedded `LocalImage` bitmap and derived `ImageBitsLocked` flag are intentionally not captured
- Document preview runtime facade (`GhJSON.Grasshopper.PreviewOperations`): `GhJsonGrasshopper.GetPreviewState(document)` / `SetPreviewState(update, document)` inspect and control a `GH_Document`'s preview state — `PreviewMode`, `PreviewFilter`, `PreviewMeshType`, the stored custom and resolved effective meshing parameters, and the `PreviewBoundary` polygon. `DocumentPreviewUpdate` is a partial patch (only supplied fields applied); `PreviewMeshParameters` is a nullable-field mirror of `Rhino.Geometry.MeshingParameters` covering the full mesh-settings surface. All document access marshals through `UiThreadDispatcher`; applied changes expire the preview conduit. Runtime-only — preview state is never serialized into GhJSON documents.
- Variable-parameter reconciliation: a new pre-core handler grows `IGH_VariableParameterComponent` parameter lists to the counts declared in `inputSettings`/`outputSettings` before settings and connections are applied (grow-only, grow before wiring; script components keep their dedicated path)
- New parameter setting `wireDisplay` (default/faint/hidden) round-trips on all parameters; `access`/`isOptional`/`description` remain component-author defaults and are intentionally not captured for regular parameters
- New data type serializers: `transform:` (row-major 4×4), `interval2d:` (UV domain), `datetime:` (ISO-8601 roundtrip), `guid:` (UUID value)
- Data-tree marker values: `null:` for empty items and `unhandled:<clr-type>[:<summary>]` for nonportable values, including referenced geometry without its Rhino object ID; markers restore as index-preserving empty slots, and an undecodable token fails the parameter import atomically instead of applying a shifted tree
- `gh.generic.state` is now bidirectional through explicit member registration only: `GenericStateMemberRegistry` declares ordered `GenericStateMember` contracts (built-in: `GH_MultiDimensionalSlider` `SliderMode`/`XInterval`/`YInterval`/`ZInterval`/`Value`) instead of broad reflection, so JSON cannot trigger unregistered setters; unknown keys, conversion failures, and missing contracts are reported as diagnostics
- Typed operation diagnostics: `GhJsonOperationDiagnostic` (severity, stable code, optional component id/name, message) is produced at operation boundaries — `PutResult.Diagnostics`, `DeserializationResult.Diagnostics`, and the new `ApplyParamData(param, settings, out IReadOnlyList<GhJsonOperationDiagnostic>)` overload; legacy `Warnings` lists remain as compatibility projections and persisted warnings are never replayed
- Capture coverage is classified once during serialization and returned at the operation boundary: `GhJsonGrasshopper.Serialize(objects, options, out IReadOnlyList<GhJsonCaptureIssue> coverage)` with `SerializationCoverage` (`NotAssessed`/`Dedicated`/`Partial`/`Uncovered`); coverage is filtered to the returned page and is never stored in the document model
- `gh.gradient` extension handler for `GH_GradientControl`: captures `GH_Gradient.Linear` and every grip in index order (position + left/right `argb:` colors, including bicolor grips); restore validates the full payload, stages a replacement `GH_Gradient`, and assigns it once — malformed payloads emit a `gradient.invalid-state` diagnostic and leave the live gradient untouched
- `gh.pathmapper` extension handler for `GH_PathMapper`: captures ordered `GH_LexerCombo` source/target masks; restore validates every rule (nonblank masks, resolvable `GH_Lexer` paths — no script evaluation or file loading), then clears and replaces `Lexers` atomically — malformed payloads emit a `pathmapper.invalid-state` diagnostic and preserve existing rules; an empty `rules` array explicitly clears all rules
- `gh.graphmapper` extension handler for `GH_GraphMapper` covering all eleven native `IGH_Graph` types (`linear`, `bezier`, `sine`, `double-sine`, `conic`, `gaussian`, `parabola`, `perlin`, `power`, `sinc`, `square-root`): captures graph type, X/Y domains as `interval:` values (reversed domains preserved), the container `LockGrips` flag, and `parameters` — the graph's own `GH_IO` archive chunk projected to JSON verbatim (finite `gh_double` items; indexed items become arrays, nested chunks become `{name, index?, items, chunks}` objects). The archive chunk is the authoritative state: native graphs regenerate their grips from it, and redundant mirror grips (gaussian, perlin) cannot be replayed position-by-position without losing parameters. Restore rebuilds the chunk, feeds it to the native `Read`+`PrepareForUse`, then verifies the graph writes back exactly the documented parameters plus `IsValid` before assigning a detached `GH_GraphContainer` once — malformed or inconsistent payloads emit a `graphmapper.invalid-state` diagnostic and leave the live container untouched; unsupported graph types produce a capture warning instead of a fabricated payload
- `gh.colourwheel` extension handler for `GH_ColourWheel`: captures the wheel style plus the ordered grip-angle, luminance, saturation and per-grip range arrays through the same `ColourGrips` archive chunk the native state uses; restore validates the whole payload and applies it via the native `GH_ColourWheelState.Read` — malformed payloads emit a `colourwheel.invalid-state` diagnostic and leave the live state untouched
- `gh.csharpscript` extension handler for the hidden classic C# Script component (`Component_CSNET_Script` and its `*_OBSOLETE` variant): captures the `ScriptSource` `imports`/`script`/`additional` sections under `csCode` with the same wire shape as `gh.vbscript`; `ScriptComponentRegistry` now lists the classic/legacy script GUIDs and `ScriptIOHandler` treats the new keys as script-owned parameter shapes
- `gh.legacyscript` extension handler for the legacy C# / VB Script components (`ComponentLegacy*`): captures `language`, `source`, `extra` and `references` from the private `m_script` `ScriptUserData` object, restoring them through the same reflection surface with a language-mismatch diagnostic
- New built-in `gh.generic.state` member contracts: `GH_DialKnob` (Minimum/Maximum/Range/Decimals/Limit/Value), `GH_DigitScroller` (Digits/Radix/Prefix/Suffix/Value — restored through the display-symmetric digit-buffer setter plus the private `m_currentValue` sink so decimal values stay idempotent), `GH_GeometryPipeline` (LayerFilter/NameFilter/TypeFilter/IncludeLocked/IncludeHidden/GroupByLayer/GroupByType) and `GH_Timer` (Interval/LockTargets); `GenericStateMemberRegistry` also supports late-bound contracts resolved from loaded AppDomain assemblies, used for `Component_Expression` (`Expression`) and `CalendarObject` (`LocalDate`) which are not compile-time references
- New late-bound `gh.generic.state` contracts for the Data Input and Data Output components (`IOComponents.DataIO.*` in IOComponents.gha, resolved from the loaded AppDomain): Data Input captures `SourceFile` (the `.ghdata` path it watches) plus `DelayOnSourceChangeTicks` (the file-watcher debounce encoded as `TimeSpan` ticks — the native `UpdateDelay` archive item); Data Output captures `Destination` (the `.ghdata` output path). `.ghdata` file contents are never serialized — Data Input's output topology is derived from the file, so a missing source degrades to ordinary missing-parameter warnings. Member delegates are covered by unit tests on a stand-in type; the live contract is late-bound, so no test reference to IOComponents was added
- `VBScriptHandler` also covers the superseded `Component_VBNET_Script_OBSOLETE` variant, reading the same `ScriptSource` object from its private `m_script` field
- `gh.cluster` extension handler for `GH_Cluster`: captures the embedded document as a complete nested GhJSON document through the same capture pipeline — hooks (`Cluster Input`/`Cluster Output`) serialize as ordinary components and wire through ordinary connections, so clusters nest recursively — plus the ordered `inputs`/`outputs` declaration matching the outer parameters one-to-one (hook order = pivot Y, then X, then document order). Restore rebuilds the inner document off-canvas through the normal instantiation/placement pipeline and wraps it via `CreateFromDocument`, which derives the outer parameters from the hooks; declared entries patch hook `CustomName`/`CustomNickName`/`CustomDescription` before the wrap and `access` on both hook and produced outer parameter (the outer parameter does not inherit hook access). Signature-only payloads synthesize one hook per entry so the outer parameter contract still materializes; `filePath` references load through the native `CreateFromFilePath`. The handler runs at priority 1200 — above variable-parameter reconciliation — so outer parameters exist before `inputSettings`/`outputSettings` bind. Password-protected content is never read or written (`protected` marker + diagnostic). Runs inside Rhino only: `GH_Document` cannot be constructed standalone, so restore paths degrade to typed `cluster.*` diagnostics off-Rhino.
- `metadata.unresolvedDependencies`: component GUIDs served by no registered library are recorded as `{ componentGuid, name?, source? }` markers deduplicated by GUID — `source` is `unresolved` when no proxy serves the GUID or `userobject` when a user-object proxy does — so hosted/user-object-only plugins keep the dependency signal without a fabricated library name; model `GhJsonUnresolvedDependency` + `GhJsonMetadata.UnresolvedDependencies`, embedded v1.0 schema extended
- `connections` are now emitted in wire-order-preserving order: sorted by destination endpoint (`to.id`, `to.paramIndex`) then by each source's index inside the destination parameter's `Sources` — since `AddSource` appends, consumers replaying the array in document order rebuild the exact captured multi-source merge order
- `IDocumentLinkHandler` contract for handlers whose captured state references other document objects: `ObjectHandlerOrchestrator.ConvertDocumentLinkGuids` rewrites stored instance-GUID links to document-local component ids after id assignment (called from `CanvasReader`), and `ApplyDocumentLinks` resolves ids back to live objects after placement (called from `CanvasPlacer`, typed diagnostics included); `SmartHopperStateHandler`'s `selectedObjects` conversion migrated to the shared pass
- `gh.genepool` extension handler for the bundled `GalapagosGeneListObject` (verified reflection surface — no compile-time reference): captures bounds/count/decimals plus the ordered value list through the indexer with midpoint padding and range clamping (invariant-culture string form for decimals that cannot round-trip through a double); restore validates the payload all-or-nothing, applies `decimals → bounds → count → values` in the native order, and verifies the written values — malformed payloads emit `genepool.invalid-state` and leave the pool untouched
- `gh.galapagos` extension handler for the bundled `GalapagosObject` solver: projects the complete `GP_SolverSettings` surface to typed JSON (enum names verbatim, `Infinity`/`-Infinity`/`NaN` strings for non-finite doubles, coupling/coalescence/mutation strategy tables); genome-list and fitness references ride `IDocumentLinkHandler`. Restore validates every entry, builds a detached settings instance echoed through the native `Serialize()`/`Deserialize()` pair, then assigns via `Settings` once — malformed payloads emit `galapagos.invalid-state` and preserve live settings; unresolved links report `galapagos.unresolved-link`
- `octopus.solver` extension handler for the third-party `OctopusOriginalComponent` (verified against the installed plugin): captures `genomes`/`objectives` document links, the `genomeSettings`/`objectiveSettings` wrapper lists (`GHGA_ParameterWrapper`/`GHGA_NumParameters`, including `id: null` pseudo-objectives), and a 53-member scalar whitelist of the `GA` object — the native GZip+`BinaryFormatter` `gaByteArr` snapshot is intentionally not reproduced. `ApplyDocumentLinks` resolves links, then constructs a detached `GA`, applies scalars, rebuilds both wrapper lists bound to the resolved objects, and assigns it with `owner_` pointing at the component — all-or-nothing (`octopus.invalid-state`); a links-only payload never resets an existing `GA`
- New late-bound `gh.generic.state` contract for the Galapagos Fitness Landscape component (`GalapagosComponents.GalapagosFitnessLandscape`, resolved from loaded AppDomain assemblies): captures the three persisted members — `_colourMode`/`_contourMode` (private enums, serialized by name) and `_RemapLandscape` — matching the native `Write()` items; computed contour/peak run data is excluded
- `OptimizerHandlerTests` covers all three handlers and the Fitness Landscape contract on stand-in types mirroring the verified plugin surfaces (no Galapagos/Octopus compile-time references), including parsed-document round-trips and malformed-payload all-or-nothing guarantees
- Embedded schema snapshot updated with `gh.genepool`/`gh.galapagos`/`octopus.solver` extension schemas and their `extensions.schema.json` registry entries
- `metahopper.selection` extension handler for the third-party `MH_SelectButtonComponent` family (15 verified subclasses — Bake, BestPracticizer, Control Wire Display, Enable/Disable, Expire, Label Groups, Get Selected, Move, Rename, Set Group, Hide/Show, Set Panel, Set Scribble, Set Sketch): captures the active/inactive GUID lists as a `selection` document-link list and resolves ids back through `ApplyDocumentLinks` after placement; surfaces resolve by reflection against the loaded AppDomain (no compile-time reference)
- `urbano.state` extension handler for the third-party Urbano plugin (obfuscated assembly): `items` replays the component's archive items (`'Persona'` from `ActivityDemandCollection.Entries`, `'AmenityCapacityData'`) through the native `Read` overlaid on the live archive; `parameters` captures the multi-select dictionary `a` as its native `'Value'` CSV and the toggle `a` bool, restoring via direct field mutation because the native parameter `Read` NREs on sparse chunks
- New late-bound `gh.generic.state` contracts for Metahopper: `MetaHopper.GroupToggler` captures/restores `enabled`/`toggleActive`/`toggleVisible` directly on the fields (the native `Read` throws on sparse chunks) and replicates the `enabled` → button-attribute copy, and `MetaHopper.InputNameComponent` captures `HasNameParameter`
- `ThirdPartyPluginHandlerTests` covers both handlers and the GroupToggler contract on stand-in doubles mirroring the verified (obfuscated) plugin surfaces — including parsed-document round-trips and the archive-item replay path
- `human.valuelist` extension handler for the third-party Human plugin's own value-list parameters (`Human.GH_ValueList` and deprecated `Human.Deprecated.GH_ValueList_old`, verified against the installed plugin — no compile-time reference): captures `listMode` (the shared `GH_ValueListMode` enum name), the ordered `items` (`name`/`expression`, plus per-item `selected` on the current variant which stores `List<GH_ValueListItem>`) and `selectedIndex` for the deprecated variant's `ListIndex`; restore validates listMode/items, applies mode → index → cleared-and-rebuilt item list in native order via the verified reflection surface — malformed payloads emit `human.invalid-state` and leave the live list untouched
- New generic late-bound contract machinery: `GenericStateMemberRegistry.BuildLateBoundMembers` builds capture/restore specs (`LateBoundMemberSpec.Prop`/`Field`/`PropToField`) that read through the public property where the native `Write()` does and write the same sink the native `Read()` uses, then invoke the plugin's parameterless resync hooks (`UpdateMenu`/`updateMessage`/`AssignMessage`/`Enable*`, guarded) after each member write; a single unverified member aborts the whole contract — never partial
- New late-bound `gh.generic.state` contracts for the Human plugin's remaining persisted state (26 type contracts): bake flags `DeleteOldBakes`/`PreserveTrees` (the `PreviouslyBakedGuids`/`GuidsToDelete` Rhino-document references are session-local and deliberately excluded), `DynamicPipeline` (the eight pipeline filters — captured via props, restored through the backing fields the native `Read()` writes — plus `listenToAttributes`), `invert`/`LiveMode`/`AnimateRestore`/`RestoreFrames`, the to-screen family `m_scWithvp`+`viewportFilter`, the `ScreenToWorldTag` enums (`endGlyph`/`drawMode`), the `enableFullPath`/`explodeGeom`/`viewportFilter` property-to-field members — all followed by the plugin's `UpdateMenu`/`UpdateMessage`/`updateMessage` resync hooks
- New late-bound `gh.generic.state` contracts for HumanUI (HumanUI.gha — 10 type contracts): `ButtonStyle`/`ClickMode`/`ChildStatus` plugin enums (serialized by name), `showLabel`×3, `DoVLChecking`, `EnableHorizScroll`, `MakeChild`, `AddEventsEnabled` (persisted natively under the placeholder name `SomeProperty`), each with the plugin's `UpdateMenu`/`UpdateMessage`/`updateMessage` hook; `LaunchWindow_Component`'s contract covers the derived `CreateTransparentWindow_Component` via the base-type walk. `SaveElementState_Component` is excluded — its persisted dictionary is keyed by live WPF element instance GUIDs
- New late-bound `gh.generic.state` contracts for LunchBox (LunchBox.gha — 11 components): `Encryption`/`Format` mode strings (`_encrypt`/`_serializer`/`_format`) restored with the private `EnableEncryption`/`EnableSerializer`/`AssignMessage` recomputation hooks, and the `DataStruct` flag on the CSV/Excel/Text reader family restored with its `_asColumns`/`_asBlob`/`_dataStruct` derived-field mirror via `BuildLunchBoxDataStructMembers`
- New late-bound `gh.generic.state` contracts for LunchBoxML (LunchBoxML.gha — 5 types): `MLnodeNormalize` `m_useCDF`/`m_maxBins` fields, `MLnodeGetColumnNames` `columns` string array + `UpdateParamNames` output rebuild, and the three `*_Param` enum mode props (`m_normalizeMode`/`m_replacementMode`/`m_SVMKernelType`); public menu-mirror fields are not persisted natively and stay excluded
- `ThirdPartyPluginHandlerTests` covers `human.valuelist` (both value-list variants on stand-in doubles, parsed-document round-trips, malformed-payload atomicity) and the generic late-bound machinery (field/prop-to-field members, enum members, the LunchBox data-struct mirror) — the plugin contracts are late-bound, so no test references to the plugin assemblies were added
- Third-party coverage survey: Docofossor and TreeFrog verified as needing no handler — Docofossor's df_* components are compiled-IronPython `DotNetCompiledComponent` descendants hosted by `GhPython.Assemblies.GhpyLoader` with no `Write`/`Read` overrides, so all state is wired parameters plus baseline machinery
- Embedded schema snapshot updated with the `human.valuelist` extension schema and its `extensions.schema.json` registry entry
- Embedded schema snapshot updated with `metahopper.selection`/`urbano.state` extension schemas and their `extensions.schema.json` registry entries
- `metadata.unresolvedDependencies` entries now carry a `family` hint (spec-first — same change landed in ghjson-spec): the best-effort product family of the missing dependency, derived from the unserved proxy's declared `Desc.Category` (Ladybug Tools user objects report `"Ladybug"`/`"Honeybee"`/`"Dragonfly"`) or — failing that — the product folder of a conventional `<product>/user_objects/*.ghuser` path. A hint only, never a resolvable name
- `gh.ghpython` now captures the `ZuiPythonComponent` configuration flags alongside `code` (spec-first): `hideCodeInput`, `hideOutput`, `isAdvancedMode`, `inputIsPath`, and `marshalOutGuids` (the private `m_marshalOutputGuids` field on `ScriptingAncestorComponent` — native archive item `MarshalOutGuids`). Captured through property getters / restored through the setters, followed by `VariableParameterMaintenance` so the built-in `code`/`out` parameters reconcile — Ladybug-style user objects rebuilt through the extension round-trip their hidden-parameter and marshalling configuration. `IScriptComponent` marshalling options remain inapplicable
- New late-bound `gh.generic.state` contracts: `LadybugGrasshopper.Ladybug_ImageViewer` (the only stateful component in the Ladybug Tools utility .gha — `Scale`/`DisableClickable`/`SaveImgWithCoords`, restored onto the `ifSaveThis` field rather than reproducing the native `Read()` bug that writes it into `DisableClickable`) and `WeaverbirdBeakCommon.ISubDBaseComponent` (Weaverbird's only custom persisted state — the SubD family's private `DynamicPreviewMethods` enum field, shape-detected and serialized by member name)
- `ThirdPartyPluginHandlerTests` covers the new Ladybug/Weaverbird contracts plus the `ZuiPythonComponent` flag surface on stand-in doubles (a private class literally named `ZuiPythonComponent` — type-name detection — and a `ScriptingAncestorDouble` base carrying the private marshalling field); `MetadataBuilderTests` covers `family` derivation from declared category and product folder
- `wallacei.solver` extension handler for the Wallacei X evolutionary engine (`componentGuid 31c3b95d-be66-41aa-9219-9fda28c0b847`, obfuscated `Wallacei_7WIP.gha` — verified against the installed build's live `Write()` output): `items` captures the eight custom top-level archive items the component's own `Write()` emits — the CSV run-results/counter strings `allFitness`/`allFrontIdx`/`allGenomes`/`curFrontIdx`/`curFrontIdxSave`/`popGen`/`total` (captured verbatim, including large generation histories, exactly as `.gh` stores) plus the `wlcDone` run-completed flag — and replays them through the native `Read()` overlaid on the object's own live archive, whose `GetString`/`GetBoolean`/`ItemExists` reads restore the stored-data surface while standard fields stay untouched. The verified archive contains no document links: gene associations are re-established via the wired `Genes` input plus `wlc_` nicknames (baseline machinery), and solver settings are editor-window state outside the archive — so no `IDocumentLinkHandler` is needed. Unknown keys and wrong-typed values are skipped with a `wallacei.unknown-item` diagnostic; a rejected replay reports `wallacei.invalid-state`
- `karamba.state` extension handler for Karamba3D components (`Karamba.gha` 3.1.60921 — ~106 component types whose `Write()` persists non-standard content): captures the archive delta — every non-standard top-level item (`ExecuteParallel` on the async bases, `ParamsHidden`, `ExportFilePath`/`ExportPath`/`ImportPath`/`TablePath`/`ReportFilePath`, `GradientIndex`, `GuidGeneratorSeed`, `Legend_*`, `UseFuzzySearch`) and every non-standard child chunk (the `EvalUnits` enabled-unit menu `{count: i32, unit[i]: {name: string}}`) — verbatim under `{items, chunks}` and replays it overlaid on the object's own live archive through the native `Read()`. Dispatch matches any `IGH_Component` from a `Karamba` assembly or with a `Karamba.GHopper.Utilities.UIWidgets.*` base-type ancestor; the standard surface (`Hidden`/`Locked`/`Name`/`Attributes`/`param_*`, …) is filtered both ways so the core pipeline's fields can never be re-stamped through the replay
- Shared `ArchiveChunkProjection` helper (`GhJSON.Grasshopper.Serialization`): the generalized chunk↔JSON projection used by both handlers — string/boolean/int32/int64 (`{"i64": n}`)/finite-double scalars, indexed item runs as arrays, recursive child chunks as `{name, index?, items, chunks}` — generalizing the double-only shape `gh.graphmapper` uses; both directions take name/entry filters and collect per-entry skips so a single diagnostic reports the whole replay
- `ThirdPartyPluginHandlerTests` covers `wallacei.solver` and `karamba.state` on stand-in doubles mirroring the verified archive surfaces (a `Karamba.GHopper.Utilities.UIWidgets.SwitcherBaseDouble` namespace double drives the family dispatch — full-name matching is the contract), plus `ArchiveChunkProjection` multi-type/indexed/filter round-trips — no test references to the plugin assemblies
- Embedded schema snapshot updated with the `wallacei.solver` and `karamba.state` extension schemas and their `extensions.schema.json` registry entries

### Changed
- Registered `componentState.extensions` keys are now honoured as identity claims in `ComponentInstantiator` (spec §3.4): when a declared `componentGuid` is unserved but an extension's canonical component-type GUID resolves — e.g. `gh.ghpython` → `ZuiPythonComponent` (`410755b1-224a-4c1e-a407-bf32fb45ea7e`) — the component is placed through the base type's identity and a new `component.identity-fallback` warning diagnostic reports the claim that resolved it. A missing Ladybug user object therefore rebuilds as a working GhPython component whenever GhPython itself is installed, while a totally absent base type still produces `component.unresolved-identity` — never a name substitution

### Fixed
- `ValueListHandler`'s canonical component GUID was a value that matched nothing (`0b59d304-…`), silently disabling the `gh.valuelist` extension's GUID identity claim; corrected to `GH_ValueList`'s real `ComponentGuid` (`00027467-0d24-4fa7-b178-8dc0ac5f42ec`, verified against the component's `ComponentGuid` getter IL)
- `GhPythonScriptHandler` previously declared `Guid.Empty` as its canonical GUID, so `gh.ghpython` could never serve as an identity claim; it now exposes the verified `ZuiPythonComponent` type GUID
- **Third-party extension keys renamed to the `<plugin>.<topic>` convention** (spec-first — same change landed in ghjson-spec): the `gh.` prefix is reserved for objects that ship with Grasshopper/Rhino itself, so `OctopusHandler`, `MetahopperHandler`, `UrbanoHandler` and `HumanHandler` now emit/consume `octopus.solver`, `metahopper.selection`, `urbano.state` and `human.valuelist` respectively (was `gh.octopus`/`gh.metahopper`/`gh.urbano`/`gh.human`). Embedded schema files, `SchemaExtensionUrl`s, diagnostics prose and tests renamed to match; payloads are unchanged — documents written against the pre-rename key names need the key renamed on read.
- `gh.pathmapper` export no longer emits rules with missing source/target masks (previously serialized as empty strings that the extension schema rejects); an incomplete rule now produces a capture warning and the whole extension is skipped
- Extension payloads that pass through `GhJson.ToJson`/`FromJson` are normalized back to `JObject`/`JArray` before handler restore (`ExtensionPayload`), fixing gradient/path-mapper state and `gh.generic.state` restore from parsed documents (previously extension values arrived as CLR dictionaries/lists and restore silently skipped them)
- Thin-component audit now flags components carrying only `gh.generic.state` (partial coverage) in addition to external-plugin objects with no captured extension; `gh.generic.state` no longer counts as a specialized handler
- Connection endpoints are now index-authoritative: an explicit `paramIndex` selects the port after variable-parameter maintenance and a conflicting `paramName` is reported instead of silently winning; name-only endpoints require a unique exact name/nickname match with no positional or fuzzy fallback, and unresolved endpoints surface typed diagnostics
- Parameter settings for IO identification, modifiers, and internalized data now bind through the shared `ParameterBinding` seam (positional for variable-parameter components after maintenance, unique-name for sparse settings) instead of per-handler matching logic
- `GhJSON.Grasshopper.Tests` now runs standalone: `PrivateAssets` on the Grasshopper package reference disables copy-local stripping so the test host loads `Grasshopper.dll`
- CI: the Mistral model used by AI-assisted workflows (changelog review, release notes) is now configurable through the `MISTRAL_MODEL` repository variable, defaulting to `mistral-large-4-0` (was `mistral-medium-latest`)
- Repo hygiene: added `.gitattributes` (`* text=auto`) so text files — including the embedded schema snapshot under `src/GhJSON.Core/Validation/Schemas/` — stay LF-normalized in the index regardless of each contributor's `core.autocrlf` setting, matching ghjson-spec; the embedded `gh.filepath`, `gh.ghpython` and `smarthopper.state` schemas were verified byte-identical to the canonical spec (the apparent divergence was spec-side working-tree line endings only)
- `metadata.dependencies` now attributes each component to the Grasshopper library serving its `ComponentGuid` via the component server (`GH_ComponentServer.FindAssemblyByObject`), emitting `GH_AssemblyInfo.Name` for non-core libraries — hosted types (e.g. script components configured by user-object packages) attribute to the real product instead of the CLR hosting assembly; the CLR-assembly heuristic remains as a fallback only when the component server is not loaded, and emitted names are sorted case-insensitively
- Strict component identity on restore: a present `componentGuid` that resolves to no live proxy now stops instantiation with a `component.unresolved-identity` diagnostic instead of falling back to name matching — a missing plugin can no longer silently substitute a different component by name; name/alias/fuzzy matching only applies when `componentGuid` is absent
- `CanvasReader.ExtractConnections` resolves each recipient's owner through a parameter→owner map instead of `IGH_Param.Attributes` (which is null until `CreateAttributes` runs), so connection extraction no longer depends on attribute creation order
- `GenePoolHandler` failed closed against the real `GalapagosGeneListObject`: its verified surface required a `set_Item(int, decimal)` accessor, but the live indexer is `[IndexerName("Value")]` (IL `set_Value`), so `BuildSurface` returned null and every restore emitted `genepool.invalid-state`. The surface now requires the decompiled-verified members only (raw `Minimum`/`Maximum`, clamping `Count`/`Decimals`, private `List<decimal> m_values`), and restore rebuilds `m_values` via `Clear()`/`Add()` with midpoint padding — mirroring the native `Read()` exactly, without the indexer's per-write `FixValueList` pass. The `GenePoolDouble` test stand-in now mirrors the real surface (`[IndexerName("Value")]`, clamping setters) so a future `set_Item` dependency would fail closed in unit tests
- `DocumentFixer.RemoveInvalidConnections` no longer deletes `boundary: true` connections — they legitimately reference component ids outside the document (page boundary), matching the validator's informational treatment and `PageJoiner`'s preservation
- `CanvasPlacer.CreateConnection` unresolved-endpoint diagnostic now names the offending endpoint ids and distinguishes a component that was declared but not placed from an id never declared in the document (or on another page for boundary connections), replacing the blanket "component not installed" reason; the method is now `internal` so the diagnostic is unit-tested. The companion silent-drop fix on the consumer side keeps `GhJson.Fix` from removing declared connections before placement in SmartHopper's `gh_put`/`gh_apply_changes`/`gh_merge` paths
- Floating parameters with an empty `Name` produced duplicated `outputSettings` entries: `IOIdentificationHandler` emits `param_{instanceGuid}` while `IOModifiersHandler`/`InternalizedDataHandler` looked the entry up by the empty `param.Name` and appended a second one; all handlers now key through the shared `IOIdentificationHandler.ParameterSettingsName` helper

## [1.3.7] - 2026-11-16

### Added
- New `BoundedUiPost` primitive for async UI-thread operations with explicit ownership and cancellation
- New `UiThreadDispatcher.PostAsync` adapter for `RhinoApp.InvokeOnUiThread`
- New `GhJsonGrasshopper` facade methods for document/object lookup, node sizing, layout, and bounded UI posting
- New `CanvasPlacer.Prepare`/`Apply` split with `PreparedPut` handle for non-mutating preparation and atomic canvas updates
- New `PutOptions.RequestSolution` to control synchronous `NewSolution` execution or defer via `ScheduleSolution`
- New `ConnectionHelper.TryResolveEndpointParam` and `GhJsonGrasshopper.TryResolveEndpoint` with typed resolution feedback for wire creation warnings
- New `LayoutRefinementOptions.UnanchoredTargetTopLeft` to align disconnected parts to a shared target

### Changed
- `CanvasPlacer` undo records now mirror apply order for consistent undo behavior

## [1.3.6] - 2026-11-15

### Added
- New surgical data-editing API: `GhJsonGrasshopper.EditParamData` and `GhJsonGrasshopper.EditPanelData` for validated, staged edits of live persistent data trees using GhJSON-encoded values
- New `GhJSON.Core.DataEditing` primitives: `GhJsonDataPosition`, `GhJsonDataEdit`, and `GhJsonDataEditResult`

### Changed
- Improved UI-thread dispatch for canvas mutations to prevent failed operations from applying after timeout
- Consolidated Goo conversion in `GooFactory`: incompatible typed assignments now fail instead of silently storing default values

## [1.3.5] - 2026-11-12

### Changed
- Improved wire routing: connected ports now align precisely after anchor fitting, with stable deterministic results
- Grasshopper measurements now use actual input/output grips, including floating parameters and named ports
- Compact layout is now the default with consistent 28px/48px spacing between elements
- `Put` operations preserve supplied pivots when `AutoOffset` is enabled, with collision avoidance respecting fixed objects
- Reorganized `README.md` with clearer package overviews, quick-start examples, and capability summaries

### Added
- New `LayoutNodeMetrics` overload with optional named-port index maps for host-independent constraint fitting

### Fixed
- Off-canvas objects now report accurate bounds instead of default values
- Layout measurement now accounts for wiring state, ensuring wired panels render at correct sizes
- Wired output-leaf panels now align properly with their source ports
- `PivotHandler` now maintains consistency between attribute bounds and applied pivots
- Connection endpoints with only `paramName` now resolve through component's declared input/output settings
- `PortAlignment` and `WireClearance` now correctly resolve named endpoints, preventing wire stacking

## [1.3.4] - 2026-11-05

### Added

- Added `Disconnect` overload with `out bool removed` parameter to distinguish actual wire removal from no-op cases [#123](https://github.com/architects-toolkit/ghjson-dotnet/issues/123)

## [1.3.3] - 2026-11-01

### Added
- `ConnectionDirection` enum (`Upstream`, `Downstream`, `Both`) and a `WithConnected(depth, direction)` overload plus a matching `ConnectionWalker.ExpandByDepth` parameter for directional connection expansion: upstream walks input `Sources` toward parent components, downstream walks output `Recipients`, and `Both` preserves the previous undirected traversal. The existing single-argument `WithConnected(depth)` remains undirected.

### Fixed
- Deserialization now continues for the entire document even if a single component fails, with errors recorded in `DeserializationResult.Warnings` and `PutResult.Warnings`

## [1.3.2] - 2026-10-20

### Fixed

- `GhJson.Diff` no longer mutates the right-hand document when stripping `instanceGuid` from added components and groups

## [1.3.0] - 2026-10-10

### Added

- `GhJsonGrasshopper.ApplyParamData`: Apply persistent (internalized) data from `GhJsonParameterSettings` to a live canvas parameter, enabling single-value edits from automation tools
- `PutOptions.UpdateExistingByInstanceGuid`: Update existing components in place by matching `instanceGuid`, preserving identity, position, and wiring
- `PutResult.ComponentsUpdated` and `PutResult.UpdatedObjects` for tracking in-place updates

### Fixed

- `Put` no longer creates duplicate wires when a connection already exists between endpoints
- Panel `outputSettings` now correctly maps `internalizedData`/`runtimeData` to newline-separated user text (one item per line)
- Clarified Panel `multiline` semantics in documentation: `true` emits whole text as a single item, `false` emits one item per line
- Fixed version parsing in `tools/Change-SolutionVersion.ps1` to support same-day dev sequence format (`X.Y.Z-dev.YYMMDD.N`)
- Corrected `text` key usage in panel example in `docs/ARCHITECTURE.md`

### New Contributors

## [1.2.0] - 2026-09-24

### Added
- Port-aware layout engine with real component bounds support via `LayoutOptions.NodeSizeProvider` and `GhJsonGrasshopper.CreateNodeSizeProvider`
- Per-column/row sizing based on actual component dimensions
- Port-to-port wire alignment with automatic convergence passes
- Wire corridor clearance to maintain minimum distance (20px default) between wires and intermediate components
- Shared layout pipeline via `GhJsonGrasshopper.ComputeLayout` combining core and refinement passes
- Unified `CanvasLayoutOptions` for consistent spacing and measurement across all layout operations

### Changed
- Default spacing now uses tighter edge-to-edge gaps (80px horizontal, 28px vertical, 100px island vertical)
- Islands now stack vertically with shared left edge, ordered by original position or size
- Obsolete components are excluded from name/fuzzy resolution and require explicit GUIDs
- Layout refinements moved to `GhJSON.Core` for headless use with custom metrics
- Position clustering now uses tolerance-based grouping (≤1px difference)
- `Release 2 - Tag on Release Preparation Merge` no longer mutates code: removed the post-release dev-version bump tail (`chore/bump-*` branch, bump PR, auto-merge). The release-prep PR remains the only validated place version files change; the next development version comes from the version-bump workflow

### Fixed
- "Deconstruct Point" now resolves to Rhino 8's "Deconstruct" component via new aliases
- Panel and slider placement now accounts for Grasshopper's pivot differences
- Panels size to content when no explicit bounds are provided
- Connected panels reserve minimum height (55px) for data display
- Undo after delete/clear operations now works correctly
- Canvas bounds calculation now uses rendered bounds directly

## [1.1.2] - 2026-09-07

### Changed

- **CI/CD**: Migrated to a single-main release pipeline with stabilization branches

### Removed

- Dev-era CI/CD workflows superseded by the new pipeline

## [1.1.1] - 2026-07-05

### New Features

#### Paginated GhJSON Documents

- **Boundary connections** preserved across pages instead of silently dropped
  - `GhJsonConnection.Boundary` flag marks connections that reference components outside the current page
  - `GhJson.SegmentDocument()` now keeps any connection that touches the requested page and marks cross-page ones as boundary
  - `GhJsonValidator` allows boundary connections and reports them as informational messages instead of errors
- **Pagination metadata** added to `GhJsonMetadata` via `GhJsonPagination`
  - `page`, `pageSize`, `totalPages` fields
  - Automatically populated by `GhJson.SegmentDocument()` when the document spans multiple pages
  - Pagination is always emitted for multi-page documents, even when `IncludeMetadata` is disabled
  - Pagination is omitted for single-page documents, even when `IncludeMetadata` is enabled
- **Page joining** via `GhJson.JoinPages()` reuses `DocumentMerger` to reassemble paginated documents
  - Deduplicates overlapping components by ID and instance GUID
  - Resolves boundary connections when both endpoints are present
  - Merges group members across pages and removes empty groups
  - Strips pagination metadata and recomputes counts

#### Component State Serialization

- **File Path floating parameter support** (`GhJSON.Grasshopper.Serialization.ObjectHandlers.FilePathHandler`)
  - Serializes the file filter and `ExpireOnFileEvent` flag via the new `gh.filepath` extension schema
  - The actual file path is preserved through existing internalized data serialization
  - Added `gh.filepath` schema to the official GhJSON v1.0 extension registry

#### Thread-Safe Canvas Operations

- **Thread-safe connection helper** (`GhJSON.Grasshopper.ConnectionOperations.CanvasConnector`)
  - `GhJsonGrasshopper.Connect()` now delegates to `CanvasConnector`, marshaling canvas access to the Rhino UI thread, recording a single undo event, and blocking until completion, matching the deletion helper pattern
  - Added `GhJsonGrasshopper.Disconnect()` to remove wires between components with the same UI-thread safety and undo support
  - Added `GhJsonGrasshopper.CaptureExternalConnections()` to capture all wires that connect a set of components to components outside the set, enabling replacement workflows to preserve external wiring
  - Prevents "Cross-thread operation not valid" errors when connecting or disconnecting components from non-UI threads (e.g., MCP/AI tool calls)

#### Topology Classification Facade

- **`GhJsonGrasshopper.ClassifyTopology()`** facade method exposes the topological classification (start/end/middle/isolated nodes) of a set of canvas objects, delegating to the internal `ConnectionWalker.Classify`
  - Made `TopologyClassification` public as the DTO returned by the facade
  - `ConnectionWalker` remains `internal`

### Changed

- **Number Slider value format documented**
  - `componentState.extensions["gh.numberslider"].value` uses the compact format `current<min~max>` (e.g. `10<5~50>` for min=5, value=10, max=50)
  - Trailing zeros are normalized on round-trip, so `10<5~50.00>` is reported back as `10<5~50>`
  - Documented in the GhJSON.NET Usage Guide, `NumberSliderHandler` XML docstring, and the `gh_get`/`gh_put` MCP tool descriptions

- **Integer-only pivot coordinates**
  - `GhJsonPivot.X` and `GhJsonPivot.Y` are now `int` and the v1.0 schema only accepts integer coordinates
  - Compact `"X,Y"` and object `{x,y}` formats no longer allow decimal values
  - Fractional Grasshopper canvas coordinates are rounded to the nearest integer when serialized
  - `PivotConverter` is now `public` so it can be instantiated from any consuming assembly
- **Paginated output respects `IncludeMetadata`**
  - When `IncludeMetadata` is `false`, the metadata block is suppressed unless pagination is required (multi-page documents)
  - When pagination is required, only the `pagination` object is emitted; title, counts, generator, and version fields are omitted
  - Single-page documents never include `pagination`, even when `IncludeMetadata` is `true`

- **GhPatch add operations no longer accept `instanceGuid`**
  - `patch.components.add` and `patch.groups.add` entries must not specify `instanceGuid`; the updated GhPatch schema prohibits it and `PatchValidator` reports a clear error with the JSON path.
  - `PatchApplier` no longer checks for `instanceGuid` collisions on add; the `PatchConflictKind.InstanceGuidCollision` kind has been replaced by `PatchConflictKind.IdCollision` for id collisions when `RenumberCollidingAddedIds` is disabled.
  - `SchemaLoader` now loads the main GhJSON schema when loading the patch schema so that the patch schema can reference `ghjson.schema.json` definitions.
- **AI-generated release descriptions**
  - `milestone-release-draft.yml` now uses the Mistral AI Chat API to generate a developer-oriented release description of new features, breaking changes, and deprecations from the relevant changelog section.
- Updated GitHub Actions workflow and reusable action references to Node 24-compatible versions.

### Fixed

- `GhJsonGrasshopper.Put()` now records placed components and groups as one Grasshopper add-object undo event, so users can remove the placed network with Ctrl+Z.
- **Confusing GhJSON validator error messages** when schema validation uses `anyOf`/`oneOf` identity branches
  - `GhJsonValidator.FlattenDetails` and `PatchValidator.FlattenDetails` now suppress errors from failing `anyOf`/`oneOf` branches when another branch is valid
  - Previously, valid components could report misleading "missing instanceGuid/componentGuid" errors alongside the real issue (e.g., an unknown property)
- `ComponentNameResolver` `"string"` and `"str"` aliases now resolve to `"Panel"` (Grasshopper Panel) instead of ambiguous `"Text"`, which could resolve to third-party components such as Mandrill Text
- **Runtime data schema sync**
  - The v1.0 GhJSON schema now allows `runtimeData` on `inputSettings`/`outputSettings` entries.
  - This matches the `RuntimeData` property on `GhJsonParameterSettings` and the `IncludeRuntimeData` option; documents and patches that contain volatile data validate again.
  - `runtimeData` is also documented as a volatile field to drop during GhPatch checksum normalization.

## [1.1.0] - 2026-06-19

### New Features

#### Automatic Component Layout

- **Dependency Graph Layout Engine**: New algorithm-based layout system with Sugiyama implementation
  - `LayoutEngine.CalculateLayout()` - Main entry point for layout calculations
  - `LayoutOptions` - Configurable spacing and algorithm selection
  - `LayoutResult` - Structured output with positions, islands, and diagnostics
  - `LayoutAlgorithm` enum - Extensible algorithm selector (currently Sugiyama only)
  - Internal modular Sugiyama implementation: LayerAssignment, EdgeConcentration, RowOrdering, CrossingMinimizer, CoordinateAssigner
  - `GraphBuilder` - Converts GhJsonDocument to internal graph representation
  - `IslandDetector` - Identifies disconnected component groups
- **Layout Façade Methods** in `GhJson.cs`:
  - `GhJson.CalculateLayout()` - Calculate optimal component positions using dependency graph analysis
  - `GhJson.AssignPivots()` - Apply calculated layout positions to document components
  - `GhJson.ReorganizePivots()` - Convenience method combining calculate and assign operations
- **Grasshopper-Aware Layout Refinements** in `GhJSON.Grasshopper/LayoutRefinements`:
  - `BoundsAwareSpacing` - Adjusts spacing based on actual component bounds (width/height)
  - `PortAlignment` - Aligns parameter components to input port positions
  - `CollisionResolver` - Prevents component overlaps and minimizes connection lengths
  - `LayoutRefinementEngine` - Orchestrates all refinement passes with configurable options
  - `LayoutRefinementOptions` - Configuration for enabling/disabling specific refinements

#### Fuzzy Name Resolution (AI-Friendly)

- **Smart component name matching** when exact names are unknown or misspelled
  - `ComponentNameResolver`: alias dictionary + fuzzy matching for Grasshopper component names
  - `ComponentTypeResolver`: pattern dictionary to prioritize/deprioritize certain component types (e.g. legacy script components)
  - `ParameterNameResolver`: alias dictionary + fuzzy matching for parameter names
  - `FuzzyMatcher`: core utility with exact, normalized, prefix, contains, and Levenshtein matching
  - `NameResolver`: unified public facade exposed via `GhJson.ResolveComponentName()` / `GhJson.ResolveParameterName()`
- **Automatic fallback** in deserialization and connection wiring when exact lookups fail
  - `ComponentInstantiator` falls back to fuzzy matching when exact name lookup fails during deserialization
  - `CanvasPlacer.GetParameter` falls back to fuzzy matching when exact parameter name lookup fails during connection wiring
  - Example: `"python"` now correctly resolves to `"Python 3 Script"` on Rhino 8 (previously failed)
- **Inspired by [Grasshopper MCP](https://github.com/alfredatnycu/grasshopper-mcp)** — an open-source MCP to connect Grasshopper with Claude Desktop (MIT License, compatible with our Apache License 2.0)

#### Canvas Operations

- **Delete operations** (`GhJSON.Grasshopper.DeleteOperations`) with full undo support
  - `GhJsonGrasshopper.Delete()`: Delete specific objects from the canvas by GUID with batch undo support
  - `GhJsonGrasshopper.Clear()`: Clear all objects from the canvas
  - `DeleteOptions`: Configuration for deletion behavior (redraw)
  - `DeleteResult`: Structured result with deleted/failed GUIDs and counts
  - All operations register proper Grasshopper undo events for Ctrl+Z support
- **Viewport filtering** — `CanvasSelector.WithViewport(RectangleF)` restricts queries to visible canvas area

#### Schema Validation

- **JSON Schema validation** against official GhJSON v1.0 specification
  - Validates raw JSON to catch unknown/invalid properties (catches errors that strong-typed deserialization would silently drop)
  - Three levels: `Minimal` (fast), `Standard` (with schema), `Strict` (with semantics)
  - Offline validation using embedded schema bundle (14 schemas including all extensions)

#### Document Building

- **Automatic ID assignment** in `DocumentBuilder.Build()`: Components lacking both `id` and `instanceGuid` now automatically receive sequential IDs before validation, eliminating the need for callers to manually assign IDs to new components

#### Diff and Patch Operations

- **Compare and apply document changes** (`GhJSON.Core.DiffOperations`, `GhJSON.Core.PatchModels`)
  - `GhJson.Diff(left, right, options?)` / `GhJson.DiffToPatch(...)` compare two `GhJsonDocument` instances and produce a `GhPatchDocument` describing the differences
  - `GhJson.ApplyPatch(baseDoc, patch, options?)` applies a `GhPatchDocument` to a base document, recording any conflicts in the result
  - `GhJson.PatchFromJson` / `GhJson.PatchToJson` / `GhJson.PatchFromFile` / `GhJson.PatchToFile` for `.ghpatch` serialization
  - `GhJson.ValidatePatch(...)` for structural patch validation
- **Identity precedence for matching**: `instanceGuid` > `id` > structural fingerprint (`componentGuid` + `name` + optional `pivot`)
- **Connection identity**: canonical `paramName`, with fallback to `paramIndex`
- **Diff options** (`DiffOptions`) defaults: ignore runtime messages, metadata counters and timestamps; pivots are diffed by default
- **Apply patch options** (`ApplyPatchOptions`) defaults: `VerifyBase = true` (refuses apply on base checksum mismatch), `ContinueOnConflict = true`, `RenumberCollidingAddedIds = true`
- **Conflict kinds**: `MatchNotFound`, `MatchAmbiguous`, `InstanceGuidCollision`, `ConnectionAlreadyPresent`, `ConnectionNotFound`, `DanglingMember`, `BaseChecksumMismatch`, `SchemaVersionMismatch`
- Implements the sibling `.ghpatch` profile defined in [ghjson-spec](https://architects-toolkit.github.io/ghjson-spec/)

### Noticeable Changes for End Users

- **Improved component positioning** — `CanvasPlacer` now uses the new layout engine with refinements for cleaner, more professional-looking Grasshopper definitions
- **More forgiving name matching** — AI-generated or hand-written GhJSON using informal names ("python", "slider", "pt") now works reliably
- **Better Rhino 8 compatibility** — component resolution correctly maps to current Grasshopper naming (e.g., "Python 3 Script" instead of legacy "Python Script")
- **Reliable undo** — deleting multiple objects via GhJSON now reverts with a single Ctrl+Z

### Noticeable Changes for Developers

- **Automatic ID assignment** — `DocumentBuilder.Build()` now auto-assigns sequential IDs to components lacking both `id` and `instanceGuid`, eliminating manual ID management
- **Stable layout keys** — components with only `id` (no `instanceGuid`) no longer collide into `Guid.Empty`; deterministic synthetic GUIDs ensure layout works for id-only documents
- **Headless-safe refinements** — `CollisionResolver` and `PortAlignment` gracefully degrade when no Grasshopper canvas is available (tests, automation)
- **Iterative layout algorithm** — `LayerAssignment` rewritten to avoid stack overflow on deep chains (thousands of nodes) and detect cycles instead of infinite recursion
- **Deterministic fuzzy matching** — `FuzzyMatcher` tie-breaking is now stable across runs

### Infrastructure & Tooling

- **Schema synchronization** — `tools/Sync-Schemas.ps1` downloads and validates schema drift from the official ghjson-spec repository; dynamically discovers all extension schemas
- **Automated workflows** — version badge updates, copyright year management, dev-to-main PR validation, license header checks
- **CI/CD** — composite actions for versioning, changelog updates, and release preparation
- **Dependencies** — Rhino and Grasshopper downgraded to 8.0 for broader compatibility

### Fixed

- `PatchValidator` now loads the patch schema as a bundle with the main GhJSON schema, registers all schemas in the per-evaluation `SchemaRegistry`, and uses the shared `SchemaEvaluationLock`; this resolves `ghjson.schema.json#/$defs/...` `$ref`s when `ValidatePatch` is called with `preferOnline: true`.
- `ComponentNameResolver` Python aliases now resolve to `"Python 3 Script"` (Rhino 8 canonical name) instead of legacy `"Python Script"`
- `ComponentNameResolver` IronPython alias now resolves to `"IronPython 2 Script"` (Rhino 8 canonical name) instead of legacy `"IronPython Script"`
- `ComponentNameResolver` alias dictionary expanded with missing entries: `"python3"`, `"ghpython"`, `"python script"`, `"csharp script"`, `"c# component"`, `"number slider"` (with space), `"str"`, `"string"` (→ Text), `"streamfilter"`, `"filter"` (→ Stream Filter)
- `BaseScriptHandler.CanHandle` now also checks for extension key presence in `componentState.extensions`, preventing handler mismatch when component names are rewritten by alias resolution
- `ComponentNameResolver` alias verification — no longer returns aliases absent from the known set; falls back to fuzzy matching
- `GraphBuilder` GUID collision — id-only components now get stable synthetic keys instead of collapsing to `Guid.Empty`
- `CanvasDeleter` race condition — now blocks until UI thread completion; result reflects actual deletion outcome
- `PortAlignment` drift — removed accumulating `+ spacingY / 2` offset on chained connections
- `CrossingMinimizer` — added iteration cap (24) to prevent theoretical non-convergence

## [1.0.0] - 2026-02-08

- Initial release
