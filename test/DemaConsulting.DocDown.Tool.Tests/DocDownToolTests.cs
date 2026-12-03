using System.IO.Compression;
using System.Text.Json;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Excel;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Rendering;
using DemaConsulting.DocDown.PowerPoint;
using DemaConsulting.DocDown.PowerPoint.Rendering;
using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.DocDown.Tool.Cli;
using DemaConsulting.DocDown.Tool.Tests.TestData;
using DemaConsulting.DocDown.Visio;
using DemaConsulting.DocDown.Visio.Rendering;
using DemaConsulting.DocDown.Word;
using DemaConsulting.HelpCards.Catalog;
using DemaConsulting.HelpCards.Testing;
using DemaConsulting.TestResults;
using DemaConsulting.TestResults.IO;

namespace DemaConsulting.DocDown.Tool.Tests;

/// <summary>
///     System-level integration tests for the <c>docdown</c> command-line tool, driven end to end
///     through the tool's in-process entry point against a PDF generated at test time.
/// </summary>
/// <remarks>
///     Each scenario runs the real tool over a real document and asserts on its captured output and
///     exit code. The tool builds its engine exactly as production does —
///     <c>new DocDownBuilder().AddPdf().AddPdfRendering().AddWord().AddVisio().AddPowerPoint().AddExcel().AddPowerPointRendering().AddVisioRendering().Build()</c>
///     — so these tests exercise the same explicit, reflection-free registration the shipped tool
///     uses.
/// </remarks>
[Collection("Console")]
public class DocDownToolTests : IClassFixture<ValidationRuns>
{
    /// <summary>The system-level validation runs shared by the scenarios in this class.</summary>
    private readonly ValidationRuns _runs;

    /// <summary>
    ///     Initializes the test class with its shared validation runs.
    /// </summary>
    /// <param name="runs">The shared runs, injected by xUnit.</param>
    /// <remarks>
    ///     A class fixture is the narrowest scope that works: xUnit already runs one class's tests
    ///     sequentially, so the two runs never overlap, and no other class is constrained. These are
    ///     the suite's only command-line validation runs, and the only place Microsoft Office is
    ///     driven — every unit-level assertion about <c>--validate</c> uses a managed engine instead.
    /// </remarks>
    public DocDownToolTests(ValidationRuns runs) => _runs = runs;

    /// <summary>
    ///     Proves a generated PDF extracts cleanly: the tool prints the absolute path to
    ///     <c>summary.txt</c> and exits zero.
    /// </summary>
    [Fact]
    public void DocDownTool_Extract_GeneratedPdf_PrintsAbsoluteSummaryPathAndExitsZero()
    {
        // Arrange: a generated single-page text PDF and a fresh scratch folder
        using var temp = new TempScratch();
        var input = WriteFixture(temp, "input.pdf", ToolPdfFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: run the tool
        var (exit, log) = CliHarness.Run("--input", input, "--scratch", scratch);

        // Assert: exit zero and an absolute summary.txt path that exists on disk
        Assert.True(exit == 0, log);
        Assert.Contains("Extraction produced the output layout.", log, StringComparison.Ordinal);
        Assert.DoesNotContain("note(s) recorded", log, StringComparison.Ordinal);
        var summaryLine = FindSummaryLine(log);
        Assert.True(Path.IsPathFullyQualified(summaryLine));
        Assert.EndsWith("summary.txt", summaryLine, StringComparison.Ordinal);
        Assert.True(File.Exists(summaryLine));
    }

    /// <summary>
    ///     Proves an unreadable input renders the structured failure (not a bare exception) and
    ///     exits non-zero.
    /// </summary>
    [Fact]
    public void DocDownTool_Extract_UnreadableInput_RendersStructuredFailureAndExitsNonZero()
    {
        // Arrange: a path that does not exist
        using var temp = new TempScratch();
        var input = Path.Join(temp.Path, "missing.pdf");
        var scratch = Path.Join(temp.Path, "out");

        // Act
        var (exit, log) = CliHarness.Run("--input", input, "--scratch", scratch);

        // Assert: non-zero and the structured explanation prose, not a stack trace
        Assert.Equal(1, exit);
        Assert.Contains("The source document 'missing.pdf' could not be read.", log, StringComparison.Ordinal);
        Assert.Contains("Detected format:", log, StringComparison.Ordinal);
        Assert.DoesNotContain("Extraction failed.", log, StringComparison.Ordinal);
        Assert.DoesNotContain("at DemaConsulting.DocDown.", log, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the default engine registers exactly the PDF, PDF rendering, Word, Visio,
    ///     PowerPoint, Excel, PowerPoint rendering, and Visio rendering backends through the
    ///     explicit builder seams, with no reflection.
    /// </summary>
    [Fact]
    public void DocDownTool_Build_DefaultEngine_RegistersBackendsExplicitly()
    {
        // Arrange & Act: build the engine through the tool's own entry point, so drift cannot go unseen
        var engine = Program.BuildEngine();
        var backends = engine.GetBackends();

        // Assert: every backend package's extractors are registered explicitly
        Assert.Equal(8, backends.Count);
        Assert.Contains(backends, backend => backend.Descriptor.Id == "pdf");
        Assert.Contains(backends, backend => backend.Descriptor.Id == "pdf-rendering");
        Assert.Contains(backends, backend => backend.Descriptor.Id == "word-openxml");
        Assert.Contains(backends, backend => backend.Descriptor.Id == "visio-openxml");
        Assert.Contains(backends, backend => backend.Descriptor.Id == "powerpoint-openxml");
        Assert.Contains(backends, backend => backend.Descriptor.Id == "excel-openxml");
        Assert.Contains(backends, backend => backend.Descriptor.Id == "powerpoint-rendering");
        Assert.Contains(backends, backend => backend.Descriptor.Id == "visio-rendering");
    }

    /// <summary>
    ///     Proves <c>--no-images</c> is reported as a note in the produced summary and manifest.
    /// </summary>
    [Fact]
    public void DocDownTool_Extract_NoImages_ReportsRecordedNoteInSummaryAndManifest()
    {
        // Arrange
        using var temp = new TempScratch();
        var input = WriteFixture(temp, "input.pdf", ToolPdfFixtures.SimpleText());
        var scratch = Path.Join(temp.Path, "out");

        // Act: suppress embedded images
        var (exit, log) = CliHarness.Run("--input", input, "--scratch", scratch, "--no-images");

        // Assert: output is still produced, with one recorded note and the new produced wording
        Assert.True(exit == 0, log);
        Assert.Contains("Extraction produced the output layout.", log, StringComparison.Ordinal);
        Assert.Contains("1 note(s) recorded; see summary.txt for detail.", log, StringComparison.Ordinal);

        var summaryPath = FindSummaryLine(log);
        var summary = File.ReadAllText(summaryPath);
        Assert.Contains(
            "Status          : PRODUCED  - the standard output layout was written.",
            summary,
            StringComparison.Ordinal);
        Assert.Contains("Could not read", summary, StringComparison.Ordinal);
        Assert.Contains(
            "Embedded image extraction was disabled by the caller; no images were written.",
            summary,
            StringComparison.Ordinal);

        var manifestPath = Path.Join(Path.GetDirectoryName(summaryPath)!, "manifest.json");
        Assert.True(File.Exists(manifestPath));
        using var manifest = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var root = manifest.RootElement;
        Assert.Equal("3.2", root.GetProperty("schemaVersion").GetString());
        var note = Assert.Single(root.GetProperty("notes").EnumerateArray().Select(static element => element.GetString()));
        Assert.Equal("Embedded image extraction was disabled by the caller; no images were written.", note);
        Assert.False(root.TryGetProperty("artifacts", out _));
        Assert.False(root.TryGetProperty("diagnostics", out _));
        Assert.False(root.TryGetProperty("gaps", out _));
        Assert.False(root.TryGetProperty("selection", out _));
    }

    /// <summary>
    ///     Proves <c>--validate --results &lt;file&gt;.trx</c> writes a well-formed TRX file that
    ///     re-parses.
    /// </summary>
    [Fact]
    public void DocDownTool_Validate_ResultsTrx_ProducesWellFormedTrx()
    {
        // Arrange / Act: the class's shared self-validation that wrote a TRX results file
        var (exit, log) = (_runs.Trx.ExitCode, _runs.Trx.Log);
        var trx = _runs.Trx.ResultsPath;

        // Assert: the file exists, re-parses, and carries the engine self-test cases
        Assert.True(exit == 0, log);
        Assert.True(File.Exists(trx));
        var parsed = TrxSerializer.Deserialize(File.ReadAllText(trx));
        Assert.NotEmpty(parsed.Results);
        Assert.Contains(parsed.Results, r => r.Name == "core.manifest-schema");
        Assert.DoesNotContain(parsed.Results, r => r.Name == "core.gap-accuracy");
        Assert.Contains(parsed.Results, r => r.Name == "pdf.parseRoundTrip");
    }

    /// <summary>
    ///     Proves <c>--validate --results &lt;file&gt;.xml</c> writes a well-formed JUnit file that
    ///     re-parses.
    /// </summary>
    [Fact]
    public void DocDownTool_Validate_ResultsXml_ProducesWellFormedJUnit()
    {
        // Arrange / Act: the class's shared self-validation that wrote a JUnit results file
        var (exit, log) = (_runs.JUnit.ExitCode, _runs.JUnit.Log);
        var xml = _runs.JUnit.ResultsPath;

        // Assert
        Assert.True(exit == 0, log);
        Assert.True(File.Exists(xml));
        var parsed = JUnitSerializer.Deserialize(File.ReadAllText(xml));
        Assert.NotEmpty(parsed.Results);
    }

    /// <summary>
    ///     Proves the always-skipped PDF page-rendering self-test is recorded as
    ///     <see cref="TestOutcome.NotExecuted"/>, distinct from a failure.
    /// </summary>
    [Fact]
    public void DocDownTool_Validate_SkippedPdfRenderCase_RecordedAsNotExecuted()
    {
        // Arrange / Act: the class's shared self-validation that wrote a TRX results file
        var trx = _runs.Trx.ResultsPath;

        // Assert: the page-rendering case is not-executed, and not a failure
        var parsed = TrxSerializer.Deserialize(File.ReadAllText(trx));
        var render = Assert.Single(parsed.Results, r => r.Name == "pdf.pageRendering");
        Assert.Equal(TestOutcome.NotExecuted, render.Outcome);
        Assert.NotEqual(TestOutcome.Failed, render.Outcome);
    }

    /// <summary>
    ///     Proves the rendering backend's self-test case surfaces under <c>--validate</c> and is
    ///     always recorded as passed, under a name distinct from the base backend's case, since
    ///     CanvasNet.Pdf is always available.
    /// </summary>
    [Fact]
    public void DocDownTool_Validate_RenderingSelfTestCase_IsRecordedAndPasses()
    {
        // Arrange / Act: the class's shared self-validation that wrote a TRX results file
        var trx = _runs.Trx.ResultsPath;

        // Assert: the distinctly named rendering case is present and passed
        var parsed = TrxSerializer.Deserialize(File.ReadAllText(trx));
        var render = Assert.Single(parsed.Results, r => r.Name == "pdf-rendering.renderRoundTrip");
        Assert.Equal(TestOutcome.Passed, render.Outcome);
    }

    /// <summary>
    ///     Proves <c>--list-backends</c> reports the PDF backend as available.
    /// </summary>
    [Fact]
    public void DocDownTool_ListBackends_DefaultEngine_ListsPdfAvailable()
    {
        // Act
        var (exit, log) = CliHarness.Run("--list-backends");
        var lines = log.Split('\n').Select(static line => line.TrimEnd('\r')).ToList();
        var pdfIndex = lines.FindIndex(static line => line == "  pdf - PDF (PdfPig)");
        var renderingIndex = lines.FindIndex(static line => line == "  pdf-rendering - PDF pages (CanvasNet.Pdf)");

        // Assert
        Assert.True(exit == 0, log);
        Assert.Contains("Registered backends:", log, StringComparison.Ordinal);
        Assert.DoesNotContain("capabilities:", log, StringComparison.Ordinal);
        Assert.True(pdfIndex >= 0);
        Assert.Equal("    formats: pdf", lines[pdfIndex + 1]);
        Assert.Equal("    status: available", lines[pdfIndex + 2]);
        Assert.True(renderingIndex >= 0);
        Assert.Equal("    formats: pdf", lines[renderingIndex + 1]);
        Assert.Equal("    status: available", lines[renderingIndex + 2]);
    }

    /// <summary>
    ///     Proves <c>--version</c> prints an informational version string.
    /// </summary>
    [Fact]
    public void DocDownTool_Version_PrintsInformationalVersion()
    {
        // Act
        var (exit, log) = CliHarness.Run("--version");

        // Assert
        Assert.True(exit == 0, log);
        Assert.Matches(@"\d+\.\d+\.\d+", log);
    }

    /// <summary>
    ///     Proves <c>--help</c> prints the usage and options.
    /// </summary>
    [Fact]
    public void DocDownTool_Help_PrintsUsageAndOptions()
    {
        // Act
        var (exit, log) = CliHarness.Run("--help");

        // Assert
        Assert.True(exit == 0, log);
        Assert.Contains("Usage:", log, StringComparison.Ordinal);
        Assert.Contains("Options:", log, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an unrecognized argument makes the tool exit non-zero with an error and no stack trace.
    /// </summary>
    [Fact]
    public void DocDownTool_BadArgument_WritesErrorAndExitsNonZero()
    {
        // Arrange: capture standard error while invoking the real Main
        var originalError = Console.Error;
        using var captured = new StringWriter();
        Console.SetError(captured);
        int exit;
        try
        {
            exit = global::DemaConsulting.DocDown.Tool.Program.Main(["--bogus-argument"]);
        }
        finally
        {
            Console.SetError(originalError);
        }

        // Assert: exit 1, an error message, and no stack trace
        Assert.Equal(1, exit);
        Assert.Contains("Error:", captured.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", captured.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an option of the tool given where another option's value belongs is reported as a
    ///     missing value, with an <c>Error:</c> message and exit code 1, even under <c>--silent</c>.
    /// </summary>
    [Fact]
    public void DocDownTool_LogFlag_FollowedByOption_ReportsMissingValue()
    {
        // Act: run the real Main with --log followed by another option of the tool
        var (exit, output, error) = RunMain("--log", "--silent");

        // Assert: exit 1 and the missing-value message on standard error, and no file named --silent
        Assert.Equal(1, exit);
        Assert.Contains("Error: --log requires a filename argument", error, StringComparison.Ordinal);
        Assert.DoesNotContain("(Parameter", error, StringComparison.Ordinal);
        Assert.Empty(output);
    }

    /// <summary>
    ///     Proves the tool creates the missing folders of the log file and of the results file.
    /// </summary>
    [Fact]
    public void DocDownTool_OutputFiles_MissingFolder_CreatesFolders()
    {
        // Arrange: a log path below folders that do not exist
        using var temp = new TempScratch();
        var logFile = Path.Join(temp.Path, "logs", "nested", "docdown.log");

        // Act: run the real Main with the log in the missing folder; and the shared validation run
        // that wrote its JUnit results into a folder that did not exist
        var (exit, _, error) = RunMain("--silent", "--log", logFile, "--version");
        var jUnit = _runs.JUnit;

        // Assert: both files were written into their newly created folders
        Assert.True(exit == 0, error);
        Assert.Matches(@"\d+\.\d+\.\d+", File.ReadAllText(logFile));
        Assert.True(jUnit.ExitCode == 0, jUnit.Log);
        Assert.True(File.Exists(jUnit.ResultsPath));
    }

    /// <summary>
    ///     Proves a log folder that cannot be created is reported with an <c>Error:</c> message and exit 1.
    /// </summary>
    [Fact]
    public void DocDownTool_LogFlag_FolderCannotBeCreated_ReportsError()
    {
        // Arrange: an existing file stands where the folder of the log file must be
        using var temp = new TempScratch();
        var blocker = temp.CreateFile("blocker.txt", "not a folder");
        var logFile = Path.Join(blocker, "sub", "out.log");

        // Act: run the real Main with the blocked log path
        var (exit, _, error) = RunMain("--log", logFile, "--version");

        // Assert: exit 1 and a plain error, not a crash
        Assert.Equal(1, exit);
        Assert.Contains("Error: Failed to open log file", error, StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", error, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a results folder that cannot be created is reported with an <c>Error:</c> message and
    ///     exit 1, and that the error follows <c>--silent</c> and <c>--log</c>: it is recorded in the log.
    /// </summary>
    [Fact]
    public void DocDownTool_ResultsFlag_FolderCannotBeCreated_ReportsError()
    {
        // Arrange / Act: the class's shared self-validation whose results path lies below an existing file
        var run = _runs.BlockedResults;

        // Assert: exit 1, the error recorded in the log, and no results file
        Assert.Equal(1, run.ExitCode);
        Assert.Contains("Error: Failed to write results file:", run.Log, StringComparison.Ordinal);
        Assert.False(File.Exists(run.ResultsPath));
    }

    /// <summary>
    ///     Proves the <c>help</c> command lists the help topics of the built tool.
    /// </summary>
    [Fact]
    public void DocDownTool_HelpTopics_HelpVerb_ListsTopics()
    {
        // Arrange: the built tool beside the test assembly
        var dllPath = ToolDllPath();

        // Act: run the tool with the help verb
        var exitCode = Runner.Run(out var output, "dotnet", dllPath, "help");

        // Assert: every topic is listed with its command, without the banner
        Assert.Equal(0, exitCode);
        foreach (var topic in HelpCommand.RootCardIds)
        {
            Assert.Contains($"{HelpCommand.ToolName} help {topic}", output, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Copyright", output, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an unknown help topic returns the usage-error exit code.
    /// </summary>
    [Fact]
    public void DocDownTool_HelpTopics_UnknownTopic_ReturnsUsageError()
    {
        // Arrange: the built tool beside the test assembly
        var dllPath = ToolDllPath();

        // Act: ask for a topic that does not exist
        var exitCode = Runner.Run(out var output, "dotnet", dllPath, "help", "no-such-topic");

        // Assert: exit code 2 and a message that names the topic
        Assert.Equal(2, exitCode);
        Assert.Contains("no-such-topic", output, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves every command example in the help cards gives the result that its card states.
    /// </summary>
    [Fact]
    public void DocDownTool_HelpExamples_AllCommandExamples_GiveStatedResults()
    {
        // Arrange: the catalog the tool ships, and the documents that the examples read
        var dllPath = ToolDllPath();
        var catalog = HelpCatalog.Create(HelpCommand.CreateOptions().GetCatalogConfiguration());
        var exampleFiles = Directory.GetFiles(Path.Join(AppContext.BaseDirectory, "TestData", "HelpExamples"));

        // Act: run every command example against the built tool in the runner's scratch folder; the runner
        // compares the exit codes and the 'expect' fragments. The input documents are copied in before every
        // command, so that a command that writes a file cannot affect the next one.
        var report = HelpExampleRunner.Run(catalog, invocation =>
        {
            foreach (var file in exampleFiles)
            {
                File.Copy(file, Path.Join(invocation.WorkingDirectory, Path.GetFileName(file)), true);
            }

            var exitCode = Runner.RunInDirectory(
                out var output,
                invocation.WorkingDirectory,
                "dotnet",
                [dllPath, .. invocation.Arguments]);
            return new HelpExampleOutcome(exitCode, output);
        });

        // Assert: the cards hold command examples, and every one gave the result its card states
        Assert.True(report.CommandsRun > 0, "The help cards contain no command examples.");
        report.AssertSucceeded();
    }

    /// <summary>Gets the path of the built tool assembly, which the test project copies beside its own.</summary>
    private static string ToolDllPath()
    {
        var dllPath = Path.Join(AppContext.BaseDirectory, "DemaConsulting.DocDown.Tool.dll");
        Assert.True(File.Exists(dllPath), $"Could not find the DocDown Tool DLL at {dllPath}");
        return dllPath;
    }

    /// <summary>Runs the real <c>Program.Main</c> while capturing standard output and standard error.</summary>
    /// <param name="args">The command-line arguments.</param>
    /// <returns>The exit code and the captured standard output and standard error.</returns>
    private static (int ExitCode, string Output, string Error) RunMain(params string[] args)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var capturedOut = new StringWriter();
        using var capturedError = new StringWriter();
        Console.SetOut(capturedOut);
        Console.SetError(capturedError);
        try
        {
            var exit = global::DemaConsulting.DocDown.Tool.Program.Main(args);
            return (exit, capturedOut.ToString(), capturedError.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    /// <summary>Writes fixture bytes to a file under the temporary folder and returns its path.</summary>
    private static string WriteFixture(TempScratch temp, string name, byte[] bytes)
    {
        var path = Path.Join(temp.Path, name);
        File.WriteAllBytes(path, bytes);
        return path;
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
