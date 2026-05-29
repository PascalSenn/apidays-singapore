# Semantic Introspection Provider Architecture

## Overview

The semantic introspection system allows GraphQL schemas to expose searchable, schema-aware capabilities via two new introspection query fields: `__search` and `__definitions`. These enable natural-language discovery of schema elements and coordinate-based definition retrieval, built on top of standard GraphQL introspection (`__schema`, `__type`).

The architecture spans two layers:
1. **Core Layer** (`HotChocolate.Types`): Standard GraphQL introspection infrastructure
2. **Fusion Layer** (`HotChocolate.Fusion`): Composite schema support for semantic introspection

---

## Core Architecture (HotChocolate.Types)

### 1. Schema Options Registration

**File:** `src/HotChocolate/Core/src/Types/SchemaOptions.cs:116`

```csharp
public bool EnableSemanticIntrospection { get; set; } = true;
```

Semantic introspection is **enabled by default** at the schema options level. This controls whether the `__search` and `__definitions` fields are injected into the Query root type.

### 2. Type Interceptor Registration

**File:** `src/HotChocolate/Core/src/Types/Types/Introspection/IntrospectionTypeInterceptor.cs:9-74`

The `IntrospectionTypeInterceptor` runs with position `uint.MaxValue - 200` (late in the initialization chain) and conditionally injects the semantic introspection fields:

```csharp
public override void OnBeforeCompleteTypes()
{
    if (_queryTypeConfiguration is not null)
    {
        var position = 0;
        _queryTypeConfiguration.Fields.Insert(position++, CreateSchemaField(_context));
        _queryTypeConfiguration.Fields.Insert(position++, CreateTypeField(_context));
        _queryTypeConfiguration.Fields.Insert(position, CreateTypeNameField(_context));

        if (_context.Options.EnableSemanticIntrospection)
        {
            _queryTypeConfiguration.Fields.Add(CreateSearchField(_context));
            _queryTypeConfiguration.Fields.Add(CreateDefinitionsField(_context));
        }
    }
    // ...
}
```

**Key points:**
- Standard introspection fields (`__schema`, `__type`, `__typename`) are **always** injected (lines 53-55)
- Semantic fields (`__search`, `__definitions`) are **conditionally** injected based on `EnableSemanticIntrospection` (lines 59-61)
- Fields are inserted in order: standard introspection first, then semantic

### 3. Field Definitions

**File:** `src/HotChocolate/Core/src/Types/Types/Introspection/IntrospectionFields.cs:71-197`

#### `__search` Field (lines 71-142)

```csharp
internal static ObjectFieldConfiguration CreateSearchField(IDescriptorContext context)
{
    var descriptor = ObjectFieldDescriptor.New(context, IntrospectionFieldNames.Search);

    descriptor
        .Argument("query", a => a.Type<NonNullType<StringType>>())
        .Argument("first", a => a.Type<NonNullType<IntType>>().DefaultValue(10))
        .Argument("after", a => a.Type<StringType>())
        .Argument("min_score", a => a.Type<FloatType>())
        .Type<NonNullType<ListType<NonNullType<__SearchResult>>>>()
        .Resolve(Resolve);
    // ...
}
```

**Signature:** `__search(query: String!, first: Int! = 10, after: String, min_score: Float): [__SearchResult!]!`

**Resolution logic** (lines 86-139):
1. Retrieves the `ISchemaSearchProvider` from DI (line 88)
2. Returns empty array if no provider is registered
3. Validates arguments: `first > 0` and `first <= 150` (MaxFirstLimit)
4. Delegates to `provider.SearchAsync()` with pagination and scoring parameters
5. Catches `InvalidSearchCursorException` and `SearchQueryTooLargeException` to produce user-friendly GraphQL errors

#### `__definitions` Field (lines 144-197)

```csharp
internal static ObjectFieldConfiguration CreateDefinitionsField(IDescriptorContext context)
{
    var descriptor = ObjectFieldDescriptor.New(context, IntrospectionFieldNames.Definitions);

    descriptor
        .Argument("coordinates", a => a.Type<NonNullType<ListType<NonNullType<StringType>>>>())
        .Type<NonNullType<ListType<NonNullType<__SchemaDefinition>>>>()
        .Resolve(Resolve);
    // ...
}
```

**Signature:** `__definitions(coordinates: [String!]!): [__SchemaDefinition!]!`

**Resolution logic** (lines 156-194):
1. Takes an array of schema coordinates (e.g., `"User.id"`, `"Query.users"`)
2. Validates total <= 150 items (MaxFirstLimit)
3. Parses each coordinate string via `SchemaCoordinate.TryParse()`
4. Resolves each to a schema member via `ctx.Schema.TryGetMember()`
5. Returns typed definitions (ITypeDefinition, IOutputFieldDefinition, etc.)

### 4. Search Provider Interface

**File:** `src/HotChocolate/Core/src/Types.Abstractions/ISchemaSearchProvider.cs:8-65`

```csharp
public interface ISchemaSearchProvider
{
    ValueTask<IReadOnlyList<SchemaSearchResult>> SearchAsync(
        string query, int first, string? after, float? minScore, 
        CancellationToken cancellationToken = default);

    ValueTask<IReadOnlyList<SchemaCoordinatePath>> GetPathsToRootAsync(
        SchemaCoordinate coordinate, CancellationToken cancellationToken = default);
}
```

Two key methods:
- **SearchAsync**: Natural-language search with pagination and relevance scoring
- **GetPathsToRootAsync**: Traces paths from a schema coordinate back to root types (Query/Mutation/Subscription)

### 5. Search Result Types

**File:** `src/HotChocolate/Core/src/Types.Abstractions/SchemaSearchResult.cs:6-46`

```csharp
public readonly record struct SchemaSearchResult
{
    public SchemaCoordinate Coordinate { get; }
    public float? Score { get; }
    public string Cursor { get; }
}
```

Represents a single search result with:
- **Coordinate**: The schema element's identifier (e.g., `User.id`)
- **Score**: Relevance score in [0.0, 1.0], or null if not supported
- **Cursor**: Opaque pagination cursor

### 6. Schema Builder Setup

**File:** `src/HotChocolate/Core/src/Types/SchemaBuilder.Setup.cs:608-613`

```csharp
services.TryAddSingleton<ISchemaSearchProvider>(
    static sp =>
    {
        var schema = sp.GetRequiredService<ISchemaDefinition>();
        return new BM25SearchProvider(schema);
    });
```

The **BM25SearchProvider** (a full-text search implementation using BM25 relevance ranking) is registered as the default `ISchemaSearchProvider`. Custom implementations can be registered before schema creation to override this.

---

## Fusion Architecture (HotChocolate.Fusion)

### 1. Schema Options Extension

**File:** `src/HotChocolate/Fusion/src/Fusion.Execution.Types/FusionSchemaOptions.cs:3-26`

```csharp
internal struct FusionSchemaOptions : IFusionSchemaOptions
{
    public bool EnableSemanticIntrospection { get; private set; }

    public static FusionSchemaOptions From(IFusionSchemaOptions? options)
    {
        var copy = new FusionSchemaOptions();
        if (options is not null)
        {
            copy.EnableSemanticIntrospection = options.EnableSemanticIntrospection;
        }
        return copy;
    }
}
```

`FusionSchemaOptions` wraps the Fusion-specific configuration, including semantic introspection enablement, and provides a factory method to construct from the interface.

### 2. Semantic Introspection Schema Definition

**File:** `src/HotChocolate/Fusion/src/Fusion.Execution.Types/Completion/SemanticIntrospectionSchema.cs:5-29`

```csharp
internal static class SemanticIntrospectionSchema
{
    public static ReadOnlySpan<byte> SourceText =>
        """
        type __SearchResult {
          cursor: String!
          coordinate: String!
          definition: __SchemaDefinition!
          pathsToRoot: [[String!]!]!
          score: Float
        }

        union __SchemaDefinition = __Type | __Field | __InputValue | __EnumValue | __Directive
        """;

    public static DocumentNode Document
    {
        get { return s_document ??= Utf8GraphQLParser.Parse(SourceText); }
    }
}
```

This static class defines the **SDL (Schema Definition Language)** for the semantic introspection extension types:
- **`__SearchResult` type**: A structured result object with coordinate, definition, paths to root, and relevance score
- **`__SchemaDefinition` union**: Represents any schema element (type, field, input value, enum value, or directive)

These types are **distinct from the core's SearchResult and __SearchResult** because Fusion has its own execution layer with different resolver mechanics.

### 3. Composite Schema Builder Integration

**File:** `src/HotChocolate/Fusion/src/Fusion.Execution.Types/Completion/CompositeSchemaBuilder.cs:74-79, 288-401`

#### Step 1: Include Semantic Introspection Types in Composite Schema (lines 74-79)

```csharp
var introspectionDefinitions = options.EnableSemanticIntrospection
    ? IntrospectionSchema.Document.Definitions
        .Concat(SemanticIntrospectionSchema.Document.Definitions)
    : IntrospectionSchema.Document.Definitions.AsEnumerable();

foreach (var definition in introspectionDefinitions.Concat(schemaDocument.Definitions))
```

When `EnableSemanticIntrospection` is true, the composite schema includes:
1. Standard introspection types from `IntrospectionSchema` (`__Schema`, `__Type`, etc.)
2. **New** semantic types from `SemanticIntrospectionSchema` (`__SearchResult`, `__SchemaDefinition` union)
3. User-defined types from the schema document

#### Step 2: Conditionally Add `__search` and `__definitions` Fields to Query (lines 288-401)

```csharp
private static FusionOutputFieldDefinitionCollection CreateOutputFields(
    IReadOnlyList<FieldDefinitionNode> fields,
    bool isQuery,
    bool enableSemanticIntrospection)
{
    var introspectionFieldCount = isQuery ? 3 : 0; // __schema, __type, __typename
    if (isQuery && enableSemanticIntrospection)
    {
        introspectionFieldCount += 2; // __search and __definitions
    }

    // ... Create field array of size fields.Count + introspectionFieldCount ...

    if (isQuery)
    {
        // Standard introspection fields (lines 306-338)
        sourceFields[fieldIndex++] = new FusionOutputFieldDefinition(
            IntrospectionFieldNames.Schema, ...);
        sourceFields[fieldIndex++] = new FusionOutputFieldDefinition(
            IntrospectionFieldNames.Type, ...);
        sourceFields[fieldIndex++] = new FusionOutputFieldDefinition(
            IntrospectionFieldNames.TypeName, ...);

        if (enableSemanticIntrospection)
        {
            // __search field (lines 342-382)
            sourceFields[fieldIndex++] = new FusionOutputFieldDefinition(
                IntrospectionFieldNames.Search,
                arguments: [
                    new FusionInputFieldDefinition(0, "query", ...),
                    new FusionInputFieldDefinition(1, "first", ..., defaultValue: 10),
                    new FusionInputFieldDefinition(2, "after", ...),
                    new FusionInputFieldDefinition(3, "min_score", ...)
                ]);

            // __definitions field (lines 384-400)
            sourceFields[fieldIndex++] = new FusionOutputFieldDefinition(
                IntrospectionFieldNames.Definitions,
                arguments: [
                    new FusionInputFieldDefinition(0, "coordinates", ...)
                ]);
        }

        // User-defined fields (lines 403-416)
        for (var i = 0; i < fields.Count; i++)
        {
            sourceFields[fieldIndex + i] = new FusionOutputFieldDefinition(
                field.Name.Value, ...);
        }
    }
}
```

The Fusion composite schema builder:
1. Allocates space for standard + semantic fields in the Query type
2. Inserts standard introspection fields first (`__schema`, `__type`, `__typename`)
3. **Conditionally** inserts semantic fields (`__search`, `__definitions`) if enabled
4. Appends user-defined Query fields

### 4. Fusion Execution Resolvers

#### Query Root Resolver (lines 8-35)

**File:** `src/HotChocolate/Fusion/src/Fusion.Execution/Execution/Introspection/Query.cs:8-35`

```csharp
internal class Query : ITypeResolverInterceptor
{
    private readonly bool _enableSemanticIntrospection;

    public Query(bool enableSemanticIntrospection = false)
    {
        _enableSemanticIntrospection = enableSemanticIntrospection;
    }

    public void OnApplyResolver(string fieldName, IFeatureCollection features)
    {
        switch (fieldName)
        {
            case "__schema":
                features.Set(new ResolveFieldValue(Schema));
                break;

            case "__type":
                features.Set(new ResolveFieldValue(Type));
                break;

            case "__search" when _enableSemanticIntrospection:
                features.Set(new AsyncResolveFieldValue(SearchAsync));
                break;

            case "__definitions" when _enableSemanticIntrospection:
                features.Set(new ResolveFieldValue(Definitions));
                break;
        }
    }
}
```

The `Query` type interceptor:
- Provides resolvers for all introspection fields
- Wraps `__search` in `AsyncResolveFieldValue` (lines 29-30)
- Wraps `__definitions` in `ResolveFieldValue` (lines 33-34)
- Guards semantic resolvers with `_enableSemanticIntrospection` check

#### `__search` Resolver Implementation (lines 57-140)

```csharp
public static async ValueTask SearchAsync(FieldContext context)
{
    var provider = context.Schema.Services.GetService<ISchemaSearchProvider>();

    if (provider is null)
    {
        context.FieldResult.CreateListValue(0);
        return;
    }

    var query = context.ArgumentValue<StringValueNode>("query").Value;
    var first = int.Parse(context.ArgumentValue<IntValueNode>("first").Value);

    if (first <= 0 || first > MaxFirstLimit)
    {
        throw new GraphQLException(...);
    }

    string? after = null;
    var afterNode = context.ArgumentValue<IValueNode>("after");
    if (afterNode is StringValueNode afterString)
    {
        after = afterString.Value;
    }

    float? minScore = null;
    var minScoreNode = context.ArgumentValue<IValueNode>("min_score");
    if (minScoreNode is FloatValueNode floatNode)
    {
        minScore = float.Parse(floatNode.Value, ...);
    }
    else if (minScoreNode is IntValueNode intNode)
    {
        minScore = float.Parse(intNode.Value, ...);
    }

    IReadOnlyList<SchemaSearchResult> results;

    try
    {
        results = await provider.SearchAsync(
            query, first, after, minScore, context.RequestAborted);
    }
    catch (InvalidSearchCursorException)
    {
        throw new GraphQLException(
            ErrorBuilder.New()
                .SetMessage("The value of `after` is not a valid cursor.")
                .Build());
    }
    catch (SearchQueryTooLargeException)
    {
        throw new GraphQLException(
            ErrorBuilder.New()
                .SetMessage("The search query exceeds the maximum allowed length.")
                .Build());
    }

    var list = context.FieldResult.CreateListValue(results.Count);
    var i = 0;
    foreach (var element in list.EnumerateArray())
    {
        context.AddRuntimeResult(results[i++]);
        element.CreateObjectValue(context.Selection, context.IncludeFlags);
    }
}
```

The search resolver:
1. Retrieves the `ISchemaSearchProvider` from DI (line 59)
2. Extracts arguments as `ValueNode` objects (Fusion's execution model)
3. Validates bounds on `first` argument
4. Parses `after` cursor and `min_score` from the argument nodes
5. Delegates to `provider.SearchAsync()` (lines 110-115)
6. Creates a JSON array of `SchemaSearchResult` objects for the response

#### `__definitions` Resolver Implementation (lines 142-199)

```csharp
public static void Definitions(FieldContext context)
{
    var coordinatesNode = context.ArgumentValue<ListValueNode>("coordinates");

    if (coordinatesNode.Items.Count > MaxFirstLimit)
    {
        throw new GraphQLException(...);
    }

    var definitions = new List<object>(coordinatesNode.Items.Count);

    foreach (var item in coordinatesNode.Items)
    {
        if (item is not StringValueNode coordinateString)
        {
            throw new GraphQLException(...);
        }

        if (!SchemaCoordinate.TryParse(coordinateString.Value, out var coordinate))
        {
            throw new GraphQLException(...);
        }

        if (!context.Schema.TryGetMember(coordinate.Value, out var definition))
        {
            throw new GraphQLException(...);
        }

        definitions.Add(definition);
    }

    var list = context.FieldResult.CreateListValue(definitions.Count);
    var i = 0;
    foreach (var element in list.EnumerateArray())
    {
        var definition = definitions[i++];
        var objectType = SchemaDefinitionTypeResolver.ResolveObjectType(context.Schema, definition);
        context.AddRuntimeResult(definition);
        element.CreateObjectValue(context.Selection, objectType, context.IncludeFlags);
    }
}
```

The definitions resolver:
1. Extracts the `coordinates` list argument
2. Validates count <= 150
3. For each coordinate string:
   - Parses it via `SchemaCoordinate.TryParse()`
   - Resolves to a schema member via `context.Schema.TryGetMember()`
   - Collects the object (ITypeDefinition, IOutputFieldDefinition, etc.)
4. Creates a JSON array, mapping each definition to its concrete type

#### `__SearchResult` Field Resolver (lines 8-86)

**File:** `src/HotChocolate/Fusion/src/Fusion.Execution/Execution/Introspection/__SearchResult.cs`

```csharp
internal sealed class __SearchResult : ITypeResolverInterceptor
{
    public void OnApplyResolver(string fieldName, IFeatureCollection features)
    {
        switch (fieldName)
        {
            case "cursor":
                features.Set(new ResolveFieldValue(Cursor));
                break;

            case "coordinate":
                features.Set(new ResolveFieldValue(Coordinate));
                break;

            case "definition":
                features.Set(new ResolveFieldValue(Definition));
                break;

            case "pathsToRoot":
                features.Set(new AsyncResolveFieldValue(PathsToRootAsync));
                break;

            case "score":
                features.Set(new ResolveFieldValue(Score));
                break;
        }
    }

    // Resolvers for each field:
    public static void Cursor(FieldContext context)
        => context.WriteValue(context.Parent<SchemaSearchResult>().Cursor);

    public static void Coordinate(FieldContext context)
        => context.WriteValue(context.Parent<SchemaSearchResult>().Coordinate.ToString());

    public static void Definition(FieldContext context)
    {
        var result = context.Parent<SchemaSearchResult>();
        var member = context.Schema.GetMember(result.Coordinate);
        var objectType = SchemaDefinitionTypeResolver.ResolveObjectType(context.Schema, member);
        context.FieldResult.CreateObjectValue(context.Selection, objectType, context.IncludeFlags);
        context.AddRuntimeResult(member);
    }

    public static async ValueTask PathsToRootAsync(FieldContext context)
    {
        var result = context.Parent<SchemaSearchResult>();
        var provider = context.Schema.Services.GetRequiredService<ISchemaSearchProvider>();
        var paths = await provider.GetPathsToRootAsync(
            result.Coordinate, context.RequestAborted);

        var outerList = context.FieldResult.CreateListValue(paths.Count);
        var outerIndex = 0;
        foreach (var outerElement in outerList.EnumerateArray())
        {
            var path = paths[outerIndex++].ToStringArray();
            var innerList = outerElement.CreateListValue(path.Length);

            var innerIndex = 0;
            foreach (var innerElement in innerList.EnumerateArray())
            {
                innerElement.SetStringValue(path[innerIndex++]);
            }
        }
    }

    public static void Score(FieldContext context)
    {
        var result = context.Parent<SchemaSearchResult>();
        if (result.Score.HasValue)
        {
            context.WriteFloatValue(result.Score.Value);
        }
    }
}
```

The `__SearchResult` type interceptor provides field resolvers:
- **cursor**: Returns the opaque pagination cursor
- **coordinate**: Stringifies the schema coordinate
- **definition**: Resolves the member object to its concrete introspection type (__Type, __Field, etc.)
- **pathsToRoot**: Async—calls `provider.GetPathsToRootAsync()` to fetch paths from the coordinate to root types
- **score**: Optionally returns the relevance score

#### Type Definition Resolver (lines 5-37)

**File:** `src/HotChocolate/Fusion/src/Fusion.Execution/Execution/Introspection/SchemaDefinitionTypeResolver.cs`

```csharp
internal static class SchemaDefinitionTypeResolver
{
    public static IObjectTypeDefinition ResolveObjectType(
        ISchemaDefinition schema, object? runtimeValue)
    {
        var typeName = ResolveTypeName(runtimeValue);
        if (schema.Types.TryGetType(typeName, out var type)
            && type is IObjectTypeDefinition resolvedType)
        {
            return resolvedType;
        }

        throw new InvalidOperationException(
            $"The schema does not declare an object type named '{typeName}'.");
    }

    public static string ResolveTypeName(object? runtimeValue)
    {
        return runtimeValue switch
        {
            ITypeDefinition => "__Type",
            IOutputFieldDefinition => "__Field",
            IInputValueDefinition => "__InputValue",
            IEnumValue => "__EnumValue",
            IDirectiveDefinition => "__Directive",
            _ => throw new InvalidOperationException(...)
        };
    }
}
```

Maps runtime schema member objects to their concrete introspection type names:
- Schema types → `__Type`
- Output fields → `__Field`
- Input values → `__InputValue`
- Enum values → `__EnumValue`
- Directives → `__Directive`

### 5. Fusion Request Executor Setup

**File:** `src/HotChocolate/Fusion/src/Fusion.Execution/Execution/FusionRequestExecutorManager.cs:411-416`

```csharp
if (options.EnableSemanticIntrospection)
{
    services.TryAddSingleton<ISchemaSearchProvider>(
        static sp => new HotChocolate.Types.Introspection.BM25SearchProvider(
            sp.GetRequiredService<ISchemaDefinition>()));
}
```

When Fusion creates the request executor and semantic introspection is enabled:
- Registers the `BM25SearchProvider` as the `ISchemaSearchProvider` singleton
- Ensures it's available to both `Query` field resolvers and `__SearchResult.pathsToRoot` resolver

---

## Data Flow Summary

### `__search` Query Execution

```
GraphQL Query: { __search(query: "user", first: 10) { cursor coordinate definition { ... } pathsToRoot } }
       ↓
IntrospectionTypeInterceptor.OnBeforeCompleteTypes() [Core layer]
  → Injects CreateSearchField() into Query type
       ↓
Fusion CompositeSchemaBuilder.CreateOutputFields() [Fusion layer]
  → Optionally includes __search field definition in composite schema
       ↓
Query.SearchAsync() resolver [Fusion layer]
  → Retrieves ISchemaSearchProvider from DI
  → Calls provider.SearchAsync(query, first, after, minScore, cancellation)
  → Returns IReadOnlyList<SchemaSearchResult>
       ↓
__SearchResult type resolver [Fusion layer]
  → Resolves each SchemaSearchResult field:
    - cursor: Returns opaque pagination token
    - coordinate: Stringifies SchemaCoordinate
    - definition: Calls SchemaDefinitionTypeResolver to map to __Type/__Field/__InputValue/__EnumValue/__Directive
    - pathsToRoot: Awaits provider.GetPathsToRootAsync(coordinate) and materializes nested path array
    - score: Returns relevance score if present
```

### `__definitions` Query Execution

```
GraphQL Query: { __definitions(coordinates: ["User.id", "Query.users"]) { cursor definition { ... } } }
       ↓
Query.Definitions() resolver [Fusion layer]
  → For each coordinate string:
    - Parses via SchemaCoordinate.TryParse()
    - Resolves to member via context.Schema.TryGetMember()
  → Returns List<object> (mixed ITypeDefinition, IOutputFieldDefinition, etc.)
       ↓
__SearchResult type resolver (for definition field)
  → Maps each member object to concrete introspection type
  → Resolves its fields (__typename, name, description, etc.)
```

---

## Key Design Decisions

1. **Dual-Layer Types**: The semantic schema defines its own `__SearchResult` and `__SchemaDefinition` types (Fusion layer) distinct from the core's search infrastructure. This allows independent evolution and leverages Fusion's execution model.

2. **Pluggable Search Provider**: `ISchemaSearchProvider` is DI-registered and can be overridden by callers. The default `BM25SearchProvider` uses full-text BM25 scoring; custom implementations can use different algorithms or data sources.

3. **Default Enabled**: `EnableSemanticIntrospection` defaults to `true` in `SchemaOptions` (Core layer) but can be disabled at schema creation time or conditionally set in Fusion options.

4. **Execution Symmetry**: Fusion's `Query` and `__SearchResult` resolvers mirror Core's `IntrospectionFields` resolvers, ensuring consistent behavior across both schema types.

5. **Path Tracing**: The `pathsToRoot` field is **async** and deferred to the provider—this allows implementations to compute connectivity graphs on-demand or cache them for performance.

---

## Integration Points

| Layer | File | Responsibility |
|-------|------|-----------------|
| Core | `SchemaOptions.cs:116` | Flag to enable/disable semantic introspection |
| Core | `IntrospectionTypeInterceptor.cs:48-73` | Conditionally inject `__search` and `__definitions` fields into Query type |
| Core | `IntrospectionFields.cs:71-197` | Define `CreateSearchField()` and `CreateDefinitionsField()` configurations |
| Core | `SchemaBuilder.Setup.cs:608-613` | Register `BM25SearchProvider` as default `ISchemaSearchProvider` |
| Abstractions | `ISchemaSearchProvider.cs` | Provider interface for search and path resolution |
| Abstractions | `SchemaSearchResult.cs` | Result value object with coordinate, score, cursor |
| Fusion | `FusionSchemaOptions.cs` | Fusion-specific configuration for semantic introspection |
| Fusion | `SemanticIntrospectionSchema.cs` | SDL definitions for `__SearchResult` and `__SchemaDefinition` union |
| Fusion | `CompositeSchemaBuilder.cs:74-79, 288-401` | Include semantic schema types and conditionally add fields to Query |
| Fusion | `Query.cs:8-140` | Resolver interceptor for `__search`, `__definitions`, and standard introspection |
| Fusion | `__SearchResult.cs:8-86` | Resolver interceptor for `__SearchResult` type fields |
| Fusion | `SchemaDefinitionTypeResolver.cs` | Map runtime schema objects to introspection type names |
| Fusion | `FusionRequestExecutorManager.cs:411-416` | Register `BM25SearchProvider` when semantic introspection is enabled |

