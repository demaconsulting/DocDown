using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Tool.Utilities;

namespace DemaConsulting.DocDown.Tool.Cli;

/// <summary>
///     Owns the parsed command-line arguments and every channel the tool writes to: standard
///     output, standard error, and an optional <c>--log</c> file.
/// </summary>
/// <remarks>
///     <para>
///         The type follows the DEMA tool house pattern: a private constructor with a static
///         <see cref="Create"/> factory, a nested <see cref="ArgumentParser"/> that dispatches on a
///         <c>switch</c>, and <see cref="WriteLine"/>/<see cref="WriteError"/> routing that a
///         <c>--silent</c> flag suppresses on the console but never on the log. <see cref="WriteError"/>
///         sets the error flag unconditionally, so <see cref="ExitCode"/> reports failure even when
///         the console output was silenced.
///     </para>
///     <para>
///         Instances are not thread-safe and are intended to be used from a single thread for the
///         lifetime of one invocation. <see cref="Dispose"/> closes the log file.
///     </para>
/// </remarks>
internal sealed class Context : IDisposable
{
    /// <summary>Log file stream writer (if logging is enabled).</summary>
    private StreamWriter? _logWriter;

    /// <summary>Indicates whether any error has been reported.</summary>
    private bool _hasErrors;

    /// <summary>Gets a value indicating whether the version flag was specified.</summary>
    public bool Version { get; private init; }

    /// <summary>Gets a value indicating whether the help flag was specified.</summary>
    public bool Help { get; private init; }

    /// <summary>Gets a value indicating whether the silent flag was specified.</summary>
    public bool Silent { get; private init; }

    /// <summary>Gets a value indicating whether the validate flag was specified.</summary>
    public bool Validate { get; private init; }

    /// <summary>Gets the validation results file path, or <see langword="null"/> when not requested.</summary>
    public string? ResultsFile { get; private init; }

    /// <summary>Gets the first heading level of the --validate report, 1-6 (default is 1).</summary>
    public int HeadingDepth { get; private init; } = 1;

    /// <summary>Gets a value indicating whether the list-backends command was requested.</summary>
    public bool ListBackends { get; private init; }

    /// <summary>Gets the document to extract, or <see langword="null"/> when none was specified.</summary>
    public string? Input { get; private init; }

    /// <summary>Gets the scratch folder to extract into, or <see langword="null"/> when none was specified.</summary>
    public string? Scratch { get; private init; }

    /// <summary>Gets a value indicating whether rendered page images were requested.</summary>
    public bool RenderPages { get; private init; }

    /// <summary>Gets a value indicating whether embedded image extraction is enabled (default true).</summary>
    public bool IncludeEmbeddedImages { get; private init; } = true;

    /// <summary>Gets the requested page range, or <see langword="null"/> for the whole document.</summary>
    public PageRange? Pages { get; private init; }

    /// <summary>Gets the requested page-render DPI, or <see langword="null"/> to use the engine default.</summary>
    public int? Dpi { get; private init; }

    /// <summary>Gets the maximum image dimension in pixels, or <see langword="null"/> for no limit.</summary>
    public int? MaxImageDimensionPx { get; private init; }

    /// <summary>Gets the maximum image size in bytes, or <see langword="null"/> for no limit.</summary>
    public long? MaxImageBytes { get; private init; }

    /// <summary>Gets the requested scratch-folder policy, or <see langword="null"/> to use the engine default.</summary>
    public ScratchFolderMode? ScratchMode { get; private init; }

    /// <summary>Gets a value indicating whether tracked changes should be shown accepted rather than as markup.</summary>
    public bool AcceptTrackedChanges { get; private init; }

    /// <summary>Gets the proposed exit code for the application (0 for success, 1 for errors).</summary>
    public int ExitCode => _hasErrors ? 1 : 0;

    /// <summary>Private constructor - use <see cref="Create"/> instead.</summary>
    private Context()
    {
    }

    /// <summary>
    ///     Creates a <see cref="Context"/> from command-line arguments.
    /// </summary>
    /// <param name="args">Command-line arguments.</param>
    /// <returns>A new, fully parsed <see cref="Context"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="args"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">Thrown when an argument is unrecognized or malformed.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the specified log file cannot be opened.</exception>
    public static Context Create(string[] args)
    {
        // Validate input
        ArgumentNullException.ThrowIfNull(args);

        var parser = new ArgumentParser();
        parser.ParseArguments(args);

        var result = new Context
        {
            Version = parser.Version,
            Help = parser.Help,
            Silent = parser.Silent,
            Validate = parser.Validate,
            ResultsFile = parser.ResultsFile,
            HeadingDepth = parser.HeadingDepth,
            ListBackends = parser.ListBackends,
            Input = parser.Input,
            Scratch = parser.Scratch,
            RenderPages = parser.RenderPages,
            IncludeEmbeddedImages = parser.IncludeEmbeddedImages,
            Pages = parser.Pages,
            Dpi = parser.Dpi,
            MaxImageDimensionPx = parser.MaxImageDimensionPx,
            MaxImageBytes = parser.MaxImageBytes,
            ScratchMode = parser.ScratchMode,
            AcceptTrackedChanges = parser.AcceptTrackedChanges
        };

        // Open log file if specified
        if (parser.LogFile != null)
        {
            result.OpenLogFile(parser.LogFile);
        }

        return result;
    }

    /// <summary>
    ///     Projects the parsed extraction flags onto a fresh <see cref="ExtractionOptions"/>.
    /// </summary>
    /// <returns>An options instance carrying only the values the caller supplied on the command line.</returns>
    /// <remarks>
    ///     Only options the caller explicitly set are written; every other property is left at the
    ///     <see cref="ExtractionOptions"/> default. No option is invented that Core does not support.
    /// </remarks>
    public ExtractionOptions BuildExtractionOptions()
    {
        var options = new ExtractionOptions
        {
            RenderPages = RenderPages,
            IncludeEmbeddedImages = IncludeEmbeddedImages,
            AcceptTrackedChanges = AcceptTrackedChanges
        };

        if (Pages.HasValue)
        {
            options.Pages = Pages.Value;
        }

        if (Dpi.HasValue)
        {
            options.PageRenderDpi = Dpi.Value;
        }

        if (MaxImageDimensionPx.HasValue)
        {
            options.MaxImageDimensionPx = MaxImageDimensionPx.Value;
        }

        if (MaxImageBytes.HasValue)
        {
            options.MaxImageBytes = MaxImageBytes.Value;
        }

        if (ScratchMode.HasValue)
        {
            options.ScratchFolder = ScratchMode.Value;
        }

        return options;
    }

    /// <summary>Opens the log file for writing with immediate flushing.</summary>
    /// <param name="logFile">Log file path.</param>
    /// <remarks>The folder of the log file is created when it does not exist.</remarks>
    /// <exception cref="InvalidOperationException">
    ///     Thrown when the folder cannot be created or the log file cannot be opened.
    /// </exception>
    private void OpenLogFile(string logFile)
    {
        try
        {
            // Create the folder of the log file when it does not exist
            PathHelpers.CreateParentDirectory(logFile);

            // AutoFlush so log entries reach disk even if the process terminates before Dispose
            _logWriter = new StreamWriter(logFile, append: false) { AutoFlush = true };
        }
        // Every way opening the file can fail is wrapped with the path for context
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException)
        {
            throw new InvalidOperationException($"Failed to open log file '{logFile}': {ex.Message}", ex);
        }
    }

    /// <summary>
    ///     Writes a line to standard output and to the log file (when open).
    /// </summary>
    /// <param name="message">The message to write.</param>
    /// <remarks>Standard-output writing is suppressed when <see cref="Silent"/> is set; the log is not.</remarks>
    public void WriteLine(string message)
    {
        if (!Silent)
        {
            Console.WriteLine(message);
        }

        _logWriter?.WriteLine(message);
    }

    /// <summary>
    ///     Writes an error message to standard error and to the log file (when open), and records
    ///     that an error occurred.
    /// </summary>
    /// <param name="message">The error message to write.</param>
    /// <remarks>
    ///     The error flag is set <strong>unconditionally</strong>, so <see cref="ExitCode"/> returns
    ///     1 even when <see cref="Silent"/> suppresses the console output. Standard-error writing is
    ///     suppressed when silent; the log is not.
    /// </remarks>
    public void WriteError(string message)
    {
        // Mark that we have encountered errors regardless of silence
        _hasErrors = true;

        if (!Silent)
        {
            var previousColor = Console.ForegroundColor;
            Console.ForegroundColor = ConsoleColor.Red;
            Console.Error.WriteLine(message);
            Console.ForegroundColor = previousColor;
        }

        _logWriter?.WriteLine(message);
    }

    /// <summary>Closes the log file, if one is open.</summary>
    public void Dispose()
    {
        _logWriter?.Dispose();
        _logWriter = null;
    }

    /// <summary>
    ///     Parses command-line arguments into the fields the <see cref="Context"/> is built from.
    /// </summary>
    private sealed class ArgumentParser
    {
        /// <summary>
        ///     Every option name the parser accepts; keep in step with <see cref="ParseArgument"/>.
        /// </summary>
        /// <remarks>
        ///     An option that takes a value must not swallow another option of the tool as that value
        ///     (for example <c>--log --silent</c>), so the next token is checked against this exact list.
        ///     Other values that start with <c>-</c> are still accepted.
        /// </remarks>
        private static readonly HashSet<string> KnownOptions = new(StringComparer.Ordinal)
        {
            "-v", "--version",
            "-?", "-h", "--help",
            "--silent",
            "--validate",
            "--log",
            "--results", "--result",
            "--depth",
            "--list-backends",
            "--input",
            "--scratch",
            "--pages",
            "--no-pages",
            "--no-images",
            "--page-range",
            "--dpi",
            "--max-image-dim",
            "--max-image-bytes",
            "--accept-changes",
            "--overwrite"
        };

        /// <summary>Gets a value indicating whether the version flag was specified.</summary>
        public bool Version { get; private set; }

        /// <summary>Gets a value indicating whether the help flag was specified.</summary>
        public bool Help { get; private set; }

        /// <summary>Gets a value indicating whether the silent flag was specified.</summary>
        public bool Silent { get; private set; }

        /// <summary>Gets a value indicating whether the validate flag was specified.</summary>
        public bool Validate { get; private set; }

        /// <summary>Gets the log file path.</summary>
        public string? LogFile { get; private set; }

        /// <summary>Gets the validation results file path.</summary>
        public string? ResultsFile { get; private set; }

        /// <summary>Gets the first heading level of the --validate report (1-6).</summary>
        public int HeadingDepth { get; private set; } = 1;

        /// <summary>Gets a value indicating whether the list-backends command was requested.</summary>
        public bool ListBackends { get; private set; }

        /// <summary>Gets the document to extract.</summary>
        public string? Input { get; private set; }

        /// <summary>Gets the scratch folder to extract into.</summary>
        public string? Scratch { get; private set; }

        /// <summary>Gets a value indicating whether rendered pages were requested.</summary>
        public bool RenderPages { get; private set; }

        /// <summary>Gets a value indicating whether embedded image extraction is enabled.</summary>
        public bool IncludeEmbeddedImages { get; private set; } = true;

        /// <summary>Gets the requested page range.</summary>
        public PageRange? Pages { get; private set; }

        /// <summary>Gets the requested page-render DPI.</summary>
        public int? Dpi { get; private set; }

        /// <summary>Gets the maximum image dimension in pixels.</summary>
        public int? MaxImageDimensionPx { get; private set; }

        /// <summary>Gets the maximum image size in bytes.</summary>
        public long? MaxImageBytes { get; private set; }


        /// <summary>Gets the requested scratch-folder policy.</summary>
        public ScratchFolderMode? ScratchMode { get; private set; }

        /// <summary>Gets a value indicating whether tracked changes should be shown accepted.</summary>
        public bool AcceptTrackedChanges { get; private set; }

        /// <summary>Parses every argument in order.</summary>
        /// <param name="args">Command-line arguments.</param>
        public void ParseArguments(string[] args)
        {
            ArgumentNullException.ThrowIfNull(args);

            int i = 0;
            while (i < args.Length)
            {
                var arg = args[i++];
                i = ParseArgument(arg, args, i);
            }
        }

        /// <summary>Parses a single argument and returns the index of the next one.</summary>
        /// <param name="arg">The argument to parse.</param>
        /// <param name="args">All arguments.</param>
        /// <param name="index">The index following <paramref name="arg"/>.</param>
        /// <returns>The updated index.</returns>
        /// <exception cref="ArgumentException">Thrown when the argument is unrecognized or malformed.</exception>
        private int ParseArgument(string arg, string[] args, int index)
        {
            switch (arg)
            {
                case "-v":
                case "--version":
                    Version = true;
                    return index;

                case "-?":
                case "-h":
                case "--help":
                    Help = true;
                    return index;

                case "--silent":
                    Silent = true;
                    return index;

                case "--validate":
                    Validate = true;
                    return index;

                case "--log":
                    LogFile = GetRequiredStringArgument(arg, args, index, "a filename argument");
                    return index + 1;

                case "--results":
                case "--result":
                    ResultsFile = GetRequiredStringArgument(arg, args, index, "a results filename argument");
                    return index + 1;

                case "--depth":
                    HeadingDepth = GetRequiredIntArgument(arg, args, index, "a heading depth argument", 1, 6);
                    return index + 1;

                case "--list-backends":
                    ListBackends = true;
                    return index;

                case "--input":
                    Input = GetRequiredStringArgument(arg, args, index, "a document path argument");
                    return index + 1;

                case "--scratch":
                    Scratch = GetRequiredStringArgument(arg, args, index, "a folder argument");
                    return index + 1;

                case "--pages":
                    RenderPages = true;
                    return index;

                case "--no-pages":
                    RenderPages = false;
                    return index;

                case "--no-images":
                    IncludeEmbeddedImages = false;
                    return index;

                case "--page-range":
                    Pages = ParsePageRange(arg, GetRequiredStringArgument(arg, args, index, "a page range argument (a-b)"));
                    return index + 1;

                case "--dpi":
                    Dpi = GetRequiredIntArgument(arg, args, index, "a DPI argument", 36, 1200);
                    return index + 1;

                case "--max-image-dim":
                    MaxImageDimensionPx = GetRequiredIntArgument(arg, args, index, "a pixel dimension argument", 1, int.MaxValue);
                    return index + 1;

                case "--max-image-bytes":
                    MaxImageBytes = GetRequiredLongArgument(arg, args, index, "a byte-count argument", 1, long.MaxValue);
                    return index + 1;

                case "--accept-changes":
                    AcceptTrackedChanges = true;
                    return index;

                case "--overwrite":
                    ScratchMode = ParseScratchMode(arg, GetRequiredStringArgument(arg, args, index, "a scratch policy argument (clean|overwrite)"));
                    return index + 1;

                default:
                    // No parameter name: Program prints the message, which must not end in "(Parameter 'args')"
                    throw new ArgumentException($"Unsupported argument '{arg}'");
            }
        }

        /// <summary>Gets a required string argument value.</summary>
        /// <param name="arg">The option that takes the value.</param>
        /// <param name="args">All arguments.</param>
        /// <param name="index">The index of the value.</param>
        /// <param name="description">What the option requires, used in the error message.</param>
        /// <returns>The value.</returns>
        /// <exception cref="ArgumentException">
        ///     Thrown when the value is missing or is one of the tool's own option names.
        /// </exception>
        private static string GetRequiredStringArgument(string arg, string[] args, int index, string description)
        {
            // A missing value, or another option of the tool in its place, is a missing value
            if (index >= args.Length || KnownOptions.Contains(args[index]))
            {
                throw new ArgumentException($"{arg} requires {description}");
            }

            return args[index];
        }

        /// <summary>Gets a required integer argument in the inclusive range [min, max].</summary>
        private static int GetRequiredIntArgument(string arg, string[] args, int index, string description, int min, int max)
        {
            var value = GetRequiredStringArgument(arg, args, index, description);
            if (!int.TryParse(value, out var result) || result < min || result > max)
            {
                throw new ArgumentException($"{arg} requires an integer between {min} and {max} for {description}");
            }

            return result;
        }

        /// <summary>Gets a required long argument in the inclusive range [min, max].</summary>
        private static long GetRequiredLongArgument(string arg, string[] args, int index, string description, long min, long max)
        {
            var value = GetRequiredStringArgument(arg, args, index, description);
            if (!long.TryParse(value, out var result) || result < min || result > max)
            {
                throw new ArgumentException($"{arg} requires an integer between {min} and {max} for {description}");
            }

            return result;
        }

        /// <summary>Parses a <c>a-b</c> page range into a <see cref="PageRange"/>.</summary>
        private static PageRange ParsePageRange(string arg, string value)
        {
            var parts = value.Split('-');
            if (parts.Length != 2
                || !int.TryParse(parts[0], out var first)
                || !int.TryParse(parts[1], out var last)
                || first < 1
                || last < first)
            {
                throw new ArgumentException($"{arg} requires a page range in the form 'a-b' with 1 <= a <= b");
            }

            return new PageRange(first, last);
        }

        /// <summary>Parses a scratch-policy token into a <see cref="ScratchFolderMode"/>.</summary>
        private static ScratchFolderMode ParseScratchMode(string arg, string value) => value switch
        {
            "clean" => ScratchFolderMode.CleanIfDocDownFolder,
            "overwrite" => ScratchFolderMode.Overwrite,
            _ => throw new ArgumentException($"{arg} requires 'clean' or 'overwrite'")
        };
    }
}
