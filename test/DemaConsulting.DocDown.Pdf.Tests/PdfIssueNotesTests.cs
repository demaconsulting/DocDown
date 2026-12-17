using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.PdfKit;

namespace DemaConsulting.DocDown.Pdf.Tests;

/// <summary>
///     Unit tests for the PDF issue notes, proving how the problems PdfKit records are aggregated
///     into one plain note per code for the whole document, which ones are left to other notes,
///     and how page lists and issue groups are worded.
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
    ///     Proves many issues of one code on one page become one note with their count and code,
    ///     and each code gets its own note, in code order.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_Report_RepeatedIssuesOnOnePage_AggregatesIntoOneNotePerCodeWithCount()
    {
        // Arrange: 500 identical unknown-operator warnings and one font defect on page 5
        var issues = Enumerable.Range(0, 500)
            .Select(_ => Issue(PdfIssueKind.ContentOperation, PdfErrorCodes.ContentUnknownOperator, 4))
            .Append(Issue(PdfIssueKind.FontDefect, PdfErrorCodes.FontDefect, 4));
        var sink = new RecordingSink();

        // Act: report them
        PdfIssueNotes.Report(sink, issues, NothingElseReported);

        // Assert: one note per code, each with its count and the page, ordered by code
        Assert.Equal(
            [
                $"The PDF reader reported 500 drawing operations it could not apply ({PdfErrorCodes.ContentUnknownOperator}) on page 5.",
                $"The PDF reader reported 1 font defect that can make text wrong or missing ({PdfErrorCodes.FontDefect}) on page 5."
            ],
            sink.Notes.Select(note => note.Message));
    }

    /// <summary>
    ///     Proves one code recorded on many pages is one note for the document, naming the first
    ///     twenty pages and counting the rest.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_Report_SameCodeOnManyPages_ReportsOneNoteWithBoundedPageList()
    {
        // Arrange: two unknown-operator warnings on each of 25 pages
        var issues = Enumerable.Range(0, 25)
            .SelectMany(page => new[]
            {
                Issue(PdfIssueKind.ContentOperation, PdfErrorCodes.ContentUnknownOperator, page),
                Issue(PdfIssueKind.ContentOperation, PdfErrorCodes.ContentUnknownOperator, page)
            });
        var sink = new RecordingSink();

        // Act: report them
        PdfIssueNotes.Report(sink, issues, NothingElseReported);

        // Assert: one note with the exact total, twenty named pages, and the rest counted
        Assert.Equal(
            $"The PDF reader reported 50 drawing operations it could not apply ({PdfErrorCodes.ContentUnknownOperator}) "
            + "on pages 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, and 5 more pages.",
            Assert.Single(sink.Notes).Message);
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
        Assert.Equal(
            $"The PDF reader reported 1 processing limit that cut its work short ({PdfErrorCodes.LimitExceeded}) on page 3.",
            Assert.Single(sink.Notes).Message);
    }

    /// <summary>
    ///     Proves an issue of the document as a whole and issues on pages are each placed where they
    ///     occurred, and that an issue message is never quoted.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_Report_DocumentAndPageIssues_PlacesEachWithoutQuoting()
    {
        // Arrange: a structure defect on the document and on page 3, and a syntax error on page 1,
        // with messages that must not leak
        PdfIssue[] issues =
        [
            Issue(PdfIssueKind.StructureDefect, PdfErrorCodes.StructureDefect, 2),
            Issue(PdfIssueKind.StructureDefect, PdfErrorCodes.StructureDefect, null),
            Issue(PdfIssueKind.ContentSyntax, PdfErrorCodes.ContentSyntaxError, 0)
        ];
        var sink = new RecordingSink();

        // Act: report them
        PdfIssueNotes.Report(sink, issues, NothingElseReported);

        // Assert: each code's note says where it occurred, and no message text is quoted
        Assert.Contains(
            sink.Notes,
            note => note.Message == $"The PDF reader reported 2 defects in the document's tag structure ({PdfErrorCodes.StructureDefect}) "
                    + "for the document as a whole and on page 3.");
        Assert.Contains(
            sink.Notes,
            note => note.Message == "The PDF reader reported 1 damaged piece of page content it had to skip or repair "
                    + $"({PdfErrorCodes.ContentSyntaxError}) on page 1.");
        Assert.Equal(2, sink.Notes.Count);
        Assert.DoesNotContain(sink.Notes, note => note.Message.Contains("secret", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Proves page lists are worded for one, two, several, and more than twenty pages.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_DescribePages_PageSets_WordsBoundedLists()
    {
        // Act + Assert: each size of list reads naturally and is bounded
        Assert.Equal("page 4", PdfIssueNotes.DescribePages([3]));
        Assert.Equal("pages 1 and 2", PdfIssueNotes.DescribePages([1, 0]));
        Assert.Equal("pages 1, 2, and 5", PdfIssueNotes.DescribePages([0, 1, 4]));
        Assert.Equal(
            "pages 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, and 1 more page",
            PdfIssueNotes.DescribePages(Enumerable.Range(0, 21).ToList()));
    }

    /// <summary>
    ///     Proves issues are described by code and a fixed phrase, never by their message, with the
    ///     codes beyond the limit counted.
    /// </summary>
    [Fact]
    public void PdfIssueNotes_DescribeByCode_DamagedDocumentIssues_DescribesByCodeWithoutQuoting()
    {
        // Arrange: two page-tree defects and one structure defect, with messages that must not leak
        PdfIssue[] issues =
        [
            Issue(PdfIssueKind.PageAccessFailure, PdfErrorCodes.PageAccessFailure, null, PdfIssueSeverity.Error),
            Issue(PdfIssueKind.PageAccessFailure, PdfErrorCodes.PageAccessFailure, null, PdfIssueSeverity.Error),
            Issue(PdfIssueKind.StructureDefect, PdfErrorCodes.StructureDefect, null)
        ];

        // Act: describe them in full, and with room for one code only
        var full = PdfIssueNotes.DescribeByCode(issues, 5);
        var bounded = PdfIssueNotes.DescribeByCode(issues, 1);

        // Assert: one phrase per code, ordered by code, the remainder counted, and no message quoted
        Assert.Contains($"2 defects in the document's page tree ({PdfErrorCodes.PageAccessFailure})", full, StringComparison.Ordinal);
        Assert.Contains($"1 defect in the document's tag structure ({PdfErrorCodes.StructureDefect})", full, StringComparison.Ordinal);
        Assert.EndsWith("; and 1 more kind of problem", bounded, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", full, StringComparison.Ordinal);
        Assert.Equal(string.Empty, PdfIssueNotes.DescribeByCode([], 5));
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
            "The PDF reader reported 1 other problem (future.code) on page 1.",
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
