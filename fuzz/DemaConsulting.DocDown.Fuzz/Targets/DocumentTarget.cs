using System.Collections.Concurrent;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Excel;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Rendering;
using DemaConsulting.DocDown.PowerPoint;
using DemaConsulting.DocDown.PowerPoint.Rendering;
using DemaConsulting.DocDown.Visio;
using DemaConsulting.DocDown.Visio.Rendering;
using DemaConsulting.DocDown.Word;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Fuzz target for one document format: runs the full extraction engine on the input written to a file, into a
///     scratch folder of its own, and checks the documented contract of the result.
/// </summary>
/// <remarks>
///     <para>
///         Each format registers only its own backend, plus its page-rendering backend where rendering is cheap enough
///         to run per execution (PDF, PowerPoint, Visio), exactly as the tool registers them. Rendering targets
///         request page images at the lowest resolution the tool accepts and for the first pages only; the page range
///         restricts the extraction too, which bounds the cost of an execution without leaving out a code path. The
///         Office targets repair the checksums of the stored zip entries of the input first
///         (<see cref="ZipCrcRepair"/>), so a mutation of the XML reaches the parsers.
///     </para>
///     <para>
///         The engine is documented never to throw for document content: only argument faults and cancellation
///         surface as exceptions, and every adverse condition is a <c>Produced</c> result with notes or an
///         <c>Unreadable</c> result with an explanation. A target therefore lets every exception escape (a crash) and
///         throws <see cref="FuzzCrashException"/> for a result that breaks the contract, for any output outside the
///         scratch folder (<see cref="FuzzSandbox.AssertContained"/>), and for resource exhaustion that the engine
///         contained (<see cref="ResourceGuard"/>). With the environment variable <c>FUZZ_REPORT_CONTAINED=1</c> it
///         also writes, once per distinct first line, what a backend threw for an <c>Unreadable</c> input, to feed the
///         triage of third-party findings; the report never changes the verdict.
///     </para>
///     <para>
///         The engine and options are immutable after construction and shared by every execution, so an instance is
///         safe for concurrent use; each execution has its own <see cref="FuzzSandbox"/>.
///     </para>
/// </remarks>
internal sealed class DocumentTarget
{
    /// <summary>The name of the environment variable that selects the report of contained backend exceptions.</summary>
    private const string ReportVariable = "FUZZ_REPORT_CONTAINED";

    /// <summary>The page range of the rendering targets: the first four pages.</summary>
    private static readonly PageRange RenderedPages = new(1, 4);

    /// <summary>The lowest page resolution the tool accepts, used by the rendering targets.</summary>
    private const int RenderDpi = 36;

    /// <summary>The distinct contained backend failures already reported, by first line.</summary>
    private static readonly ConcurrentDictionary<string, bool> Reported = new(StringComparer.Ordinal);

    /// <summary>The engine with the format's backends.</summary>
    private readonly DocDownEngine _engine;

    /// <summary>The extension of the input file, without the dot, which selects the backend.</summary>
    private readonly string _extension;

    /// <summary>Whether the target requests page images.</summary>
    private readonly bool _renderPages;

    /// <summary>Whether the input is a zip package whose stored entries get their checksums repaired (<see cref="ZipCrcRepair"/>).</summary>
    private readonly bool _repairZip;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DocumentTarget"/> class.
    /// </summary>
    /// <param name="extension">The extension of the input file, without the dot.</param>
    /// <param name="renderPages">Whether to request page images.</param>
    /// <param name="repairZip">Whether the input is a zip package whose stored entries get their checksums repaired.</param>
    /// <param name="register">Registers the format's backends on a builder.</param>
    private DocumentTarget(string extension, bool renderPages, bool repairZip, Func<DocDownBuilder, DocDownBuilder> register)
    {
        _extension = extension;
        _renderPages = renderPages;
        _repairZip = repairZip;
        _engine = register(new DocDownBuilder()).Build();
    }

    /// <summary>Gets the PDF target: the managed PDF backend and its page renderer.</summary>
    public static DocumentTarget Pdf { get; } = new("pdf", true, false, builder => builder.AddPdf().AddPdfRendering());

    /// <summary>Gets the Word target: the Word backend.</summary>
    public static DocumentTarget Docx { get; } = new("docx", false, true, builder => builder.AddWord());

    /// <summary>Gets the Excel target: the Excel backend.</summary>
    public static DocumentTarget Xlsx { get; } = new("xlsx", false, true, builder => builder.AddExcel());

    /// <summary>Gets the PowerPoint target: the PowerPoint backend and its slide renderer.</summary>
    public static DocumentTarget Pptx { get; } = new("pptx", true, true, builder => builder.AddPowerPoint().AddPowerPointRendering());

    /// <summary>Gets the Visio target: the Visio backend and its page renderer.</summary>
    public static DocumentTarget Vsdx { get; } = new("vsdx", true, true, builder => builder.AddVisio().AddVisioRendering());

    /// <summary>
    ///     Runs the target.
    /// </summary>
    /// <param name="data">The bytes of the document.</param>
    /// <exception cref="FuzzCrashException">
    ///     Thrown when the result breaks the documented contract, when output was written outside the scratch folder,
    ///     or when the extraction raised resource exhaustion that the engine contained.
    /// </exception>
    public void Run(ReadOnlySpan<byte> data)
    {
        using var sandbox = FuzzSandbox.Create(_extension, _repairZip ? ZipCrcRepair.Repair(data) : data);
        ExtractionResult? result = null;

        // Extract with the resource guard watching for contained memory or stack exhaustion
        var exhaustion = ResourceGuard.Observe(() =>
            result = _engine.ExtractAsync(sandbox.InputPath, sandbox.ScratchPath, CreateOptions()).AsTask().GetAwaiter().GetResult());
        if (exhaustion is not null)
        {
            throw new FuzzCrashException($"The extraction contained resource exhaustion: {exhaustion}");
        }

        // Check the documented contract of the result, then where it was written
        AssertContract(result!);
        sandbox.AssertContained(result!);
        ReportContained(result!);
    }

    /// <summary>
    ///     Creates the options of one extraction.
    /// </summary>
    /// <returns>Fresh options: the defaults, plus low-resolution page images of the first pages for a rendering target.</returns>
    private ExtractionOptions CreateOptions() => _renderPages
        ? new ExtractionOptions { RenderPages = true, PageRenderDpi = RenderDpi, Pages = RenderedPages }
        : new ExtractionOptions();

    /// <summary>
    ///     Checks the documented contract of an extraction result.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <exception cref="FuzzCrashException">
    ///     Thrown for an outcome that is not defined, a produced result with a failure, or an unreadable result without
    ///     an explanation.
    /// </exception>
    private static void AssertContract(ExtractionResult result)
    {
        switch (result.Outcome)
        {
            case ExtractionOutcome.Produced when result.Failure is not null:
                throw new FuzzCrashException($"A produced extraction carries a failure: {result.Failure.Summary}");

            case ExtractionOutcome.Produced:
                return;

            case ExtractionOutcome.Unreadable when string.IsNullOrWhiteSpace(result.Failure?.Explanation):
                throw new FuzzCrashException("An unreadable extraction carries no explanation");

            case ExtractionOutcome.Unreadable:
                return;

            default:
                throw new FuzzCrashException($"The extraction returned the undefined outcome {(int)result.Outcome}");
        }
    }

    /// <summary>
    ///     Writes what a backend threw for an unreadable input, once per distinct first line, when the report is enabled.
    /// </summary>
    /// <param name="result">The result.</param>
    private static void ReportContained(ExtractionResult result)
    {
        if (result.Outcome != ExtractionOutcome.Unreadable
            || Environment.GetEnvironmentVariable(ReportVariable) != "1"
            || result.Failure is null)
        {
            return;
        }

        var lines = result.Failure.Explanation.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var key = lines.LastOrDefault(line => line.Contains("threw", StringComparison.Ordinal)) ?? result.Failure.Summary;
        if (Reported.TryAdd(key, true))
        {
            Console.Error.WriteLine($"contained: {key}");
        }
    }
}
