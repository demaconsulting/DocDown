using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.PdfKit;

namespace DemaConsulting.DocDown.Pdf.Tests;

/// <summary>
///     Unit tests for the PDF issue notes, proving how the problems PdfKit records are aggregated
///     into plain notes per page and per code, and which ones are left to other notes.
/// </summary>
/// <remarks>
///     The issues are built directly as PdfKit <see cref="PdfIssue"/> records, so every filtering
///     and aggregation rule is exercised on exactly the issue it concerns; the end-to-end path from a
///     real damaged page is proven at the system level.
/// </remarks>
public class PdfIssueNotesTests
{
    /// <summary>A context in which no other note was recorded.</summary>
    private static readonly PdfIssueNoteContext NothingElseReported = new(new HashSet<int>(), MetadataNoteRecorded: false);

    /// <summary>
    ///     Proves many issues of one code on one page become one note with their count and code.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_Report_RepeatedIssuesOnOnePage_AggregatesIntoOneNoteWithCount()
    {
        // Arrange: 500 identical unknown-operator warnings and one font defect on page 5
        var issues = Enumerable.Range(0, 500)
            .Select(_ => Issue(PdfIssueKind.ContentOperation, PdfErrorCodes.ContentUnknownOperator, 4))
            .Append(Issue(PdfIssueKind.FontDefect, PdfErrorCodes.FontDefect, 4));
        var sink = new RecordingSink();

        // Act: report them
        PdfIssueNotes.Report(sink, issues, NothingElseReported);

        // Assert: one note names the page, each code with its count, in code order
        var note = Assert.Single(sink.Notes).Message;
        Assert.Equal(
            "Page 5: the PDF reader reported problems on this page: "
            + $"500 drawing operations it could not apply ({PdfErrorCodes.ContentUnknownOperator}); "
            + $"1 font defect that can make text wrong or missing ({PdfErrorCodes.FontDefect}).",
            note);
    }

    /// <summary>
    ///     Proves an informational issue, which lost no content, is not reported.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_Report_InformationalIssue_IsSkipped()
    {
        // Arrange: an informational issue on page 1
        var sink = new RecordingSink();

        // Act: report it
        PdfIssueNotes.Report(
            sink, [Issue(PdfIssueKind.Other, PdfErrorCodes.IssueOther, 0, PdfIssueSeverity.Information)], NothingElseReported);

        // Assert: nothing is reported
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves issues whose condition another note already states are not reported again.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_Report_ConditionsReportedElsewhere_AreSkipped()
    {
        // Arrange: hidden text, unmapped glyphs, image and annotation defects, a limit on a truncated
        // page, and a metadata defect after the unreadable-information note
        PdfIssue[] issues =
        [
            Issue(PdfIssueKind.HiddenText, PdfErrorCodes.TextHidden, 0),
            Issue(PdfIssueKind.UnmappedGlyphs, PdfErrorCodes.TextUnmappedGlyphs, 0),
            Issue(PdfIssueKind.PrivateUseCharacters, PdfErrorCodes.TextPrivateUse, 0, PdfIssueSeverity.Warning),
            Issue(PdfIssueKind.ImageDefect, PdfErrorCodes.ImageDefect, 0),
            Issue(PdfIssueKind.AnnotationDefect, PdfErrorCodes.AnnotationDefect, 0),
            Issue(PdfIssueKind.LimitReached, PdfErrorCodes.LimitExceeded, 2, PdfIssueSeverity.Error) with { LimitName = "MaxLetters" },
            Issue(PdfIssueKind.MetadataDefect, PdfErrorCodes.MetadataDefect, null)
        ];
        var sink = new RecordingSink();

        // Act: report them with the truncation and metadata notes already recorded
        PdfIssueNotes.Report(sink, issues, new PdfIssueNoteContext(new HashSet<int> { 2 }, MetadataNoteRecorded: true));

        // Assert: nothing is reported twice
        Assert.Empty(sink.Notes);
    }

    /// <summary>
    ///     Proves a region-detection limit on a truncated page is still reported, because the
    ///     truncation note covers only the text.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_Report_RegionLimitOnTruncatedPage_IsStillReported()
    {
        // Arrange: a ruling limit reached on a page the truncation note already names
        var issue = Issue(PdfIssueKind.LimitReached, PdfErrorCodes.LimitExceeded, 2, PdfIssueSeverity.Error) with { LimitName = "MaxRulings" };
        var sink = new RecordingSink();

        // Act: report it
        PdfIssueNotes.Report(sink, [issue], new PdfIssueNoteContext(new HashSet<int> { 2 }, MetadataNoteRecorded: false));

        // Assert: the limit is reported for page 3
        var note = Assert.Single(sink.Notes).Message;
        Assert.StartsWith("Page 3: ", note, StringComparison.Ordinal);
        Assert.Contains($"1 processing limit that cut its work short ({PdfErrorCodes.LimitExceeded})", note, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Proves the document-level note comes first, then the pages in ascending order, and that an
    ///     issue message is never quoted.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_Report_DocumentAndPageIssues_ReportsDocumentFirstThenPagesWithoutQuoting()
    {
        // Arrange: issues on page 3, on the document, and on page 1, with messages that must not leak
        PdfIssue[] issues =
        [
            Issue(PdfIssueKind.UnreadableStream, PdfErrorCodes.ContentUnreadable, 2, PdfIssueSeverity.Error),
            Issue(PdfIssueKind.StructureDefect, PdfErrorCodes.StructureDefect, null),
            Issue(PdfIssueKind.ContentSyntax, PdfErrorCodes.ContentSyntaxError, 0)
        ];
        var sink = new RecordingSink();

        // Act: report them
        PdfIssueNotes.Report(sink, issues, NothingElseReported);

        // Assert: document, page 1, page 3 — and no message text
        Assert.Collection(
            sink.Notes,
            note => Assert.Equal(
                "The PDF reader reported problems with the document as a whole: "
                + $"1 defect in the document's tag structure ({PdfErrorCodes.StructureDefect}).",
                note.Message),
            note => Assert.StartsWith("Page 1: ", note.Message, StringComparison.Ordinal),
            note => Assert.StartsWith("Page 3: ", note.Message, StringComparison.Ordinal));
        Assert.DoesNotContain(sink.Notes, note => note.Message.Contains("secret", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves an issue of a kind PdfKit adds later is still reported, with a generic phrase and its code.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_Report_UnknownKind_UsesGenericPhraseAndCode()
    {
        // Arrange: an issue whose kind this unit does not know
        var sink = new RecordingSink();

        // Act: report it
        PdfIssueNotes.Report(sink, [Issue((PdfIssueKind)999, "future.code", 0)], NothingElseReported);

        // Assert: the code identifies it exactly
        Assert.Equal(
            "Page 1: the PDF reader reported problems on this page: 1 other problem (future.code).",
            Assert.Single(sink.Notes).Message);
    }

    /// <summary>
    ///     Proves a null sink is rejected as a caller error.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_Report_NullSink_ThrowsArgumentNullException()
    {
        // Act + Assert: the sink is the unit's only output channel and is mandatory
        Assert.Throws<ArgumentNullException>(() => PdfIssueNotes.Report(null!, [], NothingElseReported));
    }

    /// <summary>
    ///     Builds one PdfKit issue.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="code">The stable code.</param>
    /// <param name="pageIndex">The zero-based page, or <see langword="null"/> for the document.</param>
    /// <param name="severity">The severity; a warning by default.</param>
    /// <returns>The issue, whose message is text that must never reach a note.</returns>
    /// <remarks>Pure.</remarks>
    private static PdfIssue Issue(
        PdfIssueKind kind, string code, int? pageIndex, PdfIssueSeverity severity = PdfIssueSeverity.Warning) =>
        new(kind, severity, "secret document text") { Code = code, PageIndex = pageIndex };
}
