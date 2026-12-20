using System.Collections.Concurrent;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Excel.OpenXml;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Rendering;
using DemaConsulting.DocDown.PowerPoint.OpenXml;
using DemaConsulting.DocDown.PowerPoint.Rendering;
using DemaConsulting.DocDown.Visio.OpenXml;
using DemaConsulting.DocDown.Visio.Rendering;
using DemaConsulting.DocDown.Word.OpenXml;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Fuzz target for one document format: runs the full extraction engine on the input written to a file, into a
///     scratch folder of its own, and checks the documented contract of the result.
/// </summary>
/// <remarks>
///     <para>
///         Each format registers only its own backend, plus its page-rendering backend where rendering is cheap enough
///         to run per execution (PDF, PowerPoint, Visio), constructed as the tool's builder extensions construct them
///         (<c>AddPdf()</c> is <c>AddExtractor(() =&gt; new PdfDocumentExtractor())</c>, and so on) and each wrapped
///         in an <see cref="ObservedExtractor"/>, which records the exception a backend throws. Rendering targets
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
///         scratch folder (<see cref="FuzzSandbox.AssertContained"/>), for resource exhaustion that the engine
///         contained (<see cref="ResourceGuard"/>), and for a backend exception that the engine contained but that is
///         not on the allow-list of malformed-input exceptions (<see cref="ExceptionPolicy"/>): a defect such as a
///         <see cref="NullReferenceException"/> in a backend must not pass as an unreadable document. With the
///         environment variable <c>FUZZ_REPORT_CONTAINED=1</c> it also writes, once per distinct exception type and
///         first message line, what a backend threw, to feed the triage; the report never changes the verdict.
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
    /// <param name="backends">Creates the format's backends; each is wrapped in an <see cref="ObservedExtractor"/>.</param>
    /// <remarks>Internal, not private, so the harness self-tests can build a target around a backend of their own.</remarks>
    internal DocumentTarget(string extension, bool renderPages, bool repairZip, params Func<IDocumentExtractor>[] backends)
    {
        _extension = extension;
        _renderPages = renderPages;
        _repairZip = repairZip;

        var builder = new DocDownBuilder();
        foreach (var create in backends)
        {
            builder.AddExtractor(() => new ObservedExtractor(create()));
        }

        _engine = builder.Build();
    }

    /// <summary>Gets the PDF target: the managed PDF backend and its page renderer.</summary>
    public static DocumentTarget Pdf { get; } = new("pdf", true, false, () => new PdfDocumentExtractor(), () => new PdfPageRenderingExtractor());

    /// <summary>Gets the Word target: the Word backend.</summary>
    public static DocumentTarget Docx { get; } = new("docx", false, true, () => new WordOpenXmlExtractor());

    /// <summary>Gets the Excel target: the Excel backend.</summary>
    public static DocumentTarget Xlsx { get; } = new("xlsx", false, true, () => new ExcelOpenXmlExtractor());

    /// <summary>Gets the PowerPoint target: the PowerPoint backend and its slide renderer.</summary>
    public static DocumentTarget Pptx { get; } = new("pptx", true, true, () => new PowerPointOpenXmlExtractor(), () => new PowerPointPageRenderingExtractor());

    /// <summary>Gets the Visio target: the Visio backend and its page renderer.</summary>
    public static DocumentTarget Vsdx { get; } = new("vsdx", true, true, () => new VisioOpenXmlExtractor(), () => new VisioPageRenderingExtractor());

    /// <summary>
    ///     Runs the target.
    /// </summary>
    /// <param name="data">The bytes of the document.</param>
    /// <exception cref="FuzzCrashException">
    ///     Thrown when the result breaks the documented contract, when output was written outside the scratch folder,
    ///     when the extraction raised resource exhaustion that the engine contained, or when the engine contained a
    ///     backend exception that is not on the allow-list of malformed-input exceptions.
    /// </exception>
    public void Run(ReadOnlySpan<byte> data)
    {
        using var sandbox = FuzzSandbox.Create(_extension, _repairZip ? ZipCrcRepair.Repair(data) : data);
        ExtractionResult? result = null;
        ObservedExtractor.Fault? fault = null;

        // Extract with the resource guard watching for contained memory or stack exhaustion, and the backends observed
        var exhaustion = ResourceGuard.Observe(() => fault = ObservedExtractor.Observe(() =>
            result = _engine.ExtractAsync(sandbox.InputPath, sandbox.ScratchPath, CreateOptions()).AsTask().GetAwaiter().GetResult()));
        if (exhaustion is not null)
        {
            throw new FuzzCrashException($"The extraction contained resource exhaustion: {exhaustion}");
        }

        // A contained backend exception is a documented outcome only when it is on the allow-list
        if (fault is not null)
        {
            ReportContained(fault.Exception);
            if (!ExceptionPolicy.IsDocumentedOutcome(fault.Exception, fault.CancellationRequested))
            {
                throw new FuzzCrashException(
                    $"The engine contained {fault.Exception.GetType().FullName} from a backend, which is not a documented malformed-input exception: {fault.Exception.Message}",
                    fault.Exception);
            }
        }

        // Check the documented contract of the result, then where it was written
        AssertContract(result!);
        sandbox.AssertContained(result!);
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
    ///     Writes what a backend threw, once per distinct exception type and first message line, when the report is
    ///     enabled.
    /// </summary>
    /// <param name="exception">The exception the backend threw.</param>
    /// <remarks>A triage aid only: the message is printed, never used to decide the verdict.</remarks>
    private static void ReportContained(Exception exception)
    {
        if (Environment.GetEnvironmentVariable(ReportVariable) != "1")
        {
            return;
        }

        var firstLine = exception.Message.Split('\n', 2)[0].Trim();
        var key = $"{exception.GetType().FullName} (thrown by {ExceptionPolicy.DescribeThrower(exception)}): {firstLine}";
        if (Reported.TryAdd(key, true))
        {
            Console.Error.WriteLine($"contained: {key}");
        }
    }
}
