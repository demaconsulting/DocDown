using System.Collections.Concurrent;
using System.Globalization;
using DemaConsulting.DocDown.Core;

namespace DemaConsulting.DocDown.Fuzz.Targets;

/// <summary>
///     A private folder for one execution of a document target: the input file and the scratch folder, checked for
///     containment after the extraction and deleted afterwards.
/// </summary>
/// <remarks>
///     <para>
///         The layout is <c>{temp}/docdown-fuzz/{process id}/{execution}/box/input.{extension}</c> and
///         <c>.../box/scratch/</c>, the scratch folder not yet existing when the extraction starts. The whole
///         per-process folder belongs to the harness, so the containment check lists all of it: an output written
///         through <c>..</c> up to three levels out of the scratch folder, or into any folder of the process other than
///         a live execution, is found, and every output path the result reports must resolve inside the scratch
///         folder.
///     </para>
///     <para>
///         That is the whole of what the harness observes. It does not watch the rest of the file system: a write to
///         any other absolute path (outside the per-process folder and not reported in the result) is not detected
///         here. Writes elsewhere are guarded by the path-containment design of DocDown itself (every output goes
///         through <see cref="ExtractionSink"/> and <see cref="ScratchFolder"/>, which reject a path that escapes the
///         scratch folder) and by the unit tests of those types, not by this harness.
///     </para>
///     <para>
///         The per-process folder is removed when the type is first used (a folder left by an earlier process with
///         the same id) and when the process exits normally. An instance is not thread-safe; one instance per
///         execution. Several executions may run at once in one process (the replay tests), so the execution
///         folders of the other live sandboxes are not reported. Deletion is best effort (one retry): a file still
///         locked by the operating system is not a defect of DocDown, and a folder that cannot be deleted is
///         remembered and not reported later.
///     </para>
/// </remarks>
internal sealed class FuzzSandbox : IDisposable
{
    /// <summary>The per-process folder, <c>{temp}/docdown-fuzz/{process id}</c>, which holds every execution folder.</summary>
    private static readonly string ProcessRoot = Path.Join(
        Path.GetTempPath(), "docdown-fuzz", Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

    /// <summary>
    ///     The execution folders that the containment check of another execution must not report: those of live
    ///     sandboxes, and those that could not be deleted.
    /// </summary>
    private static readonly ConcurrentDictionary<string, bool> KnownRoots = new(PathComparer);

    /// <summary>The number of executions of this process, used to name each execution folder.</summary>
    private static long _executions;

    /// <summary>The input bytes, kept to prove the extraction did not modify the input file.</summary>
    private readonly byte[] _input;

    /// <summary>
    ///     Removes a per-process folder left by an earlier process with the same id, and arranges for the folder to
    ///     be removed when this process exits normally.
    /// </summary>
    /// <remarks>Side effect: deletes a folder under the temporary folder, best effort.</remarks>
    static FuzzSandbox()
    {
        DeleteBestEffort(ProcessRoot);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteBestEffort(ProcessRoot);
    }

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
        var root = Path.Join(ProcessRoot, execution.ToString(CultureInfo.InvariantCulture));

        // The folder is registered before it exists, so a concurrent containment check never reports it
        KnownRoots[root] = true;
        var sandbox = new FuzzSandbox(root, extension, data.ToArray());
        Directory.CreateDirectory(sandbox.Box);
        File.WriteAllBytes(sandbox.InputPath, sandbox._input);
        return sandbox;
    }

    /// <summary>
    ///     Checks that an extraction wrote nothing outside the scratch folder within the per-process folder, that every
    ///     output path the result reports lies inside the scratch folder, and that the input is untouched.
    /// </summary>
    /// <remarks>
    ///     A write to an absolute path outside the per-process folder that the result does not report is not observed;
    ///     see the remarks of the class.
    /// </remarks>
    /// <param name="result">The result the extraction returned; must not be null.</param>
    /// <exception cref="FuzzCrashException">
    ///     Thrown when a path of the result resolves outside the scratch folder or names no file, when a file or folder
    ///     exists in the per-process folder other than the input file, the scratch folder, and the folders of other live
    ///     executions, when the scratch folder holds a reparse point, or when the input file changed.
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

        // Nothing else exists in the per-process folder: every entry is this execution's folder or a known one. Only
        // this folder is listed; writes anywhere else are guarded by DocDown's own path containment, not here
        foreach (var entry in new DirectoryInfo(ProcessRoot).EnumerateFileSystemInfos())
        {
            var isOther = !SamePath(entry.FullName, Root) && KnownRoots.ContainsKey(entry.FullName) && entry is DirectoryInfo;
            if (!SamePath(entry.FullName, Root) && !isOther)
            {
                throw new FuzzCrashException($"The extraction wrote '{entry.FullName}' outside the scratch folder '{ScratchPath}'");
            }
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
        // A folder that cannot be deleted stays known, so a later containment check does not report it
        if (DeleteBestEffort(Root))
        {
            KnownRoots.TryRemove(Root, out _);
        }
    }

    /// <summary>
    ///     Deletes a folder, retrying once.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>True when the folder no longer exists.</returns>
    private static bool DeleteBestEffort(string folder)
    {
        for (var attempt = 0; attempt < 2 && Directory.Exists(folder); attempt++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file still held by the operating system (an indexer or a virus scanner) is not a defect of
                // DocDown; wait briefly and retry once, then leave it in the temporary folder
                Thread.Sleep(50);
            }
        }

        return !Directory.Exists(folder);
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

    /// <summary>Gets the comparer of paths on this platform, matching <see cref="PathComparison"/>.</summary>
    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
