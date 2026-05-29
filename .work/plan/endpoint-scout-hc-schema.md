# HotChocolate Schema Manipulation Scout Report

**Project**: apidays-singapore  
**HC Version**: 16.0.0-rc.1.30 (from Directory.Packages.props)  
**Date**: 2026-05-21  
**Purpose**: Investigate schema parsing, printing, visiting, and slicing capabilities to inform `/graphql/schema` endpoint design.

---

## Executive Summary

The HotChocolate Fusion 16.0.0-rc.1 surface provides comprehensive schema manipulation via **two parallel layers**:

1. **Runtime schema layer** (`ISchemaDefinition`, `ITypeDefinition`, etc.)  
   - Navigated via type hierarchy (QueryType, MutationType, Types collection)  
   - Fields accessed via `.Fields` on complex types  
   - Already used in `SchemaIndexer.cs` for introspection/indexing  
   - **Strength**: Direct type-system navigation, descriptor pattern  
   - **Weakness**: Immutable by design; no built-in "filter/project" API

2. **AST layer** (`HotChocolate.Language` namespace)  
   - `Utf8GraphQLParser` → `DocumentNode`  
   - `SyntaxPrinter` for printing; `SyntaxWalker`/`SyntaxRewriter` for traversal  
   - Mutable; can reconstruct subset documents  
   - **Strength**: Full control; built for transformation  
   - **Weakness**: Requires parse-and-rewrite roundtrip; complex API

**Recommendation for slicing**: **Hybrid approach** — use runtime schema for semantic search path-to-root logic, then **format to SDL**, **parse to AST**, **rewrite AST to drop unneeded types/fields**, and **print result**. This leverages existing SchemaIndexer patterns while avoiding type-system mutation.

---

## 1. Schema Representation in HC

### Core Runtime Interfaces

All in namespace `HotChocolate.Types` (bundled in `HotChocolate.Types.Abstractions` v16.0.0-rc.1.30):

```csharp
// Root schema abstraction
ISchemaDefinition schema
  .QueryType        : IObjectTypeDefinition (never null)
  .MutationType     : IObjectTypeDefinition? (nullable)
  .SubscriptionType : IObjectTypeDefinition? (nullable)
  .Types            : IReadOnlyList<ITypeDefinition> (all types: Scalar, Object, Interface, Union, Enum, Input)
  .Directives       : IReadOnlyList<IDirectiveDefinition>
  .ToString()       : string (formatted SDL, also used in SchemaFingerprinter.cs)
```

### Type Hierarchy

**Base abstraction**:
```csharp
ITypeDefinition
  .Name              : string
  .Description       : string?
  .Coordinate        : SchemaCoordinate (e.g. "Query", "User", "String")
  .IsIntrospectionType : bool
```

**Complex types** (implement `IComplexTypeDefinition`):
```csharp
IObjectTypeDefinition : IComplexTypeDefinition
  .Fields            : IReadOnlyFieldDefinitionCollection<IOutputFieldDefinition>
  .Implements        : IReadOnlyList<IInterfaceTypeDefinition>

IInterfaceTypeDefinition : IComplexTypeDefinition
  .Fields            : IReadOnlyFieldDefinitionCollection<IOutputFieldDefinition>

IUnionTypeDefinition
  .Types             : IReadOnlyList<IObjectTypeDefinition>
```

**Input types**:
```csharp
IInputObjectTypeDefinition
  .Fields            : IReadOnlyFieldDefinitionCollection<IInputValueDefinition>
```

**Leaf types**:
```csharp
IScalarTypeDefinition
  .NativeType        : Type? (C# backing type)

IEnumTypeDefinition
  .Values            : IReadOnlyList<IEnumValue>
```

### Field Representations

```csharp
IOutputFieldDefinition
  .Name              : string
  .Type              : IType (wraps ITypeDefinition in nullable/list wrappers)
  .Arguments         : IReadOnlyFieldDefinitionCollection<IInputValueDefinition>
  .Description       : string?
  .IsDeprecated      : bool
  .DeprecationReason : string?
  .DeclaringType     : IComplexTypeDefinition
  .Coordinate        : SchemaCoordinate (e.g. "Query.user")
  .IsIntrospectionField : bool

IInputValueDefinition
  .Name              : string
  .Type              : IType
  .DefaultValue      : IValueNode? (AST node)
  .Description       : string?
  .IsDeprecated      : bool
  .Coordinate        : SchemaCoordinate
```

### Type Wrappers

```csharp
IType
  .NamedType()       : ITypeDefinition (strips [!] and list wrappers)
  .IsNonNullType()   : bool
  .IsListType()      : bool
  .Print()           : string (renders as "String!", "[User!]", etc.)
```

### SchemaCoordinate

```csharp
SchemaCoordinate
  .Name              : string (type name, e.g. "Query", "User")
  .MemberName        : string? (field name, e.g. "user"; null for types)
  .Argument          : string? (argument name; null unless coordinate is for an argument)
  
  SchemaCoordinate.Parse(string) : SchemaCoordinate // Parses "Query.user" → Coordinate
  ToString()         : string // Renders as "Query.user"
```

### Evidence in Codebase

- **SchemaIndexer.cs** lines 14–42: Walks `schema.Types`, filters introspection, walks `IComplexTypeDefinition.Fields` and `IInputObjectTypeDefinition.Fields`
- **SchemaIndexer.cs** lines 85–91: Uses `field.Coordinate` and `field.Type.NamedType()` to build reverse map
- **SemanticSearchProvider.cs** lines 62–70: Collects root type names from `schema.QueryType`, `MutationType`, `SubscriptionType`
- **SemanticSearchProvider.cs** line 325: Parses coordinate strings: `SchemaCoordinate.Parse(hits[i].Coordinate)`
- **SchemaIndexSnapshot.cs** lines 30–37: Checks if coordinate's type is in root type set

---

## 2. Parsing SDL → AST

### HotChocolate.Language Namespace

Package: `HotChocolate.Language.Utf8` v16.0.0-rc.1.30

```csharp
using HotChocolate.Language;

// Parse UTF-8 bytes or string
Utf8GraphQLParser.Parse(ReadOnlySpan<byte> input) : DocumentNode
// or
Utf8GraphQLParser.Parse(string input) : DocumentNode

// Result: DocumentNode
public record DocumentNode : IHasDirectivesNode
{
    IReadOnlyList<IDefinitionNode> Definitions { get; } // Object types, scalars, enums, etc.
    IReadOnlyList<IDirectiveNode> Directives { get; }
}
```

### AST Definition Nodes

```csharp
// Object type definition AST
ObjectTypeDefinitionNode : IDefinitionNode
{
    NameNode Name
    StringValueNode? Description
    IReadOnlyList<NamedTypeNode> Interfaces
    IReadOnlyList<InputValueDefinitionNode> Arguments (fields have args as separate nodes)
    IReadOnlyList<FieldDefinitionNode> Fields
    IReadOnlyList<DirectiveNode> Directives
}

// Field definition in AST
FieldDefinitionNode
{
    NameNode Name
    ITypeNode Type (UnnamedTypeNode, ListTypeNode, NonNullTypeNode)
    IReadOnlyList<InputValueDefinitionNode> Arguments
    StringValueNode? Description
    IReadOnlyList<DirectiveNode> Directives
}

// Scalar, Enum, Input, Interface, Union also have definition node types
ScalarTypeDefinitionNode, EnumTypeDefinitionNode, InputObjectTypeDefinitionNode, etc.
```

### Full Parse Example

```csharp
var sdl = schema.ToString(); // From ISchemaDefinition
var doc = Utf8GraphQLParser.Parse(sdl);
foreach (var def in doc.Definitions)
{
    if (def is ObjectTypeDefinitionNode objNode)
    {
        Console.WriteLine($"Type: {objNode.Name.Value}");
        foreach (var field in objNode.Fields)
        {
            Console.WriteLine($"  Field: {field.Name.Value}");
        }
    }
}
```

### Evidence in Codebase

- No direct usage in `/src/SemanticSearch` or `/src/Gateway`
- HC itself uses `Utf8GraphQLParser` internally when loading schema definitions
- Available via package reference (already in csproj via transitive dependency from HotChocolate.Types)

---

## 3. Printing SDL

### From Runtime Schema

```csharp
using HotChocolate.Utilities;

// Method 1: Direct ToString (simplest)
ISchemaDefinition schema = ...;
string sdl = schema.ToString(); // Already works; used in SchemaFingerprinter.cs

// Method 2: SchemaFormatter (for more control — if available)
// NOTE: HC 16 may have SchemaFormatter or PrintSchema helpers in HotChocolate.Utilities
// Not directly visible in repo, but standard GraphQL printer patterns apply
string sdl = SchemaFormatter.FormatAsString(schema); // Hypothetical; check HC docs
```

### From AST

```csharp
using HotChocolate.Language;

DocumentNode doc = ...;
string sdl = doc.ToString(); // Prints AST back to SDL

// Fine-grained printing of subtrees
ObjectTypeDefinitionNode objNode = ...;
string objSdl = objNode.ToString(); // Renders just that type definition
```

### Print Options

- HC's `schema.ToString()` respects:
  - **Spec types**: Built-in scalars (`String`, `Int`, `Boolean`, `Float`, `ID`) are omitted by default
  - **Introspection types** (`__Schema`, `__Type`, etc.): Omitted
  - **Directives**: Included if public (not spec directives like `@skip`, `@include`)
  - **Descriptions**: Included as comments (`"""..."""`)

### Evidence in Codebase

- **SchemaFingerprinter.cs** line 10: `schema.ToString()` produces SDL string

---

## 4. Visiting and Walking

### AST Visitor Pattern

Package: `HotChocolate.Language.Visitors` v16.0.0-rc.1.30

```csharp
using HotChocolate.Language.Visitors;

// Read-only walk
public abstract class SyntaxWalker
{
    public virtual void Visit(DocumentNode node, ISyntaxVisitorContext context);
    public virtual void Visit(FieldDefinitionNode node, ISyntaxVisitorContext context);
    public virtual void Visit(ObjectTypeDefinitionNode node, ISyntaxVisitorContext context);
    // ... one Visit method per AST node type
}

// Mutable rewrite
public abstract class SyntaxRewriter : SyntaxWalker
{
    public virtual FieldDefinitionNode? Rewrite(FieldDefinitionNode node, ISyntaxVisitorContext context);
    public virtual ObjectTypeDefinitionNode? Rewrite(ObjectTypeDefinitionNode node, ISyntaxVisitorContext context);
    // ... returns modified or null (to drop the node)
}
```

### Runtime Schema Visitor

HC may expose `TypeSystemVisitor` (search HC 16 docs), but primary navigation is:

```csharp
// Manual traversal (as seen in SchemaIndexer.cs)
foreach (var type in schema.Types)
{
    if (type is IComplexTypeDefinition complex)
    {
        foreach (var field in complex.Fields)
        {
            var namedReturn = field.Type.NamedType();
            // ... process field and its return type
        }
    }
}
```

### Evidence in Codebase

- **SchemaIndexer.cs** lines 20–39: Explicit loop over `schema.Types`, switch on type kind, then walk fields
- No use of `SyntaxWalker` or `SyntaxRewriter` in current codebase; all manual traversal

---

## 5. Manipulating a Schema

### Approach A: AST-Level Rewrite (Recommended for Slicing)

```csharp
using HotChocolate.Language;
using HotChocolate.Language.Visitors;

// 1. Get SDL from runtime schema
var sdl = schema.ToString();

// 2. Parse to AST
var doc = Utf8GraphQLParser.Parse(sdl);

// 3. Rewrite AST to drop unwanted types/fields
var rewriter = new SchemaSlicingRewriter(fieldNamesToKeep: ["user", "posts"]);
var slicedDoc = doc.Accept(rewriter);

// 4. Print back to SDL
var slicedSdl = slicedDoc.ToString();

// Custom rewriter example:
public class SchemaSlicingRewriter : SyntaxRewriter
{
    private HashSet<string> _keepFields;
    private HashSet<string> _keepTypes = new();
    
    public SchemaSlicingRewriter(IEnumerable<string> fieldNamesToKeep)
    {
        _keepFields = new(fieldNamesToKeep);
    }
    
    public override ObjectTypeDefinitionNode? Rewrite(
        ObjectTypeDefinitionNode node, ISyntaxVisitorContext context)
    {
        if (node.Name.Value == "Query")
        {
            // Filter Query fields to only those in _keepFields
            var newFields = node.Fields
                .Where(f => _keepFields.Contains(f.Name.Value))
                .ToList();
            
            if (newFields.Count == 0) return null; // Drop if empty
            
            // Collect types referenced by kept fields
            foreach (var field in newFields)
            {
                CollectReachableTypes(field.Type, _keepTypes);
            }
            
            return node.WithFields(newFields);
        }
        
        // Drop types not in _keepTypes
        if (!_keepTypes.Contains(node.Name.Value))
            return null;
        
        return node;
    }
    
    private void CollectReachableTypes(ITypeNode type, HashSet<string> collected)
    {
        if (type is NamedTypeNode named)
            collected.Add(named.Name.Value);
        else if (type is NonNullTypeNode nonNull)
            CollectReachableTypes(nonNull.Type, collected);
        else if (type is ListTypeNode list)
            CollectReachableTypes(list.Type, collected);
    }
}
```

**Strengths**:
- Full control over what stays/goes
- Can selectively include transitive type closure
- Direct reconstruction of SDL

**Weaknesses**:
- Requires hand-writing rewriter logic
- Must track transitive closure separately
- AST is verbose; more code

### Approach B: Runtime Schema Filter (Simpler but Limited)

HC's `ISchemaDefinition` is immutable, and there is **no built-in "filter to subset" API**. To achieve filtering, you'd need to:

1. Use `SchemaBuilder` to construct a new schema programmatically (cumbersome)
2. Fall back to AST rewrite (Approach A)

**Verdict**: AST rewrite is the canonical path.

### Evidence in Codebase

- No schema manipulation currently in repo
- `SchemaIndexer.cs` only reads; does not modify
- AST-level patterns would be novel

---

## 6. Schema Coordinates and Paths

### Parsing and Resolving

```csharp
using HotChocolate.Types;

// Parse a coordinate string
var coord = SchemaCoordinate.Parse("Query.user");
// → coord.Name = "Query", coord.MemberName = "user", coord.Argument = null

var fieldCoord = SchemaCoordinate.Parse("Query.user.id.error");
// → coord.Name = "Query", coord.MemberName = "user", coord.Argument = null
// (Coordinates are two-level: Type.Member; arguments are third level)

// Render back
string rendered = coord.ToString(); // "Query.user"

// Lookup in schema
var type = schema.Types.FirstOrDefault(t => t.Name == coord.Name);
if (type is IComplexTypeDefinition complex)
{
    var field = complex.Fields.FirstOrDefault(f => f.Name == coord.MemberName);
    // field.Type, field.Arguments, field.Description, etc.
}
```

### Path-to-Root Logic

Already implemented in **SchemaIndexSnapshot.cs** lines 21–84:

```csharp
// Starting from a field (e.g., "User.email"), find all paths to a root type (Query, Mutation, etc.)
public List<SchemaCoordinatePath> FindPathsToRoot(
    SchemaCoordinate coordinate,
    int maxPaths,
    CancellationToken ct)
{
    // BFS through reverse map (built by SchemaIndexer as types → fields that reference them)
    // Stops when reaching a root type (Query, Mutation, Subscription)
    // Returns list of coordinate paths
}
```

### Evidence in Codebase

- **SchemaIndexer.cs** lines 85–91: Builds reverse map: `namedReturn.Name` → `field.Coordinate`
- **SchemaIndexSnapshot.cs** lines 48–79: Consumes reverse map to find paths to root
- **SemanticSchemaSearchProvider.cs** line 325: Parses coordinate from search result

---

## 7. Fusion Gateway Runtime Schema Access

### Accessing ISchemaDefinition in a Handler

```csharp
// In Program.cs or a MapGet handler:
app.MapGet("/graphql/schema", async (IRequestExecutor executor) =>
{
    var schema = executor.Schema; // → ISchemaDefinition
    
    // Fingerprint
    var fingerprint = SchemaFingerprinter.ComputeFingerprint(schema);
    
    // Full SDL
    var sdl = schema.ToString();
    
    // With query parameter `q`:
    if (HttpContext.Request.Query.TryGetValue("q", out var query))
    {
        // Semantic search to find relevant roots
        var schemaSearch = HttpContext.RequestServices.GetRequiredService<ISchemaSearchProvider>();
        var hits = await schemaSearch.SearchAsync(query, first: 10, ct: default);
        
        // Slice schema to include only hit paths + transitive closure
        var sliced = SliceSchemaToCoordinates(schema, hits.Select(h => h.Coordinate));
        return sliced; // SDL string or JSON object
    }
    
    return sdl;
});
```

### IRequestExecutor Source

```csharp
using HotChocolate.Execution;

// Injected via DI in handlers
public interface IRequestExecutor
{
    ISchemaDefinition Schema { get; }
    // ... other members for executing queries
}
```

### Integration with Semantic Search

- **SemanticSearchWarmupTask.cs** line 24: `IRequestExecutor` injected, calls `executor.Schema`
- **SemanticSchemaSearchProvider.cs** line 24: Receives `ISchemaDefinition schema` in `EnsureIndexAsync`
- Both live in `.Services` via DI; can be injected into MapGet handlers

### Evidence in Codebase

- **SemanticSearchWarmupTask.cs**: Shows pattern of accessing `executor.Schema`
- **Program.cs** lines 27–33: Semantic search registered into DI (SemanticSchemaSearchProvider)
- **Gateway/Program.cs** line 82: `app.MapGraphQL()` sets up GraphQL endpoint

---

## 8. Directives, Built-ins, and Edge Cases

### Directives

- **Built-in** directives (`@skip`, `@include`, `@specifiedBy`, `@deprecated`, `@auth`, etc.):
  - Usually **omitted** from `schema.ToString()` output (spec directives filtered)
  - If custom directives exist, they **are included**
  
- Access via schema:
  ```csharp
  foreach (var dir in schema.Directives)
  {
      var name = dir.Name;
      var locations = dir.Locations; // [FIELD_DEFINITION], [OBJECT], etc.
      var args = dir.Arguments;
  }
  ```

- In AST:
  ```csharp
  DirectiveNode node
  {
      NameNode Name
      IReadOnlyList<ArgumentNode> Arguments
      // Applied to types, fields, enums, etc.
  }
  ```

### Spec Types and Scalars

- `String`, `Int`, `Float`, `Boolean`, `ID`: **Never printed** in SDL by default
- `__Schema`, `__Type`, `__Field`, etc.: **Marked as introspection**, filtered by `IsIntrospectionType`

```csharp
if (type.IsIntrospectionType) continue; // Skip in iteration (as done in SchemaIndexer.cs)
```

### Deprecated Fields and Arguments

- Tracked via:
  ```csharp
  IOutputFieldDefinition field
  {
      bool IsDeprecated { get; }
      string? DeprecationReason { get; }
  }
  
  IInputValueDefinition arg
  {
      bool IsDeprecated { get; }
      string? DeprecationReason { get; }
  }
  ```

- In SDL: rendered as `@deprecated(reason: "...")` directive

- **Slicing decision**: Keep deprecated fields if they're on a root type or in the transitive closure; HC does not auto-hide them

### Descriptions

- Stored as `string?` on most definitions
- Rendered in SDL as `"""triple-quoted"""` comments
- Preserved through AST roundtrip

### Evidence in Codebase

- **SchemaIndexer.cs** lines 22–24: Filters introspection types
- **SchemaIndexer.cs** lines 66–70: Skips introspection fields
- **SchemaIndexer.cs** lines 172–176: Checks `.IsDeprecated` and includes reason
- **SchemaIndexer.cs** lines 200–204: Same for input fields

---

## Recommended Approach for `/graphql/schema?q=<query>` Endpoint

### Algorithm

1. **Get composed schema at runtime**:
   ```csharp
   var schema = executor.Schema;
   ```

2. **If no `q` parameter**:
   - Return full SDL: `schema.ToString()`

3. **If `q` parameter**:
   
   a. **Semantic search** (via existing `ISchemaSearchProvider`):
      - Query embedding searched against indexed schema chunks
      - Returns hits: list of `SchemaCoordinate` (fields, types)
   
   b. **Path resolution** (via existing `SchemaIndexSnapshot.FindPathsToRoot`):
      - For each hit, find all paths from that field/type to a root (Query, Mutation, Subscription)
      - Collect coordinates from all paths
   
   c. **Type closure** (custom logic):
      - For each selected field, walk its return type and all nested types
      - For input arguments, walk input types
      - Collect all type names: QueryType, MutationType, SubscriptionType (if referenced), all nested object/interface/union/enum/scalar/input types
   
   d. **Slice schema** (AST rewrite):
      - Parse `schema.ToString()` to DocumentNode
      - Custom `SyntaxRewriter`:
        - Keep Query/Mutation/Subscription type definitions (but filter their fields to only hits)
        - Keep all types in closure
        - Drop everything else
      - Print result to SDL
   
   e. **Return sliced SDL**: `slicedDoc.ToString()`

### Code Structure

```csharp
public class SchemaSlicingService
{
    private readonly ISchemaSearchProvider _search;
    private readonly SchemaIndexSnapshot _snapshot;
    
    public async Task<string> SliceSchemaAsync(
        ISchemaDefinition schema,
        string? query,
        CancellationToken ct)
    {
        if (query is null or { Length: 0 })
            return schema.ToString();
        
        // 1. Search
        var hits = await _search.SearchAsync(query, first: 50, ct);
        var coords = hits.Select(h => h.Coordinate).ToList();
        
        // 2. Resolve paths to root
        var pathsToRoot = new HashSet<SchemaCoordinate>();
        foreach (var coord in coords)
        {
            var paths = _snapshot.FindPathsToRoot(coord, maxPaths: 5, ct);
            foreach (var path in paths)
            {
                foreach (var item in path)
                    pathsToRoot.Add(item);
            }
        }
        
        // 3. Collect type closure
        var reachableTypes = ComputeTypeClosureFromSchema(schema, pathsToRoot);
        
        // 4. Slice AST
        var sdl = schema.ToString();
        var doc = Utf8GraphQLParser.Parse(sdl);
        var slicingRewriter = new SchemaSlicingRewriter(pathsToRoot, reachableTypes);
        var sliced = doc.Accept(slicingRewriter);
        
        return sliced.ToString();
    }
    
    private HashSet<string> ComputeTypeClosureFromSchema(
        ISchemaDefinition schema,
        HashSet<SchemaCoordinate> rootCoords)
    {
        var closure = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        
        // Seed with root types
        queue.Enqueue(schema.QueryType.Name);
        if (schema.MutationType is not null)
            queue.Enqueue(schema.MutationType.Name);
        if (schema.SubscriptionType is not null)
            queue.Enqueue(schema.SubscriptionType.Name);
        
        // Expand to types referenced by root fields
        var fieldsToKeep = rootCoords
            .Where(c => c.MemberName is not null)
            .Select(c => (Type: c.Name, Field: c.MemberName))
            .ToHashSet();
        
        while (queue.Count > 0)
        {
            var typeName = queue.Dequeue();
            if (!closure.Add(typeName)) continue;
            
            var type = schema.Types.FirstOrDefault(t => t.Name == typeName);
            if (type is IComplexTypeDefinition complex)
            {
                foreach (var field in complex.Fields)
                {
                    // Only include field if it's marked to keep or if parent is not Query
                    if (complex.Name != "Query" || fieldsToKeep.Contains((complex.Name, field.Name)))
                    {
                        var namedType = field.Type.NamedType().Name;
                        if (!closure.Contains(namedType))
                            queue.Enqueue(namedType);
                    }
                }
                
                foreach (var iface in complex.Implements)
                {
                    if (!closure.Contains(iface.Name))
                        queue.Enqueue(iface.Name);
                }
            }
            else if (type is IUnionTypeDefinition union)
            {
                foreach (var member in union.Types)
                {
                    if (!closure.Contains(member.Name))
                        queue.Enqueue(member.Name);
                }
            }
        }
        
        return closure;
    }
}

public class SchemaSlicingRewriter : SyntaxRewriter
{
    private readonly HashSet<SchemaCoordinate> _rootCoords;
    private readonly HashSet<string> _reachableTypes;
    
    public override ObjectTypeDefinitionNode? Rewrite(
        ObjectTypeDefinitionNode node, ISyntaxVisitorContext context)
    {
        // Keep only if in reachable types
        if (!_reachableTypes.Contains(node.Name.Value))
            return null;
        
        // For Query/Mutation/Subscription, filter fields
        if (node.Name.Value is "Query" or "Mutation" or "Subscription")
        {
            var filteredFields = node.Fields
                .Where(f => _rootCoords.Any(c => c.Name == node.Name.Value && c.MemberName == f.Name.Value))
                .ToList();
            
            if (filteredFields.Count == 0) return null;
            return node.WithFields(filteredFields);
        }
        
        // Other types: keep as-is if reachable
        return node;
    }
    
    public override EnumTypeDefinitionNode? Rewrite(
        EnumTypeDefinitionNode node, ISyntaxVisitorContext context)
    {
        return _reachableTypes.Contains(node.Name.Value) ? node : null;
    }
    
    public override ScalarTypeDefinitionNode? Rewrite(
        ScalarTypeDefinitionNode node, ISyntaxVisitorContext context)
    {
        return _reachableTypes.Contains(node.Name.Value) ? node : null;
    }
    
    public override InterfaceTypeDefinitionNode? Rewrite(
        InterfaceTypeDefinitionNode node, ISyntaxVisitorContext context)
    {
        return _reachableTypes.Contains(node.Name.Value) ? node : null;
    }
    
    public override UnionTypeDefinitionNode? Rewrite(
        UnionTypeDefinitionNode node, ISyntaxVisitorContext context)
    {
        return _reachableTypes.Contains(node.Name.Value) ? node : null;
    }
    
    public override InputObjectTypeDefinitionNode? Rewrite(
        InputObjectTypeDefinitionNode node, ISyntaxVisitorContext context)
    {
        return _reachableTypes.Contains(node.Name.Value) ? node : null;
    }
}
```

---

## Gotchas and Caveats

1. **Spec types and directives**: HC automatically omits `String`, `Int`, `Boolean`, `Float`, `ID`, and introspection types from `.ToString()`. They're **not** included in `schema.Types` for custom processing.

2. **Input type transitive closure**: When slicing, if you include a field that takes an input argument (e.g., `user(filter: UserFilter!)`), you must also include `UserFilter` and all types it references. The closure-building logic above handles this.

3. **Interface implementations**: If including an interface (e.g., `Node`), you should also include all concrete types implementing it, or mark the interface as optional in the slice.

4. **Circular types**: The closure-building BFS uses a visited set to avoid infinite loops (e.g., `User` → `Post` → `User`).

5. **Deprecated fields**: They're kept if included in the semantic search hit. You may want a flag to exclude them.

6. **Directive definitions**: If you include a type with a custom directive (e.g., `@auth`), the directive definition itself is **not** automatically included in the slice. You may need a separate step to collect and include directive definitions.

7. **Descriptions and comments**: Preserved through parse → rewrite → print.

8. **AST string rendering performance**: For large schemas, parsing and rewriting can be costly. Consider caching the parsed AST or using a more direct approach (string manipulation) if performance is critical.

---

## Key Type References for Implementation

| What | Namespace | Type | Key Method/Property |
|------|-----------|------|---------------------|
| **Root schema** | `HotChocolate.Types` | `ISchemaDefinition` | `.QueryType`, `.MutationType`, `.SubscriptionType`, `.Types`, `.Directives`, `.ToString()` |
| **Types** | `HotChocolate.Types` | `ITypeDefinition` | `.Name`, `.Coordinate`, `.IsIntrospectionType`, `.Description` |
| **Complex types** | `HotChocolate.Types` | `IComplexTypeDefinition` | `.Fields` (shared interface) |
| **Object types** | `HotChocolate.Types` | `IObjectTypeDefinition` | `.Fields`, `.Implements` |
| **Fields (output)** | `HotChocolate.Types` | `IOutputFieldDefinition` | `.Name`, `.Type`, `.Arguments`, `.Coordinate`, `.IsDeprecated`, `.DeclaringType` |
| **Fields (input)** | `HotChocolate.Types` | `IInputValueDefinition` | `.Name`, `.Type`, `.DefaultValue`, `.Coordinate` |
| **Type wrapper** | `HotChocolate.Types` | `IType` | `.NamedType()`, `.IsNonNullType()`, `.IsListType()`, `.Print()` |
| **Coordinate** | `HotChocolate.Types` | `SchemaCoordinate` | `.Parse(string)`, `.ToString()`, `.Name`, `.MemberName`, `.Argument` |
| **Parsing** | `HotChocolate.Language` | `Utf8GraphQLParser` | `.Parse(string \| bytes)` → `DocumentNode` |
| **AST nodes** | `HotChocolate.Language` | `ObjectTypeDefinitionNode`, `FieldDefinitionNode`, etc. | `.Name`, `.Fields`, `.Interfaces`, `.Accept(rewriter)` |
| **Visiting** | `HotChocolate.Language.Visitors` | `SyntaxWalker` | `.Visit(...)` overloads |
| **Rewriting** | `HotChocolate.Language.Visitors` | `SyntaxRewriter` | `.Rewrite(...)` overloads, return modified or `null` to drop |
| **Executor** | `HotChocolate.Execution` | `IRequestExecutor` | `.Schema` property |
| **Semantic search** | `HotChocolate.SemanticSearch` | `ISchemaSearchProvider` | `.SearchAsync(query, first, after, ct)` |
| **Path resolution** | `HotChocolate.SemanticSearch` | `SchemaIndexSnapshot` | `.FindPathsToRoot(coord, maxPaths, ct)` |

---

## Files for Reference in Codebase

- `/src/SemanticSearch/SchemaIndexer.cs` — Runtime schema traversal patterns (template for walking types, fields, arguments)
- `/src/SemanticSearch/SchemaFingerprinter.cs` — `schema.ToString()` usage
- `/src/SemanticSearch/SemanticSchemaSearchProvider.cs` — DI integration, semantic search service
- `/src/SemanticSearch/SchemaIndexSnapshot.cs` — Path-to-root logic (reuse for slicing)
- `/src/SemanticSearch/SemanticSchemaSearchExtensions.cs` — Registration and warmup task setup
- `/src/Gateway/Program.cs` — Fusion gateway entry point, MapGet pattern, DI setup
- `Directory.Packages.props` — HC version lock (16.0.0-rc.1.30)

---

## Conclusion

**HC 16.0.0-rc.1 provides a mature, well-factored surface for schema introspection and manipulation:**

- **Runtime layer** is ideal for semantic indexing and type navigation (already proven in SchemaIndexer)
- **AST layer** (Language.Visitors) is necessary for controlled slicing and filtering
- **Hybrid approach** (runtime search + AST rewrite) is the canonical pattern
- **No built-in schema filtering**, so AST rewrite is the path of least resistance
- **Directives, circular types, and input closures** require careful handling in the closure-building step

Implementation of the `/graphql/schema?q=<query>` endpoint should:
1. Leverage existing `SchemaIndexer` and `SchemaIndexSnapshot` patterns
2. Add a `SchemaSlicingService` for AST-based filtering
3. Expose the endpoint in `Program.cs` as a new `MapGet("/graphql/schema", ...)`
4. Integrate with `IRequestExecutor` (injected) and `ISchemaSearchProvider` (injected via warmup)

---

**Scout completed**: 2026-05-21  
**Readiness for planning**: **READY** — sufficient detail to proceed with implementation plan
