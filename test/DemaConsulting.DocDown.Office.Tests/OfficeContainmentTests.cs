using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Office.Tests.Excel.TestData;
using DemaConsulting.DocDown.Office.Tests.PowerPoint.TestData;
using DemaConsulting.DocDown.Office.Tests.TestData;
using DemaConsulting.DocDown.Office.Tests.Visio.TestData;
using DemaConsulting.DocDown.Office.Tests.Word.TestData;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Office.Tests;

/// <summary>
///     System-level tests proving that a package DocDown cannot read safely is contained by every
///     Office backend: refused with an explanation, or read with a note, never a crash.
/// </summary>
/// <remarks>
///     Each case runs the real engine with every Office backend registered over a document generated
///     at test time, so what is asserted is the outcome a user sees: the result and the files on disk.
///     The fixtures nest a few hundred levels, past the guard's limit but well short of the depth that
///     would exhaust the test thread's stack, so a regression fails an assertion instead of ending the
///     test process.
/// </remarks>
public class OfficeContainmentTests
{
    /// <summary>Gets the ambient test cancellation token.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves a document, workbook, or presentation whose main part nests too deeply is reported as
    ///     unreadable with an explanation naming the nesting, and the output layout is still written.
    /// </summary>
    /// <param name="name">The input file name, whose extension selects the format.</param>
    [Theory]
    [InlineData("nested.docx")]
    [InlineData("nested.xlsx")]
    [InlineData("nested.pptx")]
    public async Task OfficeContainment_DeeplyNestedMainPart_IsUnreadableWithExplanation(string name)
    {
        // Arrange / Act: extract a package whose main part nests past the limit
        using var temp = new TempScratch();
        var bytes = Path.GetExtension(name) switch
        {
            ".docx" => DocxFixtures.DocumentWithNestedTables(100),
            ".xlsx" => XlsxFixtures.DeeplyNestedWorkbookPart(),
            _ => PptxFixtures.DeeplyNestedPresentationPart()
        };
        var (scratch, result) = await ExtractAsync(temp, name, bytes);

        // Assert: unreadable, with a plain explanation of why, and the layout still on disk
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            "main part nests its XML more than 256 levels deep, beyond what DocDown reads safely",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a header, worksheet, or slide that nests too deeply is set aside with a note naming
    ///     its role, while the rest of the document is still produced.
    /// </summary>
    /// <param name="name">The input file name, whose extension selects the format.</param>
    /// <param name="role">The role the note names the set-aside part by.</param>
    /// <param name="keptText">Text from a part that is not set aside, which must still be extracted.</param>
    [Theory]
    [InlineData("deep-header.docx", "header", "Body text survives the header")]
    [InlineData("deep-sheet.xlsx", "worksheet", "Cell on the readable sheet")]
    [InlineData("deep-slide.pptx", "slide", "Body on the readable slide")]
    public async Task OfficeContainment_DeeplyNestedSecondaryPart_IsProducedWithNote(
        string name, string role, string keptText)
    {
        // Arrange / Act: extract a package with one secondary part nested past the limit
        using var temp = new TempScratch();
        var bytes = Path.GetExtension(name) switch
        {
            ".docx" => DocxFixtures.DocumentWithDeeplyNestedHeader(),
            ".xlsx" => XlsxFixtures.DeeplyNestedSheetWorkbook(),
            _ => PptxFixtures.DeckWithDeeplyNestedSlide()
        };
        var (scratch, result) = await ExtractAsync(temp, name, bytes);

        // Assert: produced, with one note naming the part by role and the limit
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(
            result.Notes,
            note => note.Message == $"1 {role} part was not read because its XML nests more than 256 levels deep, "
                + "beyond what DocDown reads safely.");

        // Assert: the readable parts still reached the output
        var allText = string.Concat(
            Directory.GetFiles(scratch, "*.md", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.Contains(keptText, allText, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a document, workbook, or presentation that declares a relationship to a missing part is
    ///     produced with one note, rather than failing as a whole.
    /// </summary>
    /// <param name="name">The input file name, whose extension selects the format.</param>
    /// <param name="keptText">Text that must still be extracted.</param>
    [Theory]
    [InlineData("missing-part.docx", "quick brown fox")]
    [InlineData("missing-part.xlsx", "Coolant Pressure Requirement")]
    [InlineData("missing-part.pptx", "First bullet")]
    public async Task OfficeContainment_RelationshipToMissingPart_IsProducedWithNote(string name, string keptText)
    {
        // Arrange / Act: extract a package whose main part declares a relationship to a missing part
        using var temp = new TempScratch();
        var bytes = Path.GetExtension(name) switch
        {
            ".docx" => DocxFixtures.DocumentWithRelationshipToMissingPart(),
            ".xlsx" => XlsxFixtures.RelationshipToMissingPartWorkbook(),
            _ => PptxFixtures.DeckWithRelationshipToMissingPart()
        };
        var (scratch, result) = await ExtractAsync(temp, name, bytes);

        // Assert: produced, with one plain note, and the content still extracted
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(
            result.Notes,
            note => note.Message == "1 relationship in the package points to a part that is missing, so that item was skipped.");
        var allText = string.Concat(
            Directory.GetFiles(scratch, "*.md", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.Contains(keptText, allText, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a document, workbook, or presentation carrying a document type declaration is reported
    ///     as unreadable with an explanation that says it contains a DTD, which DocDown refuses for
    ///     safety, rather than the parser's advice on how to enable DTDs.
    /// </summary>
    /// <param name="name">The input file name, whose extension selects the format.</param>
    /// <param name="noun">The noun the explanation uses for the document.</param>
    [Theory]
    [InlineData("dtd.docx", "document")]
    [InlineData("dtd.xlsx", "workbook")]
    [InlineData("dtd.pptx", "presentation")]
    public async Task OfficeContainment_DocumentWithDtd_IsUnreadableWithDtdExplanation(string name, string noun)
    {
        // Arrange / Act: extract a package whose main part opens with a DTD
        using var temp = new TempScratch();
        var bytes = Path.GetExtension(name) switch
        {
            ".docx" => DocxFixtures.DocumentWithDtd(),
            ".xlsx" => XlsxFixtures.WorkbookWithDtd(),
            _ => PptxFixtures.DeckWithDtd()
        };
        var (scratch, result) = await ExtractAsync(temp, name, bytes);

        // Assert: unreadable, explained as a DTD refusal, never as a setting to change
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            $"The {noun} contains a DTD (a document type declaration). DocDown refuses DTDs for safety",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        Assert.DoesNotContain("DtdProcessing", result.Failure.Explanation, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a DTD anywhere in a package is refused before anything parses it: in a part no reader
    ///     loads, in a part nested too deeply to read, in a chart part the Excel reader parses itself, and
    ///     in a Visio page, core properties part, or relationship entry. Each document is reported as
    ///     unreadable with the DTD explanation, and the text the DTD's entity defines reaches no output.
    /// </summary>
    /// <param name="name">The input file name, whose extension selects the format.</param>
    /// <param name="noun">The noun the explanation uses for the document.</param>
    [Theory]
    [InlineData("web-settings-dtd.docx", "document")]
    [InlineData("deep-header-dtd.docx", "document")]
    [InlineData("chart-dtd.xlsx", "workbook")]
    [InlineData("page-dtd.vsdx", "drawing")]
    [InlineData("core-dtd.vsdx", "drawing")]
    [InlineData("rels-dtd.vsdx", "drawing")]
    public async Task OfficeContainment_DtdAnywhereInPackage_IsUnreadableWithDtdExplanation(string name, string noun)
    {
        // Arrange / Act: extract a package that carries a DTD in the entry the name describes
        using var temp = new TempScratch();
        var bytes = name switch
        {
            "web-settings-dtd.docx" => DocxFixtures.DocumentWithDtdInWebSettings(),
            "deep-header-dtd.docx" => DocxFixtures.DocumentWithDtdInDeeplyNestedHeader(),
            "chart-dtd.xlsx" => XlsxFixtures.ChartWorkbookWithDtd(),
            "page-dtd.vsdx" => VsdxFixtures.PageWithDtd(),
            "core-dtd.vsdx" => VsdxFixtures.CorePropertiesWithDtd(),
            _ => VsdxFixtures.RelationshipsWithDtd()
        };
        var (scratch, result) = await ExtractAsync(temp, name, bytes);

        // Assert: unreadable, explained as a DTD refusal, never as a setting to change
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            $"The {noun} contains a DTD (a document type declaration). DocDown refuses DTDs for safety",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        Assert.DoesNotContain("DtdProcessing", result.Failure.Explanation, StringComparison.Ordinal);

        // Assert: the entity was never expanded, so its text is in no file, file name, note, or explanation
        AssertEntityNeverExpanded(scratch, result);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a failure that has nothing to do with a DTD (a main part nested too deeply, or a
    ///     package that is not a readable container) is never explained as a DTD refusal.
    /// </summary>
    /// <param name="name">The input file name, whose extension selects the format.</param>
    [Theory]
    [InlineData("nested.docx")]
    [InlineData("nested.pptx")]
    [InlineData("corrupt.xlsx")]
    public async Task OfficeContainment_FailureWithoutDtd_IsNotExplainedAsDtd(string name)
    {
        // Arrange / Act: extract a package that fails for a reason other than a DTD
        using var temp = new TempScratch();
        var bytes = name switch
        {
            "nested.docx" => DocxFixtures.DocumentWithNestedTables(100),
            "nested.pptx" => PptxFixtures.DeeplyNestedPresentationPart(),
            _ => XlsxFixtures.TwoSheetWorkbook()[..200]
        };
        var (scratch, result) = await ExtractAsync(temp, name, bytes);

        // Assert: unreadable, with an explanation that does not claim a DTD
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.DoesNotContain("DTD", result.Failure.Explanation, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a workbook whose worksheet decompresses to more than 256 MiB of XML, the shape of a
    ///     decompression bomb, is reported as unreadable with an explanation naming the size cap, before
    ///     the Open XML SDK materializes the sheet.
    /// </summary>
    [Fact]
    public async Task OfficeContainment_OversizedWorksheet_IsUnreadableWithExplanation()
    {
        // Arrange / Act: extract a small workbook whose first worksheet holds more than 256 MiB of cells
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "oversized.xlsx", XlsxFixtures.OversizedSheetWorkbook());

        // Assert: unreadable, with a plain explanation naming the cap
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            "A worksheet of the workbook decompresses to more than 256 MiB of XML, beyond what DocDown reads safely",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a part other than the main part or a worksheet that decompresses to more than 256 MiB of
    ///     XML is set aside with a note naming its role, while the rest of the workbook is still produced.
    /// </summary>
    [Fact]
    public async Task OfficeContainment_OversizedSecondaryPart_IsProducedWithNote()
    {
        // Arrange / Act: extract a workbook whose comments part holds more than 256 MiB of comments
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "oversized-comments.xlsx", XlsxFixtures.OversizedCommentsWorkbook());

        // Assert: produced, with one note naming the comments part by role and the cap
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        Assert.Contains(
            result.Notes,
            note => note.Message == "1 comments part was not read because its XML decompresses to more than 256 MiB, "
                + "beyond what DocDown reads safely.");

        // Assert: the worksheet's cell still reached the output, and no filler comment did
        var allText = string.Concat(
            Directory.GetFiles(scratch, "*.md", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.Contains("40 psi", allText, StringComparison.Ordinal);
        Assert.DoesNotContain("Oversized comment filler", allText, StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a document whose package lists more than 100,000 Zip entries is reported as unreadable
    ///     with an explanation naming the entry limit, before any entry is read.
    /// </summary>
    /// <remarks>
    ///     The pull-request review's shape of unbounded work: a small file listing very many tiny entries
    ///     stays under every byte cap, so only a count of entries bounds the work of reading it.
    /// </remarks>
    [Fact]
    public async Task OfficeContainment_PackageWithTooManyEntries_IsUnreadableWithExplanation()
    {
        // Arrange: a clean document with enough empty entries added to list one more than the limit
        var package = DocumentWithEntryCount(100_001);

        // Act: extract it
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "many-entries.docx", package);

        // Assert: unreadable, with a plain explanation naming the entry limit
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            "The document's package declares more than 100,000 entries, beyond what DocDown reads safely",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a document whose end-of-central-directory record declares fewer entries than its package
    ///     holds is reported as unreadable, without an exception escaping the extraction.
    /// </summary>
    /// <remarks>
    ///     The Zip reader refuses to list more entries than declared, so neither the guard's scan nor the
    ///     package reader ever reaches the entries past the declared count; the extraction turns that into
    ///     its ordinary unreadable result.
    /// </remarks>
    [Fact]
    public async Task OfficeContainment_PackageDeclaringFewerEntriesThanItHolds_IsUnreadable()
    {
        // Arrange: a clean document whose record declares a single entry
        var package = DocumentDeclaringEntryCount(1);

        // Act: extract it
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "understated-count.docx", package);

        // Assert: unreadable, with a failure explanation, and the output layout still present
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Proves a document whose parts together hold more than the prolog budget of whitespace before
    ///     their first elements is reported as unreadable with an explanation naming that budget.
    /// </summary>
    /// <remarks>
    ///     The pull-request review's shape of unbounded work: each part's padding stays within the 1 MiB
    ///     per-part bound, so only a budget across all parts bounds the decompression the DTD check does.
    ///     130 parts of almost 1 MiB each is just over the 128 MiB budget.
    /// </remarks>
    [Fact]
    public async Task OfficeContainment_PackageWithManyLongPrologs_IsUnreadableWithExplanation()
    {
        // Arrange: a clean document with 130 entries that each start with almost 1 MiB of whitespace
        var package = DocumentWithLongPrologEntries(130, (1024 * 1024) - 16);

        // Act: extract it
        using var temp = new TempScratch();
        var (scratch, result) = await ExtractAsync(temp, "long-prologs.docx", package);

        // Assert: unreadable, with a plain explanation naming the prolog budget
        Assert.Equal(ExtractionOutcome.Unreadable, result.Outcome);
        Assert.NotNull(result.Failure);
        Assert.Contains(
            "Reaching the first elements of the document's parts takes more than 128 MiB of reading in total",
            result.Failure.Explanation,
            StringComparison.Ordinal);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>
    ///     Builds a clean document with extra entries whose content is whitespace followed by one element.
    /// </summary>
    /// <param name="entryCount">The number of extra entries.</param>
    /// <param name="whitespace">The number of space characters before each entry's element.</param>
    /// <returns>The document bytes.</returns>
    private static byte[] DocumentWithLongPrologEntries(int entryCount, int whitespace)
    {
        var padding = Encoding.ASCII.GetBytes(new string(' ', whitespace));
        using var output = new MemoryStream();
        output.Write(DocxFixtures.CleanDocument());
        using (var archive = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true))
        {
            for (var index = 0; index < entryCount; index++)
            {
                using var entry = archive.CreateEntry(
                    $"padding/{index.ToString("x", CultureInfo.InvariantCulture)}.xml", CompressionLevel.Fastest).Open();
                entry.Write(padding);
                entry.Write("<r/>"u8);
            }
        }

        return output.ToArray();
    }

    /// <summary>
    ///     Builds a clean document whose end-of-central-directory record declares the given entry count.
    /// </summary>
    /// <param name="declared">The entry count to declare, on this disk and in total.</param>
    /// <returns>The document bytes; its entries and directory are unchanged.</returns>
    private static byte[] DocumentDeclaringEntryCount(ushort declared)
    {
        var package = DocxFixtures.CleanDocument().ToArray();
        var record = package.Length - 22;
        Assert.Equal(0x06054b50u, BinaryPrimitives.ReadUInt32LittleEndian(package.AsSpan(record)));
        BinaryPrimitives.WriteUInt16LittleEndian(package.AsSpan(record + 8), declared);
        BinaryPrimitives.WriteUInt16LittleEndian(package.AsSpan(record + 10), declared);
        return package;
    }

    /// <summary>
    ///     Builds a clean document whose package lists the given number of Zip entries, the extra ones empty.
    /// </summary>
    /// <param name="entryCount">The number of entries the package lists; at least the clean document's own.</param>
    /// <returns>The document bytes.</returns>
    private static byte[] DocumentWithEntryCount(int entryCount)
    {
        using var output = new MemoryStream();
        output.Write(DocxFixtures.CleanDocument());
        using (var archive = new ZipArchive(output, ZipArchiveMode.Update, leaveOpen: true))
        {
            for (var index = archive.Entries.Count; index < entryCount; index++)
            {
                archive.CreateEntry($"filler/{index.ToString("x", CultureInfo.InvariantCulture)}", CompressionLevel.NoCompression);
            }
        }

        return output.ToArray();
    }

    /// <summary>
    ///     Asserts that the text a fixture's DTD entity defines reached no part of an extraction's output.
    /// </summary>
    /// <param name="scratch">The output folder.</param>
    /// <param name="result">The extraction result.</param>
    /// <remarks>
    ///     Checks every file's content and every file and folder name under the output folder, which
    ///     covers <c>content.md</c>, <c>summary.txt</c>, <c>manifest.json</c>, and <c>metadata.json</c>,
    ///     and the result's notes and failure explanation.
    /// </remarks>
    private static void AssertEntityNeverExpanded(string scratch, ExtractionResult result)
    {
        const string expansion = OfficePackageEditor.EntityExpansionText;
        foreach (var path in Directory.GetFileSystemEntries(scratch, "*", SearchOption.AllDirectories))
        {
            Assert.DoesNotContain(expansion, Path.GetRelativePath(scratch, path), StringComparison.Ordinal);
            if (File.Exists(path))
            {
                Assert.DoesNotContain(expansion, File.ReadAllText(path), StringComparison.Ordinal);
            }
        }

        Assert.DoesNotContain(result.Notes, note => note.Message.Contains(expansion, StringComparison.Ordinal));
        Assert.DoesNotContain(expansion, result.Failure?.Explanation ?? string.Empty, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Extracts a fixture through an engine carrying every Office backend.
    /// </summary>
    /// <param name="temp">The temporary folder that holds the input and the output.</param>
    /// <param name="name">The input file name.</param>
    /// <param name="bytes">The input bytes.</param>
    /// <returns>The output folder and the extraction result.</returns>
    private static async Task<(string Folder, ExtractionResult Result)> ExtractAsync(
        TempScratch temp, string name, byte[] bytes)
    {
        var engine = new DocDownBuilder().AddOffice().Build();
        var input = Path.Join(temp.Path, name);
        await File.WriteAllBytesAsync(input, bytes, Ct);
        var scratch = Path.Join(temp.Path, "out");
        var result = await engine.ExtractAsync(DocumentSource.FromFile(input), scratch, new ExtractionOptions(), Ct);
        return (scratch, result);
    }
}
