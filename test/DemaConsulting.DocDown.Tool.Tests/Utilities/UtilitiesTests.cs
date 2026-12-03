using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.DocDown.Tool.Utilities;

namespace DemaConsulting.DocDown.Tool.Tests.Utilities;

/// <summary>
///     Subsystem tests for the Utilities subsystem: preparing the folder of an output file and then
///     writing the file, the way the tool's output-writing units use it.
/// </summary>
public class UtilitiesTests
{
    /// <summary>Proves an output file can be written into a folder that did not exist before.</summary>
    [Fact]
    public void Utilities_OutputFileWorkflow_MissingFolder_CreatesFolderForFile()
    {
        // Arrange: an output path below folders that do not exist
        using var temp = new TempScratch();
        var outputFile = Path.Join(temp.Path, "reports", "nested", "result.txt");

        // Act: create the folder of the output file, then write the file
        PathHelpers.CreateParentDirectory(outputFile);
        File.WriteAllText(outputFile, "result");

        // Assert: the file was written into the new folder
        Assert.Equal("result", File.ReadAllText(outputFile));
    }

    /// <summary>Proves a folder that cannot be created surfaces as an I/O error the caller can report.</summary>
    [Fact]
    public void Utilities_OutputFileWorkflow_FolderIsFile_ThrowsIOException()
    {
        // Arrange: an existing file stands where the folder of the output file must be
        using var temp = new TempScratch();
        var blocker = temp.CreateFile("blocker.txt", "not a folder");
        var outputFile = Path.Join(blocker, "sub", "result.txt");

        // Act / Assert: preparing the folder fails with an I/O error before any file is written
        Assert.ThrowsAny<IOException>(() => PathHelpers.CreateParentDirectory(outputFile));
        Assert.False(File.Exists(outputFile));
    }
}
