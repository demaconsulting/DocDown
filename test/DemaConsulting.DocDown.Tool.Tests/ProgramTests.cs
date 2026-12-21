using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.DocDown.Tool.Cli;
using DemaConsulting.DocDown.Tool.Tests.TestData;
using ToolProgram = DemaConsulting.DocDown.Tool.Program;

namespace DemaConsulting.DocDown.Tool.Tests;

/// <summary>
///     Unit tests for the <c>Program</c> unit: priority-ordered dispatch, the version and help
///     output, the extraction path, and the expected-error handling in <c>Main</c>.
/// </summary>
[Collection("Console")]
public class ProgramTests
{
    /// <summary>Proves the version flag writes an informational version string.</summary>
    [Fact]
    public void Program_Run_VersionFlag_WritesInformationalVersion()
    {
        var (exit, log) = CliHarness.Run("--version");

        Assert.Equal(0, exit);
        Assert.Matches(@"\d+\.\d+\.\d+", log);
    }

    /// <summary>Proves the help flag writes the usage and option list, ending with the pointer to the help command.</summary>
    [Fact]
    public void Program_Run_HelpFlag_WritesUsageAndOptions()
    {
        var (exit, log) = CliHarness.Run("--help");

        Assert.Equal(0, exit);
        Assert.Contains("Usage: docdown", log, StringComparison.Ordinal);
        Assert.Contains("Options:", log, StringComparison.Ordinal);
        Assert.Contains("--input", log, StringComparison.Ordinal);
        Assert.Contains($"{HelpCommand.ToolName} help [topic]", log, StringComparison.Ordinal);
        Assert.EndsWith(HelpCommand.Default.Footer, log.TrimEnd(), StringComparison.Ordinal);
    }

    /// <summary>Proves Main answers the help verb from the help cards before the options are parsed.</summary>
    [Fact]
    public void Program_Main_HelpVerb_PrintsHelpIndex()
    {
        // Arrange: capture console output
        var originalOut = Console.Out;
        try
        {
            using var outWriter = new StringWriter();
            Console.SetOut(outWriter);

            // Act: invoke Main with the help verb, which is not an option
            var result = ToolProgram.Main(["help"]);

            // Assert: the topic index is printed without the banner, and the exit code is success
            var output = outWriter.ToString();
            Assert.Equal(0, result);
            CliHarness.AssertHelpIndex(output);
            Assert.DoesNotContain("Copyright", output, StringComparison.Ordinal);
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    /// <summary>Proves dispatch is priority-ordered: version beats help and validate.</summary>
    [Fact]
    public void Program_Run_PriorityOrder_VersionBeatsOtherCommands()
    {
        var (exit, log) = CliHarness.Run("--version", "--help", "--validate");

        // Version wins: only the version prints, and neither help nor the banner appears
        Assert.Equal(0, exit);
        Assert.Matches(@"\d+\.\d+\.\d+", log);
        Assert.DoesNotContain("Usage:", log, StringComparison.Ordinal);
        Assert.DoesNotContain("DocDown Tool version", log, StringComparison.Ordinal);
    }

    /// <summary>Proves the extraction path prints the absolute summary path and exits zero.</summary>
    [Fact]
    public void Program_Run_Extraction_PrintsAbsoluteSummaryPath()
    {
        // Arrange: a generated PDF and a fresh scratch folder unique to this run
        using var temp = new TempScratch();
        var input = Path.Join(temp.Path, "input.pdf");
        File.WriteAllBytes(input, ToolPdfFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the extraction
        var (exit, log) = CliHarness.Run("--input", input, "--scratch", scratch);

        // Assert: the emitted summary line — read out of the log, never recomputed — is fully
        // qualified, names summary.txt, exists on disk, and lies under the scratch folder targeted
        Assert.Equal(0, exit);
        Assert.Contains("Extraction produced the output layout.", log, StringComparison.Ordinal);
        Assert.DoesNotContain("Extraction succeeded", log, StringComparison.Ordinal);
        var summaryLine = FindSummaryLine(log);
        Assert.True(Path.IsPathFullyQualified(summaryLine));
        Assert.EndsWith("summary.txt", summaryLine, StringComparison.Ordinal);
        Assert.True(File.Exists(summaryLine));
        Assert.StartsWith(Path.GetFullPath(scratch), summaryLine, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    ///     Proves an extraction with <c>--pages</c> of a document whose images use self-referencing color
    ///     spaces ends normally, writes the layout, renders the ordinary page, and states the fixed reasons.
    /// </summary>
    /// <remarks>
    ///     End to end through the command line, as the reported crash was: a walk without a bound would end
    ///     the test process instead of returning an exit code.
    /// </remarks>
    [Fact]
    public void Program_Run_SelfReferencingColorSpacesWithPages_ExitsWithSuccess()
    {
        // Arrange: the two-cycle document and a fresh scratch folder
        using var temp = new TempScratch();
        var input = Path.Join(temp.Path, "cycles.pdf");
        File.WriteAllBytes(input, ColorSpaceCyclePdf.SelfReferencingColorSpaces());
        var scratch = Path.Join(temp.Path, "out");

        // Act: extract with page rendering
        var (exit, log) = CliHarness.Run("--input", input, "--scratch", scratch, "--pages");

        // Assert: success, the layout written, page 2 rendered, and the fixed reasons in the summary
        Assert.Equal(0, exit);
        Assert.Contains("Extraction produced the output layout.", log, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Join(scratch, "pages", "page0002.png")));
        Assert.False(File.Exists(Path.Join(scratch, "pages", "page0001.png")));
        var summary = File.ReadAllText(Path.Join(scratch, "summary.txt"));
        Assert.Contains("the page has a color space that refers to itself", summary, StringComparison.Ordinal);
        Assert.Contains("a color space that refers to itself): 2", summary, StringComparison.Ordinal);
    }

    /// <summary>Proves an unreadable input renders the structured failure rather than throwing.</summary>
    [Fact]
    public void Program_Run_UnreadableInput_RendersStructuredFailure()
    {
        using var temp = new TempScratch();
        var input = Path.Join(temp.Path, "missing.pdf");
        var scratch = Path.Join(temp.Path, "out");

        var (exit, log) = CliHarness.Run("--input", input, "--scratch", scratch);

        Assert.Equal(1, exit);
        Assert.Contains("The source document 'missing.pdf' could not be read.", log, StringComparison.Ordinal);
        Assert.Contains("Detected format:", log, StringComparison.Ordinal);
        Assert.DoesNotContain("Extraction failed.", log, StringComparison.Ordinal);
    }

    /// <summary>Proves a missing required <c>--input</c> is an expected argument error.</summary>
    [Fact]
    public void Program_Run_MissingInput_ThrowsArgumentException()
    {
        using var temp = new TempScratch();
        var scratch = Path.Join(temp.Path, "out");

        Assert.Throws<ArgumentException>(() => CliHarness.Run("--scratch", scratch));
    }

    /// <summary>Proves a missing required <c>--scratch</c> is an expected argument error.</summary>
    [Fact]
    public void Program_Run_MissingScratch_ThrowsArgumentException()
    {
        using var temp = new TempScratch();
        var input = Path.Join(temp.Path, "input.pdf");

        Assert.Throws<ArgumentException>(() => CliHarness.Run("--input", input));
    }
    /// <summary>Proves an unrecognized argument returns 1 with an error and no stack trace.</summary>
    [Fact]
    public void Program_Main_UnknownArgument_WritesErrorAndReturnsOneWithoutStackTrace()
    {
        var (exit, error) = RunMainCapturingError("--bogus-argument");

        Assert.Equal(1, exit);
        Assert.Contains("Error:", error, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", error, StringComparison.Ordinal);
    }

    /// <summary>Proves a log file that cannot be opened returns 1 with an error and no stack trace.</summary>
    [Fact]
    public void Program_Main_LogOpenFailure_ReturnsOneWithoutStackTrace()
    {
        // Arrange: an existing file stands where the folder of the log file must be, so the folder
        // cannot be created (a missing folder alone is now created)
        using var temp = new TempScratch();
        var blocker = temp.CreateFile("blocker.txt", "not a folder");
        var logPath = Path.Join(blocker, "sub", "out.log");

        // Act: run Main with the blocked log path
        var (exit, error) = RunMainCapturingError("--log", logPath, "--version");

        // Assert: exit 1 and an "Error:" message naming the log file, with no stack trace
        Assert.Equal(1, exit);
        Assert.Contains("Error: Failed to open log file", error, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", error, StringComparison.Ordinal);
    }

    /// <summary>Proves an argument error is printed through Main without a parameter-name suffix.</summary>
    [Fact]
    public void Program_Main_UnknownArgument_ReportsErrorWithoutParameterName()
    {
        // Act: run Main with an unknown argument
        var (exit, error) = RunMainCapturingError("--bogus-argument");

        // Assert: exit 1 and the plain message, without "(Parameter 'args')"
        Assert.Equal(1, exit);
        Assert.Contains("Error: Unsupported argument '--bogus-argument'", error, StringComparison.Ordinal);
        Assert.DoesNotContain("(Parameter", error, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a scratch folder the engine refuses while writing the output layout (a path too long
    ///     for the manifest and summary file names) is reported through Main as an error with exit 1.
    /// </summary>
    [Fact]
    public void Program_Main_ScratchPathTooLongForOutput_ReportsErrorAndReturnsOne()
    {
        // Arrange: a scratch path short enough to be prepared but too long for the files written into it
        using var temp = new TempScratch();
        var basePath = Path.GetFullPath(temp.Path);
        var scratchLength = ScratchFolder.MaxTotalPathLength - 5;
        var scratch = Path.Join(basePath, new string('s', scratchLength - basePath.Length - 1));
        var input = Path.Join(temp.Path, "missing.pdf");

        // Act: run Main with the over-long scratch path
        var (exit, error) = RunMainCapturingError("--input", input, "--scratch", scratch);

        // Assert: exit 1 and an "Error:" message naming the limit, not an unexpected error with a stack trace
        Assert.Equal(1, exit);
        Assert.Contains("Error: The allocated path exceeds", error, StringComparison.Ordinal);
        Assert.DoesNotContain("Unexpected error", error, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", error, StringComparison.Ordinal);
    }

    /// <summary>Proves the failures that come from arguments, files, folders, or data are classified as expected.</summary>
    [Fact]
    public void Program_IsExpectedError_ExpectedFailure_ReturnsTrue()
    {
        // Arrange: one instance of every expected failure type, including subclasses
        Exception[] expected =
        [
            new ArgumentException("bad argument"),
            new InvalidOperationException("bad operation"),
            new IOException("io"),
            new FileNotFoundException("missing"),
            new DirectoryNotFoundException("missing folder"),
            new PathTooLongException("too long"),
            new UnauthorizedAccessException("denied"),
            new FormatException("bad format"),
            new InvalidDataException("bad data"),
            new ScratchFolderException("pathTooLong", "too long")
        ];

        // Act / Assert: every one is an expected failure
        Assert.All(expected, ex => Assert.True(ToolProgram.IsExpectedError(ex), ex.GetType().Name));
    }

    /// <summary>Proves other failures are not classified as expected, so they keep the unexpected-error path.</summary>
    [Fact]
    public void Program_IsExpectedError_UnexpectedFailure_ReturnsFalse()
    {
        // Arrange: failures that indicate a defect rather than a user error
        Exception[] unexpected =
        [
            new NullReferenceException("defect"),
            new NotSupportedException("not supported"),
            new KeyNotFoundException("missing key"),
            new OperationCanceledException("canceled")
        ];

        // Act / Assert: none is an expected failure
        Assert.All(unexpected, ex => Assert.False(ToolProgram.IsExpectedError(ex), ex.GetType().Name));
    }

    /// <summary>Proves <c>--list-backends</c> reports the PDF backend.</summary>
    [Fact]
    public void Program_Run_ListBackends_ListsPdf()
    {
        var (exit, log) = CliHarness.Run("--list-backends");
        var lines = log.Split('\n').Select(static line => line.TrimEnd('\r')).ToList();
        var pdfIndex = lines.FindIndex(static line => line == "  pdf - PDF (PdfKit)");

        Assert.Equal(0, exit);
        Assert.Contains("Registered backends:", log, StringComparison.Ordinal);
        Assert.DoesNotContain("capabilities:", log, StringComparison.Ordinal);
        Assert.True(pdfIndex >= 0);
        Assert.Equal("    formats: pdf", lines[pdfIndex + 1]);
        Assert.Equal("    status: available", lines[pdfIndex + 2]);
    }

    /// <summary>Runs <c>Program.Main</c> while capturing standard error.</summary>
    private static (int ExitCode, string Error) RunMainCapturingError(params string[] args)
    {
        var originalError = Console.Error;
        var originalOut = Console.Out;
        using var capturedError = new StringWriter();
        using var capturedOut = new StringWriter();
        Console.SetError(capturedError);
        Console.SetOut(capturedOut);
        try
        {
            var exit = ToolProgram.Main(args);
            return (exit, capturedError.ToString());
        }
        finally
        {
            Console.SetError(originalError);
            Console.SetOut(originalOut);
        }
    }

    /// <summary>Finds the line of tool output that names the produced <c>summary.txt</c>.</summary>
    private static string FindSummaryLine(string log)
    {
        var line = log
            .Split('\n')
            .Select(l => l.TrimEnd('\r'))
            .FirstOrDefault(l => l.EndsWith("summary.txt", StringComparison.Ordinal));
        Assert.NotNull(line);
        return line;
    }
}
