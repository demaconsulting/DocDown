using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Tool.Tests;

/// <summary>
///     The captured outcome of one <c>--validate</c> invocation through the real command line.
/// </summary>
/// <param name="ExitCode">The exit code the tool proposed.</param>
/// <param name="Log">The captured log content.</param>
/// <param name="ResultsPath">The absolute path of the results file the run wrote.</param>
/// <remarks>Immutable, so the tests sharing one run cannot perturb each other. Thread-safe.</remarks>
public sealed record ValidationRun(int ExitCode, string Log, string ResultsPath);

/// <summary>
///     Executes the system-level <c>--validate</c> runs exactly once each, and shares them with the
///     scenarios that assert on their output.
/// </summary>
/// <remarks>
///     <para>
///         These are the only validation runs in the suite that go through the real command line over
///         the shipped engine, which means genuinely rendering pages through the managed rendering
///         backends. That is the point of it: the render cases must actually run and pass here,
///         not be skipped or tolerated. Everything the <c>Validation</c> unit can be
///         asked on its own — the header, the results-file shapes, the exit code — is proven in
///         <c>ValidationTests</c> over a managed engine that starts no Office backend at all.
///     </para>
///     <para>
///         Two passing runs are kept rather than one because each proves a distinct path from the
///         command line through to a serializer, and neither serializer is reachable from the other's
///         run; the JUnit run also writes into a folder that does not exist yet. A third run requests a
///         results file whose folder cannot be created, which proves the failure path end to end. Each
///         is created lazily, so a test selection that touches none of them runs no validation.
///     </para>
///     <para>
///         xUnit runs a class's tests one at a time, so the runs never overlap within a process;
///         <c>CliHarness.RunValidation</c> covers the three target-framework processes.
///     </para>
/// </remarks>
public sealed class ValidationRuns : IDisposable
{
    /// <summary>The scratch folder holding the results files the shared runs wrote.</summary>
    /// <remarks>Owned for the lifetime of the fixture so a shared results file outlives the test that triggered it.</remarks>
    private readonly TempScratch _work = new();

    /// <summary>The single <c>--validate --results &lt;file&gt;.trx</c> run.</summary>
    private readonly Lazy<ValidationRun> _trx;

    /// <summary>The single <c>--validate --results &lt;file&gt;.xml</c> run, into a folder that does not exist yet.</summary>
    private readonly Lazy<ValidationRun> _jUnit;

    /// <summary>The single <c>--validate --results</c> run whose results folder cannot be created.</summary>
    private readonly Lazy<ValidationRun> _blockedResults;

    /// <summary>
    ///     Initializes the shared runs without executing any of them.
    /// </summary>
    /// <remarks>Construction is free; each run is launched on first use and never again.</remarks>
    public ValidationRuns()
    {
        _trx = Defer(() => Invoke(Path.Join(_work.Path, "results.trx")));
        _jUnit = Defer(() => Invoke(Path.Join(_work.Path, "reports", "nested", "results.xml")));
        _blockedResults = Defer(() => Invoke(Path.Join(_work.CreateFile("blocker.txt", "not a folder"), "sub", "results.trx")));
    }

    /// <summary>Gets the outcome of the <c>--validate</c> run that wrote a TRX results file.</summary>
    public ValidationRun Trx => _trx.Value;

    /// <summary>
    ///     Gets the outcome of the <c>--validate</c> run that wrote a JUnit results file into a folder
    ///     that did not exist before the run.
    /// </summary>
    public ValidationRun JUnit => _jUnit.Value;

    /// <summary>
    ///     Gets the outcome of the <c>--validate</c> run whose results path lies below an existing file,
    ///     so the results folder cannot be created.
    /// </summary>
    public ValidationRun BlockedResults => _blockedResults.Value;

    /// <summary>Removes the scratch folder holding the shared results files.</summary>
    public void Dispose() => _work.Dispose();

    /// <summary>
    ///     Wraps a run factory so it executes at most once, on first use.
    /// </summary>
    /// <param name="factory">The factory that performs the invocation.</param>
    /// <returns>The deferred run.</returns>
    private static Lazy<ValidationRun> Defer(Func<ValidationRun> factory) =>
        new(factory, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    ///     Runs one command-line validation through the serializing harness entry point.
    /// </summary>
    /// <param name="resultsPath">The absolute results file path to request.</param>
    /// <returns>The captured outcome.</returns>
    /// <remarks>
    ///     Routed through <c>CliHarness.RunValidation</c>, which drives <c>Program.Run</c> with
    ///     <c>--silent --log</c>. Side effect: runs the tool's self-validation over the shipped engine.
    /// </remarks>
    private static ValidationRun Invoke(string resultsPath)
    {
        var (exit, log) = CliHarness.RunValidation("--validate", "--results", resultsPath);
        return new ValidationRun(exit, log, resultsPath);
    }
}
