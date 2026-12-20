using DemaConsulting.DocDown.Core;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     A private folder for one execution of a document target: the input file and the scratch folder, checked for
///     containment after the extraction and deleted afterwards.
/// </summary>
/// <remarks>
///     <para>
///         The layout is <c>{temp}/docdown-fuzz/{process id}/{execution}/box/input.{extension}</c> and
///         <c>.../box/scratch/</c>, the scratch folder not yet existing when the extraction starts. The two levels
///         above the scratch folder belong to the execution, so an output written through <c>..</c> up to two levels
///         out of the scratch folder lands in a folder the containment check lists.
///     </para>
///     <para>
///         Not thread-safe; one instance per execution. Deletion is best effort (one retry): a file still locked by
///         the operating system is not a defect of DocDown, and the folder is under the temporary folder.
///     </para>
/// </remarks>
internal sealed class FuzzSandbox : IDisposable
{
    /// <summary>The number of executions of this process, used to name each execution folder.</summary>
    private static long _executions;

    /// <summary>The input bytes, kept to prove the extraction did not modify the input file.</summary>
    private readonly byte[] _input;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FuzzSandbox"/> class.
    /// </summary>
    /// <param name="root">The execution folder.</param>
    /// <param name="extension">The extension of the input file, without the dot.</param>
    /// <param name="input">The input bytes.</param>
    private FuzzSandbox(string root, string extension, byte[] input)
    {
        Root = root;
        Box = Path.Join(root, "box");
        InputPath = Path.Join(Box, $"input.{extension}");
        ScratchPath = Path.Join(Box, "scratch");
        _input = input;
    }

    /// <summary>Gets the execution folder, which holds only <see cref="Box"/>.</summary>
    public string Root { get; }

    /// <summary>Gets the folder that holds only the input file and the scratch folder.</summary>
    public string Box { get; }

    /// <summary>Gets the absolute path of the input file.</summary>
    public string InputPath { get; }

    /// <summary>Gets the absolute path of the scratch folder, which does not exist before the extraction.</summary>
    public string ScratchPath { get; }

    /// <summary>
    ///     Creates the execution folder and writes the input file.
    /// </summary>
    /// <param name="extension">The extension of the input file, without the dot.</param>
    /// <param name="data">The input bytes.</param>
    /// <returns>The sandbox; dispose it to delete the folder.</returns>
    /// <remarks>Side effect: creates folders and one file under the temporary folder.</remarks>
    public static FuzzSandbox Create(string extension, ReadOnlySpan<byte> data)
    {
        var execution = Interlocked.Increment(ref _executions);
        var root = Path.Join(
            Path.GetTempPath(),
            "docdown-fuzz",
            Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            execution.ToString(System.Globalization.CultureInfo.InvariantCulture));

        // A folder left by an earlier process with the same id is removed so the containment check starts clean
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        var sandbox = new FuzzSandbox(root, extension, data.ToArray());
        Directory.CreateDirectory(sandbox.Box);
        File.WriteAllBytes(sandbox.InputPath, sandbox._input);
        return sandbox;
    }

    /// <summary>
    ///     Checks that an extraction wrote nothing outside the scratch folder and left the input untouched.
    /// </summary>
    /// <param name="result">The result the extraction returned; must not be null.</param>
    /// <exception cref="FuzzCrashException">
    ///     Thrown when a path of the result resolves outside the scratch folder or names no file, when a file or folder
    ///     exists in the execution folder other than the input file and the scratch folder, when the scratch folder holds
    ///     a reparse point, or when the input file changed.
    /// </exception>
    public void AssertContained(ExtractionResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        // The result names the scratch folder it was given
        if (!SamePath(result.ScratchFolder, ScratchPath))
        {
            throw new FuzzCrashException($"The result names the scratch folder '{result.ScratchFolder}', not '{ScratchPath}'");
        }

        // Every path of the result names an existing file inside the scratch folder
        AssertInsideScratch("summary", result.SummaryPath);
        AssertInsideScratch("manifest", result.ManifestPath);
        var relative = new[] { result.ContentPath, result.ReviewCommentsPath }
            .Concat(result.ImagePaths)
            .Concat(result.PagePaths)
            .Concat(result.PartPaths)
            .OfType<string>();
        foreach (var path in relative)
        {
            AssertInsideScratch("artifact", Path.Join(ScratchPath, path));
        }

        // Nothing else exists in the execution folder, and nothing in the scratch folder is a link
        foreach (var entry in new DirectoryInfo(Root).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            var full = entry.FullName;
            var allowed = SamePath(full, Box) || SamePath(full, InputPath) || SamePath(full, ScratchPath) || IsInside(full, ScratchPath);
            if (!allowed)
            {
                throw new FuzzCrashException($"The extraction wrote '{full}' outside the scratch folder '{ScratchPath}'");
            }

            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new FuzzCrashException($"The extraction created the link '{full}'");
            }
        }

        // The input file is unchanged
        if (!File.Exists(InputPath) || !File.ReadAllBytes(InputPath).AsSpan().SequenceEqual(_input))
        {
            throw new FuzzCrashException($"The extraction modified or removed the input file '{InputPath}'");
        }
    }

    /// <summary>
    ///     Deletes the execution folder, best effort.
    /// </summary>
    public void Dispose()
    {
        for (var attempt = 0; attempt < 2 && Directory.Exists(Root); attempt++)
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file still held by the operating system (an indexer or a virus scanner) is not a defect of
                // DocDown; wait briefly and retry once, then leave it in the temporary folder
                Thread.Sleep(50);
            }
        }
    }

    /// <summary>
    ///     Checks that a path of the result names an existing file inside the scratch folder.
    /// </summary>
    /// <param name="what">What the path is, for the message.</param>
    /// <param name="path">The path to check.</param>
    /// <exception cref="FuzzCrashException">Thrown when the path is outside the scratch folder or names no file.</exception>
    private void AssertInsideScratch(string what, string path)
    {
        var full = Path.GetFullPath(path);
        if (!IsInside(full, ScratchPath))
        {
            throw new FuzzCrashException($"The {what} path '{path}' resolves outside the scratch folder '{ScratchPath}'");
        }

        if (!File.Exists(full))
        {
            throw new FuzzCrashException($"The {what} path '{path}' names no file");
        }
    }

    /// <summary>
    ///     Determines whether a path lies strictly inside a folder.
    /// </summary>
    /// <param name="path">The absolute path.</param>
    /// <param name="folder">The absolute folder.</param>
    /// <returns>True when <paramref name="path"/> is below <paramref name="folder"/>.</returns>
    private static bool IsInside(string path, string folder)
    {
        var prefix = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(prefix, PathComparison);
    }

    /// <summary>
    ///     Determines whether two paths name the same location.
    /// </summary>
    /// <param name="left">The first path.</param>
    /// <param name="right">The second path.</param>
    /// <returns>True when both resolve to the same full path.</returns>
    private static bool SamePath(string left, string right) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(left)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(right)),
            PathComparison);

    /// <summary>Gets the comparison of paths on this platform: case-insensitive on Windows, ordinal elsewhere.</summary>
    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
}
