# GhJSON .NET Library Architecture

> Comprehensive architecture proposal for the ghjson-dotnet library.

## Overview

The **ghjson-dotnet** library provides a robust, modular .NET implementation for working with GhJSON (Grasshopper JSON) documents. It is designed as an **independent library** that can be used standalone or integrated into larger systems like SmartHopper.

## Design Principles

1. **Modularity**: Each concern is isolated into dedicated modules with clear interfaces
2. **Extensibility**: New data types, component handlers, validators, etc. can be added without modifying core code
3. **Separation of Concerns**: GhJSON.Core handles pure JSON operations; GhJSON.Grasshopper handles Rhino/GH integration
4. **Fail-Fast**: Explicit errors over silent fallbacks
5. **Testability**: All core logic testable without Grasshopper dependencies
6. **Compliant**: Is fully compliant with ghjsonschema-v1.0
7. **Organized**: Is comprehensively organized following ghjson schema structure

---

## Project Structure

### Concept

- The project must be organized following the ghjson schema structure.
- The façade classes must be the only entry points to the library. All other classes must be internal.
- The façade classes must be organized in a comprehensive manner, grouping related functionality based on how user will need them.
- In a second level, the project must be organized following the main methods exposed in the façade classes.

### File structure

```text
ghjson-dotnet/
├── src/
│   ├── GhJSON.Core/                    # Pure .NET, no GH dependencies
│   │   ├── SchemaModels/               # Document and subobjects models
│   │   ├── SchemaMigration/            # Schema migration
│   │   ├── Serialization/              # JSON serialization
│   │   ├── Deserialization/            # JSON deserialization
│   │   ├── Validation/                 # Schema validation
│   │   ├── FixOperations/              # Schema fix operations
│   │   ├── MergeOperations/            # Schema merge operations
│   │   ├── DiffOperations/             # Diff/patch operations on `.ghpatch` documents
│   │   ├── PatchModels/                # Strongly-typed model for `.ghpatch` documents
│   │   ├── NameResolution/             # Fuzzy name matching for components and parameters
│   │   ├── DependencyGraph/            # Sugiyama-style layout engine (host-independent)
│   │   ├── LayoutRefinements/          # Layout refinement passes on abstract node metrics
│   │   ├── TidyUpOperations/           # Schema tidy up operations
│   │   └── GhJson.cs                   # Main façade entry point
│   │
│   └── GhJSON.Grasshopper/             # Grasshopper integration
│       ├── Serialization/              # GH object serialization
│       ├── Deserialization/            # GH object deserialization
│       ├── GetOperations/              # GH object retrieval operations from canvas
│       ├── PutOperations/              # GH object placement operations on canvas
│       ├── PreviewOperations/          # Runtime document preview state (get/set, never serialized)
│       ├── LayoutRefinements/          # Adapter measuring live objects into core node metrics
│       ├── Validation/                 # GH-specific validation (could all validation be moved to Core?)
│       ├── Utils/                      # Utility functions
│       │   ├── Canvas/                 # Canvas operations
│       │   ├── Graph/                  # Dependency analysis
│       │   ├── Introspection/          # Runtime inspection
│       │   └── [...]
│       └── GhJsonGrasshopper.cs        # Main façade entry point
│
├── tests/
│   ├── GhJSON.Core.Schema.Tests/
│   ├── GhJSON.Core.Serialization.Tests/
│   ├── GhJSON.Core.Deserialization.Tests/
│   ├── GhJSON.Core.Validation.Tests/
│   ├── GhJSON.Core.FixOperations.Tests/
│   ├── GhJSON.Core.MergeOperations.Tests/
│   ├── GhJSON.Core.TidyUpOperations.Tests/
│   ├── GhJSON.Core.SchemaMigration.Tests/
│   ├── GhJSON.Grasshopper.Serialization.Tests/
│   ├── GhJSON.Grasshopper.Deserialization.Tests/
│   ├── GhJSON.Grasshopper.Utils.Canvas.Tests/
│   ├── GhJSON.Grasshopper.Utils.Graph.Tests/
│   ├── GhJSON.Grasshopper.Utils.Introspection.Tests/
│   └── more tests...
│
└── docs/
```

---

## GhJSON.Core

**Purpose**: Platform-independent operations on GhJSON documents. No Grasshopper or Rhino dependencies.

### Placement Layout Contract

- `CalculateLayout` and `ComputeLayout` explicitly compute a fresh arrangement; their compact defaults are 28px horizontal/vertical edge gaps and 48px island separation.
- Placement preserves supplied pivots, including `(0,0)`, and computes positions only for pivotless new objects. Existing objects updated without a pivot retain their position.
- A mixed document's missing positions are relative to connected fixed bounds centers (`LayoutRefinementOptions.FixedPositions`). Single-anchor islands translate rigidly; multiple anchors blend translations by inverse graph distance. Collision avoidance adjusts only unfixed nodes. `UnanchoredOffset`/`AutoOffset` apply only to disconnected parts without anchors. `PutOptions.Offset` is an explicit caller-requested translation, not automatic layout.
- Core/refinement spacing defaults share one definition; collision resolution consumes the configured vertical gap instead of a separate hard-coded padding.
- Hosts stage the final positions before review and then place them verbatim. AI generators should omit pivots, while import/round-trip workflows preserve them.
- Fixed nodes are graph boundaries: an anchor cannot influence a missing node through another fixed node. Incompatible authored geometry may prevent exact port alignment or preserve a wire crossing; collision avoidance takes priority without moving authored objects.
- Alignment refinement groups compatible port-to-port constraints after anchor
  fitting. Singly connected input and output leaves receive priority; compatible
  chains then move as rigid vertical groups so collision handling cannot
  independently undo accepted alignments. Fixed pivots, measured object separation,
  and unobstructed aligned-wire corridors take precedence over exact alignment.
- Constraints use each document connection and its measured endpoint ports rather
  than collapsing multiple wires between a component pair. Stable edge/group
  ordering makes conflict resolution repeatable. This is a deterministic
  feasibility heuristic, not a promise of a globally optimal layout or simultaneous
  alignment of incompatible authored geometry.
- The Grasshopper metrics adapter measures `InputGrip`/`OutputGrip` when available,
  including floating parameters; custom attributes retain a bounds-based fallback.
  Optional named-port index maps prefer full names over nicknames and reject
  ambiguous aliases. Explicit indices always take precedence. The original
  `LayoutNodeMetrics` constructor remains available.

### Core Validation Responsibilities

`GhJSON.Core` validation is responsible for:

- Schema validation (JSON Schema conformance), including extension schemas.
- Structural validation beyond schema, including:
  - Unique component IDs.
  - Connection reference integrity: all connection endpoint `id` values must reference existing components.

When both `id` and `instanceGuid` are present on a component, `id` is authoritative for internal references (connections, groups).

### Core API

```csharp
namespace GhJSON.Core
{
    /// <summary>
    /// Main entry point for GhJSON document operations.
    /// </summary>
    public static class GhJson
    {
        // Schema version
        public static string CurrentVersion { get; }

        // Document creation (mutable POCOs + immutable DocumentBuilder)
        public static DocumentBuilder CreateDocumentBuilder();
        public static DocumentBuilder CreateDocumentBuilder(GhJsonDocument document);
        public static GhJsonMetadata CreateMetadataProperty();
        public static GhJsonComponent CreateComponentObject();
        public static GhJsonParameterSettings CreateComponentParameterObject();
        public static GhJsonComponentState CreateComponentStateObject();
        public static GhJsonConnection CreateConnectionObject();
        public static GhJsonConnectionEndpoint CreateConnectionEndpointObject();
        public static GhJsonGroup CreateGroupObject();

        // Input/Output
        public static GhJsonDocument FromFile(string path);
        public static GhJsonDocument FromStream(Stream stream);
        public static GhJsonDocument FromJson(string json);
        public static void ToFile(GhJsonDocument doc, string path, WriteOptions? options = null);
        public static string ToJson(GhJsonDocument doc, WriteOptions? options = null);

        // Validation
        public static ValidationResult Validate(GhJsonDocument doc, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false);
        public static ValidationResult Validate(string json, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false);
        public static bool IsValid(GhJsonDocument doc, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false);
        public static bool IsValid(string json, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false);
        public static bool IsValid(string json, out string? message, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false);

        // Async Validation
        public static Task<ValidationResult> ValidateAsync(GhJsonDocument doc, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false, CancellationToken cancellationToken = default);
        public static Task<ValidationResult> ValidateAsync(string json, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false, CancellationToken cancellationToken = default);
        public static Task<bool> IsValidAsync(GhJsonDocument doc, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false, CancellationToken cancellationToken = default);
        public static Task<bool> IsValidAsync(string json, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null, bool preferOnline = false, CancellationToken cancellationToken = default);

        // Convenience: prefer online schema
        public static ValidationResult ValidateOnline(GhJsonDocument doc, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null);
        public static ValidationResult ValidateOnline(string json, ValidationLevel level = ValidationLevel.Standard, string? schemaVersion = null);

        // Fix
        public static FixResult Fix(GhJsonDocument doc, FixOptions? options = null);
        public static FixResult FixMetadata(GhJsonDocument doc);
        public static FixResult AssignMissingIds(GhJsonDocument doc);
        public static FixResult ReassignIds(GhJsonDocument doc);
        public static FixResult GenerateMissingInstanceGuids(GhJsonDocument doc);
        public static FixResult RegenerateInstanceGuids(GhJsonDocument doc);

        // Merge
        public static MergeResult Merge(GhJsonDocument baseDoc, GhJsonDocument incomingDoc, MergeOptions? options = null);

        // Diff & Patch (`.ghpatch` sibling profile)
        public static DiffResult Diff(GhJsonDocument left, GhJsonDocument right, DiffOptions? options = null);
        public static GhPatchDocument DiffToPatch(GhJsonDocument left, GhJsonDocument right, DiffOptions? options = null);
        public static GhPatchDocument PatchFromJson(string json);
        public static string PatchToJson(GhPatchDocument patch, WriteOptions? options = null);
        public static GhPatchDocument PatchFromFile(string path);
        public static void PatchToFile(GhPatchDocument patch, string path, WriteOptions? options = null);
        public static ApplyPatchResult ApplyPatch(GhJsonDocument baseDoc, GhPatchDocument patch, ApplyPatchOptions? options = null);
        public static ApplyPatchResult ApplyPatch(string baseJson, string patchJson, ApplyPatchOptions? options = null);
        public static ValidationResult ValidatePatch(GhPatchDocument patch, bool preferOnline = false, string? schemaVersion = null);
        public static ValidationResult ValidatePatch(string patchJson, bool preferOnline = false, string? schemaVersion = null);

        // Schema Migration
        public static MigrationResult MigrateSchema(GhJsonDocument doc, string? targetVersion = null);
        public static bool NeedsMigration(GhJsonDocument doc, string? targetVersion = null);

        // Name Resolution
        public static string? ResolveComponentAlias(string input);
        public static string? ResolveComponentName(string input, IEnumerable<string> knownComponentNames, int maxLevenshteinDistance = 3);
        public static string? ResolveParameterAlias(string input);
        public static string? ResolveParameterName(string input, IEnumerable<string> knownParameterNames, int maxLevenshteinDistance = 2);
    }
}
```

---

## GhJSON.Grasshopper

**Purpose**: Grasshopper-specific serialization and canvas operations. Requires Grasshopper references.

### Grasshopper Validation Responsibilities

`GhJSON.Grasshopper` validation is responsible for Grasshopper-specific semantic checks, including:

- Component existence in installed libraries (by `componentGuid` and/or `name`).
- Parameter matching rules (e.g., resolving `paramName`/`paramIndex` against the instantiated component).
- Type compatibility rules for connections (e.g., detecting obvious mismatches between source/target parameter types).

### Grasshopper API Endpoints

```csharp
namespace GhJSON.Grasshopper
{
    /// <summary>
    /// Main entry point for Grasshopper operations.
    /// </summary>
    public static class GhJsonGrasshopper
    {
        // Serialize (GH → GhJSON)
        public static GhJsonDocument Serialize(
            IEnumerable<IGH_DocumentObject> objects,
            SerializationOptions? options = null);

        // Deserialize (GhJSON → GH objects, not placed on canvas)
        public static DeserializationResult Deserialize(
            GhJsonDocument document,
            DeserializationOptions? options = null);

        // Get (read from canvas)
        public static GhJsonDocument Get(GetOptions? options = null);
        public static GhJsonDocument GetSelected();
        public static GhJsonDocument GetByGuids(IEnumerable<Guid> guids);

        // Put (place on canvas)
        public static PutResult Put(
            GhJsonDocument document,
            PutOptions? options = null);

        // Query (filter & select from canvas)
        public static CanvasSelector Select();
        public static CanvasSelector Select(GH_Document document);
        public static CanvasSelector Select(IEnumerable<IGH_DocumentObject> objects);

        // Preview (runtime document preview state — never serialized)
        public static DocumentPreviewState? GetPreviewState(GH_Document? document = null);
        public static DocumentPreviewState? SetPreviewState(DocumentPreviewUpdate update, GH_Document? document = null);

        // Data Type Extensibility
        public static void RegisterCustomDataTypeSerializer<T>(IDataTypeSerializer<T> serializer);
        public static void UnregisterCustomDataTypeSerializer<T>();
        public static IEnumerable<IDataTypeSerializer> GetRegisteredDataTypeSerializers();

        // Object Handler Extensibility
        public static void RegisterCustomObjectHandler(IObjectHandler handler);
        public static void UnregisterCustomObjectHandler(IObjectHandler handler);
        public static IEnumerable<IObjectHandler> GetRegisteredObjectHandlers();
    }
}
```

### Document preview state (runtime only)

`PreviewOperations` exposes a document's preview settings through a typed facade — **runtime inspection and control only; none of it is part of the GhJSON document schema**:

- `DocumentPreviewState` snapshots `GH_Document.PreviewMode` (`GH_PreviewMode`: `Disabled`/`Wireframe`/`Shaded`), `PreviewFilter` (`GH_PreviewFilter`: `None`/`Selected`), `PreviewMeshType` (`GH_PreviewMesh`: `None`/`LowQuality`/`HighQuality`/`Document`/`Custom`), the stored custom parameters (`PreviewCustomMeshParameters`), the resolved effective parameters (`PreviewCurrentMeshParameters()` — captured value-by-value because the returned instance may be shared), the `PreviewBoundary` polygon as canvas-space `PointF`s, and `ContainsCustomPreviewObjects`.
- `DocumentPreviewUpdate` is a partial patch — every field nullable, only supplied values applied (`HasChanges` reports whether anything would change). `CustomMeshParameters` merges over the stored parameters via a fresh `MeshingParameters` copy (the document's instance is never mutated in place); `BoundaryPoints` (≥3 points) replaces the boundary while `ClearBoundary` removes it. `Validate()` rejects degenerate polygons before any mutation.
- `PreviewMeshParameters` is the nullable-field mirror of `Rhino.Geometry.MeshingParameters` — the same surface Grasshopper's mesh-settings dialog edits (`SimplePlanes`, `JaggedSeams`, `RefineGrid`, `DoublePrecision`, `ComputeCurvature`, `ClosedObjectPostProcess`, `GridMinCount`/`GridMaxCount`, `GridAngle`/`GridAspectRatio`/`GridAmplification`, `Tolerance`/`MinimumTolerance`/`RelativeTolerance`, `MinimumEdgeLength`/`MaximumEdgeLength`, `RefineAngle`, `TextureRange`; the derived `RefineAngleInDegrees` is intentionally not carried).
- `DocumentPreview` (internal) marshals all access through `UiThreadDispatcher.RunAndWait`. After an applied change it calls `doc.ExpirePreview(redraw: true)` so the viewport conduit rebuilds preview meshes — guarded, since a hidden document has no conduit. Preview settings are document view settings: Grasshopper records no undo for them, so the calls are not undoable; `SetPreviewState` instead returns the post-update state.
- Facade entry points on `GhJsonGrasshopper`: `GetPreviewState(GH_Document? document = null)` and `SetPreviewState(DocumentPreviewUpdate update, GH_Document? document = null)`; a `null` document resolves to the active canvas document and a missing document yields `null`.

---

## Data Type Serialization

### Format Standard

All data types use a **prefix:value** format for explicit type identification. Every time that a value is serialized, use the Data Type Serializer:

| Type      | Prefix        | Format                                              | Example                              |
|-----------|---------------|-----------------------------------------------------|--------------------------------------|
| Text | `text` | `text:value` | `text:Hello World` |
| Number | `number` | `number:value` | `number:3.14159` |
| Integer | `integer` | `integer:value` | `integer:42` |
| Boolean | `boolean` | `boolean:value` | `boolean:true` |
| Color | `argb` | `argb:A,R,G,B` | `argb:255,128,64,255` |
| Point3d | `pointXYZ` | `pointXYZ:x,y,z` | `pointXYZ:10.5,20.0,30.5` |
| Vector3d | `vectorXYZ` | `vectorXYZ:x,y,z` | `vectorXYZ:1.0,0.0,0.0` |
| Line | `line2p` | `line2p:x1,y1,z1;x2,y2,z2` | `line2p:0,0,0;10,10,10` |
| Plane | `planeOXY` | `planeOXY:ox,oy,oz;xx,xy,xz;yx,yy,yz` | `planeOXY:0,0,0;1,0,0;0,1,0` |
| Circle | `circleCNRS` | `circleCNRS:cx,cy,cz;nx,ny,nz;r;sx,sy,sz` | `circleCNRS:0,0,0;0,0,1;5.0;5,0,0` |
| Arc | `arc3P` | `arc3P:x1,y1,z1;x2,y2,z2;x3,y3,z3` | `arc3P:0,0,0;5,5,0;10,0,0` |
| Box | `boxOXY` | `boxOXY:ox,oy,oz;xx,xy,xz;yx,yy,yz;x0,x1;y0,y1;z0,z1` | `boxOXY:0,0,0;1,0,0;0,1,0;-5,5;-5,5;0,10` |
| Rectangle | `rectangleCXY` | `rectangleCXY:cx,cy,cz;xx,xy,xz;yx,yy,yz;w,h` | `rectangleCXY:0,0,0;1,0,0;0,1,0;10,5` |
| Interval | `interval` | `interval:min<max` | `interval:0.0<10.0` |
| Interval2d | `interval2d` | `interval2d:uMin<uMax;vMin<vMax` | `interval2d:0<1;0<1` |
| Bounds | `bounds` | `bounds:WxH` | `bounds:100x200` |
| Transform | `transform` | `transform:m00,m01,...,m33` (row-major 4×4) | `transform:1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1` |
| DateTime | `datetime` | `datetime:<ISO-8601 roundtrip>` | `datetime:2026-11-24T10:30:00.0000000Z` |
| Guid | `guid` | `guid:<uuid>` | `guid:3fa85f64-5717-4562-b3fc-2c963f66afa6` |
| Complex | `complex` | `complex:re,im` | `complex:1.5,-2.25` |
| Matrix | `matrix` | `matrix:RxC;m00,m01,...,mRC` (row-major) | `matrix:2x2;1,0,0,1` |
| GH_Path | `path` | `path:{i;j;...}` (bare `i;j` and empty `path:` accepted) | `path:{0;1;2}` |
| CultureInfo | `culture` | `culture:<name>` (empty = invariant) | `culture:en-US` |
| Char | `char` | `char:<c>` | `char:x` |

### Marker values

Data-tree items that cannot round-trip as ordinary typed values use explicit marker tokens instead of degrading to `text:`:

| Marker | Meaning | Restore behavior |
|--------|---------|------------------|
| `null:` | The source item was an explicit `null` goo slot. | Restores an empty slot at the same index. |
| `unhandled:<clr-type>[:<summary>]` | The value has no registered serializer (declared loss). Referenced Rhino geometry also emits `unhandled:<type>:Referenced Rhino geometry`. | Restores an empty slot at the same index and reports a `data.declared-loss` diagnostic. |

Both markers are decoded by the shared `GhJsonValueCodec`, which classifies tokens as `Value`, `Null`, `DeclaredLoss`, or `Invalid`. `guid:` is always an ordinary UUID value, never a marker. Sparse item indexes are preserved (gaps become empty slots), and a token that fails to decode fails the whole import for that parameter rather than applying a shifted tree. Surgical edits via `EditParamData`/`EditPanelData` accept ordinary values only and reject marker tokens without mutation.

### Data Type Extensibility

**Extensibility Pattern**:

```csharp
// Register custom serializer
DataTypeRegistry.Register(new MyCustomSerializer());

// Serializers implement IDataTypeSerializer
public interface IDataTypeSerializer
{
    string TypeName { get; }           // e.g., "Color", "Point3d"
    Type TargetType { get; }           // e.g., typeof(Color)
    string Prefix { get; }             // e.g., "argb", "pointXYZ"
    
    string Serialize(object value);
    object Deserialize(string value);
    bool IsValid(string value);
}
```

```csharp
// Register a custom serializer
DataTypeRegistry.Register(new MyCustomTypeSerializer());

// Custom serializer example
public class MyCustomTypeSerializer : IDataTypeSerializer
{
    public string TypeName => "MyType";
    public string Prefix => "mytype";
    public Type TargetType => typeof(MyCustomType);
    
    public string Serialize(object value)
    {
        var v = (MyCustomType)value;
        return $"{Prefix}:{v.Property1},{v.Property2}";
    }
    
    public object Deserialize(string value)
    {
        var parts = value.Split(':')[1].Split(',');
        return new MyCustomType(parts[0], parts[1]);
    }
    
    public bool IsValid(string value) => 
        value.StartsWith($"{Prefix}:") && value.Split(',').Length == 2;
}
```

## Parameter Settings

Parameter settings configure input and output parameters on components. All boolean flags use the `is*` prefix per the GhJSON schema.

### Parameter Settings Properties

| Property | Type | Description |
|----------|------|-------------|
| `parameterName` | string | **Required**. The name of the parameter. |
| `nickName` | string | Custom nickname for the parameter. |
| `dataMapping` | string | Data tree mapping mode: `"none"`, `"flatten"`, `"graft"`. |
| `expression` | string | Expression that transforms parameter data. Presence implies the parameter has an expression. |
| `access` | string | Data access mode for script parameters: `"item"`, `"list"`, `"tree"`. |
| `typeHint` | string | Type hint for script parameters (e.g., `"int"`, `"double"`, `"Point3d"`). |
| `isPrincipal` | boolean | Whether this is the principal (master) input parameter. Affects parameter matching behavior. |
| `isRequired` | boolean | Whether this parameter is required (cannot be removed). Applicable to variable parameter components. |
| `isReparameterized` | boolean | Whether the parameter domain is reparameterized. |
| `isReversed` | boolean | Whether to reverse the parameter data order. |
| `isSimplified` | boolean | Whether to simplify the parameter data tree. |
| `isInverted` | boolean | Whether to invert boolean values (`Param_Boolean` only). |
| `isUnitized` | boolean | Whether to unitize vectors (`Param_Vector` only). |
| `internalizedData` | object | Internalized data for the parameter (data tree format). |

### Connection Endpoints

Connections reference parameters using either `paramName` or `paramIndex`:

```json
{
  "from": { "id": 1, "paramName": "Number" },
  "to": { "id": 2, "paramIndex": 0 }
}
```

| Property | Type | Description |
|----------|------|-------------|
| `id` | integer | **Required**. The integer ID of the component. |
| `paramName` | string | Parameter name (required if `paramIndex` is not provided). |
| `paramIndex` | integer | Zero-based parameter index (required if `paramName` is not provided). |

Use `paramIndex` for reliable matching when parameter names may vary due to localization or custom nicknames.

**Resolution rules** (`ConnectionHelper.TryResolveEndpointParam`, exposed publicly as `GhJsonGrasshopper.TryResolveEndpoint`):

- An explicit `paramIndex` is authoritative: it selects the parameter at that position after variable-parameter maintenance. When `paramName` is also supplied it must match that parameter's name or nickname — a disagreement is reported as a conflict, never silently resolved by name.
- A name-only endpoint resolves exclusively through a unique exact match on name or nickname (case-insensitive). Ambiguous or missing names produce a typed `EndpointResolution` failure instead of a first-match fallback.
- Standalone parameters (`IGH_Param`) resolve to themselves; objects that are neither components nor parameters cannot be wired.
- Unresolved or conflicting endpoints surface as warnings/diagnostics at the operation boundary rather than being dropped silently.

Parameter *settings* bind to live parameters through the shared `ParameterBinding` seam (`Serialization/ParameterBinding.cs`): variable-parameter components whose shape is owned by the grow/recreate pipeline bind positionally after maintenance, while ordinary sparse settings bind only by unique exact name. `ScriptIOHandler` owns the shape of script components, so those never use positional binding.

**Wire order preservation** (`CanvasReader.ExtractConnections`): multi-source wire order is semantic — Grasshopper merges a parameter's sources in `IGH_Param.Sources` order. The emitted `connections` array is therefore ordered by destination endpoint (`to.id`, `to.paramIndex`) and, within each destination parameter, by the source's index inside `Sources`. Since `IGH_Param.AddSource` appends, consumers replaying the array in document order rebuild the captured order. Recipient→owner resolution uses a parameter→owner map rather than `IGH_Param.Attributes`, which is null until `CreateAttributes` runs.

---

## Metadata Properties

The `metadata` object contains document-level information:

| Property | Type | Description |
|----------|------|-------------|
| `title` | string | The title of the definition. |
| `description` | string | A description of what this definition does. |
| `version` | string | Version of the definition itself (incremented on each save). |
| `author` | string | The author of this definition. |
| `created` | string | Creation timestamp in ISO 8601 format. |
| `modified` | string | Last modification timestamp in ISO 8601 format. |
| `rhinoVersion` | string | The Rhino version this definition was created with. |
| `grasshopperVersion` | string | The Grasshopper version this definition was created with. |
| `tags` | string[] | List of tags for categorizing and searching definitions. |
| `dependencies` | string[] | Grasshopper library names serving the document's components (core libraries excluded). |
| `unresolvedDependencies` | object[] | Component types no installed library serves — `{ componentGuid, name?, source?, family? }` markers. `family` is a best-effort product hint (the user object's declared category, else its containing product folder). |
| `componentCount` | integer | Total number of components in the document. |
| `connectionCount` | integer | Total number of connections in the document. |
| `groupCount` | integer | Total number of groups in the document. |
| `generatorName` | string | Name of the tool that generated this GhJSON file. |
| `generatorVersion` | string | Version of the tool that generated this file. |
| `extensions` | object | Extension point for metadata produced by object handlers. |

---

## Component State and Extensions

### Component State

The `componentState` object contains UI-specific state. Only three properties are defined in the core schema:

| Property | Type | Description |
|----------|------|-------------|
| `selected` | boolean | Whether the component is currently selected on the canvas. |
| `locked` | boolean | Whether the component is locked (disabled). |
| `hidden` | boolean | Whether the component preview is hidden. |
| `extensions` | object | Extension point for component-specific properties. |

All other component-specific properties (panel text, slider values, script code, etc.) are stored in the `extensions` object.

### Extensions Mechanism

Extensions allow component handlers to add specialized properties without modifying the core schema. Extensions are namespaced to avoid conflicts:

- `gh.*` - Reserved for native Grasshopper component extensions
- `vendor.*` - Third-party vendor extensions

**Extension locations:**

- `metadata.extensions` - Document-level extensions
- `componentState.extensions` - Component-level extensions

**Built-in Grasshopper extensions:**

| Extension Key | Description |
|---------------|-------------|
| `gh.numberslider` | Slider value, rounding mode |
| `gh.panel` | Panel text, font, alignment, bounds, multiline, wrap settings. `multiline` maps to GH's "Multiline Data": `true` emits the text as a single item, `false` (default) emits one item per line. Panel `outputSettings.internalizedData`/`runtimeData` map to newline-separated `text` |
| `gh.scribble` | Scribble text, font, corners |
| `gh.valuelist` | Value list items, list mode, selected indices |
| `gh.button` | Button state |
| `gh.toggle` | Toggle state |
| `gh.colourswatch` | Colour swatch value |
| `gh.csharp` | C# Script code, marshalling options |
| `gh.python` | Python 3 Script code, marshalling options |
| `gh.ironpython` | IronPython Script code, marshalling options |
| `gh.ghpython` | Legacy GhPython (`ZuiPythonComponent`) script code plus the ZuiPython flags (`hideCodeInput`, `hideOutput`, `isAdvancedMode`, `inputIsPath`, `marshalOutGuids`) — covers Ladybug Tools/Honeybee user objects; the extension's canonical GUID is the `ZuiPythonComponent` type GUID used by the identity-fallback resolution path |
| `gh.vbscript` | VB Script code sections (imports, script, additional), incl. the `*_OBSOLETE` variant |
| `gh.csharpscript` | Classic C# Script code sections (imports, script, additional) |
| `gh.legacyscript` | Legacy C#/VB Script source + references (`ComponentLegacy*`) |
| `gh.colourwheel` | Colour Wheel style + grip/luminance/saturation/range arrays |
| `gh.cluster` | Cluster embedded document (a complete nested GhJSON document — hooks are ordinary components, clusters nest) + ordered `inputs`/`outputs` hook declarations; `protected`/`filePath` markers cover password-protected and file-referenced clusters |
| `gh.genepool` | Gene Pool (`GalapagosGeneListObject`) bounds/count/decimals + ordered value list; restore re-applies `decimals → bounds → count → values` and verifies the written values |
| `gh.galapagos` | Galapagos solver: `genomes`/`fitness` document links + projected `GP_SolverSettings` (enum names, `Infinity`/`NaN` string sentinels, coupling/coalescence/mutation tables) |
| `octopus.solver` | Octopus solver (third-party): `genomes`/`objectives` document links + `genomeSettings`/`objectiveSettings` wrapper lists + the 53-member scalar `GA` whitelist (the native GZip+`BinaryFormatter` GA snapshot is intentionally not reproduced) |
| `metahopper.selection` | Metahopper selection components (third-party): `selection` document links (active-first union of the active/inactive GUID lists) — the component resolves selected objects by GUID at runtime, so the ids are restored through the shared document-link pass |
| `urbano.state` | Urbano components/parameters (third-party): `items` archive-item capture (native `Write`/`Read` replay for `'Persona'`/`'AmenityCapacityData'` strings) plus `parameters` carrying the multi-select `a` CSV and toggle `Value` state restored through direct field mutation (native `Read` NREs on sparse chunks) |
| `human.valuelist` | Human plugin value-list parameters (third-party): `listMode` (`GH_ValueListMode` name — the same enum as `gh.valuelist`), ordered `items` (`name`/`expression`, plus per-item `selected` on `Human.GH_ValueList`) and `selectedIndex` for the deprecated `Human.Deprecated.GH_ValueList_old` single `ListIndex` selection |
| `wallacei.solver` | Wallacei X evolutionary engine (third-party): `items` replays the component's own archive items (the `allFitness`/`allFrontIdx`/`allGenomes`/`curFrontIdx`/`curFrontIdxSave`/`popGen`/`total` CSV run state + `wlcDone` flag) through a sparse `GH_LooseChunk` fed to the native `Read()`; no document links — gene associations ride the wired `Genes` input |
| `karamba.state` | Karamba3D components (third-party, ~106 component types): `items` + `chunks` capture the component's non-standard archive delta (e.g. `ExecuteParallel`, `ParamsHidden`, `ExportFilePath`, `GradientIndex`, the `EvalUnits` menu chunk) verbatim via the shared `ArchiveChunkProjection`, replayed through a sparse `GH_LooseChunk` to the native `Read()` — the standard surface is filtered both ways |
| `gh.generic.state` | Explicitly registered component state members (`properties` object). See below. |

**Document-object links:** extension payloads that reference other components store component ids (never instance GUIDs). Handlers implementing `IDocumentLinkHandler` capture raw GUIDs during `Serialize`, then `ObjectHandlerOrchestrator.ConvertDocumentLinkGuids` (called by `CanvasReader` after id assignment) rewrites them to ids — unresolved targets are dropped/nulled with a warning — and `ApplyDocumentLinks` (called by `CanvasPlacer` after all objects are placed) resolves ids back onto the live object. `SmartHopperStateHandler`'s `selectedObjects`, `gh.galapagos`, `octopus.solver`, and `metahopper.selection` ride this pass. The third-party handlers resolve their plugin surfaces by reflection against the loaded AppDomain — Galapagos/Octopus/Metahopper/Urbano/Wallacei/Karamba assemblies are not compile-time references — and the optimizer handlers use all-or-nothing validation (`{key}.invalid-state` diagnostics leave live state untouched).

**`gh.generic.state` contract:** `GenericStateHandler` captures and restores only members declared in `GenericStateMemberRegistry` — there is no broad reflection over arbitrary public members, so a JSON payload cannot trigger setters that were never opted in. Each member is a `GenericStateMember(name, valueType, read, write)` built through the typed `Member<TObject,TValue>` factory; member order is deterministic and defines capture/restore order. Built-in contracts cover `GH_MultiDimensionalSlider` (`SliderMode`, `XInterval`, `YInterval`, `ZInterval`, `Value`), `GH_DialKnob` (`Minimum`, `Maximum`, `Range`, `Decimals`, `Limit`, `Value`), `GH_DigitScroller` (`Digits`, `Radix`, `Prefix`, `Suffix`, `Value` — the raw digit buffer restores through the display-symmetric `GH_DigitNumber` setter plus the private `m_currentValue` sink), `GH_GeometryPipeline` (`LayerFilter`, `NameFilter`, `TypeFilter`, `IncludeLocked`, `IncludeHidden`, `GroupByLayer`, `GroupByType`) and `GH_Timer` (`Interval`, `LockTargets`). Component-library types that are not compile-time references register through a late-bound path that resolves the CLR type from the loaded AppDomain (`Component_Expression` → `Expression`, `CalendarObject` → `LocalDate`, `IOComponents.DataIO.DataInputComponent` → `SourceFile`/`DelayOnSourceChangeTicks`, `DataOutputComponent` → `Destination`, `GalapagosComponents.GalapagosFitnessLandscape` → `ColourMode`/`ContourMode`/`Remap`, `MetaHopper.GroupToggler` → `Enabled`/`ToggleActive`/`ToggleVisible` (fields written directly — the native `Read` throws on sparse chunks — with the `enabled` → button-attribute replication), `MetaHopper.InputNameComponent` → `HasNameParameter`). Third-party plugin families registered through the generic spec builder (`LateBoundMemberSpec.Prop`/`Field`/`PropToField` — capture via the public property where the native `Write()` does, restore through the sink the native `Read()` uses, plus the plugin's own `UpdateMenu`/`updateMessage`/`AssignMessage` resync hooks): Human (bake flags, `DynamicPipeline` filters, `invert`/`LiveMode`/`AnimateRestore`/`RestoreFrames`, the to-screen/viewport-filter families, `enableFullPath`, `explodeGeom`, `ScreenToWorldTag` enums — `PreviouslyBakedGuids` excluded as session-local Rhino references), HumanUI (`ButtonStyle`/`ClickMode`/`ChildStatus` enums, `showLabel`/`DoVLChecking`/`MakeChild`/`AddEventsEnabled`/`EnableHorizScroll` flags — `SaveElementState` excluded: its dictionary is keyed by live WPF element GUIDs), LunchBox (`Encryption`/`Format` mode strings with `Enable*`/`AssignMessage` mirrors, `DataStruct` with `_asColumns`/`_dataStruct` mirrors) and LunchBoxML (`m_useCDF`/`m_maxBins`, `columns` + `UpdateParamNames` output rebuild, the three `*_Param` mode enums), `LadybugGrasshopper.Ladybug_ImageViewer` → `Scale`/`DisableClickable`/`SaveImgWithCoords` (fields written directly — the native `Read()` bug that restores `SaveImgWithCoords` into `DisableClickable` is not reproduced), and `WeaverbirdBeakCommon.ISubDBaseComponent` → `DynamicPreview` (shape-detected private field of the nested `DynamicPreviewMethods` enum — the SubD family's context-menu calculation-level restraint, serialized by enum name). Additional contracts are opt-in through `GenericStateMemberRegistry.Register` (currently internal to `GhJSON.Grasshopper`; a public registration facade is a possible future API). On restore, unknown keys are ignored with a `generic-state.unknown-member` diagnostic, conversion failures report `generic-state.conversion-failed`, missing contracts report `generic-state.no-contract`, and failed writes report `generic-state.write-failed`.

**Example with extensions:**

```json
{
  "name": "Panel",
  "id": 1,
  "componentState": {
    "selected": false,
    "locked": false,
    "hidden": false,
    "extensions": {
      "gh.panel": {
        "text": "Hello World",
        "multiline": true,
        "wrap": true,
        "alignment": 0,
        "bounds": "150x100",
        "font": {
          "name": "Arial",
          "size": 14,
          "bold": false,
          "italic": false
        }
      }
    }
  }
}
```

---

## File Format Requirements

### File Extension

GhJSON files use the `.ghjson` extension.

### Encoding

GhJSON files MUST be encoded in UTF-8 without BOM.

### MIME Type

The recommended MIME type for GhJSON files is:

```text
application/vnd.grasshopper.ghjson+json
```

### Schema URL

The canonical JSON Schema is available at:

```text
https://architects-toolkit.github.io/ghjson-spec/schema/v1.0/ghjson.schema.json
```

---

## Validation Hierarchy

GhJSON validation occurs at three levels:

### 1. Schema Validation (GhJSON.Core)

- JSON Schema conformance
- Extension schema validation
- Property type checking

### 2. Structural Validation (GhJSON.Core)

- Unique component IDs
- Connection reference integrity (all endpoint `id` values reference existing components)
- Group membership validity (all `members` reference existing component IDs)

### 3. Grasshopper Validation (GhJSON.Grasshopper)

- Component existence in installed libraries (by `componentGuid` and/or `name`)
- Parameter matching rules (resolving `paramName`/`paramIndex` against instantiated components)
- Type compatibility rules for connections

---

## Object Serialization and Deserialization Process

The object serialization is designed to extend compatibility with new components. Thus, the processing logic is quite complex, but robust.

### Serialization process

1. The Serialize method receives a list of IGH_ActiveObject.
2. For each object, the ObjectHandlerOrchestrator checks all compatible handlers in ObjectHandlerRegistry and applies all them in the priority order.
3. For property value serialization, the ObjectHandlerOrchestrator checks for compatible DataTypeSerializers.
4. Subsequent handlers will never override properties set by previous handlers. This protection is ensured at ObjectHandlerOrchestrator level, not at IObjectHandler level.
5. For special components or specific data types, custom handlers can set additional properties in the componentState property of the component schema.

### Deserialization process

1. The Deserialize method receives a list of GhJsonComponent.
2. For each component, `ComponentInstantiator` resolves the object: a declared `componentGuid` is strict identity — it is tried via `EmitObjectProxy` first, followed by the deterministic GUIDs behind registered extension keys, and when every explicit path misses instantiation stops with a `component.unresolved-identity` diagnostic instead of substituting a name-matched type. When the declared GUID misses but an extension key's canonical GUID resolves (e.g. `gh.ghpython` → the `ZuiPythonComponent` type GUID), the component is placed through the base type's identity and a `component.identity-fallback` warning is reported. Only components without `componentGuid` (authored documents) continue to exact-name match, alias dictionary, and fuzzy name resolution via `ComponentNameResolver`.
3. For each component, the ObjectHandlerOrchestrator checks all compatible handlers and applies all them in the priority order.
4. For property value deserialization, the ObjectHandlerOrchestrator checks for compatible DataTypeSerializers. This is easier than serialization, because all DataTypes use a prefix to identify the data type.
5. Subsequent handlers will never set again properties that were already set by previous handlers. This protection is ensured at ObjectHandlerOrchestrator level, not at IObjectHandler level.
6. For special components or specific data types, custom handlers can set additional properties to the IGH_DocumentObject from the componentState property of the component schema.

```csharp
public interface IObjectHandler
    {
        // Determines if this handler can process the given document object.
        bool CanHandle(IGH_DocumentObject obj);

        // Determines if this handler can process the given serialized component.
        bool CanHandle(GhJsonComponent component);

        // Serialization operation
        GhJsonComponent Serialize(IGH_DocumentObject obj);

        // Deserialization operation
        void Deserialize(GhJsonComponent component, IGH_DocumentObject obj);

        // Schema extension URL (defined if this handler adds a schema extension)
        string SchemaExtensionUrl { get; }
    }
```

```csharp
// Built in objects
ObjectHandlerRegistry.Register(new IdentificationHandler(), priority: 0);
ObjectHandlerRegistry.Register(new PivotHandler(), priority: 0);
ObjectHandlerRegistry.Register(new SelectedPropertyHandler(), priority: 0);
ObjectHandlerRegistry.Register(new LockedPropertyHandler(), priority: 0);
ObjectHandlerRegistry.Register(new HiddenPropertyHandler(), priority: 0);
ObjectHandlerRegistry.Register(new RuntimeMessagesHandler(), priority: 0);
ObjectHandlerRegistry.Register(new IOIdentificationHandler(), priority: 0);
ObjectHandlerRegistry.Register(new IOModifiersHandler(), priority: 0);
ObjectHandlerRegistry.Register(new InternalizedDataHandler(), priority: 0);

// Extension objects (their data is in the extensions property in componentState)
ObjectHandlerRegistry.Register(new NumberSliderHandler(), priority: 100);
ObjectHandlerRegistry.Register(new PanelHandler(), priority: 100);
ObjectHandlerRegistry.Register(new ScribbleHandler(), priority: 100);
ObjectHandlerRegistry.Register(new ValueListHandler(), priority: 100);
ObjectHandlerRegistry.Register(new ButtonHandler(), priority: 100);
ObjectHandlerRegistry.Register(new ToggleHandler(), priority: 100);
ObjectHandlerRegistry.Register(new ColorSwatchHandler(), priority: 100);
ObjectHandlerRegistry.Register(new ScriptIOHandler(), priority: 100);
ObjectHandlerRegistry.Register(new CSharpScriptHandler(), priority: 100);
ObjectHandlerRegistry.Register(new PythonScriptHandler(), priority: 100);
ObjectHandlerRegistry.Register(new IronPythonScriptHandler(), priority: 100);
ObjectHandlerRegistry.Register(new VBScriptHandler(), priority: 100);
ObjectHandlerRegistry.Register(new GhPythonScriptHandler(), priority: 100);
```

---

## Operation-Boundary Diagnostics and Capture Coverage

Diagnostics and coverage are produced at the Grasshopper operation boundary — never stored inside the serialized document model.

### Capture coverage

`CanvasReader` classifies each component once while serializing and returns the assessment together with the document:

```csharp
public static GhJsonDocument Serialize(
    IEnumerable<IGH_DocumentObject> objects,
    SerializationOptions? options,
    out IReadOnlyList<GhJsonCaptureIssue> coverage);
```

The existing `Serialize(objects, options)` overload delegates to this method and discards the coverage. `GhJsonCaptureIssue(componentId, name, library, coverage)` carries one entry per returned component; when pagination is active the coverage list is filtered to the returned page. `SerializationCoverage` values:

| Value | Meaning |
|-------|---------|
| `NotAssessed` | No dedicated contract applied and no loss evidence exists. |
| `Dedicated` | A specialized handler extension was captured (handler evidence, not a completeness guarantee). |
| `Partial` | Only `gh.generic.state` captured the component's state. |
| `Uncovered` | Advisory heuristic: a non-Grasshopper-assembly object was serialized with no handler extension; custom state is likely but not proven lost. |

Consumers must not parse warning prose to determine coverage; the human-readable warnings remain for file-level consumers.

### Restore diagnostics

`GhJsonOperationDiagnostic(severity, code, message, componentId?, componentName?)` (`GhJSON.Grasshopper.Diagnostics`) is the typed diagnostic record. A `HandlerExecutionContext` scopes each handler pass (deserialize, apply, post-placement): built-in handlers report through it with stable codes such as `data.declared-loss`, `data.import-failed`, `generic-state.*`, and `handler.warning`/`handler.error` for third-party handlers that still use the mutable prose lists. Diagnostics already persisted on the source document are never replayed as new findings.

Results surface typed diagnostics alongside the legacy prose channels:

- `PutResult.Diagnostics` — new list; `PutResult.Warnings` remains as a compatibility projection of warning/error-severity diagnostics.
- `DeserializationResult.Diagnostics` — diagnostics collected while instantiating/applying components; `Warnings` keeps its prose projection.
- `GhJsonGrasshopper.ApplyParamData(param, settings, out IReadOnlyList<GhJsonOperationDiagnostic> diagnostics)` — overload of the existing `ApplyParamData` that reports data-tree decode findings.
- `ObjectHandlerOrchestrator.Deserialize`/`PostPlacement`/`ApplyDocumentLinks` return the diagnostics they produced (internal API).
