using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.DocDown.Tool.Utilities;

namespace DemaConsulting.DocDown.Tool.Tests.Utilities;

/// <summary>
///     Unit tests for the <c>PathHelpers</c> unit: creating the missing folder of an output file.
/// </summary>
public class PathHelpersTests
{
    /// <summary>Proves every missing folder of an output file path is created, and the file is not.</summary>
    [Fact]
    public void PathHelpers_CreateParentDirectory_MissingFolder_CreatesFolder()
    {
        // Arrange: a file path two folder levels below a folder that does not exist
        using var temp = new TempScratch();
        var filePath = Path.Join(temp.Path, "missing", "sub", "output.log");

        // Act: create the folder of the file
        PathHelpers.CreateParentDirectory(filePath);

        // Assert: the folder exists and the file itself was not created
        Assert.True(Directory.Exists(Path.Join(temp.Path, "missing", "sub")));
        Assert.False(File.Exists(filePath));
    }

    /// <summary>Proves an existing folder and the files in it are left as they are.</summary>
    [Fact]
    public void PathHelpers_CreateParentDirectory_ExistingFolder_KeepsContents()
    {
        // Arrange: an existing folder that already holds a file
        using var temp = new TempScratch();
        var existingFile = temp.CreateFile("existing.txt", "keep");

        // Act: ask for the folder of a new file in the same folder
        PathHelpers.CreateParentDirectory(Path.Join(temp.Path, "output.log"));

        // Assert: the existing file is unchanged
        Assert.Equal("keep", File.ReadAllText(existingFile));
    }

    /// <summary>Proves a folder that cannot be created, because a file has its name, raises an I/O error.</summary>
    [Fact]
    public void PathHelpers_CreateParentDirectory_FolderIsFile_ThrowsIOException()
    {
        // Arrange: a file that stands where the folder of the output file must be
        using var temp = new TempScratch();
        var blocker = temp.CreateFile("blocker.txt", "not a folder");

        // Act / Assert: the folder cannot be created
        Assert.ThrowsAny<IOException>(() => PathHelpers.CreateParentDirectory(Path.Join(blocker, "sub", "output.log")));
    }

    /// <summary>Proves a null path is rejected.</summary>
    [Fact]
    public void PathHelpers_CreateParentDirectory_NullPath_ThrowsArgumentNullException()
    {
        // Act / Assert: a null path throws ArgumentNullException
        Assert.Throws<ArgumentNullException>(() => PathHelpers.CreateParentDirectory(null!));
    }

    /// <summary>Proves an empty or blank path, which names no file, is rejected.</summary>
    /// <param name="filePath">The empty or blank path.</param>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void PathHelpers_CreateParentDirectory_EmptyPath_ThrowsArgumentException(string filePath)
    {
        // Act / Assert: an empty or blank path throws ArgumentException
        Assert.Throws<ArgumentException>(() => PathHelpers.CreateParentDirectory(filePath));
    }
}
