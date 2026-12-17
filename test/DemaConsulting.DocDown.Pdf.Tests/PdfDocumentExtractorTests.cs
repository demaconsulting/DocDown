using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf;
using DemaConsulting.DocDown.Pdf.Tests.TestData;
using DemaConsulting.DocDown.TestSupport;

namespace DemaConsulting.DocDown.Pdf.Tests;

/// <summary>
///     Unit tests for <see cref="PdfDocumentExtractor"/>, proving its identity, its cheap and safe
///     availability probe, its document-metadata reporting, its environment facts, its page-range
///     handling, its zero-count inventory reporting, and its self-test cases.
/// </summary>
/// <remarks>
///     These tests drive the extractor directly against a <see cref="RecordingSink"/> and a stub
///     context, so what the extractor emitted — and in what order — can be asserted without running
///     the real writers or touching the filesystem. The documents are generated fixtures, so the
///     unit is exercised against real PDFs rather than against a mock parser.
/// </remarks>
public class PdfDocumentExtractorTests
{
    /// <summary>Gets the ambient test cancellation token so async calls stay responsive to cancellation.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    ///     Proves the extractor declares the supported identity and selection properties.
    /// </summary>
    [Fact]
    public void PdfDocumentExtractor_Descriptor_DeclaredProperties_MatchTheSupportedContract()
    {
        // Arrange: a freshly constructed extractor
        var extractor = new PdfDocumentExtractor();

        // Assert: identity, format, and priority are the documented values
        Assert.Equal("pdf", extractor.Id);
        Assert.Equal("PDF (PdfKit)", extractor.DisplayName);
        Assert.Equal([DocumentFormat.Pdf], extractor.SupportedFormats);
        Assert.Equal(0, extractor.Priority);
    }

    /// <summary>
    ///     Proves the availability probe is unconditional, cheap, side-effect free, and does not offer rendering.
    /// </summary>
    [Fact]
    public void PdfDocumentExtractor_ProbeAvailability_ManagedOnlyBackend_ReportsAvailableWithoutIo()
    {
        // Arrange: an extractor and a stopwatch to bound the probe's cost
        var extractor = new PdfDocumentExtractor();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Act: probe repeatedly, since the contract permits the engine to call this often
        ExtractorAvailability availability = null!;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            availability = extractor.ProbeAvailability();
        }

        stopwatch.Stop();

        // Assert: always available, never claims page rendering, and far inside the 50 ms budget
        Assert.True(availability.IsAvailable);
        Assert.Null(availability.UnavailableReason);
        Assert.False(availability.ProvidesRenderedPages);
        Assert.True(stopwatch.Elapsed.TotalMilliseconds < 50 * 100,
            $"100 probes took {stopwatch.Elapsed.TotalMilliseconds}ms, which exceeds the per-probe budget");
    }

    /// <summary>
    ///     Proves the extractor reports the document's title, author, and page count.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_DocumentWithMetadata_ReportsTitleAuthorAndPageCount()
    {
        // Arrange: a three-page fixture whose metadata the builder recorded
        var sink = new RecordingSink();

        // Act: extract through a recording sink
        await ExtractAsync(PdfFixtures.MultiPage(3), sink);

        // Assert: the metadata the document declares is reported verbatim, and the page count is real
        var info = Assert.Single(sink.DocumentInfos);
        Assert.Equal("DocDown Multi Page", info.Title);
        Assert.Equal("DocDown Test Suite", info.Author);
        Assert.Equal(3, info.PageCount);
    }

    /// <summary>
    ///     Proves the declared title and author reach the self-reported metadata with PDF provenance.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_DocumentWithMetadata_ReportsDocumentMetadata()
    {
        // Arrange: a fixture whose metadata the builder recorded
        var sink = new RecordingSink();

        // Act: extract through a recording sink
        await ExtractAsync(PdfFixtures.MultiPage(3), sink);

        // Assert: title and author are reported verbatim and attributed to the document information
        var metadata = Assert.Single(sink.DocumentMetadata);
        Assert.Contains(
            metadata.Fields,
            field => field.Name == "title" && field.Value == "DocDown Multi Page"
                && field.Source == MetadataProvenance.PdfDocumentInformation);
        Assert.Contains(metadata.Fields, field => field.Name == "author" && field.Value == "DocDown Test Suite");
    }

    /// <summary>
    ///     Proves a document with no information dictionary reports its interesting fields as absent.
    /// </summary>
    [Fact]
    public void PdfDocumentExtractor_BuildDocumentMetadata_NoInformation_ReportsFieldsAbsent()
    {
        // Act: map a missing information dictionary
        var metadata = PdfDocumentExtractor.BuildDocumentMetadata(null);

        // Assert: nothing is invented, and the four interesting fields are listed as absent
        Assert.Empty(metadata.Fields);
        Assert.Equal(["title", "author", "subject", "keywords"], metadata.AbsentInteresting);
    }

    /// <summary>
    ///     Proves the extractor records the parser and the absence of page rendering as environment facts.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_AnyDocument_ReportsEnvironmentFacts()
    {
        // Arrange: a recording sink over a simple document
        var sink = new RecordingSink();

        // Act: extract through the sink
        await ExtractAsync(PdfFixtures.SimpleText(), sink);

        // Assert: the environment names what parsed the document and that rendering is not on offer,
        // both attributed to the DemaConsulting.DocDown.Pdf component that reported them
        Assert.Contains(sink.EnvironmentFacts, fact => fact.Key == "pdf.parser" && fact.Available == true && fact.Source == "DemaConsulting.DocDown.Pdf");
        var rendering = Assert.Single(sink.EnvironmentFacts, fact => fact.Key == "pdf.pageRendering");
        Assert.False(rendering.Available);
        Assert.Equal("DemaConsulting.DocDown.Pdf", rendering.Source);
    }

    /// <summary>
    ///     Proves annotations reach the sink as review comments located by page.
    /// </summary>
    /// <remarks>
    ///     The wording of a comment's location belongs to this unit rather than to the annotation
    ///     extractor, so it is asserted here: for a PDF the honest unit of position is the page,
    ///     because an annotation's rectangle locates it on the sheet rather than within the prose.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_AnnotatedDocument_ReportsReviewComments()
    {
        // Arrange: a recording sink over a two-page annotated document
        var sink = new RecordingSink();

        // Act: extract through the sink
        await ExtractAsync(PdfFixtures.WithAnnotations(), sink);

        // Assert: every reviewer remark arrived, each located by the page it was written on
        Assert.Equal(5, sink.ReviewComments.Count);
        var first = sink.ReviewComments[0];
        Assert.Equal("Alice Reviewer", first.Author);
        Assert.Equal("Section 2 needs a citation.", first.Body);
        Assert.Equal("Page 1", first.Location);
        Assert.Equal("Page 2", sink.ReviewComments[^1].Location);
    }

    /// <summary>
    ///     Proves the content inventory names the document's reviewer comments and how many distinct
    ///     people wrote them, counted from the same annotation walk that produced the comments.
    /// </summary>
    /// <remarks>
    ///     Reviewer commentary leaves <c>content.md</c> entirely, so the inventory is the only place
    ///     <c>summary.txt</c> says a PDF carries any at all; without it a reader paging through the
    ///     summary cannot tell an annotated document from a clean one. The annotations are read once
    ///     and shared between the inventory and the review comments, so the two can never disagree —
    ///     which is what asserting both counts against the same extraction checks. The unattributed
    ///     remark is excluded from the author count because the document names nobody for it.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_AnnotatedDocument_InventoriesComments()
    {
        // Arrange: a recording sink over the two-page annotated document
        var sink = new RecordingSink();

        // Act: extract through the sink
        await ExtractAsync(PdfFixtures.WithAnnotations(), sink);

        // Assert: the inventory counts match the comments actually reported
        Assert.Contains(sink.ContentFeatures, feature => feature is { Label: "comments", Count: 5, LookedFor: true });
        Assert.Contains(
            sink.ContentFeatures,
            feature => feature is { Label: "distinct comment authors", Count: 4, LookedFor: true });
        Assert.Equal(5, sink.ReviewComments.Count);
    }

    /// <summary>
    ///     Proves a page range narrows reviewer comments along with the content.
    /// </summary>
    /// <remarks>
    ///     Comments and content are driven from the same page selection, so a comment can never arrive
    ///     from a page the output does not contain.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_PageRange_RestrictsReviewComments()
    {
        // Arrange: the annotated document with only its second page requested
        var sink = new RecordingSink();
        var options = new ExtractionOptions { Pages = new PageRange(2, 2) };

        // Act: extract the requested range
        await ExtractAsync(PdfFixtures.WithAnnotations(), sink, options);

        // Assert: only the second page's remark is reported
        var only = Assert.Single(sink.ReviewComments);
        Assert.Equal("Page 2", only.Location);
        Assert.Equal("Rewrite this conclusion.", only.Body);
    }

    /// <summary>
    ///     Proves a document with no annotations reports no review comments.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_DocumentWithoutAnnotations_ReportsNoReviewComments()
    {
        // Arrange: a recording sink over an ordinary text document
        var sink = new RecordingSink();

        // Act: extract through the sink
        await ExtractAsync(PdfFixtures.SimpleText(), sink);

        // Assert: nothing is reported, so Core has no reason to write a review-comments artifact
        Assert.Empty(sink.ReviewComments);
    }

    /// <summary>
    ///     Proves a requested page range restricts what is extracted.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_PageRange_ExtractsOnlyTheRequestedPages()
    {
        // Arrange: a four-page document with only pages two and three requested
        var sink = new RecordingSink();
        var options = new ExtractionOptions { Pages = new PageRange(2, 3) };

        // Act: extract the requested range
        await ExtractAsync(PdfFixtures.MultiPage(4), sink, options);

        // Assert: the markdown carries only the in-range pages, and the part count records the slice
        var content = string.Concat(sink.ContentWrites);
        Assert.Contains("Page 2 marker", content, StringComparison.Ordinal);
        Assert.Contains("Page 3 marker", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Page 1 marker", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Page 4 marker", content, StringComparison.Ordinal);
        Assert.Equal(2, sink.DocumentInfos[0].PartCount);
    }

    /// <summary>
    ///     Proves a text-free scanned document still writes image-backed content, reports zero text
    ///     counts, and counts the page as having no text layer in the inventory rather than in a note.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_NoTextLayer_WritesImageBackedContentAndCountsPageWithoutTextLayer()
    {
        // Arrange: a purely graphical page carrying no glyphs at all
        var sink = new RecordingSink();

        // Act: extract the scanned document
        var outcome = await ExtractAsync(PdfFixtures.NoTextLayer(), sink);

        // Assert: the extraction still produces output, but no headings or paragraphs were counted
        Assert.Equal(ExtractionOutcome.Produced, outcome);
        var content = Assert.Single(sink.ContentWrites);
        Assert.Contains("<!-- docdown:page 1 -->", content, StringComparison.Ordinal);
        Assert.Contains("](images/0001-image.png)", content, StringComparison.Ordinal);
        Assert.DoesNotContain("quick brown fox", content, StringComparison.Ordinal);
        Assert.Empty(sink.Notes);
        Assert.Collection(
            sink.ContentFeatures,
            feature =>
            {
                Assert.Equal("pages", feature.Label);
                Assert.Equal(1, feature.Count);
            },
            feature =>
            {
                Assert.Equal("headings", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("paragraphs", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("tables", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("list items", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("hidden characters omitted", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("pages without a text layer", feature.Label);
                Assert.Equal(1, feature.Count);
                Assert.Equal("page 1; likely scanned, and DocDown performs no OCR", feature.Detail);
            },
            feature =>
            {
                Assert.Equal("inline images", feature.Label);
                Assert.Equal(1, feature.Count);
            },
            feature =>
            {
                Assert.Equal("comments", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("distinct comment authors", feature.Label);
                Assert.Equal(0, feature.Count);
            });
    }

    /// <summary>
    ///     Proves the tables and list items written to the content are counted in the inventory
    ///     under the Word backend's labels.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_TablesAndLists_InventoriesTablesAndListItems()
    {
        // Arrange: a document with one ruled table, one with two ruled tables on a page, one with a
        // ruled table on each of two pages, and one with two lists of three items each
        var tableSink = new RecordingSink();
        var twoTablesSink = new RecordingSink();
        var twoPagesSink = new RecordingSink();
        var listSink = new RecordingSink();

        // Act: extract them all
        await ExtractAsync(PdfFidelityFixtures.WithRuledTable(), tableSink);
        await ExtractAsync(PdfFidelityFixtures.WithTwoRuledTables(), twoTablesSink);
        await ExtractAsync(PdfFidelityFixtures.WithRuledTablesOnTwoPages(), twoPagesSink);
        await ExtractAsync(PdfFidelityFixtures.WithUntaggedLists(), listSink);

        // Assert: one table, two tables, two tables, and six list items
        Assert.Equal(1, Assert.Single(tableSink.ContentFeatures, feature => feature.Label == "tables").Count);
        Assert.Equal(0, Assert.Single(tableSink.ContentFeatures, feature => feature.Label == "list items").Count);
        Assert.Equal(2, Assert.Single(twoTablesSink.ContentFeatures, feature => feature.Label == "tables").Count);
        Assert.Equal(2, Assert.Single(twoPagesSink.ContentFeatures, feature => feature.Label == "tables").Count);
        Assert.Equal(6, Assert.Single(listSink.ContentFeatures, feature => feature.Label == "list items").Count);
        Assert.Equal(0, Assert.Single(listSink.ContentFeatures, feature => feature.Label == "tables").Count);
    }

    /// <summary>
    ///     Proves the problems PdfKit records while reading a page are reported as one aggregated note.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_RepeatedContentIssue_ReportsOneAggregatedNote()
    {
        // Arrange: a page whose content uses an unknown operator 500 times
        var sink = new RecordingSink();

        // Act: extract it
        await ExtractAsync(PdfFidelityFixtures.WithRepeatedContentIssue(), sink);

        // Assert: one note counts the 500 issues under their code
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal(
            "The PDF reader reported 500 drawing operations it could not apply (content.unknown-operator) on page 1.",
            note);
    }

    /// <summary>
    ///     Proves the issues of a repaired document are left to the repair note, which already
    ///     describes them, rather than reported a second time.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_RepairedDocument_LeavesItsIssuesToTheRepairNote()
    {
        // Arrange: a two-page file truncated after its first page, which PdfKit repairs
        var sink = new RecordingSink();

        // Act: extract it
        await ExtractAsync(PdfFixtures.TruncatedAfterFirstPage(), sink);

        // Assert: the repair note is the only note
        var note = Assert.Single(sink.Notes).Message;
        Assert.StartsWith("The PDF is damaged and had to be repaired", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the text of a CID font that uses a predefined CJK CMap and has no ToUnicode map is
    ///     extracted through the registered CJK CMaps.
    /// </summary>
    /// <remarks>
    ///     The font names <c>UniJIS-UCS2-H</c> and carries no ToUnicode map, so only the predefined
    ///     CMap and the Adobe-Japan1 CID to Unicode map can turn its codes into text.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_CjkPredefinedCMapFont_ExtractsText()
    {
        // Arrange: a page whose Japanese line is drawn with a predefined-CMap CID font
        var sink = new RecordingSink();

        // Act: extract the document
        await ExtractAsync(PdfFidelityFixtures.WithCjkPredefinedCMapText(), sink);

        // Assert: the Japanese text is in the content, and no glyph was left without text
        var content = Assert.Single(sink.ContentWrites);
        Assert.Contains(PdfFidelityFixtures.CjkText, content, StringComparison.Ordinal);
        Assert.DoesNotContain('\uFFFD', content);
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a document with no pages completes with explicit zero-count inventory rather than throwing.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_ZeroPageDocument_ReportsZeroCountInventoryWithoutThrowing()
    {
        // Arrange: a valid document declaring no pages
        var sink = new RecordingSink();

        // Act: extract the empty document
        var outcome = await ExtractAsync(PdfFixtures.ZeroPage(), sink);

        // Assert: no exception, a produced outcome, title-only content, and zero-count inventory
        Assert.Equal(ExtractionOutcome.Produced, outcome);
        Assert.Equal(0, Assert.Single(sink.DocumentInfos).PageCount);
        var content = Assert.Single(sink.ContentWrites);
        Assert.StartsWith("# DocDown Empty", content, StringComparison.Ordinal);
        Assert.DoesNotContain("<!-- docdown:page", content, StringComparison.Ordinal);
        Assert.Empty(sink.Images);
        Assert.Empty(sink.Notes);
        Assert.Collection(
            sink.ContentFeatures,
            feature =>
            {
                Assert.Equal("pages", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("headings", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("paragraphs", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("tables", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("list items", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("hidden characters omitted", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("inline images", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("comments", feature.Label);
                Assert.Equal(0, feature.Count);
            },
            feature =>
            {
                Assert.Equal("distinct comment authors", feature.Label);
                Assert.Equal(0, feature.Count);
            });
    }

    /// <summary>
    ///     Proves a malformed document's parser fault propagates for Core to convert.
    /// </summary>
    /// <remarks>
    ///     The extractor deliberately does not translate parser faults itself: Core catches any
    ///     backend exception and turns it into a structured failure with the full layout still
    ///     written, so translating here would duplicate that machinery and lose the parser's own
    ///     explanation. This test pins that contract at the unit boundary. The parser repairs the
    ///     truncated file but recovers no page from it, and reports that as an error of its own
    ///     (<c>pages.none-recoverable</c>), which the extractor reports as damage rather than as an
    ///     empty document.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_MalformedDocument_PropagatesParserFaultForCore()
    {
        // Arrange: a truncated document with no cross-reference table
        var sink = new RecordingSink();

        // Act + Assert: the fault surfaces rather than being flattened into an outcome, and says why
        var exception = await Assert.ThrowsAnyAsync<Exception>(
            async () => await ExtractAsync(PdfFixtures.Malformed(), sink));
        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
        Assert.IsType<InvalidDataException>(exception);
        Assert.Contains("damaged", exception.Message, StringComparison.Ordinal);
        Assert.Contains("no page could be recovered", exception.Message, StringComparison.Ordinal);

        // Assert: the parser's issues are described inside one sentence without doubled punctuation
        Assert.EndsWith(").", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(".)", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an intact document whose page tree declares pages none of which can be recovered
    ///     surfaces as a damage fault for Core to convert, not as an empty document.
    /// </summary>
    /// <remarks>
    ///     The file needs no repair, so the repair flag says nothing; PdfKit reports the lost pages
    ///     as an error of its own (<c>pages.none-recoverable</c>), and that is what the extractor
    ///     turns into the fault. The explanation states how many pages the page tree declares, so the
    ///     reader can tell pages were lost rather than that the document was empty.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_UnrecoverablePageTree_PropagatesDamageFaultForCore()
    {
        // Arrange: an intact document whose page tree declares two pages and lists none
        var sink = new RecordingSink();

        // Act + Assert: the fault surfaces, naming the damage, the declared pages, and the loss
        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            async () => await ExtractAsync(PdfFixtures.WithUnrecoverablePageTree(), sink));
        Assert.Contains("damaged", exception.Message, StringComparison.Ordinal);
        Assert.Contains("declares 2 pages", exception.Message, StringComparison.Ordinal);
        Assert.Contains("no page could be recovered", exception.Message, StringComparison.Ordinal);

        // Assert: the parser's issues are described by code inside one sentence, never by their message
        Assert.Contains("(" + global::DemaConsulting.PdfKit.PdfErrorCodes.PagesNoneRecoverable + ")", exception.Message, StringComparison.Ordinal);
        Assert.EndsWith(").", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(".)", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves a document truncated before its page tree surfaces as a damage fault for Core to
    ///     convert, not as an empty document.
    /// </summary>
    /// <remarks>
    ///     The cut takes the page tree object itself, so PdfKit's repair finds no tree, reports that it
    ///     cannot reach any page (<c>page.access-failure</c>), and with it that no page could be
    ///     recovered (<c>pages.none-recoverable</c>), with no declared count to compare. The extractor
    ///     must recognize that loss too, and say the file was rebuilt.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_TruncatedBeforePageTree_PropagatesDamageFaultForCore()
    {
        // Arrange: a document cut off where its page tree begins
        var sink = new RecordingSink();

        // Act + Assert: the fault surfaces, naming the damage, the loss, and the rebuild
        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            async () => await ExtractAsync(PdfFixtures.TruncatedBeforePageTree(), sink));
        Assert.Contains("damaged", exception.Message, StringComparison.Ordinal);
        Assert.Contains("no page could be recovered", exception.Message, StringComparison.Ordinal);
        Assert.Contains("rebuilt", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("declares", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an encrypted document's parser fault propagates for Core to convert.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_EncryptedDocument_PropagatesParserFaultForCore()
    {
        // Arrange: a valid document behind a security handler the parser does not implement
        var sink = new RecordingSink();

        // Act + Assert: the fault surfaces with an explanation naming the condition
        var exception = await Assert.ThrowsAnyAsync<Exception>(
            async () => await ExtractAsync(PdfFixtures.Encrypted(), sink));
        Assert.Contains("encrypted", exception.Message, StringComparison.OrdinalIgnoreCase);

        // Assert: the parser's own exception is kept as the cause, so its explanation is not lost
        Assert.IsAssignableFrom<global::DemaConsulting.PdfKit.PdfException>(exception.InnerException);
    }

    /// <summary>
    ///     Proves a document protected by a password the caller did not supply surfaces as an
    ///     encryption fault for Core to convert.
    /// </summary>
    /// <remarks>
    ///     The fixture is written by PdfKit with AES-256 encryption under the standard security
    ///     handler, which PdfKit implements, so this is the ordinary password-protected PDF: PdfKit
    ///     tries the empty password, finds it wrong, and refuses. DocDown never supplies a password,
    ///     so that failed attempt is the only wrong-password case there is. The fault must name
    ///     encryption whatever the parser's own wording, and keep the parser's exception as its cause.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_PasswordProtectedDocument_PropagatesEncryptionFaultForCore()
    {
        // Arrange: a document behind the standard handler with an unknown user password
        var sink = new RecordingSink();

        // Act + Assert: the fault surfaces with an explanation naming encryption
        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            async () => await ExtractAsync(PdfFixtures.PasswordProtected(), sink));
        Assert.Contains("encrypted", exception.Message, StringComparison.OrdinalIgnoreCase);

        // Assert: the parser's password exception is kept as the cause
        Assert.IsType<global::DemaConsulting.PdfKit.PdfPasswordException>(exception.InnerException);
    }

    /// <summary>
    ///     Proves an encrypted document whose user password is empty is extracted like any other.
    /// </summary>
    /// <remarks>
    ///     The fixture is written by PdfKit with AES-256 encryption, an empty user password, and an
    ///     owner password. PdfKit tries the empty password itself, so the document opens without one
    ///     being supplied, and its encryption must neither fault the extraction nor hide its text.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_EmptyUserPasswordDocument_ExtractsContent()
    {
        // Arrange: a document encrypted with an empty user password and an owner password
        var sink = new RecordingSink();

        // Act: extract it
        var outcome = await ExtractAsync(PdfFixtures.EmptyUserPassword(), sink);

        // Assert: the extraction is produced, its one page reported and its text written
        Assert.Equal(ExtractionOutcome.Produced, outcome);
        Assert.Equal(1, Assert.Single(sink.DocumentInfos).PageCount);
        var markdown = Assert.Single(sink.ContentWrites);
        Assert.Contains(PdfFixtures.EmptyUserPasswordText, markdown, StringComparison.Ordinal);

        // Assert: and nothing about the extraction mentions encryption
        Assert.DoesNotContain(sink.Notes, note => note.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Proves a document refused for an unsupported feature other than encryption surfaces as a
    ///     fault naming that feature, never as an encryption fault.
    /// </summary>
    /// <remarks>
    ///     The fixture is unencrypted; its catalog sits in an object stream compressed with a filter
    ///     PdfKit does not implement, so PdfKit throws the same exception type it uses for an
    ///     unsupported security handler, but with a filter code. Calling that encryption would send
    ///     the reader looking for a password that does not exist, so the fault must name the filter
    ///     and PdfKit's code, and keep PdfKit's exception as its cause.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_UnsupportedFeatureDocument_PropagatesFeatureFaultForCore()
    {
        // Arrange: an unencrypted document whose catalog is behind an unsupported filter
        var sink = new RecordingSink();

        // Act + Assert: the fault surfaces with an explanation naming the unsupported feature
        var exception = await Assert.ThrowsAsync<InvalidDataException>(
            async () => await ExtractAsync(PdfFixtures.WithUnsupportedObjectStreamFilter(), sink));
        Assert.Contains("does not support", exception.Message, StringComparison.Ordinal);
        Assert.Contains("UnknownDecode", exception.Message, StringComparison.Ordinal);
        Assert.Contains(global::DemaConsulting.PdfKit.PdfErrorCodes.FilterUnsupported, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("encrypted", exception.Message, StringComparison.OrdinalIgnoreCase);

        // Assert: the parser's unsupported-feature exception is kept as the cause
        var cause = Assert.IsType<global::DemaConsulting.PdfKit.PdfUnsupportedFeatureException>(exception.InnerException);
        Assert.Equal(global::DemaConsulting.PdfKit.PdfErrorCodes.FilterUnsupported, cause.Code);
    }

    /// <summary>
    ///     Proves a damaged document the parser repairs is extracted as far as it was recovered, with a
    ///     note saying it was repaired.
    /// </summary>
    /// <remarks>
    ///     The fixture is a two-page file cut off after its first page. PdfKit rebuilds its structure
    ///     and recovers that page, so the extraction is produced from it; the note is what stops the
    ///     one-page result from looking like the whole document.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_RepairedDocumentWithPages_ExtractsRecoveredPagesWithRepairNote()
    {
        // Arrange: a two-page document truncated after its first page
        var sink = new RecordingSink();

        // Act: extract it
        var outcome = await ExtractAsync(PdfFixtures.TruncatedAfterFirstPage(), sink);

        // Assert: the recovered page is extracted and the lost one is not invented
        Assert.Equal(ExtractionOutcome.Produced, outcome);
        Assert.Equal(1, Assert.Single(sink.DocumentInfos).PageCount);
        var markdown = Assert.Single(sink.ContentWrites);
        Assert.Contains("Recovered page one.", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("Lost page two.", markdown, StringComparison.Ordinal);

        // Assert: and one note states the repair, the pages recovered, and the kinds of damage found
        var note = Assert.Single(sink.Notes, candidate => candidate.Message.Contains("repaired", StringComparison.Ordinal));
        Assert.Contains("damaged", note.Message, StringComparison.Ordinal);
        Assert.Contains("1 page was recovered", note.Message, StringComparison.Ordinal);
        Assert.Contains("page tree", note.Message, StringComparison.Ordinal);
        Assert.EndsWith(").", note.Message, StringComparison.Ordinal);

        // Assert: the damage is described by PdfKit's codes, never by its messages
        using var parsed = global::DemaConsulting.PdfKit.PdfDocument.Open(PdfFixtures.TruncatedAfterFirstPage());
        Assert.NotEmpty(parsed.Issues);
        Assert.Contains(parsed.Issues, issue => note.Message.Contains($"({issue.Code})", StringComparison.Ordinal));
        Assert.All(parsed.Issues, issue => Assert.DoesNotContain(issue.Message.Trim().TrimEnd('.'), note.Message, StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves a damaged document the parser repairs that declares no pages is extracted with zero
    ///     counts and a repair note that does not claim pages were lost.
    /// </summary>
    /// <remarks>
    ///     The fixture's page tree is valid and empty, but its cross-reference table and trailer are
    ///     gone, so PdfKit must rebuild the file's structure; it records the repair and no page loss.
    ///     The document is therefore not unreadable, and the note must say it was repaired and
    ///     declares no pages rather than count zero recovered pages.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_RepairedZeroPageDocument_ReportsZeroCountsWithRepairNote()
    {
        // Arrange: a document declaring no pages that has lost its cross-reference table
        var sink = new RecordingSink();

        // Act: extract it
        var outcome = await ExtractAsync(PdfFixtures.RepairedZeroPage(), sink);

        // Assert: the extraction is produced with no page and zero counts
        Assert.Equal(ExtractionOutcome.Produced, outcome);
        Assert.Equal(0, Assert.Single(sink.DocumentInfos).PageCount);
        Assert.DoesNotContain("<!-- docdown:page", Assert.Single(sink.ContentWrites), StringComparison.Ordinal);
        Assert.All(sink.ContentFeatures, feature => Assert.Equal(0, feature.Count));

        // Assert: and its one note states the repair and that the document declares no pages
        var note = Assert.Single(sink.Notes).Message;
        Assert.Contains("damaged and had to be repaired", note, StringComparison.Ordinal);
        Assert.Contains("declares no pages", note, StringComparison.Ordinal);
        Assert.DoesNotContain("pages were recovered", note, StringComparison.Ordinal);
        Assert.DoesNotContain("not included", note, StringComparison.Ordinal);
        Assert.EndsWith(".", note, StringComparison.Ordinal);
        Assert.DoesNotContain("..", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves an intact document records no repair note.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_IntactDocument_RecordsNoRepairNote()
    {
        // Arrange: an ordinary, undamaged document
        var sink = new RecordingSink();

        // Act: extract it
        await ExtractAsync(PdfFixtures.MultiPage(2), sink);

        // Assert: nothing claims a repair that did not happen
        Assert.DoesNotContain(sink.Notes, note => note.Message.Contains("repaired", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves an unreadable document information dictionary costs only the metadata, with a note.
    /// </summary>
    /// <remarks>
    ///     The information dictionary is the document's account of itself, not its content. A damaged
    ///     one must leave the extraction produced, the text intact, and every declared property
    ///     reported as absent rather than guessed.
    /// </remarks>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_UnreadableInformation_ReportsMetadataAbsentWithNote()
    {
        // Arrange: a readable page behind an information dictionary that cannot be parsed
        var sink = new RecordingSink();

        // Act: extract it
        var outcome = await ExtractAsync(PdfFixtures.WithUnreadableInformation(), sink);

        // Assert: the extraction is produced and the text is delivered
        Assert.Equal(ExtractionOutcome.Produced, outcome);
        Assert.Contains("Readable body text.", Assert.Single(sink.ContentWrites), StringComparison.Ordinal);

        // Assert: no title or author is claimed, and the metadata lists its fields as absent
        var info = Assert.Single(sink.DocumentInfos);
        Assert.Null(info.Title);
        Assert.Null(info.Author);
        Assert.Equal(1, info.PageCount);
        var metadata = Assert.Single(sink.DocumentMetadata);
        Assert.Empty(metadata.Fields);
        Assert.Equal(["title", "author", "subject", "keywords"], metadata.AbsentInteresting);

        // Assert: and a note says why
        var note = Assert.Single(sink.Notes);
        Assert.Contains("document information dictionary could not be read", note.Message, StringComparison.Ordinal);
        Assert.Contains("reported as absent", note.Message, StringComparison.Ordinal);
    }
    /// <summary>
    ///     Proves the extractor contributes the documented self-test cases.
    /// </summary>
    [Fact]
    public void PdfDocumentExtractor_GetSelfTestCases_DeployedBackend_ReturnsParseAndRenderingCases()
    {
        // Arrange: an extractor and a work folder for the cases to run against
        var extractor = new PdfDocumentExtractor();
        using var work = new TempScratch();
        var context = new SelfTestContext(work.Path, Ct);

        // Act: enumerate the cases and run each one
        var cases = extractor.GetSelfTestCases().ToList();
        var parse = Assert.Single(cases, candidate => candidate.Name == "pdf.parseRoundTrip").Run(context);
        var rendering = Assert.Single(cases, candidate => candidate.Name == "pdf.pageRendering").Run(context);

        // Assert: the parser proves itself here, and the capability this package lacks is skipped
        Assert.All(cases, candidate => Assert.Equal("pdf", candidate.Category));
        Assert.Equal(SelfTestStatus.Passed, parse.Status);
        Assert.Equal(SelfTestStatus.Skipped, rendering.Status);
        Assert.False(string.IsNullOrWhiteSpace(rendering.Message));
    }

    /// <summary>
    ///     Proves a null context is rejected as a caller error.
    /// </summary>
    [Fact]
    public async Task PdfDocumentExtractor_ExtractAsync_NullContext_ThrowsArgumentNullException()
    {
        // Arrange: an extractor and a valid source with no context
        var extractor = new PdfDocumentExtractor();
        var source = DocumentSource.FromStream(new MemoryStream(PdfFixtures.SimpleText()), "simple.pdf");

        // Act + Assert: the context is the extractor's only channel and is mandatory
        await Assert.ThrowsAsync<ArgumentNullException>(
            async () => await extractor.ExtractAsync(source, null!));
    }

    /// <summary>
    ///     Runs the extractor over a generated document with a recording sink.
    /// </summary>
    /// <param name="document">The generated document bytes.</param>
    /// <param name="sink">The sink to record through.</param>
    /// <param name="options">The options to extract with, or <see langword="null"/> for the defaults.</param>
    /// <returns>The extractor's own view of the outcome.</returns>
    /// <remarks>
    ///     Uses a stream-backed source so the unit's own buffering of a possibly non-seekable stream
    ///     is exercised on every scenario rather than only where it is asserted.
    /// </remarks>
    private static async ValueTask<ExtractionOutcome> ExtractAsync(
        byte[] document, RecordingSink sink, ExtractionOptions? options = null)
    {
        var extractor = new PdfDocumentExtractor();
        using var stream = new MemoryStream(document);
        var source = DocumentSource.FromStream(stream, "fixture.pdf");
        var context = new StubExtractionContext(options ?? new ExtractionOptions(), sink, Ct);
        return await extractor.ExtractAsync(source, context);
    }
}

/// <summary>
///     A minimal <see cref="IExtractionContext"/> for driving an extractor outside the engine.
/// </summary>
/// <remarks>
///     The engine's real context is assembled from a selection result and an environment the engine
///     owns, none of which a unit test of a backend needs. Supplying a plain stand-in keeps these
///     tests scoped to the extractor rather than to the engine that normally builds the context.
///     Immutable after construction.
/// </remarks>
internal sealed class StubExtractionContext : IExtractionContext
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="StubExtractionContext"/> class.
    /// </summary>
    /// <param name="options">The options the extractor should observe.</param>
    /// <param name="sink">The sink the extractor writes through.</param>
    /// <param name="cancellationToken">The token the extractor should observe.</param>
    /// <remarks>Fills the detection, selection, and environment members with values matching the PDF backend.</remarks>
    public StubExtractionContext(ExtractionOptions options, IExtractionSink sink, CancellationToken cancellationToken)
    {
        Options = options;
        Sink = sink;
        CancellationToken = cancellationToken;
        DetectedFormat = new FormatDetection(DocumentFormat.Pdf, DetectionBasis.Extension);
        SelectedExtractor = new ExtractorDescriptor("pdf", "PDF (PdfKit)", [DocumentFormat.Pdf], 0);
        Environment = new ExtractionEnvironment("TestOS", "X64", "test-runtime", "test-rid", []);
    }

    /// <inheritdoc />
    public ExtractionOptions Options { get; }

    /// <inheritdoc />
    public IExtractionSink Sink { get; }

    /// <inheritdoc />
    public FormatDetection DetectedFormat { get; }

    /// <inheritdoc />
    public ExtractorDescriptor SelectedExtractor { get; }

    /// <inheritdoc />
    public ExtractionEnvironment Environment { get; }

    /// <inheritdoc />
    public CancellationToken CancellationToken { get; }
}
