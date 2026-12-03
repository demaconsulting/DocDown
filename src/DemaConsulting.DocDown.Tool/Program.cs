using System.Reflection;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Office;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Rendering;
using DemaConsulting.DocDown.PowerPoint.Rendering;
using DemaConsulting.DocDown.Tool.Cli;
using DemaConsulting.DocDown.Tool.SelfTest;
using DemaConsulting.DocDown.Visio.Rendering;

namespace DemaConsulting.DocDown.Tool;

/// <summary>
///     Entry point for the <c>docdown</c> command-line tool: priority-ordered dispatch, the banner
///     and help text, the extraction and reporting logic, and the process exit code.
/// </summary>
/// <remarks>
///     <para>
///         <see cref="Main"/> treats the failures <see cref="IsExpectedError"/> lists (argument,
///         operation, file-system, bad-data, and scratch-folder errors) as expected errors — their message goes to
///         standard error as <c>Error: {message}</c> and the process returns 1 without a stack trace —
///         and re-throws anything else after writing it to standard error so the runtime can record it.
///     </para>
///     <para>
///         Extractors are registered explicitly through
///         <c>new DocDownBuilder().AddPdf().AddPdfRendering().AddOffice().AddPowerPointRendering().AddVisioRendering().Build()</c>,
///         with no reflection or assembly scanning, which is what keeps single-file publishing
///         viable. Every backend is fully managed and runtime-identifier agnostic: the optional
///         PDF, PowerPoint, and Visio rendering backends each depend only on fully-managed
///         CanvasNet packages, so none of them adds a native asset. Trimming and AOT are still left
///         off as unverified for this dependency graph.
///     </para>
/// </remarks>
internal static class Program
{
    /// <summary>
    ///     Gets the tool version from the assembly informational version attribute.
    /// </summary>
    /// <remarks>Read via reflection on every access; callers that need it repeatedly should cache it.</remarks>
    public static string Version
    {
        get
        {
            var assembly = typeof(Program).Assembly;
            return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                   ?? assembly.GetName().Version?.ToString()
                   ?? "0.0.0";
        }
    }

    /// <summary>
    ///     Main entry point for the tool.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>
    ///     0 when the output layout was produced, 1 when the document could not be read, an argument was bad,
    ///     or another expected failure occurred (see <see cref="IsExpectedError"/>);
    ///     for the <c>help</c> command, the exit code of <see cref="HelpCommand"/> (2 for a wrong help argument).
    /// </returns>
    /// <exception cref="Exception">Re-thrown after writing to standard error for any unexpected error.</exception>
    /// <remarks>
    ///     <para>
    ///         The <c>help</c> command is answered first, by <see cref="HelpCommand"/>, before the
    ///         command-line options are parsed: <c>help</c> is a command and not an option, so
    ///         <see cref="Context.Create"/> would reject it. Its exit code is returned as is.
    ///     </para>
    ///     <para>
    ///         Expected failures (see <see cref="IsExpectedError"/>) have their messages written to
    ///         standard error as <c>Error: {message}</c>, and exit code 1 is returned without a stack
    ///         trace. Any other exception is written to standard error and then re-thrown so that the
    ///         runtime can record it.
    ///     </para>
    /// </remarks>
    public static int Main(string[] args)
    {
        try
        {
            // Answer the help command before the options are parsed
            if (HelpCommand.Default.TryRun(args, out var helpExitCode))
            {
                return helpExitCode;
            }

            using var context = Context.Create(args);
            Run(context);
            return context.ExitCode;
        }
        catch (Exception ex) when (IsExpectedError(ex))
        {
            // Expected failure (bad arguments, file or data problems): message only, no stack trace
            Console.Error.WriteLine($"Error: {ex.Message}");
            return 1;
        }
        catch (Exception ex)
        {
            // Unexpected: write to stderr and re-throw so the runtime can record it
            Console.Error.WriteLine($"Unexpected error: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    ///     Determines whether an exception is an expected failure that is reported as a plain error.
    /// </summary>
    /// <param name="ex">The exception that reached <see cref="Main"/>. Must not be null.</param>
    /// <returns>
    ///     <see langword="true"/> for argument and operation errors, file-system errors
    ///     (<see cref="IOException"/> and its subclasses, <see cref="UnauthorizedAccessException"/>),
    ///     bad-data errors (<see cref="FormatException"/>, <see cref="InvalidDataException"/>), and a
    ///     scratch folder that the engine refuses while writing the output layout
    ///     (<see cref="ScratchFolderException"/>); otherwise <see langword="false"/>.
    /// </returns>
    /// <remarks>
    ///     These failures come from what the user supplied (arguments, files, folders, data), so a
    ///     one-line <c>Error:</c> message and exit code 1 serve the user better than a stack trace and a
    ///     runtime crash code. The engine returns adverse extraction conditions as data, but a
    ///     <see cref="ScratchFolderException"/> raised while the engine writes the manifest or summary
    ///     (for example a scratch path too long for those file names) propagates to here. The tool
    ///     parses no JSON or XML itself and uses no network, so no parser or HTTP exception is listed.
    ///     Stateless and thread-safe.
    /// </remarks>
    internal static bool IsExpectedError(Exception ex) =>
        ex is ArgumentException
            or InvalidOperationException
            or IOException
            or UnauthorizedAccessException
            or FormatException
            or InvalidDataException
            or ScratchFolderException;

    /// <summary>
    ///     Runs the tool logic for a parsed context.
    /// </summary>
    /// <param name="context">The parsed context.</param>
    /// <remarks>
    ///     Dispatch is priority-ordered and executes only the highest-priority match: version, then
    ///     the banner and help, then the <c>--list-backends</c> auxiliary command, then
    ///     <c>--validate</c>, then extraction.
    /// </remarks>
    public static void Run(Context context)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Priority 1: version
        if (context.Version)
        {
            context.WriteLine(Version);
            return;
        }

        PrintBanner(context);

        // Priority 2: help
        if (context.Help)
        {
            PrintHelp(context);
            return;
        }

        // Priority 3: list registered backends
        if (context.ListBackends)
        {
            RunListBackends(context);
            return;
        }

        // Priority 4: self-validation
        if (context.Validate)
        {
            Validation.Run(context, BuildEngine());
            return;
        }

        // Priority 5: extraction
        RunExtraction(context);
    }

    /// <summary>Prints the application banner.</summary>
    /// <param name="context">The context for output.</param>
    private static void PrintBanner(Context context)
    {
        context.WriteLine($"DocDown Tool version {Version}");
        context.WriteLine("Copyright (c) DEMA Consulting");
        context.WriteLine("");
    }

    /// <summary>Prints the usage and option list, ending with a pointer to the built-in help topics.</summary>
    /// <param name="context">The context for output.</param>
    private static void PrintHelp(Context context)
    {
        context.WriteLine($"Usage: {HelpCommand.ToolName} [options]");
        context.WriteLine($"       {HelpCommand.ToolName} help [topic]");
        context.WriteLine("");
        context.WriteLine("Options:");
        context.WriteLine("  -v, --version              Display version information");
        context.WriteLine("  -?, -h, --help             Display this help message");
        context.WriteLine("  --silent                   Suppress console output");
        context.WriteLine("  --validate                 Run self-validation");
        context.WriteLine("  --results <file>           Write validation results to file (.trx or .xml)");
        context.WriteLine("  --depth <#>                Set heading depth for markdown output (default: 1)");
        context.WriteLine("  --log <file>               Write output to a log file");
        context.WriteLine("  --list-backends            List registered backends with availability and reason");
        context.WriteLine("");
        context.WriteLine("Extraction options:");
        context.WriteLine("  --input <file>             Document to extract (required for extraction)");
        context.WriteLine("  --scratch <dir>            Scratch folder to write the extraction into (required)");
        context.WriteLine("  --pages                    Request rendered page images");
        context.WriteLine("  --no-pages                 Do not render page images (default)");
        context.WriteLine("  --page-range <a-b>         Restrict extraction to a page range");
        context.WriteLine("  --dpi <#>                  Page render DPI (range 36-1200)");
        context.WriteLine("  --no-images                Do not extract embedded images");
        context.WriteLine("  --max-image-dim <#>        Skip images exceeding this pixel dimension");
        context.WriteLine("  --max-image-bytes <#>      Skip images exceeding this byte size");
        context.WriteLine("  --accept-changes           Show Word tracked changes accepted instead of as markup");
        context.WriteLine("  --overwrite <clean|overwrite>  Scratch folder policy (default: clean)");
        context.WriteLine("");
        context.WriteLine(HelpCommand.Default.Footer);
    }

    /// <summary>Lists the registered backends with their formats and availability.</summary>
    /// <param name="context">The context for output.</param>
    private static void RunListBackends(Context context)
    {
        var engine = BuildEngine();
        context.WriteLine("Registered backends:");
        foreach (var backend in engine.GetBackends())
        {
            var descriptor = backend.Descriptor;
            var availability = backend.Availability;
            var formats = string.Join(", ", descriptor.SupportedFormats.Select(f => f.Id));
            var status = availability.IsAvailable ? "available" : $"unavailable ({availability.UnavailableReason})";
            context.WriteLine($"  {descriptor.Id} - {descriptor.DisplayName}");
            context.WriteLine($"    formats: {formats}");
            context.WriteLine($"    status: {status}");
        }
    }

    /// <summary>Runs an extraction and reports its outcome.</summary>
    /// <param name="context">The context carrying the input, scratch folder, and option flags.</param>
    /// <exception cref="ArgumentException">Thrown when the required <c>--input</c> or <c>--scratch</c> is missing.</exception>
    private static void RunExtraction(Context context)
    {
        if (string.IsNullOrEmpty(context.Input))
        {
            throw new ArgumentException("--input is required for extraction");
        }

        if (string.IsNullOrEmpty(context.Scratch))
        {
            throw new ArgumentException("--scratch is required for extraction");
        }

        var engine = BuildEngine();
        var options = context.BuildExtractionOptions();

        // The engine returns adverse conditions as data; only argument faults and cancellation throw
        var result = engine.ExtractAsync(context.Input, context.Scratch, options).AsTask().GetAwaiter().GetResult();

        if (result.Outcome == ExtractionOutcome.Unreadable)
        {
            // Render the prose failure verbatim (headline plus explanation)
            var failure = result.Failure;
            context.WriteError(failure?.Explanation ?? "Extraction produced no output.");
            return;
        }

        // Output was produced: report any notes and print the absolute path to summary.txt
        context.WriteLine("Extraction produced the output layout.");
        if (result.Notes.Count > 0)
        {
            context.WriteLine($"{result.Notes.Count} note(s) recorded; see summary.txt for detail.");
        }

        context.WriteLine(Path.GetFullPath(result.SummaryPath));
    }

    /// <summary>Builds the engine with every backend package registered explicitly.</summary>
    /// <returns>A configured engine.</returns>
    /// <remarks>
    ///     Registration is explicit and reflection-free, which keeps single-file publish viable.
    ///     Internal so tests can exercise the exact chain the tool ships. The
    ///     managed PDF, Word, Excel, PowerPoint, and Visio Open XML/Open Packaging backends serve
    ///     every extraction. Page rendering for PDF, PowerPoint, and Visio is each served solely by
    ///     its own fully-managed rendering backend — <c>pdf-rendering</c>, <c>powerpoint-rendering</c>,
    ///     and <c>visio-rendering</c> — since all three are produced without any native or COM dependency.
    /// </remarks>
    internal static DocDownEngine BuildEngine() =>
        new DocDownBuilder().AddPdf().AddPdfRendering().AddOffice().AddPowerPointRendering().AddVisioRendering()
            .Build();
}
