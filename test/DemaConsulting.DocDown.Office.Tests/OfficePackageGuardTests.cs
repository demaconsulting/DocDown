using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.IO.Packaging;
using System.Text;
using DemaConsulting.DocDown.Office.Tests.Excel.TestData;
using DemaConsulting.DocDown.Office.Tests.TestData;
using DemaConsulting.DocDown.Office.Tests.Visio.TestData;
using DemaConsulting.DocDown.Office.Tests.Word.TestData;

namespace DemaConsulting.DocDown.Office.Tests;

/// <summary>
///     Unit tests for <see cref="OfficePackageGuard"/>, inspecting packages synthesized at test time.
/// </summary>
/// <remarks>
///     The guard's only collaborators are <c>System.IO.Packaging</c> and <c>System.IO.Compression</c>,
///     documented dependencies, which the tests also use to inspect a rewritten package. No Open XML
///     SDK reader is involved, so each test observes exactly what the guard hands on. The size-cap
///     tests pass small caps through the guard's internal overload, so a few kilobytes stand for the
///     hundreds of megabytes the production caps allow.
/// </remarks>
public class OfficePackageGuardTests
{
    /// <summary>The WordprocessingML namespace, for parts the tests write as raw XML.</summary>
    private const string WordNamespace = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>
    ///     Proves an ordinary package is returned byte-for-byte with no notes, so documents that need no
    ///     protection read exactly as before.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_ShallowPackage_ReturnsPackageUnchangedWithoutNotes()
    {
        // Arrange: an ordinary document with a header, a table, and an image
        var package = DocxFixtures.CleanDocument();

        // Act: prepare it
        var prepared = OfficePackageGuard.Prepare(package, "document");

        // Assert: the very same bytes come back with nothing to report
        Assert.Same(package, prepared.Buffer);
        Assert.Empty(prepared.Notes);
    }

    /// <summary>
    ///     Proves a main part and a secondary part nested exactly at the limit are both kept, so the
    ///     boundary is inclusive.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_PartAtDepthLimit_IsKept()
    {
        // Arrange: one document whose body, and one whose header, nests exactly to the limit
        var deepBody = DocxFixtures.DocumentWithBodyDepth(OfficePackageGuard.MaxElementDepth);
        var deepHeader = DocxFixtures.DocumentWithHeaderDepth(OfficePackageGuard.MaxElementDepth);

        // Act: prepare both
        var preparedBody = OfficePackageGuard.Prepare(deepBody, "document");
        var preparedHeader = OfficePackageGuard.Prepare(deepHeader, "document");

        // Assert: neither is changed nor reported
        Assert.Same(deepBody, preparedBody.Buffer);
        Assert.Empty(preparedBody.Notes);
        Assert.Same(deepHeader, preparedHeader.Buffer);
        Assert.Empty(preparedHeader.Notes);
    }

    /// <summary>
    ///     Proves a secondary part one level past the limit is emptied in a rewritten copy and reported
    ///     by its role, never by its part name.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_SecondaryPartBeyondDepthLimit_BlanksPartAndReturnsRoleNote()
    {
        // Arrange: a document whose header nests one level past the limit
        var package = DocxFixtures.DocumentWithHeaderDepth(OfficePackageGuard.MaxElementDepth + 1);

        // Act: prepare it
        var prepared = OfficePackageGuard.Prepare(package, "document");

        // Assert: one note names the header by role and states the limit, without the part name
        var note = Assert.Single(prepared.Notes);
        Assert.Equal(
            "1 header part was not read because its XML nests more than 256 levels deep, beyond what DocDown reads safely.",
            note);
        Assert.DoesNotContain(".xml", note, StringComparison.Ordinal);

        // Assert: the rewritten header holds only its empty root, and the copy needs no further change
        Assert.NotSame(package, prepared.Buffer);
        Assert.Equal("<w:hdr", ReadHeaderXml(BytesOf(prepared))[..6]);
        Assert.DoesNotContain("<d:n", ReadHeaderXml(BytesOf(prepared)), StringComparison.Ordinal);
        var again = OfficePackageGuard.Prepare(BytesOf(prepared), "document");
        Assert.Empty(again.Notes);
    }

    /// <summary>
    ///     Proves a main part one level past the limit refuses the whole package with an explanation
    ///     that names the document noun and the limit.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_MainPartBeyondDepthLimit_ThrowsInvalidDataException()
    {
        // Arrange: a document whose main part nests one level past the limit
        var package = DocxFixtures.DocumentWithBodyDepth(OfficePackageGuard.MaxElementDepth + 1);

        // Act: prepare it
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.Prepare(package, "workbook"));

        // Assert: the explanation is plain and names the limit
        Assert.Equal(
            "The workbook's main part nests its XML more than 256 levels deep, beyond what DocDown reads safely, "
            + "so the workbook cannot be read.",
            exception.Message);
    }

    /// <summary>
    ///     Proves bytes that are not a package at all are handed on unchanged, so the SDK reports its
    ///     usual error rather than one the guard invented.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_NonPackageBytes_ReturnsPackageUnchanged()
    {
        // Arrange: bytes that are not a Zip package
        var package = "This is not a package."u8.ToArray();

        // Act: prepare them
        var prepared = OfficePackageGuard.Prepare(package, "document");

        // Assert: the very same bytes come back with nothing to report
        Assert.Same(package, prepared.Buffer);
        Assert.Empty(prepared.Notes);
    }

    /// <summary>
    ///     Proves a relationship to a part the package does not contain is removed in a rewritten copy and
    ///     reported in one note that names neither the part nor the relationship type.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_RelationshipToMissingPart_RemovesItAndReturnsNote()
    {
        // Arrange: an ordinary document whose main part declares an image relationship to a missing part
        var package = DocxFixtures.DocumentWithRelationshipToMissingPart();

        // Act: prepare it
        var prepared = OfficePackageGuard.Prepare(package, "document");

        // Assert: one plain note, naming no part path
        var note = Assert.Single(prepared.Notes);
        Assert.Equal(
            "1 relationship in the package points to a part that is missing, so that item was skipped.",
            note);
        Assert.DoesNotContain("missing.png", note, StringComparison.Ordinal);

        // Assert: the dangling relationship is gone from the copy, and the copy needs no further change
        Assert.DoesNotContain(MainPartRelationshipTargets(BytesOf(prepared)), target => target.EndsWith("missing.png", StringComparison.Ordinal));
        Assert.Contains(MainPartRelationshipTargets(package), target => target.EndsWith("missing.png", StringComparison.Ordinal));
        Assert.Empty(OfficePackageGuard.Prepare(BytesOf(prepared), "document").Notes);
    }

    /// <summary>
    ///     Proves an external relationship, whose target is never a part of the package, is left alone.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_ExternalRelationship_IsKept()
    {
        // Arrange: an ordinary document whose main part declares an external hyperlink
        var package = DocxFixtures.DocumentWithExternalRelationship();

        // Act: prepare it
        var prepared = OfficePackageGuard.Prepare(package, "document");

        // Assert: the very same bytes come back with nothing to report
        Assert.Same(package, prepared.Buffer);
        Assert.Empty(prepared.Notes);
    }

    /// <summary>
    ///     Proves a package with a document type declaration in one of its parts is identified as
    ///     carrying a DTD.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ContainsDtd_PartWithDoctype_ReturnsTrue()
    {
        // Arrange: a document whose main part opens with a DTD
        var package = DocxFixtures.DocumentWithDtd();

        // Act: look for a DTD
        var found = OfficePackageGuard.ContainsDtd(package);

        // Assert: it is found
        Assert.True(found);
    }

    /// <summary>
    ///     Proves an ordinary package, and bytes that are not a package, are not identified as carrying
    ///     a DTD, so another fault is never mislabeled as a DTD refusal.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ContainsDtd_NoDoctype_ReturnsFalse()
    {
        // Arrange: an ordinary document and bytes that are not a package
        var ordinary = DocxFixtures.CleanDocument();
        var notPackage = "This is not a package."u8.ToArray();

        // Act: look for a DTD in each
        var foundInOrdinary = OfficePackageGuard.ContainsDtd(ordinary);
        var foundInNotPackage = OfficePackageGuard.ContainsDtd(notPackage);

        // Assert: none is found
        Assert.False(foundInOrdinary);
        Assert.False(foundInNotPackage);
    }

    /// <summary>
    ///     Proves a DTD is found wherever a package's XML carries one: in a part no reader loads, in the
    ///     package relationships entry, and in the content types entry.
    /// </summary>
    /// <param name="where">Which entry carries the DTD.</param>
    [Theory]
    [InlineData("web settings")]
    [InlineData("relationships")]
    [InlineData("content types")]
    public void OfficePackageGuard_ContainsDtd_DtdInAnyEntry_ReturnsTrue(string where)
    {
        // Arrange: an ordinary document with a DTD added to the named entry
        var package = where switch
        {
            "web settings" => DocxFixtures.DocumentWithDtdInWebSettings(),
            "relationships" => OfficePackageEditor.TransformEntry(DocxFixtures.CleanDocument(), "_rels/.rels", OfficePackageEditor.WithDtd),
            _ => OfficePackageEditor.TransformEntry(DocxFixtures.CleanDocument(), "[Content_Types].xml", OfficePackageEditor.WithDtd)
        };

        // Act: look for a DTD
        var found = OfficePackageGuard.ContainsDtd(package);

        // Assert: it is found
        Assert.True(found);
    }

    /// <summary>
    ///     Proves an entry is recognized as XML by its content, whatever its encoding or name, and its DTD
    ///     found even after a byte order mark, an XML declaration, a comment, and a processing
    ///     instruction, and even when the root element refers to the DTD's entity in an attribute.
    /// </summary>
    /// <param name="encodingName">The entry's encoding: <c>utf-8</c>, <c>utf-8-bom</c>, <c>utf-16le</c>, <c>utf-16be</c>, or <c>utf-32le</c>.</param>
    [Theory]
    [InlineData("utf-8")]
    [InlineData("utf-8-bom")]
    [InlineData("utf-16le")]
    [InlineData("utf-16be")]
    [InlineData("utf-32le")]
    public void OfficePackageGuard_ContainsDtd_EncodedEntryWithPrologBeforeDtd_ReturnsTrue(string encodingName)
    {
        // Arrange: a Zip entry with an extension no rule would treat as XML, encoded as named
        var encoding = encodingName switch
        {
            "utf-8" => (Encoding)new UTF8Encoding(false),
            "utf-8-bom" => new UTF8Encoding(true),
            "utf-16le" => new UnicodeEncoding(false, true),
            "utf-16be" => new UnicodeEncoding(true, true),
            _ => new UTF32Encoding(false, true)
        };
        var xml = "<?xml version=\"1.0\"?>\n<!-- a comment -- with dashes -->\n<?tool setting?>\n"
            + "<!DOCTYPE r [<!ENTITY e \"expanded\">]><r a=\"&e;\">&e;</r>";
        var package = ZipWithEntry("custom/data.bin", [.. encoding.GetPreamble(), .. encoding.GetBytes(xml)]);

        // Act: look for a DTD
        var found = OfficePackageGuard.ContainsDtd(package);

        // Assert: it is found
        Assert.True(found);
    }

    /// <summary>
    ///     Proves text that only resembles a DTD is not taken for one: a declaration inside a comment, a
    ///     declaration after the root element starts, and a binary entry that merely contains the text.
    /// </summary>
    /// <param name="content">The entry's text.</param>
    [Theory]
    [InlineData("<!-- <!DOCTYPE r> --><r/>")]
    [InlineData("<r>&lt;!DOCTYPE r&gt;</r>")]
    [InlineData("\u0089PNG binary data <!DOCTYPE r>")]
    public void OfficePackageGuard_ContainsDtd_DoctypeTextOutsideProlog_ReturnsFalse(string content)
    {
        // Arrange: a Zip entry holding the text
        var package = ZipWithEntry("word/document.xml", Encoding.UTF8.GetBytes(content));

        // Act: look for a DTD
        var found = OfficePackageGuard.ContainsDtd(package);

        // Assert: none is found
        Assert.False(found);
    }

    /// <summary>
    ///     Proves a DTD refuses the package before anything parses it, even in a part no reader loads and
    ///     in a part nested too deeply, which would otherwise only be set aside.
    /// </summary>
    /// <param name="where">Which part carries the DTD.</param>
    [Theory]
    [InlineData("web settings")]
    [InlineData("deep header")]
    public void OfficePackageGuard_Prepare_DtdInAnyPart_ThrowsDtdRefusal(string where)
    {
        // Arrange: a document whose named part carries a DTD
        var package = where == "web settings"
            ? DocxFixtures.DocumentWithDtdInWebSettings()
            : DocxFixtures.DocumentWithDtdInDeeplyNestedHeader();

        // Act: prepare it
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.Prepare(package, "document"));

        // Assert: the explanation is the DTD refusal, with no parser error behind it
        Assert.Equal(OfficePackageGuard.DtdRefusalMessage("document"), exception.Message);
        Assert.Null(exception.InnerException);
    }

    /// <summary>
    ///     Proves the DTD refusal a Visio drawing uses throws for a DTD in any entry and passes a drawing
    ///     without one.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_DtdInEntry_ThrowsDtdRefusalElsePasses()
    {
        // Arrange: a drawing whose relationships entry carries a DTD, and an ordinary drawing
        var withDtd = VsdxFixtures.RelationshipsWithDtd();
        var ordinary = VsdxFixtures.WashSystem();

        // Act: check both
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(withDtd, "drawing"));
        OfficePackageGuard.ThrowIfDtd(ordinary, "drawing");

        // Assert: only the drawing with the DTD is refused, with the drawing noun
        Assert.Equal(OfficePackageGuard.DtdRefusalMessage("drawing"), exception.Message);
    }

    /// <summary>
    ///     Proves a part exactly at the per-part size cap is kept, and one byte over it is emptied and
    ///     reported by role with the cap, so the boundary is inclusive.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_SecondaryPartAroundSizeCap_KeptAtCapBlankedAbove()
    {
        // Arrange: a document whose header is its largest XML entry, and that header's exact size
        var package = DocumentWithLargeHeader();
        var headerBytes = HeaderEntryLength(package);

        // Act: prepare it with the cap at, and one byte below, the header's size
        var atCap = OfficePackageGuard.Prepare(package, "document", headerBytes, long.MaxValue);
        var overCap = OfficePackageGuard.Prepare(package, "document", headerBytes - 1, long.MaxValue);

        // Assert: at the cap nothing changes; over it the header is emptied with one role note
        Assert.Same(package, atCap.Buffer);
        Assert.Empty(atCap.Notes);
        var note = Assert.Single(overCap.Notes);
        Assert.Equal(
            $"1 header part was not read because its XML decompresses to more than "
            + $"{(headerBytes - 1).ToString("N0", CultureInfo.InvariantCulture)} bytes, beyond what DocDown reads safely.",
            note);
        Assert.Equal("<w:hdr", ReadHeaderXml(BytesOf(overCap))[..6]);
        Assert.DoesNotContain("Large header", ReadHeaderXml(BytesOf(overCap)), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a main part, a worksheet, the content types entry, and the package as a whole are
    ///     refused when over their size caps, each with a plain explanation naming the cap.
    /// </summary>
    /// <param name="what">What exceeds its cap.</param>
    /// <param name="expected">The start of the expected explanation.</param>
    [Theory]
    [InlineData("main part", "The document's main part decompresses to more than 16,384 bytes of XML, beyond what DocDown reads safely")]
    [InlineData("worksheet", "A worksheet of the workbook decompresses to more than 16,384 bytes of XML, beyond what DocDown reads safely")]
    [InlineData("content types", "The document's package structure (its content types or relationships) decompresses to more than 64 bytes")]
    [InlineData("package", "The document's XML decompresses to more than 1,024 bytes in total, beyond what DocDown reads safely")]
    public void OfficePackageGuard_Prepare_EssentialXmlBeyondSizeCap_ThrowsInvalidDataException(string what, string expected)
    {
        // Arrange: a package in which the named XML exceeds the cap the case uses
        var (package, noun, partCap, packageCap) = what switch
        {
            "main part" => (DocumentWithLargeBody(), "document", 16_384L, long.MaxValue),
            "worksheet" => (WorkbookWithLargeSheet(), "workbook", 16_384L, long.MaxValue),
            "content types" => (DocxFixtures.CleanDocument(), "document", 64L, long.MaxValue),
            _ => (DocxFixtures.CleanDocument(), "document", long.MaxValue, 1_024L)
        };

        // Act: prepare it
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.Prepare(package, noun, partCap, packageCap));

        // Assert: the explanation names what was too large and the cap
        Assert.StartsWith(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a part whose first element does not begin within the prolog bound refuses the package,
    ///     whether it starts with whitespace (which a guess would take for non-XML, escaping the size
    ///     caps and the depth measurement) or with a comment hiding a DTD beyond the bound.
    /// </summary>
    /// <param name="prolog">What runs on past the bound: <c>whitespace</c> or <c>comment</c>.</param>
    [Theory]
    [InlineData("whitespace")]
    [InlineData("comment")]
    public void OfficePackageGuard_Prepare_PrologUndecidedAtBound_ThrowsUndecidedPrologRefusal(string prolog)
    {
        // Arrange: a header nested past the depth limit, after whitespace or a comment and DTD longer than the bound
        var lead = prolog == "whitespace"
            ? new string(' ', OfficePackageGuard.MaxPrologBytes)
            : $"<!--{new string('c', OfficePackageGuard.MaxPrologBytes)}--><!DOCTYPE w:hdr [<!ENTITY e \"x\">]>";
        var package = DocumentWithHeaderXml(lead + NestedHeaderXml(OfficePackageGuard.MaxElementDepth + 1));

        // Act: prepare it
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.Prepare(package, "document"));

        // Assert: the package is refused with the fail-closed explanation, and no parser ran
        Assert.Equal(OfficePackageGuard.UndecidedPrologMessage("document"), exception.Message);
        Assert.Null(exception.InnerException);
    }

    /// <summary>
    ///     Proves the DTD refusal a Visio drawing uses also fails closed on an entry whose comment runs past
    ///     the prolog bound before a DTD.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_DtdAfterCommentPastBound_ThrowsUndecidedPrologRefusal()
    {
        // Arrange: an entry whose DTD follows a comment longer than the prolog bound
        var package = ZipWithEntry(
            "visio/pages/page1.xml",
            Encoding.UTF8.GetBytes($"<!--{new string('c', OfficePackageGuard.MaxPrologBytes)}--><!DOCTYPE p []><p/>"));

        // Act: check it
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(package, "drawing"));

        // Assert: it is refused with the fail-closed explanation
        Assert.Equal(OfficePackageGuard.UndecidedPrologMessage("drawing"), exception.Message);
    }

    /// <summary>
    ///     Proves a part that starts with more whitespace than one read buffer, but within the prolog
    ///     bound, is still measured for depth: a deep secondary part is set aside and a deep main part
    ///     refuses the package.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_DeepPartAfterLongWhitespace_IsMeasured()
    {
        // Arrange: a header and, separately, a main part that nest past the limit after 20 KB of whitespace
        var whitespace = new string(' ', 20_000);
        var deepHeader = DocumentWithHeaderXml(whitespace + NestedHeaderXml(OfficePackageGuard.MaxElementDepth + 1));
        var deepBody = OfficePackageEditor.ReplaceFirstPart(
            DocxFixtures.CleanDocument(),
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml",
            whitespace + $"<w:document xmlns:w=\"{WordNamespace}\"><w:body>"
            + string.Concat(Enumerable.Repeat("<w:x>", OfficePackageGuard.MaxElementDepth))
            + string.Concat(Enumerable.Repeat("</w:x>", OfficePackageGuard.MaxElementDepth))
            + "</w:body></w:document>");

        // Act: prepare both
        var prepared = OfficePackageGuard.Prepare(deepHeader, "document");
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.Prepare(deepBody, "document"));

        // Assert: the header is set aside by depth, and the main part refuses the document
        Assert.Equal(
            "1 header part was not read because its XML nests more than 256 levels deep, beyond what DocDown reads safely.",
            Assert.Single(prepared.Notes));
        Assert.StartsWith("The document's main part nests its XML more than 256 levels deep", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an oversized secondary part is refused rather than handed on unchanged when its root
    ///     cannot be read safely: a comment running past the prolog bound before a DTD, a DTD after a
    ///     shorter comment, or a root start tag longer than the root probe's bound.
    /// </summary>
    /// <param name="shape">How the oversized header begins.</param>
    /// <param name="expected">The start of the expected explanation.</param>
    [Theory]
    [InlineData("comment past bound then DTD", "The document has a part that starts with more than 1 MiB of whitespace")]
    [InlineData("comment then DTD", "The document contains a DTD")]
    [InlineData("root tag past probe", "The document has a part whose XML decompresses to more than 16,384 bytes and whose root element")]
    public void OfficePackageGuard_Prepare_OversizedPartWithUnsafeRoot_ThrowsInvalidDataException(string shape, string expected)
    {
        // Arrange: a header larger than the 16 KiB cap whose root cannot be read safely
        var body = $"<w:p><w:r><w:t>{new string('h', 20_000)}</w:t></w:r></w:p></w:hdr>";
        var root = $"<w:hdr xmlns:w=\"{WordNamespace}\">";
        var xml = shape switch
        {
            "comment past bound then DTD" =>
                $"<!--{new string('c', OfficePackageGuard.MaxPrologBytes)}--><!DOCTYPE w:hdr [<!ENTITY e \"x\">]>{root}{body}",
            "comment then DTD" => $"<!--{new string('c', 100_000)}--><!DOCTYPE w:hdr [<!ENTITY e \"x\">]>{root}{body}",
            _ => $"<w:hdr xmlns:w=\"{WordNamespace}\" a=\"{new string('a', OfficePackageGuard.MaxRootProbeBytes)}\">{body}"
        };
        var package = DocumentWithHeaderXml(xml);

        // Act: prepare it with a 16 KiB per-part cap
        var exception = Assert.Throws<InvalidDataException>(
            () => OfficePackageGuard.Prepare(package, "document", 16_384L, long.MaxValue));

        // Assert: the package is refused with the explanation for what made the root unsafe
        Assert.StartsWith(expected, exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an oversized secondary part with a comment before its root, within the bounds, is still
    ///     set aside, so the bounded root probe refuses only what it cannot read.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_OversizedPartWithShortCommentBeforeRoot_BlanksPart()
    {
        // Arrange: a header larger than the 16 KiB cap with a 100 KB comment before its root
        var package = DocumentWithHeaderXml(
            $"<!--{new string('c', 100_000)}--><w:hdr xmlns:w=\"{WordNamespace}\"><w:p><w:r><w:t>Large header</w:t></w:r></w:p></w:hdr>");

        // Act: prepare it with a 16 KiB per-part cap
        var prepared = OfficePackageGuard.Prepare(package, "document", 16_384L, long.MaxValue);

        // Assert: the header is emptied and reported by role
        Assert.Equal(
            "1 header part was not read because its XML decompresses to more than 16,384 bytes, beyond what DocDown reads safely.",
            Assert.Single(prepared.Notes));
        Assert.Equal("<w:hdr", ReadHeaderXml(BytesOf(prepared))[..6]);
    }

    /// <summary>
    ///     Proves a set-aside rewrite keeps every other entry, binary entries byte-for-byte, when the
    ///     entries it keeps decompress to exactly the rewrite budget, and refuses the document with a
    ///     plain explanation when they decompress to one byte more, so the boundary is inclusive.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_SetAsideAroundRewriteBudget_RewritesAtBudgetRefusesAbove()
    {
        // Arrange: a document with a too-deep header and a 64 KiB binary entry, and the kept entries' size
        var media = Enumerable.Range(0, 64 * 1024).Select(index => (byte)((index * 31) ^ (index >> 7))).ToArray();
        var package = WithEntry(
            DocxFixtures.DocumentWithHeaderDepth(OfficePackageGuard.MaxElementDepth + 1),
            "word/media/blob.bin",
            output => output.Write(media),
            CompressionLevel.Optimal);
        var keptBytes = KeptEntriesLength(package);

        // Act: prepare it with the rewrite budget at, and one byte below, the kept entries' size
        var atBudget = OfficePackageGuard.Prepare(package, "document", long.MaxValue, long.MaxValue, keptBytes);
        var exception = Assert.Throws<InvalidDataException>(
            () => OfficePackageGuard.Prepare(package, "document", long.MaxValue, long.MaxValue, keptBytes - 1));

        // Assert: at the budget the header is emptied, reported, and the binary entry survives unchanged
        Assert.Equal(
            "1 header part was not read because its XML nests more than 256 levels deep, beyond what DocDown reads safely.",
            Assert.Single(atBudget.Notes));
        var rewritten = BytesOf(atBudget);
        Assert.Equal("<w:hdr", ReadHeaderXml(rewritten)[..6]);
        Assert.Equal(media, ReadEntry(rewritten, "word/media/blob.bin"));

        // Assert: over the budget the document is refused with an explanation naming the budget
        Assert.Equal(
            $"The document has a part DocDown must set aside, but the rest of the document decompresses to more than "
            + $"{(keptBytes - 1).ToString("N0", CultureInfo.InvariantCulture)} bytes, beyond what DocDown rewrites safely, "
            + "so the document cannot be read.",
            exception.Message);
    }

    /// <summary>
    ///     Proves a document with a too-deep secondary part and a binary entry declaring 2 GiB of zeros,
    ///     compressed to about 2 MB, is refused cleanly by the production rewrite budget before the entry
    ///     is decompressed, rather than decompressed and compressed again in memory.
    /// </summary>
    /// <remarks>
    ///     The pull-request review's reproduction of unbounded rewrite work. Only the outcome is asserted;
    ///     the declared size is over the budget, so the rewrite stops before writing anything.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_Prepare_DeepPartWithHugeCompressibleBinaryEntry_ThrowsRewriteBudgetRefusal()
    {
        // Arrange: a document with a too-deep header and 2 GiB of zeros in one binary entry
        const int chunks = 2048;
        var package = WithEntry(
            DocxFixtures.DocumentWithHeaderDepth(OfficePackageGuard.MaxElementDepth + 1),
            "word/media/zeros.bin",
            output =>
            {
                var zeros = new byte[1024 * 1024];
                for (var chunk = 0; chunk < chunks; chunk++)
                {
                    output.Write(zeros);
                }
            },
            CompressionLevel.Optimal);

        // Act: prepare it with the production caps
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.Prepare(package, "document"));

        // Assert: the document is refused with the rewrite-budget explanation, naming 1 GiB
        Assert.Equal(
            "The document has a part DocDown must set aside, but the rest of the document decompresses to more than 1 GiB, "
            + "beyond what DocDown rewrites safely, so the document cannot be read.",
            exception.Message);
        Assert.Null(exception.InnerException);
    }

    /// <summary>
    ///     Proves the rewrite refuses a kept entry whose declared size is false, the same way on every
    ///     runtime: a stored entry that declares 1 KiB but holds 4 MiB refuses the document, with the
    ///     explanation that the part could not be set aside, even under a budget its declared size fits.
    /// </summary>
    /// <remarks>
    ///     .NET runtimes differ in how they read such an entry (some read all 4 MiB, some stop at the
    ///     declared 1 KiB, some fault), so the guard does not rely on them: a stored entry's compressed
    ///     data is its content, and its 4 MiB of compressed data is more than any honest entry declaring
    ///     1 KiB could take, so the rewrite fails before anything is decompressed, on every runtime.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_Prepare_SetAsideWithUnderstatedEntrySize_IsRefused()
    {
        // Arrange: a document with a too-deep header and a stored 4 MiB entry whose declared size says 1 KiB
        var package = WithEntry(
            DocxFixtures.DocumentWithHeaderDepth(OfficePackageGuard.MaxElementDepth + 1),
            "word/media/liar.bin",
            output => output.Write(new byte[4 * 1024 * 1024]),
            CompressionLevel.NoCompression);
        DeclareEntryLength(package, "word/media/liar.bin", 1024);
        const long budget = 1024L * 1024;
        Assert.True(KeptEntriesLength(package) < budget);

        // Act: prepare it with a 1 MiB rewrite budget
        var exception = Assert.Throws<InvalidDataException>(
            () => OfficePackageGuard.Prepare(package, "document", long.MaxValue, long.MaxValue, budget));

        // Assert: the false declaration fails the rewrite itself, so the document is refused as not set aside
        Assert.StartsWith(
            "The document nests its XML more than 256 levels deep in a part DocDown could not set aside",
            exception.Message,
            StringComparison.Ordinal);
        Assert.IsType<InvalidDataException>(exception.InnerException);
    }

    /// <summary>
    ///     Proves a compressed kept entry that declares less than it decompresses to never puts more than
    ///     its declared size into the rewrite: the document is refused, or the rewritten entry holds no
    ///     more than it declared.
    /// </summary>
    /// <remarks>
    ///     The entry's compressed data is small enough to be consistent with its declared 1 KiB, so only
    ///     the streaming count can catch it. Which outcome is seen depends on how the runtime reads it: a
    ///     runtime that hands on every decompressed byte is caught by the guard's own count past the
    ///     declared size, one that faults fails the rewrite, and one that stops at the declared size hands
    ///     on no more than was declared and budgeted. Every outcome keeps the rewrite within the sizes
    ///     the budget was checked against.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_Prepare_SetAsideWithUnderstatedCompressedEntry_NeverCopiesMoreThanDeclared()
    {
        // Arrange: a document with a too-deep header and a Deflate entry of 1 MiB of zeros declaring 1 KiB
        const int declared = 1024;
        var package = WithEntry(
            DocxFixtures.DocumentWithHeaderDepth(OfficePackageGuard.MaxElementDepth + 1),
            "word/media/liar.bin",
            output => output.Write(new byte[1024 * 1024]),
            CompressionLevel.SmallestSize);
        DeclareEntryLength(package, "word/media/liar.bin", declared);

        // Act: prepare it with the production caps
        PreparedPackage? prepared = null;
        var exception = Record.Exception(() => prepared = OfficePackageGuard.Prepare(package, "document"));

        // Assert: refused as not set aside, or rewritten with no more than the declared bytes in that entry
        if (exception is not null)
        {
            var refusal = Assert.IsType<InvalidDataException>(exception);
            Assert.StartsWith(
                "The document nests its XML more than 256 levels deep in a part DocDown could not set aside",
                refusal.Message,
                StringComparison.Ordinal);
            return;
        }

        Assert.NotNull(prepared);
        Assert.True(ReadEntryUpTo(BytesOf(prepared), "word/media/liar.bin", declared + 1).Length <= declared);
    }

    /// <summary>
    ///     Proves a container listing exactly <see cref="OfficePackageGuard.MaxPackageEntries"/> entries is
    ///     scanned in full, past its empty entries, and one listing a single entry more is refused with a
    ///     plain explanation before any entry is opened, by both the full guard and the DTD check alone.
    /// </summary>
    /// <remarks>
    ///     The entries are empty except the last, which declares a DTD: at the limit the scan reaches it
    ///     (so the empty entries are skipped, not taken as the end), and over the limit the count refuses
    ///     the container before the DTD could be found.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_Prepare_EntriesAroundEntryBudget_ScansAtBudgetRefusesAbove()
    {
        // Arrange: containers of empty entries ending in a DTD entry, at and one over the entry budget
        var atBudget = ZipWithEmptyEntriesThenDtd(OfficePackageGuard.MaxPackageEntries);
        var overBudget = ZipWithEmptyEntriesThenDtd(OfficePackageGuard.MaxPackageEntries + 1);

        // Act: prepare each, and check the larger for a DTD alone
        var atBudgetException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.Prepare(atBudget, "document"));
        var overBudgetException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.Prepare(overBudget, "document"));
        var visioException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(overBudget, "drawing"));

        // Assert: at the budget the DTD is found; over it the entry count refuses the package first
        Assert.Equal(OfficePackageGuard.DtdRefusalMessage("document"), atBudgetException.Message);
        Assert.Equal(
            "The document's package lists more than 100,000 entries, beyond what DocDown reads safely, so the document cannot be read.",
            overBudgetException.Message);
        Assert.Equal(
            "The drawing's package lists more than 100,000 entries, beyond what DocDown reads safely, so the drawing cannot be read.",
            visioException.Message);
    }

    /// <summary>
    ///     Proves the package buffer a reader is handed is reused, not copied, when the stream is a
    ///     read-only stream exposing its whole buffer, and copied otherwise.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ReadAllBytes_ExposedReadOnlyStream_ReusesBufferElseCopies()
    {
        // Arrange: the same bytes behind an exposed read-only stream, a hidden one, and a writable one
        var bytes = DocxFixtures.CleanDocument();
        using var exposed = new MemoryStream(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);
        using var hidden = new MemoryStream(bytes, writable: false);
        using var writable = new MemoryStream(bytes, 0, bytes.Length, writable: true, publiclyVisible: true);

        // Act: read each
        var fromExposed = OfficePackageGuard.ReadAllBytes(exposed);
        var fromHidden = OfficePackageGuard.ReadAllBytes(hidden);
        var fromWritable = OfficePackageGuard.ReadAllBytes(writable);

        // Assert: only the exposed read-only stream's array is reused; the others are equal copies
        Assert.Same(bytes, fromExposed);
        Assert.NotSame(bytes, fromHidden);
        Assert.Equal(bytes, fromHidden);
        Assert.NotSame(bytes, fromWritable);
        Assert.Equal(bytes, fromWritable);
    }

    /// <summary>
    ///     Copies the bytes a prepared package hands the SDK into an array of their own.
    /// </summary>
    /// <param name="prepared">The prepared package.</param>
    /// <returns>The first <see cref="PreparedPackage.Length"/> bytes of its buffer.</returns>
    private static byte[] BytesOf(PreparedPackage prepared)
    {
        using var stream = prepared.OpenRead();
        return stream.ToArray();
    }

    /// <summary>
    ///     Copies a package with one more Zip entry appended, streamed in by <paramref name="write"/>.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <param name="name">The new entry's name.</param>
    /// <param name="write">Writes the new entry's content to the stream it is given.</param>
    /// <param name="level">The new entry's compression level.</param>
    /// <returns>The new package bytes.</returns>
    private static byte[] WithEntry(byte[] package, string name, Action<Stream> write, CompressionLevel level)
    {
        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var reader = entry.Open();
                using var writer = target.CreateEntry(entry.FullName).Open();
                reader.CopyTo(writer);
            }

            using var added = target.CreateEntry(name, level).Open();
            write(added);
        }

        return output.ToArray();
    }

    /// <summary>
    ///     Overwrites the uncompressed size a Zip entry declares, in its local header and its central
    ///     directory record, leaving its data unchanged.
    /// </summary>
    /// <param name="package">The package bytes, changed in place.</param>
    /// <param name="name">The entry's name.</param>
    /// <param name="length">The uncompressed size to declare.</param>
    private static void DeclareEntryLength(byte[] package, string name, uint length)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var patched = 0;
        for (var offset = 0; offset + 46 <= package.Length; offset++)
        {
            var signature = BinaryPrimitives.ReadUInt32LittleEndian(package.AsSpan(offset));
            var (sizeOffset, nameLengthOffset, nameOffset) = signature switch
            {
                0x04034b50 => (22, 26, 30),
                0x02014b50 => (24, 28, 46),
                _ => (-1, -1, -1)
            };
            if (sizeOffset < 0
                || BinaryPrimitives.ReadUInt16LittleEndian(package.AsSpan(offset + nameLengthOffset)) != nameBytes.Length
                || !package.AsSpan(offset + nameOffset, nameBytes.Length).SequenceEqual(nameBytes))
            {
                continue;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(package.AsSpan(offset + sizeOffset), length);
            patched++;
        }

        Assert.Equal(2, patched);
    }

    /// <summary>
    ///     Sums the decompressed sizes the Zip entries of a document package declare, leaving out its
    ///     single header entry, which a set-aside rewrite writes afresh.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <returns>The declared sizes of every entry but the header, in bytes.</returns>
    private static long KeptEntriesLength(byte[] package)
    {
        using var archive = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);
        return archive.Entries.Sum(entry => entry.Length) - HeaderEntryLength(package);
    }

    /// <summary>
    ///     Reads the decompressed content of one Zip entry.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <param name="name">The entry's name.</param>
    /// <returns>The entry's bytes.</returns>
    private static byte[] ReadEntry(byte[] package, string name)
    {
        using var archive = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);
        using var reader = archive.GetEntry(name)!.Open();
        using var content = new MemoryStream();
        reader.CopyTo(content);
        return content.ToArray();
    }

    /// <summary>
    ///     Reads at most a given number of decompressed bytes of one Zip entry.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <param name="name">The entry's name.</param>
    /// <param name="limit">The most bytes to read.</param>
    /// <returns>The entry's first bytes, no more than <paramref name="limit"/>.</returns>
    private static byte[] ReadEntryUpTo(byte[] package, string name, int limit)
    {
        using var archive = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);
        using var reader = archive.GetEntry(name)!.Open();
        var buffer = new byte[limit];
        var read = reader.ReadAtLeast(buffer, limit, throwOnEndOfStream: false);
        return buffer[..read];
    }

    /// <summary>
    ///     Builds a Zip container of empty entries followed by one entry that declares a DTD.
    /// </summary>
    /// <param name="entryCount">The number of entries in all, the DTD entry included; at least 1.</param>
    /// <returns>The container bytes.</returns>
    private static byte[] ZipWithEmptyEntriesThenDtd(int entryCount)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (var index = 0; index < entryCount - 1; index++)
            {
                archive.CreateEntry(index.ToString("x", CultureInfo.InvariantCulture), CompressionLevel.NoCompression);
            }

            using var entry = archive.CreateEntry("last.xml").Open();
            entry.Write(Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><!DOCTYPE r [<!ENTITY e \"x\">]><r>&e;</r>"));
        }

        return output.ToArray();
    }

    /// <summary>
    ///     Builds a single-entry Zip container, which is all the DTD check needs.
    /// </summary>
    /// <param name="name">The entry name.</param>
    /// <param name="content">The entry's bytes.</param>
    /// <returns>The container bytes.</returns>
    private static byte[] ZipWithEntry(string name, byte[] content)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        using (var entry = archive.CreateEntry(name).Open())
        {
            entry.Write(content);
        }

        return output.ToArray();
    }

    /// <summary>
    ///     Builds a document whose single header part holds the given XML text exactly.
    /// </summary>
    /// <param name="xml">The header part's content.</param>
    /// <returns>The document bytes.</returns>
    private static byte[] DocumentWithHeaderXml(string xml) => OfficePackageEditor.ReplaceFirstPart(
        DocxFixtures.DocumentWithHeaderDepth(2),
        "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml",
        xml);

    /// <summary>
    ///     Builds a header root whose elements nest to the given depth, counting the root as level 1.
    /// </summary>
    /// <param name="depth">The nesting depth; at least 1.</param>
    /// <returns>The header XML text, with no declaration.</returns>
    private static string NestedHeaderXml(int depth) =>
        $"<w:hdr xmlns:w=\"{WordNamespace}\">"
        + string.Concat(Enumerable.Repeat("<w:x>", depth - 1))
        + string.Concat(Enumerable.Repeat("</w:x>", depth - 1))
        + "</w:hdr>";

    /// <summary>
    ///     Builds a document whose single header holds about 20 KB of text, more than any other XML entry.
    /// </summary>
    /// <returns>The document bytes.</returns>
    private static byte[] DocumentWithLargeHeader() => OfficePackageEditor.ReplaceFirstPart(
        DocxFixtures.DocumentWithHeaderDepth(2),
        "application/vnd.openxmlformats-officedocument.wordprocessingml.header+xml",
        $"<w:hdr xmlns:w=\"{WordNamespace}\"><w:p><w:r><w:t>Large header {new string('h', 20_000)}</w:t></w:r></w:p></w:hdr>");

    /// <summary>
    ///     Builds a document whose main part holds about 20 KB of text.
    /// </summary>
    /// <returns>The document bytes.</returns>
    private static byte[] DocumentWithLargeBody() => OfficePackageEditor.ReplaceFirstPart(
        DocxFixtures.CleanDocument(),
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml",
        $"<w:document xmlns:w=\"{WordNamespace}\"><w:body><w:p><w:r><w:t>{new string('b', 20_000)}</w:t></w:r></w:p>"
        + "</w:body></w:document>");

    /// <summary>
    ///     Builds a two-sheet workbook whose first worksheet holds about 20 KB of text.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    private static byte[] WorkbookWithLargeSheet() => OfficePackageEditor.ReplaceFirstPart(
        XlsxFixtures.TwoSheetWorkbook(),
        "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml",
        "<x:worksheet xmlns:x=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><x:sheetData><x:row r=\"1\">"
        + $"<x:c r=\"A1\" t=\"inlineStr\"><x:is><x:t>{new string('s', 20_000)}</x:t></x:is></x:c></x:row></x:sheetData></x:worksheet>");

    /// <summary>
    ///     Reads the decompressed size of a document package's single header entry.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <returns>The header entry's decompressed length in bytes.</returns>
    private static long HeaderEntryLength(byte[] package)
    {
        using var stream = new MemoryStream(package, writable: false);
        using var opened = Package.Open(stream, FileMode.Open, FileAccess.Read);
        var header = opened.GetParts().Single(part => part.ContentType.EndsWith("header+xml", StringComparison.Ordinal));
        using var archive = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);
        return archive.GetEntry(header.Uri.OriginalString.TrimStart('/'))!.Length;
    }

    /// <summary>
    ///     Lists the targets of the relationships the main part of a document package declares.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <returns>The original target strings, internal and external.</returns>
    private static List<string> MainPartRelationshipTargets(byte[] package)
    {
        using var stream = new MemoryStream(package, writable: false);
        using var opened = Package.Open(stream, FileMode.Open, FileAccess.Read);
        var main = opened.GetParts().Single(part => part.ContentType.EndsWith("document.main+xml", StringComparison.Ordinal));
        return main.GetRelationships().Select(relationship => relationship.TargetUri.OriginalString).ToList();
    }

    /// <summary>
    ///     Reads the text of the single header part of a document package.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <returns>The header part's XML text, without any XML declaration.</returns>
    private static string ReadHeaderXml(byte[] package)
    {
        using var stream = new MemoryStream(package, writable: false);
        using var opened = Package.Open(stream, FileMode.Open, FileAccess.Read);
        var header = opened.GetParts().Single(part => part.ContentType.EndsWith("header+xml", StringComparison.Ordinal));
        using var reader = new StreamReader(header.GetStream(FileMode.Open, FileAccess.Read));
        var xml = reader.ReadToEnd();
        var start = xml.IndexOf("<w:", StringComparison.Ordinal);
        return xml[start..];
    }
}
