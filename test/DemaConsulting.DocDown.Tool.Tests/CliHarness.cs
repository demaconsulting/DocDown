using System.Text.RegularExpressions;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Rendering;
using DemaConsulting.DocDown.Tool;
using DemaConsulting.DocDown.Tool.Cli;
using DemaConsulting.DocDown.Tool.SelfTest;

namespace DemaConsulting.DocDown.Tool.Tests;

/// <summary>
///     Shared helpers for driving the <c>docdown</c> tool in-process and capturing its output.
/// </summary>
/// <remarks>
///     The tool routes all output through a <see cref="Context"/>, so a test runs it with
///     <c>--silent --log &lt;temp&gt;</c> and asserts on the captured log — the same mechanism the
///     tool's own self-validation uses. All members are static.
/// </remarks>
internal static class CliHarness
{
    /// <summary>
    ///     Runs the tool's <see cref="Program.Run"/> in-process against a captured log.
    /// </summary>
    /// <param name="args">The command-line arguments (excluding the <c>--silent</c>/<c>--log</c> capture flags).</param>
    /// <returns>The proposed exit code and the captured log content.</returns>
    public static (int ExitCode, string Log) Run(params string[] args)
    {
        var logFile = System.IO.Path.Join(System.IO.Path.GetTempPath(), $"docdown-test-{Guid.NewGuid():N}.log");
        try
        {
            var full = new List<string> { "--silent", "--log", logFile };
            full.AddRange(args);

            int exit;
            using (var context = Context.Create([.. full]))
            {
                Program.Run(context);
                exit = context.ExitCode;
            }

            return (exit, File.ReadAllText(logFile));
        }
        finally
        {
            if (File.Exists(logFile))
            {
                File.Delete(logFile);
            }
        }
    }

    /// <summary>
    ///     Runs a <c>--validate</c> invocation through the real command line.
    /// </summary>
    /// <param name="args">The command-line arguments, which must include <c>--validate</c>.</param>
    /// <returns>The proposed exit code and the captured log content.</returns>
    /// <remarks>
    ///     <c>--validate</c> drives every registered backend's self-test cases, including the managed
    ///     page renders. Every backend is fully managed, so no render depends on a single-instance
    ///     application and runs may overlap freely.
    /// </remarks>
    public static (int ExitCode, string Log) RunValidation(params string[] args) => Run(args);
    /// <summary>
    ///     Runs self-validation over the supplied engine, without going through the CLI dispatch.
    /// </summary>
    /// <param name="engine">The engine whose registered backends contribute the self-test union.</param>
    /// <param name="args">Any further arguments, such as <c>--depth</c> or <c>--results</c>.</param>
    /// <returns>The proposed exit code and the captured log content.</returns>
    /// <remarks>
    ///     Lets a unit test of the <c>Validation</c> unit choose its own engine, which is the point:
    ///     the header, the results-file writing, the pass/skip/fail accounting and the exit code are
    ///     properties of the unit, not of which backends happen to be registered. Driving them over a
    ///     small managed engine proves them without launching any backend's rendering stack.
    /// </remarks>
    public static (int ExitCode, string Log) RunSelfValidation(DocDownEngine engine, params string[] args)
    {
        var logFile = System.IO.Path.Join(System.IO.Path.GetTempPath(), $"docdown-test-{Guid.NewGuid():N}.log");
        try
        {
            var full = new List<string> { "--silent", "--log", logFile, "--validate" };
            full.AddRange(args);

            int exit;
            using (var context = Context.Create([.. full]))
            {
                Validation.Run(context, engine);
                exit = context.ExitCode;
            }

            return (exit, File.ReadAllText(logFile));
        }
        finally
        {
            if (File.Exists(logFile))
            {
                File.Delete(logFile);
            }
        }
    }

    /// <summary>
    ///     Builds the engine the <c>Validation</c> unit tests run against.
    /// </summary>
    /// <returns>An engine registering only the fully managed PDF backends.</returns>
    /// <remarks>
    ///     Enough to produce every case shape the unit's accounting has to handle — a passing round
    ///     trip, an always-skipped page-rendering case, and a managed page render — and deliberately
    ///     no Office backend, because none of those assertions is about Visio or PowerPoint.
    /// </remarks>
    public static DocDownEngine BuildManagedEngine() =>
        new DocDownBuilder().AddPdf().AddPdfRendering().Build();

    /// <summary>
    ///     Asserts that <paramref name="output"/> holds the help topic index: the
    ///     <c>Help topics (docdown help &lt;topic&gt;):</c> header, followed by one row per root topic.
    /// </summary>
    /// <param name="output">The text printed by <c>docdown help</c>.</param>
    /// <remarks>
    ///     A row is the topic id at the start of a line, then two or more horizontal whitespace
    ///     characters, then its description. The check is limited to the index section (the text between
    ///     the header and the next blank line) because the preamble, the usage lines, and card content
    ///     also name topic ids. Horizontal whitespace is matched explicitly, because <c>\s</c> also
    ///     matches the line break.
    /// </remarks>
    public static void AssertHelpIndex(string output)
    {
        var header = $"Help topics ({HelpCommand.ToolName} help <topic>):";
        var headerIndex = output.IndexOf(header, StringComparison.Ordinal);
        Assert.True(headerIndex >= 0, $"The help output has no '{header}' header.");

        // The index section runs from the header to the next blank line (or the end of the output)
        var sectionStart = headerIndex + header.Length;
        var normalized = output[sectionStart..].Replace("\r\n", "\n", StringComparison.Ordinal);
        var blankLine = normalized.IndexOf("\n\n", StringComparison.Ordinal);
        var indexSection = blankLine >= 0 ? normalized[..blankLine] : normalized;

        foreach (var topic in HelpCommand.RootCardIds)
        {
            Assert.True(
                Regex.IsMatch(indexSection, $"(?m)^[ \\t]*{Regex.Escape(topic)}[ \\t]{{2,}}\\S"),
                $"The help topic index has no row for '{topic}'.");
        }
    }

    /// <summary>
    ///     Finds the repository root by walking up from the test assembly until the solution file is found.
    /// </summary>
    /// <returns>The absolute path of the repository root.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the root cannot be located.</exception>
    public static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(System.IO.Path.Join(dir.FullName, "DocDown.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException("Could not locate the repository root (DocDown.slnx).");
    }
}
