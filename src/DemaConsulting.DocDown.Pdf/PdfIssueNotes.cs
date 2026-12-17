using System.Globalization;
using DemaConsulting.DocDown.Core;
using DemaConsulting.PdfKit;

namespace DemaConsulting.DocDown.Pdf;

/// <summary>
///     Turns the problems PdfKit recorded while reading a document into plain extraction notes,
///     one per issue code for the whole document, and states page lists and issue groups in the
///     fixed wording the other PDF notes share.
/// </summary>
/// <remarks>
///     <para>
///         PdfKit records a structured <see cref="PdfIssue"/> for every defect it tolerated: an
///         operator it could not apply, a font whose text may be wrong, a stream it could not read.
///         Each of those is a step of the extraction that did not fully complete, which is exactly
///         what an <see cref="ExtractionNote"/> exists to carry, but a damaged page can record
///         hundreds of identical issues, and a long damaged document can record them on every page.
///         This unit therefore groups the issues by PdfKit's stable code and writes one note per code
///         for the whole document: a plain-language phrase with the exact count, the code in
///         parentheses, and the pages it occurred on, naming at most <see cref="MaxNamedPages"/> of
///         them and counting the rest, so the record stays bounded however long the document is.
///     </para>
///     <para>
///         Only issues of warning severity or higher are reported; an informational issue lost no
///         content. Issues of kinds that another note or the content inventory already states —
///         hidden text, glyphs without Unicode text, private-use characters, image and annotation
///         defects, the limits behind a truncated page, and the document-level issues a repair note
///         or the unreadable-information note already covers — are skipped so the same fact is never
///         reported twice. PdfKit's issue messages are never quoted, because a message may echo text
///         of the document; the phrase for each kind is fixed here, and the repair and page-loss
///         messages of <see cref="PdfDocumentExtractor"/> describe their issues through
///         <see cref="DescribeByCode"/> for the same reason. Stateless and thread-safe.
///     </para>
/// </remarks>
internal static class PdfIssueNotes
{
    /// <summary>The maximum number of page numbers any PDF note or inventory detail names.</summary>
    /// <remarks>
    ///     Bounds the text for a pathological document while still naming enough pages to be
    ///     actionable; the count of the pages not named is always stated.
    /// </remarks>
    internal const int MaxNamedPages = 20;

    /// <summary>
    ///     The names of the limits of geometric region detection, which do not cut a page's text
    ///     short and so are not covered by the truncated-pages note.
    /// </summary>
    /// <remarks>
    ///     A ruled table or a grid skipped because it reached one of these limits is a loss of table
    ///     structure on a page whose text is otherwise complete, so it is still reported here even on
    ///     a truncated page.
    /// </remarks>
    private static readonly HashSet<string> RegionLimitNames =
        new(["MaxRulings", "RulingIntersections", "MaxTables", "MaxGridCells"], StringComparer.Ordinal);

    /// <summary>
    ///     Reports the problems PdfKit recorded as plain notes, one per issue code.
    /// </summary>
    /// <param name="sink">The sink the notes are recorded on. Must not be null.</param>
    /// <param name="issues">The issues to consider, from the document and from the layout analysis. Must not be null.</param>
    /// <param name="context">What the extraction has already reported, so nothing is stated twice. Must not be null.</param>
    /// <exception cref="ArgumentNullException">Thrown when any argument is <see langword="null"/>.</exception>
    /// <remarks>
    ///     Each note states the total count of one code across the document, then where it occurred:
    ///     the document as a whole (issues whose <see cref="PdfIssue.PageIndex"/> is
    ///     <see langword="null"/>), the pages in ascending order, or both. The notes are ordered by
    ///     code, so the text is byte-deterministic. Nothing is reported when no issue survives the
    ///     filter. Side effect: records notes on the sink.
    /// </remarks>
    internal static void Report(IExtractionSink sink, IEnumerable<PdfIssue> issues, PdfIssueNoteContext context)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(context);

        var codes = issues
            .Where(issue => IsReportable(issue, context))
            .GroupBy(issue => issue.Code, StringComparer.Ordinal)
            .OrderBy(code => code.Key, StringComparer.Ordinal);

        foreach (var code in codes)
        {
            var issuesOfCode = code.ToList();
            var pages = new SortedSet<int>(issuesOfCode.Where(issue => issue.PageIndex is not null).Select(issue => issue.PageIndex!.Value));
            var wholeDocument = issuesOfCode.Exists(issue => issue.PageIndex is null);
            var where = (wholeDocument, pages.Count > 0) switch
            {
                (true, true) => $"for the document as a whole and on {DescribePages(pages)}",
                (true, false) => "for the document as a whole",
                _ => $"on {DescribePages(pages)}"
            };

            sink.ReportNote(new ExtractionNote(
                $"The PDF reader reported {Describe(issuesOfCode[0].Kind, code.Key, issuesOfCode.Count)} {where}."));
        }
    }

    /// <summary>
    ///     States a set of pages as a bounded, plain-language list.
    /// </summary>
    /// <param name="pageIndexes">The zero-based page indexes, which must not be empty.</param>
    /// <returns>
    ///     A phrase such as <c>page 3</c>, <c>pages 1 and 2</c>, <c>pages 1, 2, and 4</c>, or, past
    ///     <see cref="MaxNamedPages"/> pages, <c>pages 1, 2, …, 20, and 7 more pages</c>.
    /// </returns>
    /// <remarks>
    ///     Shared by every PDF note and inventory detail that names pages, so a long document never
    ///     produces an unbounded list and every list reads the same way. Pure.
    /// </remarks>
    internal static string DescribePages(IReadOnlyCollection<int> pageIndexes)
    {
        var named = pageIndexes.Order().Take(MaxNamedPages)
            .Select(index => (index + 1).ToString(CultureInfo.InvariantCulture)).ToList();
        var remaining = pageIndexes.Count - named.Count;
        if (remaining > 0)
        {
            var more = remaining == 1
                ? "1 more page"
                : string.Format(CultureInfo.InvariantCulture, "{0} more pages", remaining);
            return $"pages {string.Join(", ", named)}, and {more}";
        }

        return named.Count switch
        {
            1 => $"page {named[0]}",
            2 => $"pages {named[0]} and {named[1]}",
            _ => $"pages {string.Join(", ", named.Take(named.Count - 1))}, and {named[^1]}"
        };
    }

    /// <summary>
    ///     States a set of issues as fixed phrases grouped by code, without quoting any message.
    /// </summary>
    /// <param name="issues">The issues to describe. Must not be null.</param>
    /// <param name="maxCodes">The maximum number of codes named; the number of further codes is stated.</param>
    /// <returns>
    ///     A list such as <c>1 defect in the document's page tree (pages.none-recoverable); 2 defects
    ///     in the file's structure (xref.rebuilt)</c>, ordered by code, or an empty string when there
    ///     are no issues.
    /// </returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="issues"/> is <see langword="null"/>.</exception>
    /// <remarks>
    ///     Used by the repair note and the page-loss failure, which describe every issue of a damaged
    ///     document whatever its severity, so a message PdfKit built from the document's own bytes
    ///     never reaches a note or a failure explanation. Pure.
    /// </remarks>
    internal static string DescribeByCode(IEnumerable<PdfIssue> issues, int maxCodes)
    {
        ArgumentNullException.ThrowIfNull(issues);

        var groups = issues
            .GroupBy(issue => issue.Code, StringComparer.Ordinal)
            .OrderBy(code => code.Key, StringComparer.Ordinal)
            .Select(code => Describe(code.First().Kind, code.Key, code.Count()))
            .ToList();
        if (groups.Count <= maxCodes)
        {
            return string.Join("; ", groups);
        }

        var further = groups.Count - maxCodes;
        return string.Join("; ", groups.Take(maxCodes))
            + string.Format(
                CultureInfo.InvariantCulture,
                "; and {0} more {1}",
                further,
                further == 1 ? "kind of problem" : "kinds of problem");
    }

    /// <summary>
    ///     Decides whether one issue belongs in a note.
    /// </summary>
    /// <param name="issue">The issue to consider.</param>
    /// <param name="context">What the extraction has already reported.</param>
    /// <returns><see langword="true"/> when the issue is reported here.</returns>
    /// <remarks>
    ///     A severity PdfKit adds later is treated as at least a warning, so an unknown severity is
    ///     reported rather than lost. Pure.
    /// </remarks>
    private static bool IsReportable(PdfIssue issue, PdfIssueNoteContext context)
    {
        if (issue.Severity == PdfIssueSeverity.Information)
        {
            return false;
        }

        switch (issue.Kind)
        {
            // Stated by the hidden-text, unreadable-glyph, image, and annotation accounting instead
            case PdfIssueKind.HiddenText:
            case PdfIssueKind.UnmappedGlyphs:
            case PdfIssueKind.PrivateUseCharacters:
            case PdfIssueKind.ImageDefect:
            case PdfIssueKind.AnnotationDefect:
            case PdfIssueKind.AnnotationAppearance:
                return false;

            // The unreadable-information note already names a metadata defect of the document
            case PdfIssueKind.MetadataDefect when issue.PageIndex is null && context.MetadataNoteRecorded:
                return false;

            // The truncated-pages note already names a page whose text a limit cut short
            case PdfIssueKind.LimitReached
                when issue.PageIndex is { } page
                     && context.TruncatedPageIndexes.Contains(page)
                     && !RegionLimitNames.Contains(issue.LimitName ?? string.Empty):
                return false;

            default:
                return true;
        }
    }

    /// <summary>
    ///     States one group of identical issues in plain language with its count and code.
    /// </summary>
    /// <param name="kind">The kind of the issues.</param>
    /// <param name="code">PdfKit's stable code shared by the issues.</param>
    /// <param name="count">How many issues share the code.</param>
    /// <returns>A phrase such as <c>500 drawing operations it could not apply (content.unknown-operator)</c>.</returns>
    /// <remarks>Pure.</remarks>
    private static string Describe(PdfIssueKind kind, string code, int count)
    {
        var (singular, plural) = PhraseFor(kind);
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0} {1} ({2})",
            count,
            count == 1 ? singular : plural,
            code);
    }

    /// <summary>
    ///     Gets the plain-language phrase for a kind of issue.
    /// </summary>
    /// <param name="kind">The kind of issue.</param>
    /// <returns>The singular and plural noun phrases.</returns>
    /// <remarks>
    ///     A kind PdfKit adds later gets a generic phrase, and the code beside it still identifies
    ///     it exactly. Pure.
    /// </remarks>
    private static (string Singular, string Plural) PhraseFor(PdfIssueKind kind) => kind switch
    {
        PdfIssueKind.ContentOperation => ("drawing operation it could not apply", "drawing operations it could not apply"),
        PdfIssueKind.ContentSyntax => ("damaged piece of page content it had to skip or repair", "damaged pieces of page content it had to skip or repair"),
        PdfIssueKind.FontDefect => ("font defect that can make text wrong or missing", "font defects that can make text wrong or missing"),
        PdfIssueKind.MissingResource => ("missing or unreadable page resource", "missing or unreadable page resources"),
        PdfIssueKind.RecursiveContent => ("self-referencing piece of content it skipped", "self-referencing pieces of content it skipped"),
        PdfIssueKind.UnreadableStream => ("content stream it could not read", "content streams it could not read"),
        PdfIssueKind.InvalidPageContents => ("page content entry it could not read", "page content entries it could not read"),
        PdfIssueKind.LimitReached => ("processing limit that cut its work short", "processing limits that cut its work short"),
        PdfIssueKind.IssueLimitReached => ("point after which further problems were not recorded", "points after which further problems were not recorded"),
        PdfIssueKind.StructureDefect => ("defect in the document's tag structure", "defects in the document's tag structure"),
        PdfIssueKind.OptionalContent => ("defect in the document's layer definitions", "defects in the document's layer definitions"),
        PdfIssueKind.MetadataDefect => ("defect in the document's metadata", "defects in the document's metadata"),
        PdfIssueKind.PageTreeCycle or PdfIssueKind.SkippedPageTreeNode or PdfIssueKind.PageAccessFailure
            or PdfIssueKind.PagesNotRecoverable => ("defect in the document's page tree", "defects in the document's page tree"),
        PdfIssueKind.ReplacedObject or PdfIssueKind.ConflictingTrailers => ("defect in the file's structure", "defects in the file's structure"),
        PdfIssueKind.FormDefect => ("defect in the document's form fields", "defects in the document's form fields"),
        PdfIssueKind.EmbeddedFileDefect => ("defect in the document's embedded files", "defects in the document's embedded files"),
        _ => ("other problem", "other problems")
    };
}

/// <summary>
///     What an extraction has already reported, so <see cref="PdfIssueNotes"/> does not state it again.
/// </summary>
/// <param name="TruncatedPageIndexes">The zero-based indexes of the pages the truncated-pages note names.</param>
/// <param name="MetadataNoteRecorded">Whether the note about an unreadable document information dictionary was recorded.</param>
/// <remarks>Immutable and thread-safe.</remarks>
internal sealed record PdfIssueNoteContext(IReadOnlySet<int> TruncatedPageIndexes, bool MetadataNoteRecorded);
