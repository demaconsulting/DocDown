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
            "The document's package declares more than 100,000 entries, beyond what DocDown reads safely, so the document cannot be read.",
            overBudgetException.Message);
        Assert.Equal(
            "The drawing's package declares more than 100,000 entries, beyond what DocDown reads safely, so the drawing cannot be read.",
            visioException.Message);
    }

    /// <summary>
    ///     Proves a rewrite that only removes a dangling relationship copies a package exactly as large as the
    ///     rewrite budget, and refuses one a byte larger with an explanation naming the budget.
    /// </summary>
    /// <remarks>
    ///     Such a rewrite copies the whole package, so the package's own length is what the budget bounds.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_Prepare_RelationshipOnlyRewriteAroundBudget_RewritesAtBudgetRefusesAbove()
    {
        // Arrange: a document whose only change needed is removing a relationship to a missing part
        var package = DocxFixtures.DocumentWithRelationshipToMissingPart();
        var caps = (OfficePackageGuard.MaxPartXmlBytes, OfficePackageGuard.MaxPackageXmlBytes);

        // Act: prepare it with the budget at its length, and one byte below
        var atBudget = OfficePackageGuard.Prepare(package, "document", caps.MaxPartXmlBytes, caps.MaxPackageXmlBytes, package.Length);
        var exception = Assert.Throws<InvalidDataException>(
            () => OfficePackageGuard.Prepare(package, "document", caps.MaxPartXmlBytes, caps.MaxPackageXmlBytes, package.Length - 1));

        // Assert: at the budget the relationship is removed; below it the package is refused with the budget named
        Assert.Single(atBudget.Notes);
        Assert.Equal(
            "The document has relationships to missing parts that DocDown must remove, but the document is larger than "
            + $"{(package.Length - 1).ToString("N0", CultureInfo.InvariantCulture)} bytes, beyond what DocDown rewrites "
            + "safely, so the document cannot be read.",
            exception.Message);
    }

    /// <summary>
    ///     Proves the prologs of a package's entries are scanned within the prolog budget and the package is
    ///     refused, with the budget named, once they use it up.
    /// </summary>
    /// <remarks>
    ///     The header starts with 50,000 spaces, within the per-entry bound but more than the small budget
    ///     the refused case allows, so only the budget across the package can refuse it.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_Prepare_PrologsAroundAggregateBudget_ScansWithinBudgetRefusesBeyond()
    {
        // Arrange: a shallow header after 50,000 spaces, with a generous and a small prolog budget
        var package = DocumentWithHeaderXml(new string(' ', 50_000) + NestedHeaderXml(2));
        var generous = new OfficePackageGuard.ScanLimits(1024 * 1024, OfficePackageGuard.MaxCentralDirectoryBytes);
        var small = new OfficePackageGuard.ScanLimits(40_000, OfficePackageGuard.MaxCentralDirectoryBytes);

        // Act: prepare it within each
        var prepared = Prepare(package, generous);
        var exception = Assert.Throws<InvalidDataException>(() => Prepare(package, small));

        // Assert: within the generous budget it is read unchanged; beyond the small one it is refused
        Assert.Same(package, prepared.Buffer);
        Assert.Equal(OfficePackageGuard.PrologBudgetMessage("document", 40_000), exception.Message);
        Assert.StartsWith(
            "Reaching the first elements of the document's parts takes more than 40,000 bytes of reading in total",
            exception.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the DTD check a Visio drawing uses refuses a container whose entries' prologs together run
    ///     past the prolog budget, even though each prolog is within the per-entry bound.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_PrologsBeyondAggregateBudget_ThrowsPrologBudgetRefusal()
    {
        // Arrange: three entries that each start with 40,000 spaces, 120,000 prolog bytes in all
        var package = ZipWithEntries(3, Encoding.ASCII.GetBytes(new string(' ', 40_000) + "<p/>"));

        // Act: check it within a budget of 100,000 and of 200,000 bytes
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtdWithin(
            package, "drawing", new OfficePackageGuard.ScanLimits(100_000, OfficePackageGuard.MaxCentralDirectoryBytes)));
        OfficePackageGuard.ThrowIfDtdWithin(
            package, "drawing", new OfficePackageGuard.ScanLimits(200_000, OfficePackageGuard.MaxCentralDirectoryBytes));

        // Assert: refused within the smaller budget with its explanation (the larger one passed above)
        Assert.Equal(OfficePackageGuard.PrologBudgetMessage("drawing", 100_000), exception.Message);
    }

    /// <summary>
    ///     Proves ordinary entries, whose prologs are decided at once, cost the prolog budget only their
    ///     first small read, however large their content.
    /// </summary>
    /// <remarks>
    ///     1,000 entries of over 4,000 bytes each hold four times the budget given, which is 512 bytes per
    ///     entry; the scan passes because only the bytes read before an entry is decided are charged.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_Prepare_ManyOrdinaryEntries_StayWithinPrologBudget()
    {
        // Arrange: 1,000 entries, each a short declaration and an element holding 4,000 characters
        var content = Encoding.ASCII.GetBytes("<?xml version=\"1.0\"?><r>" + new string('a', 4_000) + "</r>");
        var package = ZipWithEntries(1_000, content);
        var limits = new OfficePackageGuard.ScanLimits(1_000 * 512, OfficePackageGuard.MaxCentralDirectoryBytes);

        // Act: check it for a DTD within a budget of 512 bytes per entry
        var exception = Record.Exception(() => OfficePackageGuard.ThrowIfDtdWithin(package, "drawing", limits));

        // Assert: the prolog budget did not refuse it
        Assert.Null(exception);
    }

    /// <summary>
    ///     Proves a container whose Zip64 end-of-central-directory record declares more than 100,000 entries
    ///     is refused from that declaration, before its central directory is listed.
    /// </summary>
    /// <remarks>
    ///     The container really holds one entry, and its classic record says 0xFFFF (defer to Zip64), so only
    ///     reading the Zip64 record refuses it; listing the entries would instead fail on the mismatch and
    ///     leave the container to the package reader without a refusal.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_Prepare_Zip64RecordDeclaringTooManyEntries_RefusesBeforeListing()
    {
        // Arrange: a one-entry container whose Zip64 record declares 100,001 entries
        var package = WithZip64Record(ZipWithEntry("word/document.xml", "<r/>"u8.ToArray()), 100_001);

        // Act: prepare it, and check it for a DTD alone
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.Prepare(package, "document"));
        var visioException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(package, "drawing"));

        // Assert: both are refused with the entry-count explanation
        Assert.Equal(
            "The document's package declares more than 100,000 entries, beyond what DocDown reads safely, so the document cannot be read.",
            exception.Message);
        Assert.Equal(
            "The drawing's package declares more than 100,000 entries, beyond what DocDown reads safely, so the drawing cannot be read.",
            visioException.Message);
    }

    /// <summary>
    ///     Proves a container whose declared central directory is larger than the cap is refused from that
    ///     declaration, while one exactly at the cap is scanned.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_CentralDirectoryBeyondCap_RefusesBeforeListing()
    {
        // Arrange: a one-entry container, with caps at its central directory's size and one byte below
        var package = ZipWithEntry("word/document.xml", "<r/>"u8.ToArray());
        var directoryBytes = DeclaredDirectoryBytes(package);
        var atCap = new OfficePackageGuard.ScanLimits(OfficePackageGuard.MaxPackagePrologBytes, directoryBytes);
        var belowCap = new OfficePackageGuard.ScanLimits(OfficePackageGuard.MaxPackagePrologBytes, directoryBytes - 1);

        // Act: check it within each cap, and prepare it below the cap
        OfficePackageGuard.ThrowIfDtdWithin(package, "drawing", atCap);
        var exception = Assert.Throws<InvalidDataException>(() => Prepare(package, belowCap));

        // Assert: below the cap it is refused with an explanation naming the cap
        Assert.Equal(
            "The document's package has a list of entries (its central directory) larger than "
            + $"{(directoryBytes - 1).ToString("N0", CultureInfo.InvariantCulture)} bytes, beyond what DocDown reads "
            + "safely, so the document cannot be read.",
            exception.Message);
    }

    /// <summary>
    ///     Proves a container whose central directory is larger than the cap is refused even when its
    ///     end-of-central-directory record understates the directory's size to fit within the cap.
    /// </summary>
    /// <remarks>
    ///     The Zip reader ignores the declared size and reads the directory from its offset, so only the
    ///     extent measured from the layout (the record's position less the directory's offset) bounds it.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_CentralDirectorySizeUnderstated_ThrowsCentralDirectoryRefusal()
    {
        // Arrange: a three-entry container whose real directory exceeds a 50-byte cap, declaring a size of 10
        var honest = ZipWithEntries(3, "<r/>"u8.ToArray());
        Assert.True(DeclaredDirectoryBytes(honest) > 50);
        var understated = WithDeclaredDirectorySize(honest, 10);
        var limits = new OfficePackageGuard.ScanLimits(OfficePackageGuard.MaxPackagePrologBytes, 50);

        // Act: check it within the 50-byte cap
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtdWithin(understated, "drawing", limits));

        // Assert: refused with the central-directory explanation naming the cap
        Assert.Equal(
            "The drawing's package has a list of entries (its central directory) larger than 50 bytes, beyond what "
            + "DocDown reads safely, so the drawing cannot be read.",
            exception.Message);
    }

    /// <summary>
    ///     Proves a container whose end-of-central-directory record overstates the directory's size, past the
    ///     record itself or past the whole package, is refused rather than exempted as damage.
    /// </summary>
    /// <remarks>
    ///     A declared size larger than the package was once left to the Zip reader, which ignores it and reads
    ///     the directory normally, so such a file escaped the cap. Both an overstatement within 32 bits
    ///     (0xFFFFFFF0) and one just past the package are refused, within the production cap.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_CentralDirectorySizeOverstated_ThrowsMisplacedDirectoryRefusal()
    {
        // Arrange: a three-entry container declaring a directory of 0xFFFFFFF0 bytes, and one of its length plus one
        var honest = ZipWithEntries(3, "<r/>"u8.ToArray());
        var huge = WithDeclaredDirectorySize(honest, 0xFFFFFFF0);
        var pastPackage = WithDeclaredDirectorySize(honest, (uint)honest.Length + 1);

        // Act: check each with the production limits
        var hugeException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(huge, "drawing"));
        var pastException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(pastPackage, "drawing"));

        // Assert: both refused with the explanation that the directory does not fit where the record places it
        const string Expected = "The drawing's package declares a list of entries (its central directory) that does not "
            + "fit before the record that ends it, so DocDown cannot confirm safely how large that list is and does not "
            + "read this drawing.";
        Assert.Equal(Expected, hugeException.Message);
        Assert.Equal(Expected, pastException.Message);
    }

    /// <summary>
    ///     Proves an ordinary document, whose small central directory is declared honestly, passes the
    ///     central-directory checks with the production limits and is handed on unchanged.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_Prepare_HonestSmallCentralDirectory_HandsPackageOnUnchanged()
    {
        // Arrange: a clean document as an Office writer produces it
        var package = DocxFixtures.CleanDocument();

        // Act: prepare it with the production limits
        var prepared = Prepare(package, OfficePackageGuard.ScanLimits.Default);

        // Assert: handed on as it is, with no note
        Assert.Same(package, prepared.Buffer);
        Assert.Empty(prepared.Notes);
    }

    /// <summary>
    ///     Proves the end-of-central-directory record is found behind the longest comment it can carry,
    ///     65,535 bytes, so its declarations are still checked there.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_RecordBehindLongestComment_IsStillChecked()
    {
        // Arrange: a three-entry container whose directory exceeds a 50-byte cap, with a 65,535-byte comment
        var package = WithComment(ZipWithEntries(3, "<r/>"u8.ToArray()), ushort.MaxValue);
        var limits = new OfficePackageGuard.ScanLimits(OfficePackageGuard.MaxPackagePrologBytes, 50);

        // Act: check it within the 50-byte cap
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtdWithin(package, "drawing", limits));

        // Assert: the record was found at the far edge of the search window, so the cap refused it
        Assert.StartsWith(
            "The drawing's package has a list of entries (its central directory) larger than 50 bytes",
            exception.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a Zip64 record is read only through a Zip64 locator with the right signature that points at it
    ///     inside the package: the same record declaring 100,001 entries refuses the container through a good
    ///     locator and is ignored through a locator with a wrong signature or an out-of-range position.
    /// </summary>
    /// <remarks>
    ///     The classic record declares the real count, so an ignored Zip64 record leaves an ordinary container;
    ///     the Zip reader ignores such a locator in the same way.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_Zip64LocatorBadSignatureOrOutOfRange_IgnoresZip64Record()
    {
        // Arrange: a one-entry container with a Zip64 record declaring 100,001 entries, the classic counts honest
        var good = WithZip64Record(ZipWithEntry("part.xml", "<r/>"u8.ToArray()), 100_001, null, saturateClassicCounts: false, saturateClassicSize: false);
        var badSignature = good.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(badSignature.AsSpan(Zip64LocatorOffset(badSignature)), 0x07064b51);
        var outOfRange = good.ToArray();
        BinaryPrimitives.WriteUInt64LittleEndian(outOfRange.AsSpan(Zip64LocatorOffset(outOfRange) + 8), ulong.MaxValue);

        // Act: check each for a DTD
        var goodException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(good, "drawing"));
        var badSignatureException = Record.Exception(() => OfficePackageGuard.ThrowIfDtd(badSignature, "drawing"));
        var outOfRangeException = Record.Exception(() => OfficePackageGuard.ThrowIfDtd(outOfRange, "drawing"));

        // Assert: only the good locator's record refuses the container
        Assert.StartsWith("The drawing's package declares more than 100,000 entries", goodException.Message, StringComparison.Ordinal);
        Assert.Null(badSignatureException);
        Assert.Null(outOfRangeException);
    }

    /// <summary>
    ///     Proves saturated 64-bit declarations fail closed: a Zip64 record declaring 2^64 − 1 entries is refused
    ///     by the entry count, and one declaring a directory of 2^64 − 1 bytes is refused as not fitting.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_SaturatedZip64Declarations_FailClosed()
    {
        // Arrange: one-entry containers whose Zip64 record declares the largest count, and the largest size
        var zip = ZipWithEntry("part.xml", "<r/>"u8.ToArray());
        var maxCount = WithZip64Record(zip, ulong.MaxValue);
        var maxSize = WithZip64Record(zip, 1, ulong.MaxValue, saturateClassicCounts: true, saturateClassicSize: true);

        // Act: check each for a DTD
        var countException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(maxCount, "drawing"));
        var sizeException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(maxSize, "drawing"));

        // Assert: the count refuses the first, and the layout the second
        Assert.StartsWith("The drawing's package declares more than 100,000 entries", countException.Message, StringComparison.Ordinal);
        Assert.StartsWith(
            "The drawing's package declares a list of entries (its central directory) that does not fit",
            sizeException.Message,
            StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a classic record whose size field holds 0xFFFFFFFF, deferring to an honest Zip64 record as
    ///     the Zip specification requires, is not taken for a size and the container passes.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_SaturatedClassicSizeWithZip64Record_DefersToZip64()
    {
        // Arrange: a one-entry container whose classic counts and size defer to an honest Zip64 record
        var zip = ZipWithEntry("part.xml", "<r/>"u8.ToArray());
        var package = WithZip64Record(zip, 1, null, saturateClassicCounts: true, saturateClassicSize: true);

        // Act: check it for a DTD
        var exception = Record.Exception(() => OfficePackageGuard.ThrowIfDtd(package, "drawing"));

        // Assert: not refused
        Assert.Null(exception);
    }

    /// <summary>
    ///     Proves a container that declares fewer entries than its directory holds cannot make the scan list
    ///     the rest: the Zip reader refuses to list it, so the guard finds nothing to scan and the package
    ///     reader cannot open it either, and nothing in it, a DTD included, is ever read.
    /// </summary>
    /// <remarks>
    ///     The guard depends on .NET's <see cref="ZipArchive"/> throwing as soon as it has listed one entry more
    ///     than declared; this test pins that dependence. The last entry declares a DTD, which a scan of every
    ///     listed entry would refuse.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_EntryCountUnderstated_ZipReaderRefusesToList()
    {
        // Arrange: a container of two empty entries and a DTD entry, declaring only one entry
        var package = WithDeclaredEntryCount(ZipWithEmptyEntriesThenDtd(3), 1);

        // Act: check it for a DTD, and list it as the package reader would
        var guardException = Record.Exception(() => OfficePackageGuard.ThrowIfDtd(package, "drawing"));
        var listingException = Record.Exception(() =>
        {
            using var stream = new MemoryStream(package, writable: false);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            _ = archive.Entries.Count;
        });

        // Assert: the guard raised nothing of its own, and the Zip reader refuses to list the container
        Assert.Null(guardException);
        Assert.IsType<InvalidDataException>(listingException);
    }

    /// <summary>
    ///     Proves a valid package whose Zip comment holds a fake end-of-central-directory record, in the middle
    ///     of the comment or as its last 22 bytes, is read: the fake, whose directory size does not fit, is
    ///     passed over for the genuine record before it.
    /// </summary>
    /// <remarks>
    ///     The fake repeats the genuine record's count and offset, so the Zip reader, which takes the last
    ///     signature and ignores the size, reads the package normally; a check that trusted the last signature
    ///     would refuse it as a misplaced directory.
    /// </remarks>
    [Fact]
    public void OfficePackageGuard_Prepare_CommentHoldingFakeEndRecord_HandsPackageOnUnchanged()
    {
        // Arrange: a clean document with the fake record inside its comment, and with it ending the comment
        var inside = WithFakeRecordInComment(DocxFixtures.CleanDocument(), 10, 30, fakeDirectorySize: 0xFFFFFFF0);
        var atEnd = WithFakeRecordInComment(DocxFixtures.CleanDocument(), 10, 0, fakeDirectorySize: 0xFFFFFFF0);

        // Act: prepare each, and check each for a DTD as a drawing
        var preparedInside = Prepare(inside, OfficePackageGuard.ScanLimits.Default);
        var preparedAtEnd = Prepare(atEnd, OfficePackageGuard.ScanLimits.Default);
        var visioInside = Record.Exception(() => OfficePackageGuard.ThrowIfDtd(inside, "drawing"));
        var visioAtEnd = Record.Exception(() => OfficePackageGuard.ThrowIfDtd(atEnd, "drawing"));

        // Assert: both handed on as they are, with no note, and neither refused
        Assert.Same(inside, preparedInside.Buffer);
        Assert.Empty(preparedInside.Notes);
        Assert.Same(atEnd, preparedAtEnd.Buffer);
        Assert.Empty(preparedAtEnd.Notes);
        Assert.Null(visioInside);
        Assert.Null(visioAtEnd);
    }

    /// <summary>
    ///     Proves the count a fake record ending the Zip comment declares is still checked, because the Zip
    ///     reader takes that record: one whose Zip64 record, also in the comment, declares 100,001 entries
    ///     refuses the container though the genuine record before it validates.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_CommentRecordDeclaringTooManyEntries_RefusesByItsCount()
    {
        // Arrange: a one-entry container whose comment ends in a Zip64 record, locator, and record declaring 100,001 entries
        var package = WithFakeRecordInComment(
            ZipWithEntry("part.xml", "<r/>"u8.ToArray()), 0, 0, fakeDirectorySize: 0xFFFFFFF0, fakeZip64EntryCount: 100_001);

        // Act
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(package, "drawing"));

        // Assert: refused with the entry-count explanation
        Assert.StartsWith("The drawing's package declares more than 100,000 entries", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a container whose only end-of-central-directory record does not validate is refused as a
    ///     misplaced directory: one whose directory offset points at a local header rather than a directory
    ///     header, and one followed by bytes its comment length does not cover.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_BrokenEndRecord_ThrowsMisplacedDirectoryRefusal()
    {
        // Arrange: a three-entry container whose record points its directory at offset 0, and one with trailing bytes
        var honest = ZipWithEntries(3, "<r/>"u8.ToArray());
        var wrongOffset = honest.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(wrongOffset.AsSpan(EndOfCentralDirectoryOffset(wrongOffset) + 16), 0);
        byte[] trailing = [.. honest, .. "junk"u8];

        // Act: check each with the production limits
        var offsetException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(wrongOffset, "drawing"));
        var trailingException = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtd(trailing, "drawing"));

        // Assert: both refused with the explanation that the directory does not fit where the record places it
        const string Expected = "The drawing's package declares a list of entries (its central directory) that does not "
            + "fit before the record that ends it, so DocDown cannot confirm safely how large that list is and does not "
            + "read this drawing.";
        Assert.Equal(Expected, offsetException.Message);
        Assert.Equal(Expected, trailingException.Message);
    }

    /// <summary>
    ///     Proves the first read of an entry is cut to what the prolog budget still allows: an entry whose
    ///     first element follows 400 spaces, decided within one ordinary 512-byte first read, is refused within a
    ///     300-byte budget and read within a 600-byte one.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_FirstReadBeyondRemainingBudget_ThrowsPrologBudgetRefusal()
    {
        // Arrange: one entry starting with 400 spaces, with budgets below and above its prolog
        var package = ZipWithEntry("part.xml", Encoding.ASCII.GetBytes(new string(' ', 400) + "<p/>"));
        var small = new OfficePackageGuard.ScanLimits(300, OfficePackageGuard.MaxCentralDirectoryBytes);
        var generous = new OfficePackageGuard.ScanLimits(600, OfficePackageGuard.MaxCentralDirectoryBytes);

        // Act: check it within each budget
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtdWithin(package, "drawing", small));
        var generousException = Record.Exception(() => OfficePackageGuard.ThrowIfDtdWithin(package, "drawing", generous));

        // Assert: refused within the small budget with its explanation, read within the generous one
        Assert.Equal(OfficePackageGuard.PrologBudgetMessage("drawing", 300), exception.Message);
        Assert.Null(generousException);
    }

    /// <summary>
    ///     Proves an entry is not read at all once fewer bytes of the prolog budget remain than telling its
    ///     encoding takes: a four-byte entry is refused within a three-byte budget and read within a four-byte one.
    /// </summary>
    [Fact]
    public void OfficePackageGuard_ThrowIfDtd_BudgetBelowEncodingProbe_ThrowsPrologBudgetRefusal()
    {
        // Arrange: one entry of four bytes, with budgets of three and four bytes
        var package = ZipWithEntry("part.xml", "<p/>"u8.ToArray());
        var tooSmall = new OfficePackageGuard.ScanLimits(3, OfficePackageGuard.MaxCentralDirectoryBytes);
        var enough = new OfficePackageGuard.ScanLimits(4, OfficePackageGuard.MaxCentralDirectoryBytes);

        // Act: check it within each budget
        var exception = Assert.Throws<InvalidDataException>(() => OfficePackageGuard.ThrowIfDtdWithin(package, "drawing", tooSmall));
        var enoughException = Record.Exception(() => OfficePackageGuard.ThrowIfDtdWithin(package, "drawing", enough));

        // Assert: refused within three bytes with the budget explanation, read within four
        Assert.Equal(OfficePackageGuard.PrologBudgetMessage("drawing", 3), exception.Message);
        Assert.Null(enoughException);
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
    ///     Prepares a document package with the production caps and rewrite budget and the given scan limits.
    /// </summary>
    /// <param name="package">The package bytes.</param>
    /// <param name="limits">The scan limits.</param>
    /// <returns>The prepared package.</returns>
    private static PreparedPackage Prepare(byte[] package, OfficePackageGuard.ScanLimits limits) =>
        OfficePackageGuard.Prepare(
            package, "document", OfficePackageGuard.MaxPartXmlBytes, OfficePackageGuard.MaxPackageXmlBytes,
            OfficePackageGuard.MaxRewriteBytes, limits);

    /// <summary>
    ///     Builds a Zip container of the given number of entries, each holding the same content.
    /// </summary>
    /// <param name="entryCount">The number of entries.</param>
    /// <param name="content">The content of every entry.</param>
    /// <returns>The container bytes.</returns>
    private static byte[] ZipWithEntries(int entryCount, byte[] content)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            for (var index = 0; index < entryCount; index++)
            {
                using var entry = archive.CreateEntry($"part{index.ToString(CultureInfo.InvariantCulture)}.xml").Open();
                entry.Write(content);
            }
        }

        return output.ToArray();
    }

    /// <summary>
    ///     Finds the end-of-central-directory record of a Zip container written without a comment.
    /// </summary>
    /// <param name="zip">The container bytes.</param>
    /// <returns>The record's offset.</returns>
    private static int EndOfCentralDirectoryOffset(byte[] zip)
    {
        var offset = zip.Length - 22;
        Assert.Equal(0x06054b50u, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(offset)));
        return offset;
    }

    /// <summary>
    ///     Reads the central-directory size a Zip container's end-of-central-directory record declares.
    /// </summary>
    /// <param name="zip">The container bytes, written without a comment or Zip64 record.</param>
    /// <returns>The declared size in bytes.</returns>
    private static long DeclaredDirectoryBytes(byte[] zip) =>
        BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(EndOfCentralDirectoryOffset(zip) + 12));

    /// <summary>
    ///     Copies a Zip container with a Zip64 end-of-central-directory record and locator inserted before its
    ///     classic record, declaring the given total entry count, and the classic record's counts set to 0xFFFF.
    /// </summary>
    /// <param name="zip">The container bytes, written without a comment or Zip64 record.</param>
    /// <param name="totalEntries">The total entry count the Zip64 record declares.</param>
    /// <returns>The new container bytes.</returns>
    /// <remarks>
    ///     The Zip64 record repeats the classic record's directory size and offset, so only its entry count
    ///     disagrees with the directory; the classic record's 0xFFFF counts tell a reader to use the Zip64 one.
    /// </remarks>
    private static byte[] WithZip64Record(byte[] zip, ulong totalEntries) =>
        WithZip64Record(zip, totalEntries, null, saturateClassicCounts: true, saturateClassicSize: false);

    /// <summary>
    ///     Copies a Zip container with a Zip64 end-of-central-directory record and locator inserted before its
    ///     classic record, declaring the given total entry count and, optionally, directory size.
    /// </summary>
    /// <param name="zip">The container bytes, written without a comment or Zip64 record.</param>
    /// <param name="totalEntries">The total entry count the Zip64 record declares.</param>
    /// <param name="directorySize">The directory size the Zip64 record declares, or null to repeat the classic record's.</param>
    /// <param name="saturateClassicCounts">Whether to set the classic record's entry counts to 0xFFFF, deferring to the Zip64 record.</param>
    /// <param name="saturateClassicSize">Whether to set the classic record's directory size to 0xFFFFFFFF, deferring likewise.</param>
    /// <returns>The new container bytes.</returns>
    /// <remarks>The Zip64 record repeats the classic record's directory offset; the directory itself is unchanged.</remarks>
    private static byte[] WithZip64Record(
        byte[] zip, ulong totalEntries, ulong? directorySize, bool saturateClassicCounts, bool saturateClassicSize)
    {
        var record = EndOfCentralDirectoryOffset(zip);
        var classicSize = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(record + 12));
        var directoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(record + 16));

        // The Zip64 end-of-central-directory record (56 bytes) and its locator (20 bytes)
        var zip64 = new byte[56 + 20];
        BinaryPrimitives.WriteUInt32LittleEndian(zip64.AsSpan(0), 0x06064b50);
        BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(4), 44);
        BinaryPrimitives.WriteUInt16LittleEndian(zip64.AsSpan(12), 45);
        BinaryPrimitives.WriteUInt16LittleEndian(zip64.AsSpan(14), 45);
        BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(24), totalEntries);
        BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(32), totalEntries);
        BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(40), directorySize ?? classicSize);
        BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(48), directoryOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(zip64.AsSpan(56), 0x07064b50);
        BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(64), (ulong)record);
        BinaryPrimitives.WriteUInt32LittleEndian(zip64.AsSpan(72), 1);

        // The classic record, its fields deferring to the Zip64 record where asked
        var classic = zip.AsSpan(record).ToArray();
        if (saturateClassicCounts)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(classic.AsSpan(8), 0xFFFF);
            BinaryPrimitives.WriteUInt16LittleEndian(classic.AsSpan(10), 0xFFFF);
        }

        if (saturateClassicSize)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(classic.AsSpan(12), 0xFFFFFFFF);
        }

        return [.. zip.AsSpan(0, record), .. zip64, .. classic];
    }

    /// <summary>
    ///     Finds the Zip64 locator of a container built by <see cref="WithZip64Record(byte[], ulong, ulong?, bool, bool)"/>.
    /// </summary>
    /// <param name="zip">The container bytes, with no comment.</param>
    /// <returns>The locator's offset: just before the classic record.</returns>
    private static int Zip64LocatorOffset(byte[] zip)
    {
        var locator = EndOfCentralDirectoryOffset(zip) - 20;
        Assert.Equal(0x07064b50u, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(locator)));
        return locator;
    }

    /// <summary>
    ///     Copies a Zip container with the central-directory size its end-of-central-directory record declares replaced.
    /// </summary>
    /// <param name="zip">The container bytes, written without a comment or Zip64 record.</param>
    /// <param name="size">The size to declare.</param>
    /// <returns>The new container bytes; the directory itself is unchanged.</returns>
    private static byte[] WithDeclaredDirectorySize(byte[] zip, uint size)
    {
        var copy = zip.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(copy.AsSpan(EndOfCentralDirectoryOffset(copy) + 12), size);
        return copy;
    }

    /// <summary>
    ///     Copies a Zip container with both entry counts its end-of-central-directory record declares replaced.
    /// </summary>
    /// <param name="zip">The container bytes, written without a comment or Zip64 record.</param>
    /// <param name="count">The count to declare, on this disk and in total.</param>
    /// <returns>The new container bytes; the directory itself is unchanged.</returns>
    private static byte[] WithDeclaredEntryCount(byte[] zip, ushort count)
    {
        var copy = zip.ToArray();
        var record = EndOfCentralDirectoryOffset(copy);
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(record + 8), count);
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(record + 10), count);
        return copy;
    }

    /// <summary>
    ///     Copies a Zip container with a comment that holds a fake end-of-central-directory record.
    /// </summary>
    /// <param name="zip">The container bytes, written without a comment.</param>
    /// <param name="before">The number of comment bytes before the fake record (and its Zip64 records, when asked).</param>
    /// <param name="after">The number of comment bytes after the fake record; 0 makes it end the comment.</param>
    /// <param name="fakeDirectorySize">The directory size the fake record declares.</param>
    /// <param name="fakeZip64EntryCount">
    ///     When set, a Zip64 record declaring this count (and a directory of <paramref name="fakeDirectorySize"/>
    ///     bytes at offset 0) and a locator pointing at it precede the fake record in the comment, and the fake
    ///     record's counts are 0xFFFF, deferring to it.
    /// </param>
    /// <returns>The new container bytes.</returns>
    /// <remarks>
    ///     The fake record is a copy of the genuine one, its comment length 0, with only the size (and, for
    ///     Zip64, the counts) changed; the other comment bytes are all <c>a</c>. The genuine record's comment
    ///     length covers the whole comment.
    /// </remarks>
    private static byte[] WithFakeRecordInComment(byte[] zip, int before, int after, uint fakeDirectorySize, ulong? fakeZip64EntryCount = null)
    {
        var record = EndOfCentralDirectoryOffset(zip);
        var fake = zip.AsSpan(record, 22).ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(fake.AsSpan(12), fakeDirectorySize);

        byte[] zip64 = [];
        if (fakeZip64EntryCount is { } count)
        {
            // The Zip64 record (56 bytes) and its locator (20 bytes), placed in the comment just before the fake
            zip64 = new byte[56 + 20];
            BinaryPrimitives.WriteUInt32LittleEndian(zip64.AsSpan(0), 0x06064b50);
            BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(4), 44);
            BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(24), count);
            BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(32), count);
            BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(40), fakeDirectorySize);
            BinaryPrimitives.WriteUInt32LittleEndian(zip64.AsSpan(56), 0x07064b50);
            BinaryPrimitives.WriteUInt64LittleEndian(zip64.AsSpan(64), (ulong)(record + 22 + before));
            BinaryPrimitives.WriteUInt32LittleEndian(zip64.AsSpan(72), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(fake.AsSpan(8), 0xFFFF);
            BinaryPrimitives.WriteUInt16LittleEndian(fake.AsSpan(10), 0xFFFF);
        }

        byte[] comment = [.. Enumerable.Repeat((byte)'a', before), .. zip64, .. fake, .. Enumerable.Repeat((byte)'a', after)];
        var copy = zip.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(record + 20), checked((ushort)comment.Length));
        return [.. copy, .. comment];
    }

    /// <summary>
    ///     Copies a Zip container with a comment of the given length appended to its end-of-central-directory record.
    /// </summary>
    /// <param name="zip">The container bytes, written without a comment.</param>
    /// <param name="length">The comment's length in bytes, at most 65,535.</param>
    /// <returns>The new container bytes.</returns>
    /// <remarks>The comment is all <c>a</c>, so it holds no record signature.</remarks>
    private static byte[] WithComment(byte[] zip, int length)
    {
        var copy = zip.ToArray();
        BinaryPrimitives.WriteUInt16LittleEndian(copy.AsSpan(EndOfCentralDirectoryOffset(copy) + 20), checked((ushort)length));
        return [.. copy, .. Enumerable.Repeat((byte)'a', length)];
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
