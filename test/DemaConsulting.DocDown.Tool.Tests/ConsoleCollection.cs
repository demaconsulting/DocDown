namespace DemaConsulting.DocDown.Tool.Tests;

/// <summary>
///     Defines the <c>Console</c> test collection, which runs the test classes that replace the process-wide
///     <see cref="Console.Out"/> or <see cref="Console.Error"/> one at a time and never alongside any other test.
/// </summary>
/// <remarks>
///     <see cref="Console.SetOut"/> and <see cref="Console.SetError"/> affect every test that runs at the same
///     time. A class that captures the console output, sets <see cref="Environment.ExitCode"/>, changes the
///     current directory or environment variables, or uses fixed paths relative to the current directory
///     carries <c>[Collection("Console")]</c>. <c>DisableParallelization</c> runs the collection on its own, so
///     no other test replaces the writer while it captures, and the output of <c>Program.Main</c> reaches the
///     writer that the test reads. Declared once for this test assembly; xUnit requires the definition to live
///     in the same assembly as the classes that use it.
/// </remarks>
[CollectionDefinition("Console", DisableParallelization = true)]
public sealed class ConsoleCollection;
