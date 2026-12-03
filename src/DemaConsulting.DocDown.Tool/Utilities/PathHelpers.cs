namespace DemaConsulting.DocDown.Tool.Utilities;

/// <summary>
///     File-system path helpers shared by every unit of the tool that writes an output file.
/// </summary>
/// <remarks>
///     The tool writes two output files of its own, the <c>--log</c> file and the <c>--results</c>
///     file, from two different subsystems. Keeping the folder handling for both in one place means a
///     missing folder is created the same way for every output, and a folder that cannot be created
///     fails the same way. All members are static, stateless, and thread-safe.
/// </remarks>
internal static class PathHelpers
{
    /// <summary>
    ///     Creates the folder that will hold an output file, when that folder does not exist.
    /// </summary>
    /// <param name="filePath">
    ///     Path of the output file (absolute or relative to the current directory). Must not be null,
    ///     empty, or only white space. A bare file name refers to the current folder, which already exists.
    /// </param>
    /// <remarks>
    ///     Every output path the tool writes (the log file and the results file) goes through this
    ///     helper first, so writing into a folder that does not exist yet works the way users expect
    ///     instead of failing. Creates all missing folders on the path; an existing folder and its
    ///     contents are left as they are, and the file itself is not created. Performs file-system I/O.
    ///     Not safe against a concurrent delete of the same folder.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="filePath"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    ///     Thrown when <paramref name="filePath"/> is empty, only white space, or not a valid path.
    /// </exception>
    /// <exception cref="IOException">
    ///     Thrown when the folder cannot be created, for example because a file has the folder's name.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the caller may not create the folder.</exception>
    /// <exception cref="NotSupportedException">Thrown when the path has a format the platform does not support.</exception>
    internal static void CreateParentDirectory(string filePath)
    {
        // Validate input: an empty or blank file name names no file, so it has no folder to create
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        // Find the folder of the file; only a root path has none
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        // Create every missing folder on the path (no effect when the folder exists)
        Directory.CreateDirectory(directory);
    }
}
