using DemaConsulting.DocDown.Tool.Cli;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     Fuzz target for the command line of the tool: parses the input, split into arguments, with
///     <see cref="Context.Create"/> and projects the result onto extraction options.
/// </summary>
/// <remarks>
///     <para>
///         The input is decoded as UTF-8 and split on line feeds, one argument per line (a trailing carriage return
///         is removed), so an argument can hold any character but a line feed, including spaces and NUL.
///     </para>
///     <para>
///         <c>--log</c> is the only option whose parsing touches the file system (it creates the folder and opens the
///         file), so every exact <c>--log</c> argument is replaced by <c>--results</c>, which takes one value the same
///         way and only records it. The parser is otherwise exercised exactly as the tool runs it. An
///         <see cref="ArgumentException"/> is the documented outcome of a bad command line and is handled;
///         <see cref="InvalidOperationException"/> is documented only for the log file, which the replacement rules
///         out, so it is a defect here like every other exception. A parsed command line must project onto options
///         without throwing.
///     </para>
/// </remarks>
internal static class CliTarget
{
    /// <summary>The option whose parsing creates a file, replaced before parsing.</summary>
    private const string LogOption = "--log";

    /// <summary>The option that takes one value like <see cref="LogOption"/> and touches nothing.</summary>
    private const string ResultsOption = "--results";

    /// <summary>
    ///     Splits the input into the arguments the target parses.
    /// </summary>
    /// <param name="data">The input bytes.</param>
    /// <returns>The arguments, one per line, with every exact <c>--log</c> replaced by <c>--results</c>.</returns>
    internal static string[] Arguments(ReadOnlySpan<byte> data)
    {
        var text = TargetSupport.Decode(data);
        if (text.Length == 0)
        {
            return [];
        }

        return [.. text.Split('\n').Select(line => line.EndsWith('\r') ? line[..^1] : line).Select(arg => arg == LogOption ? ResultsOption : arg)];
    }

    /// <summary>
    ///     Runs the target.
    /// </summary>
    /// <param name="data">The command line, one argument per line.</param>
    internal static void Run(ReadOnlySpan<byte> data)
    {
        var args = Arguments(data);
        Context context;
        try
        {
            context = Context.Create(args);
        }
        catch (ArgumentException)
        {
            // The documented outcome of an unrecognized or malformed command line
            return;
        }

        using (context)
        {
            _ = context.BuildExtractionOptions();
        }
    }
}
