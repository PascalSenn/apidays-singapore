// Declares the Hot Chocolate Types.Analyzers module name for this subgraph.
// The analyzer reads this attribute to generate the strongly-typed
// AddEducationTypes() extension method used by Program.cs to register every
// [QueryType] / type extension in the assembly with the GraphQL schema.
[assembly: Module("EducationTypes")]
