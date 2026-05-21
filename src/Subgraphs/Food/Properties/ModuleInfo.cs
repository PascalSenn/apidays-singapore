// Registers the Hot Chocolate Types.Analyzers source generator module for this assembly.
// The supplied module name ("FoodTypes") becomes the suffix of the generated
// AddFoodTypes() extension method that Program.cs calls during GraphQL schema setup; it
// must stay in sync with that call site.
[assembly: Module("FoodTypes")]
