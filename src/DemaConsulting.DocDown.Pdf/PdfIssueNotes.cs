using System.Globalization;
using DemaConsulting.DocDown.Core;
using DemaConsulting.PdfKit;

namespace DemaConsulting.DocDown.Pdf;

/// <summary>
///     Turns the problems PdfKit recorded while reading a document into plain extraction notes,
///     aggregated per page and per issue code with a count.
/// </summary>
/// <remarks>
///     <para>
///         PdfKit records a structured <see cref="PdfIssue"/> for every defect it tolerated: an
///         operator it could not apply, a font whose text may be wrong, a stream it could not read.
///         Each of those is a step of the extraction that did not fully complete, which is exactly
///         what an <see cref="ExtractionNote"/> exists to carry, but a damaged page can record
///         hundreds of identical issues. This unit therefore groups the issues by page and by
///         PdfKit's stable code, states each group as a plain-language phrase with its count and the
///         code in parentheses, and writes one note per page (and one for the document as a whole).
///     </para>
///     <para>
///         Only issues of warning severity or higher are reported; an informational issue lost no
///         content. Issues of kinds that another note already states — hidden text, glyphs without
///         Unicode text, private-use characters, image and annotation defects, the limits behind a
///         truncated page, and the document-level issues a repair note or the unreadable-information
///         note already covers — are skipped so the same fact is never reported twice. PdfKit's
///         issue messages are never quoted, because a message may echo text of the document; the
///         phrase for each kind is fixed here. Stateless and thread-safe.
///     </para>
/// </remarks>
internal static class PdfIssueNotes
{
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
    ///     Reports the problems PdfKit recorded as plain notes, one for the document and one per page.
    /// </summary>
    /// <param name="sink">The sink the notes are recorded on. Must not be null.</param>
    /// <param name="issues">The issues to consider, from the document and from the layout analysis. Must not be null.</param>
    /// <param name="context">What the extraction has already reported, so nothing is stated twice. Must not be null.</param>
    /// <exception cref="ArgumentNullException">Thrown when any argument is <see langword="null"/>.</exception>
    /// <remarks>
    ///     The document-level note (issues whose <see cref="PdfIssue.PageIndex"/> is
    ///     <see langword="null"/>) comes first, then one note per page in ascending page order; the
    ///     groups of a note are ordered by code, so the text is byte-deterministic. Nothing is
    ///     reported when no issue survives the filter. Side effect: records notes on the sink.
    /// </remarks>
    internal static void Report(IExtractionSink sink, IEnumerable<PdfIssue> issues, PdfIssueNoteContext context)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(issues);
        ArgumentNullException.ThrowIfNull(context);

        var groups = issues
            .Where(issue => IsReportable(issue, context))
            .GroupBy(issue => issue.PageIndex)
            .OrderBy(group => group.Key ?? -1)
            .ToList();

        foreach (var page in groups)
        {
            var codes = page
                .GroupBy(issue => issue.Code, StringComparer.Ordinal)
                .OrderBy(code => code.Key, StringComparer.Ordinal)
                .Select(code => Describe(code.First().Kind, code.Key, code.Count()));
            var list = string.Join("; ", codes);
            var message = page.Key is { } pageIndex
                ? string.Format(
                    CultureInfo.InvariantCulture,
                    "Page {0}: the PDF reader reported problems on this page: {1}.",
                    pageIndex + 1,
                    list)
                : $"The PDF reader reported problems with the document as a whole: {list}.";
            sink.ReportNote(new ExtractionNote(message));
        }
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
