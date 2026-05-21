// Declares the Hot Chocolate Types module for the Housing subgraph. The
// HotChocolate.Types.Analyzers source generator picks up this attribute and
// emits the AddHousingTypes() registration extension that Program.cs calls
// when wiring up the GraphQL schema.
[assembly: Module("HousingTypes")]
