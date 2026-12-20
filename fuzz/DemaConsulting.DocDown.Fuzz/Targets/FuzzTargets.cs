namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     The registry of fuzz targets, by name.
/// </summary>
/// <remarks>
///     The name of a target is the name of its corpus folder (<c>fuzz/corpus/{name}</c>), of its dictionary
///     (<c>fuzz/dict/{name}.dict</c>), and of the value of the <c>DOCDOWN_FUZZ_TARGET</c> environment variable that
///     selects it in the libFuzzer mode. Immutable after type initialization, so safe for concurrent reads.
/// </remarks>
internal static class FuzzTargets
{
    /// <summary>
    ///     The targets, by name.
    /// </summary>
    /// <remarks>
    ///     The document targets are wrapped in lambdas so that the engines they build are created on the first call,
    ///     inside the libFuzzer loop: instrumented code that runs before the loop has set up the shared coverage memory
    ///     fails with a <see cref="NullReferenceException"/>, so no instrumented code may run while this registry is
    ///     initialized.
    /// </remarks>
    private static readonly Dictionary<string, FuzzTargetAction> Registry = new(StringComparer.Ordinal)
    {
        ["sniff"] = SniffTarget.Run,
        ["image-dimensions"] = ImageDimensionsTarget.Run,
        ["pdf"] = data => DocumentTarget.Pdf.Run(data),
        ["docx"] = data => DocumentTarget.Docx.Run(data),
        ["xlsx"] = data => DocumentTarget.Xlsx.Run(data),
        ["pptx"] = data => DocumentTarget.Pptx.Run(data),
        ["vsdx"] = data => DocumentTarget.Vsdx.Run(data),
        ["cli"] = CliTarget.Run
    };

    /// <summary>
    ///     Gets the names of all targets, in ordinal order.
    /// </summary>
    internal static IReadOnlyList<string> Names { get; } = [.. Registry.Keys.Order(StringComparer.Ordinal)];

    /// <summary>
    ///     Determines whether a target is registered under a name.
    /// </summary>
    /// <param name="name">The name of the target.</param>
    /// <returns>True when a target is registered under <paramref name="name"/>.</returns>
    internal static bool IsRegistered(string name) => Registry.ContainsKey(name);

    /// <summary>
    ///     Gets the target registered under a name.
    /// </summary>
    /// <param name="name">The name of the target.</param>
    /// <returns>The target.</returns>
    /// <exception cref="ArgumentException">Thrown when no target is registered under <paramref name="name"/>.</exception>
    internal static FuzzTargetAction Get(string name)
    {
        return Registry.TryGetValue(name, out var target)
            ? target
            : throw new ArgumentException($"Unknown fuzz target '{name}'; known targets: {string.Join(", ", Names)}", nameof(name));
    }
}
