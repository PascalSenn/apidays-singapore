# HotChocolate Schema Versioning & Persistence Scout

## 1. Schema Versioning / Fingerprinting

**Finding: No built-in schema hash or stable version number exposed on the schema object.**

- `Schema.cs` has `DateTimeOffset CreatedAt { get; }` (timestamp of creation) but **no hash or fingerprint**.
- `ISchemaDefinition` interface exposes no version or hash property.
- `FusionRequestExecutorManager` uses `ulong _version` internally (line 46) but it's just an incrementing counter per executor, not a schema identity.
- **Recommendation:** Compute fingerprint via SDL serialization (see section 2).

## 2. SDL Serialization

**Finding: Deterministic SDL serialization is available via `SchemaFormatter`.**

**Class:** `/Users/pascalsenn/kot/graphql-platform/src/HotChocolate/Core/src/Types.Abstractions/Serialization/SchemaFormatter.cs`

**Key methods:**
- `FormatAsString(ISchemaDefinition schema, SchemaFormatterOptions? options)` — converts schema to indented SDL string (lines 18–34)
- `FormatAsDocument(ISchemaDefinition schema, SchemaFormatterOptions? options)` — returns `DocumentNode` (lines 36–71)

**Stability guarantees:**
- **Deterministic ordering:** Fields and types are ordered by name (line 49: `OrderTypesByName`, `OrderFieldsByName`)
- **Spec scalars excluded by default** (line 51: `PrintSpecScalars = false`)
- **Spec directives excluded by default** (line 52: `PrintSpecDirectives = false`)
- **Indentation is configurable:** Lines 28–33 show formatting uses `SyntaxSerializerOptions` with `Indented = true` and `PrintWidth = 80`

**Recommendation:** Hash the output of `SchemaFormatter.FormatAsString(schema)` with a stable option set (e.g., ordered fields, no spec scalars). Same schema → same string → same hash.

## 3. Fusion Gateway Hot Reload

**Finding: Fusion supports hot reload via observable configuration provider pattern.**

**Interface:** `/Users/pascalsenn/kot/graphql-platform/src/HotChocolate/Fusion/src/Fusion.Execution/Configuration/IFusionConfigurationProvider.cs`

- `IFusionConfigurationProvider : IObservable<FusionConfiguration>, IAsyncDisposable`
- Providers notify subscribers when configuration changes (line 7: `IObservable<FusionConfiguration>`)
- `Configuration` property exposes the current state (line 13)

**File watching example:** `/Users/pascalsenn/kot/graphql-platform/src/HotChocolate/Fusion/src/Fusion.Execution/Configuration/FileSystemFusionConfigurationProvider.cs`

- Uses `FileSystemWatcher` (line 24) to detect file changes
- Compares `XxHash64` of schema document (line 225) to detect actual changes (line 181)
- Only notifies subscribers if hash differs; ignores duplicate writes
- Publishes new `FusionConfiguration` via `NotifyObservers()` (line 230)

**Schema reload point:** `FusionRequestExecutorManager.GetOrCreateRequestExecutorAsync()` (lines 81–115)
- Creates a new executor when a new schema config arrives
- Old executor is kept in memory for grace period (line 140: `Task.Delay(evictionTimeout)`)

**Embedding index implication:** The index must subscribe to configuration changes and rebuild when schema changes. Can use `IObserver<FusionConfiguration>` pattern.

## 4. Async Lifecycle Hooks

**Finding: Pre-warming support exists; embedding index can inject via `IRequestExecutorWarmupTask`.**

**Interface:** `/Users/pascalsenn/kot/graphql-platform/src/HotChocolate/Core/src/Execution.Abstractions/Execution/IRequestExecutorWarmupTask.cs`

```csharp
public interface IRequestExecutorWarmupTask
{
    bool ApplyOnlyOnStartup { get; }
    Task WarmupAsync(IRequestExecutor executor, CancellationToken cancellationToken);
}
```

**Execution point:** `FusionRequestExecutorManager.WarmupExecutorAsync()` (lines 204–220)
- Called after executor is created (line 159)
- All registered `IRequestExecutorWarmupTask` services are invoked
- Non-startup tasks also run on hot reload (line 213: `if (!isInitialCreation)`)

**Usage in Fusion:** BM25SearchProvider registered in `FusionRequestExecutorManager.AddCoreServices()` (lines 411–416)
```csharp
services.TryAddSingleton<ISchemaSearchProvider>(
    static sp => new BM25SearchProvider(sp.GetRequiredService<ISchemaDefinition>())
);
```

**Embedding index solution:** Implement `IRequestExecutorWarmupTask`, set `ApplyOnlyOnStartup = false` to rebuild on schema reload.

## 5. Coordinate Format

**Finding: Canonical schema coordinate format is well-defined and stable.**

**Class:** `/Users/pascalsenn/kot/graphql-platform/src/HotChocolate/Primitives/src/Primitives/SchemaCoordinate.cs`

**Struct definition:**
```csharp
public readonly struct SchemaCoordinate
{
    public string Name { get; }           // Type name or directive name
    public string? MemberName { get; }    // Field or enum value name
    public string? ArgumentName { get; }  // Argument name
    public bool OfDirective { get; }      // Is this a directive?
}
```

**String representation (lines 98–108):**
```csharp
public override string ToString() => ToSyntax().ToString();
```

**Canonical formats:**
- **Type:** `User` (Name only)
- **Field:** `User.email` (Name.MemberName)
- **Enum value:** `OrderStatus.PENDING` (Name.MemberName)
- **Directive:** `@cost` (OfDirective=true, Name)
- **Directive argument:** `@cost(value:)` (OfDirective=true, Name, ArgumentName)
- **Field argument:** `User.posts(first:)` (Name, MemberName, ArgumentName)

**Parsing:** `SchemaCoordinate.TryParse(string, out SchemaCoordinate)` (line 121)
- Parses via `Utf8GraphQLParser.Syntax.ParseSchemaCoordinate()` (line 151)
- Returns null on invalid input

**Embedding index use:** Keys must use the canonical string format from `ToString()`. Format is ordinal (case-sensitive, no whitespace variations).

## Summary

| Aspect | Finding |
|--------|---------|
| **Schema hash** | None built-in; use SDL serialization + hash |
| **SDL printer** | `SchemaFormatter.FormatAsString()` with deterministic ordering |
| **Hot reload** | `IFusionConfigurationProvider` + `IObservable<FusionConfiguration>` |
| **Async startup** | `IRequestExecutorWarmupTask` supports pre-warming and post-reload |
| **Coordinate format** | Canonical string via `SchemaCoordinate.ToString()` — stable and parseable |

