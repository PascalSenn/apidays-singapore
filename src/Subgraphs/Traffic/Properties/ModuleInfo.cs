// <summary>
// Declares the Hot Chocolate analyser module that wires the Traffic
// subgraph's generated type extensions. The <c>Module</c> attribute tells
// the source generator to emit <c>AddTrafficTypes</c> so <c>Program.cs</c>
// can register the entire subgraph in one call.
// </summary>
[assembly: Module("TrafficTypes")]
