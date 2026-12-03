using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.DocDown.Tool.Cli;

namespace DemaConsulting.DocDown.Tool.Tests.Cli;

/// <summary>
///     Unit tests for the <c>Context</c> unit: argument parsing and validation, option mapping, and
///     the output routing that <c>--silent</c> and <c>--log</c> control.
/// </summary>
[Collection("Console")]
public class ContextTests
{
    /// <summary>Proves an unrecognized argument is rejected.</summary>
    [Fact]
    public void Context_Create_UnknownArgument_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => Context.Create(["--not-a-flag"]));
    }

    /// <summary>Proves a log file receives written lines and is flushed immediately.</summary>
    [Fact]
    public void Context_Create_LogFile_WritesLinesWithAutoFlush()
    {
        var logFile = Path.Join(Path.GetTempPath(), $"docdown-ctx-{Guid.NewGuid():N}.log");
        try
        {
            using var context = Context.Create(["--log", logFile]);
            context.WriteLine("hello world");

            // AutoFlush means the line is on disk before Dispose; read with a shared handle
            // because the writer still holds the file open.
            using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            Assert.Contains("hello world", reader.ReadToEnd(), StringComparison.Ordinal);
        }
        finally
        {
            if (File.Exists(logFile))
            {
                File.Delete(logFile);
            }
        }
    }

    /// <summary>Proves an error in silent mode still drives the exit code to 1.</summary>
    [Fact]
    public void Context_WriteError_SilentMode_StillSetsExitCodeOne()
    {
        using var context = Context.Create(["--silent"]);

        context.WriteError("something failed");

        Assert.Equal(1, context.ExitCode);
    }

    /// <summary>Proves that with no error reported the exit code is 0.</summary>
    [Fact]
    public void Context_ExitCode_NoErrors_ReturnsZero()
    {
        using var context = Context.Create(["--silent"]);

        context.WriteLine("all good");

        Assert.Equal(0, context.ExitCode);
    }

    /// <summary>Proves a heading depth outside the supported range is rejected.</summary>
    [Fact]
    public void Context_Create_DepthOutOfRange_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => Context.Create(["--depth", "7"]));
    }

    /// <summary>Proves a malformed page range is rejected.</summary>
    [Fact]
    public void Context_Create_MalformedPageRange_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => Context.Create(["--page-range", "3"]));
    }

    /// <summary>Proves a page range whose first page exceeds its last page is rejected.</summary>
    [Fact]
    public void Context_Create_ReversedPageRange_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => Context.Create(["--page-range", "5-2"]));
    }

    /// <summary>Proves a single-page range (first equals last) is accepted.</summary>
    [Fact]
    public void Context_Create_SinglePageRange_IsAccepted()
    {
        using var context = Context.Create(["--page-range", "3-3"]);

        Assert.Equal(0, context.ExitCode);
    }

    /// <summary>
    ///     Proves an argument fault carries a message that names the problem and no parameter-name suffix,
    ///     for the unknown-argument, missing-value, range, page-range, and scratch-policy faults.
    /// </summary>
    /// <param name="args">The arguments that cause the fault.</param>
    [Theory]
    [InlineData("--bogus")]
    [InlineData("--log")]
    [InlineData("--depth", "7")]
    [InlineData("--page-range", "5-2")]
    [InlineData("--overwrite", "unique")]
    public void Context_Create_ArgumentFault_MessageHasNoParameterName(params string[] args)
    {
        // Act: parse the faulty arguments
        var exception = Assert.Throws<ArgumentException>(() => Context.Create(args));

        // Assert: the message has no "(Parameter '...')" suffix and no parameter name
        Assert.DoesNotContain("(Parameter", exception.Message, StringComparison.Ordinal);
        Assert.Null(exception.ParamName);
    }

    /// <summary>
    ///     Proves an option that takes a value rejects one of the tool's own option names in place of
    ///     that value, reporting the value as missing.
    /// </summary>
    /// <param name="option">The option that takes a value.</param>
    /// <param name="next">The option name given where the value belongs.</param>
    /// <param name="expected">The expected error message.</param>
    [Theory]
    [InlineData("--log", "--silent", "--log requires a filename argument")]
    [InlineData("--results", "--validate", "--results requires a results filename argument")]
    [InlineData("--input", "--scratch", "--input requires a document path argument")]
    [InlineData("--scratch", "-v", "--scratch requires a folder argument")]
    [InlineData("--depth", "--help", "--depth requires a heading depth argument")]
    public void Context_Create_OptionFollowedByOption_ThrowsArgumentException(string option, string next, string expected)
    {
        // Act: give another option of the tool where the value belongs
        var exception = Assert.Throws<ArgumentException>(() => Context.Create([option, next, "out"]));

        // Assert: the value is reported as missing
        Assert.Equal(expected, exception.Message);
    }

    /// <summary>Proves a value that starts with a dash but is not an option of the tool is still accepted.</summary>
    [Fact]
    public void Context_Create_ResultsFlag_DashPrefixedValue_SetsResultsFile()
    {
        // Act: a results file name that begins with a dash
        using var context = Context.Create(["--results", "-results.trx"]);

        // Assert: the dash-prefixed name is taken as the value
        Assert.Equal("-results.trx", context.ResultsFile);
    }

    /// <summary>Proves the log file is written into a folder that did not exist, which is created.</summary>
    [Fact]
    public void Context_Create_LogFlag_MissingFolder_CreatesLogFile()
    {
        // Arrange: a log path two folder levels below a folder that does not exist
        using var temp = new TempScratch();
        var logFile = Path.Join(temp.Path, "logs", "nested", "tool.log");

        // Act: open the log, write a line, and close it
        using (var context = Context.Create(["--silent", "--log", logFile]))
        {
            context.WriteLine("logged line");
        }

        // Assert: the folder was created and the log holds the line
        Assert.True(File.Exists(logFile));
        Assert.Contains("logged line", File.ReadAllText(logFile), StringComparison.Ordinal);
    }

    /// <summary>Proves a log folder that cannot be created is reported as an operation fault naming the log file.</summary>
    [Fact]
    public void Context_Create_LogFlag_FolderCannotBeCreated_ThrowsInvalidOperationException()
    {
        // Arrange: an existing file stands where the folder of the log file must be
        using var temp = new TempScratch();
        var blocker = Path.Join(temp.Path, "blocker.txt");
        File.WriteAllText(blocker, "not a folder");
        var logFile = Path.Join(blocker, "sub", "out.log");

        // Act: try to open the log
        var exception = Assert.Throws<InvalidOperationException>(() => Context.Create(["--log", logFile]));

        // Assert: the message names the log file
        Assert.StartsWith("Failed to open log file", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>Proves a removed option is rejected as unsupported rather than silently ignored.</summary>
    [Fact]
    public void Context_Create_RemovedImagesOption_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => Context.Create(["--images", "png"]));
    }

    /// <summary>Proves the removed split option is rejected as unsupported.</summary>
    [Fact]
    public void Context_Create_RemovedSplitOption_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentException>(() => Context.Create(["--split", "part"]));
    }

    /// <summary>Proves writing in silent mode suppresses the console but still writes the log.</summary>
    [Fact]
    public void Context_WriteLine_SilentMode_SuppressesConsoleButWritesLog()
    {
        var logFile = Path.Join(Path.GetTempPath(), $"docdown-ctx-{Guid.NewGuid():N}.log");
        var originalOut = Console.Out;
        using var capturedOut = new StringWriter();
        Console.SetOut(capturedOut);
        try
        {
            using (var context = Context.Create(["--silent", "--log", logFile]))
            {
                context.WriteLine("silent line");
            }

            Assert.DoesNotContain("silent line", capturedOut.ToString(), StringComparison.Ordinal);
            Assert.Contains("silent line", File.ReadAllText(logFile), StringComparison.Ordinal);
        }
        finally
        {
            Console.SetOut(originalOut);
            if (File.Exists(logFile))
            {
                File.Delete(logFile);
            }
        }
    }

    /// <summary>
    ///     Proves <c>--accept-changes</c> maps onto the accepted-view option and is off by default.
    /// </summary>
    [Fact]
    public void Context_BuildExtractionOptions_AcceptChangesFlag_MapsOntoOption()
    {
        using var defaultContext = Context.Create(["--input", "doc.docx", "--scratch", "out"]);
        using var acceptContext = Context.Create(["--input", "doc.docx", "--scratch", "out", "--accept-changes"]);

        Assert.False(defaultContext.BuildExtractionOptions().AcceptTrackedChanges);
        Assert.True(acceptContext.BuildExtractionOptions().AcceptTrackedChanges);
    }

    /// <summary>
    ///     Proves the supported extraction flags project onto <see cref="ExtractionOptions"/>.
    /// </summary>
    [Fact]
    public void Context_BuildExtractionOptions_SupportedFlags_MapOntoOptions()
    {
        using var context = Context.Create(
        [
            "--input", "doc.pdf",
            "--scratch", "out",
            "--pages",
            "--page-range", "2-5",
            "--dpi", "300",
            "--max-image-dim", "1024",
            "--max-image-bytes", "2048",
            "--overwrite", "overwrite"
        ]);

        var options = context.BuildExtractionOptions();

        Assert.True(options.RenderPages);
        Assert.Equal(new PageRange(2, 5), options.Pages);
        Assert.Equal(300, options.PageRenderDpi);
        Assert.Equal(1024, options.MaxImageDimensionPx);
        Assert.Equal(2048L, options.MaxImageBytes);
        Assert.Equal(ScratchFolderMode.Overwrite, options.ScratchFolder);
    }

    /// <summary>
    ///     Proves <c>--no-images</c> and the supported scratch-policy tokens map to their enum values.
    /// </summary>
    [Theory]
    [InlineData("clean", ScratchFolderMode.CleanIfDocDownFolder)]
    [InlineData("overwrite", ScratchFolderMode.Overwrite)]
    public void Context_BuildExtractionOptions_SupportedScratchPolicyToken_MapsToMode(string token, ScratchFolderMode expected)
    {
        using var context = Context.Create(["--no-images", "--overwrite", token]);

        var options = context.BuildExtractionOptions();

        Assert.False(options.IncludeEmbeddedImages);
        Assert.Equal(expected, options.ScratchFolder);
    }

    /// <summary>
    ///     Proves removed scratch-policy tokens are rejected during argument parsing.
    /// </summary>
    /// <param name="token">The removed token that should no longer parse.</param>
    [Theory]
    [InlineData("require-empty")]
    [InlineData("unique")]
    public void Context_Create_RemovedScratchPolicyToken_ThrowsArgumentException(string token)
    {
        Assert.Throws<ArgumentException>(() => Context.Create(["--overwrite", token]));
    }
}
