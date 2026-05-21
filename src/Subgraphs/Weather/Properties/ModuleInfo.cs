// Declares the Hot Chocolate type-module name for this assembly. The
// HotChocolate.Types.Analyzers source generator scans every `[QueryType]`,
// `[ObjectType]` and similar attribute in the assembly and emits a single
// `Add<ModuleName>Types` extension method on `IRequestExecutorBuilder` named
// after the module - here `AddWeatherTypes`, which Program.cs calls during
// startup to register the subgraph's GraphQL types in one go.
[assembly: Module("WeatherTypes")]
