// <summary>
// Declares the Hot Chocolate types module name used by the
// <c>HotChocolate.Types.Analyzers</c> source generator. The generator emits an
// <c>AddHealthcareTypes()</c> extension method based on this name, which is
// referenced from <c>Program.cs</c> to register every <c>[QueryType]</c> and
// related partial class found in the Healthcare assembly.
// </summary>
[assembly: Module("HealthcareTypes")]
