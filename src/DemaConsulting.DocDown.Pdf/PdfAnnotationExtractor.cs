using System.Globalization;
using DemaConsulting.DocDown.Core;
using DemaConsulting.PdfKit;
using DemaConsulting.PdfKit.Objects;

namespace DemaConsulting.DocDown.Pdf;

/// <summary>
///     Reads the reviewer commentary a PDF carries as annotations, so those remarks reach the
///     review-comments artifact instead of being lost or mixed into the document's own content.
/// </summary>
/// <remarks>
///     <para>
///         A reviewer's remark is not part of the document — it is commentary <em>about</em> the
///         document. DocDown therefore keeps the two apart: page text goes to <c>content.md</c>, and
///         what a reviewer wrote in the margin travels to Core as a review comment. This unit is the
///         PDF half of that separation; it reads annotations and hands back the author, the body, and
///         the page each remark sits on, and it never writes markdown.
///     </para>
///     <para>
///         <strong>Which annotation types count as reviewer commentary is an explicit decision, not a
///         default.</strong> A PDF annotation is any interactive object layered over a page, and most
///         annotation types carry no human remark at all: a <c>Link</c> is navigation, a
///         <c>Widget</c> is a form control, and <c>PrinterMark</c>, <c>TrapNet</c>, and
///         <c>Watermark</c> are production artifacts. Treating every annotation as a comment would
///         fill <c>review-comments.md</c> with machinery. The included set is therefore stated as a
///         table in <see cref="CommentaryAnnotationTypes"/>, and is the set of PDF <em>markup</em>
///         annotations (ISO 32000-1 Section 12.5.6.2) — the annotations a PDF reader itself shows in
///         its comments pane — together with <c>Popup</c>. Everything outside that table is excluded
///         entirely, whatever it contains.
///     </para>
///     <para>
///         Within the included set, an annotation is kept only when its <c>/Contents</c> entry
///         carries text. That single rule is what makes the markup types behave sensibly: a
///         highlight drawn with no remark attached is a reading aid rather than a comment, and a
///         <c>Popup</c> with no text of its own is merely the window that displays its parent's
///         remark, so emitting either would invent a comment nobody wrote. A highlight or popup that
///         <em>does</em> carry text is a genuine remark and is kept.
///     </para>
///     <para>
///         <strong>Stated limitation of that rule.</strong> A producer that copies a parent
///         annotation's <c>/Contents</c> into the <c>Popup</c> that displays it yields two
///         entries for one remark. Deduplicating would mean resolving each popup's
///         <c>/Parent</c> through an indirect reference, which this unit does not do, and a
///         text match would silently drop a reviewer who genuinely wrote the same words twice.
///         Duplicating is the safer error — nothing a reviewer wrote is lost — so the behavior
///         is characterized by a test rather than changed.
///     </para>
///     <para>
///         The author is the annotation's <c>/T</c> entry, which PdfKit decodes from either a
///         literal or a hexadecimal string as <see cref="PdfAnnotation.Title"/>; an annotation that
///         names no author yields <see langword="null"/> rather than a placeholder, because "the
///         document did not say who wrote this" and "someone called Unknown wrote this" are different
///         claims and only the first is true.
///     </para>
///     <para>
///         Annotation reading is contained per page. PdfKit skips an annotation entry it cannot read
///         and reports it as an issue; a page with such an issue keeps the comments that were read
///         and is named in a plain note, and any other fault while reading a page drops only that
///         page's comments and is named in the same note. The note only claims reviewer comments may
///         be missing when the damaged annotation could have carried one: a damaged annotation whose
///         type is known to carry no commentary, such as a <c>Link</c>, is named in a separate note
///         that says no reviewer comment was affected. Neither is allowed to abort an extraction
///         whose text and images were perfectly readable. Stateless and thread-safe; the collected
///         results live for the duration of a single call.
///     </para>
/// </remarks>
internal static class PdfAnnotationExtractor
{
    /// <summary>
    ///     The annotation types whose <c>/Contents</c> entry is a reviewer's remark.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Stated as a table rather than left to be reconstructed from branches, because this is
    ///         the decision the whole unit turns on and the one a reviewer most needs to check. The
    ///         rows are the PDF markup annotations (ISO 32000-1 Section 12.5.6.2) plus
    ///         <c>Popup</c>, grouped by why they are here:
    ///     </para>
    ///     <list type="bullet">
    ///         <item>
    ///             <description>
    ///                 <c>Text</c>, <c>FreeText</c>, <c>Popup</c> — purpose-built commentary. A
    ///                 sticky note, an on-page text box, and a comment window exist only to carry
    ///                 words a person wrote.
    ///             </description>
    ///         </item>
    ///         <item>
    ///             <description>
    ///                 <c>Highlight</c>, <c>Underline</c>, <c>Squiggly</c>, <c>StrikeOut</c> — text
    ///                 markup. The mark itself is not a comment, but reviewers routinely attach a
    ///                 remark to one, and the blank-content rule keeps the bare marks out.
    ///             </description>
    ///         </item>
    ///         <item>
    ///             <description>
    ///                 <c>Line</c>, <c>Square</c>, <c>Circle</c>, <c>Polygon</c>, <c>PolyLine</c>,
    ///                 <c>Stamp</c>, <c>Caret</c>, <c>Ink</c>, <c>FileAttachment</c> — drawn or
    ///                 attached markup, included for the same reason and under the same rule. A
    ///                 "Please revise" typed into a stamp is a review comment however it was drawn.
    ///             </description>
    ///         </item>
    ///     </list>
    ///     <para>
    ///         Deliberately absent: <c>Link</c>, <c>Widget</c>, <c>Screen</c>, <c>Sound</c>,
    ///         <c>Movie</c>, <c>PrinterMark</c>, <c>TrapNet</c>, <c>Watermark</c>, <c>Artwork3D</c>,
    ///         and <c>Other</c>. None of those is a remark about the document, so text found on one
    ///         is machinery rather than commentary.
    ///     </para>
    /// </remarks>
    private static readonly HashSet<string> CommentaryAnnotationTypes =
        [
            with(StringComparer.Ordinal),

            // Purpose-built commentary
            "Text",
            "FreeText",
            "Popup",

            // Text markup, kept only when a remark is attached
            "Highlight",
            "Underline",
            "Squiggly",
            "StrikeOut",

            // Drawn and attached markup, kept only when a remark is attached
            "Line",
            "Square",
            "Circle",
            "Polygon",
            "PolyLine",
            "Stamp",
            "Caret",
            "Ink",
            "FileAttachment"
        ];

    /// <summary>The maximum number of page numbers named in the unreadable-annotations note.</summary>
    /// <remarks>
    ///     Bounds the note text for a pathologically damaged document while still naming enough pages
    ///     to be actionable. The count stated in the note is always exact even when the list of named
    ///     pages is truncated.
    /// </remarks>
    private const int MaxNamedPages = 20;

    /// <summary>
    ///     Collects the reviewer comments carried by the selected pages' annotations.
    /// </summary>
    /// <param name="document">
    ///     The open document the pages belong to, used to resolve a damaged annotation entry's type.
    ///     Must not be null.
    /// </param>
    /// <param name="pages">
    ///     The pages to read, already restricted to any requested page range. Must not be null.
    /// </param>
    /// <param name="sink">The sink any explanatory note is recorded on. Must not be null.</param>
    /// <param name="cancellationToken">A token to observe for cancellation.</param>
    /// <returns>
    ///     The comments found, in page order and, within a page, in the order the document lists its
    ///     annotations. Empty when the selected pages carry no commentary annotation with text.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     Thrown when <paramref name="document"/>, <paramref name="pages"/>, or <paramref name="sink"/>
    ///     is <see langword="null"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    ///     Thrown when <paramref name="cancellationToken"/> is canceled between pages.
    /// </exception>
    /// <remarks>
    ///     Document order is preserved because <c>review-comments.md</c> renders comments in the order
    ///     they were reported, and a reader scanning that file expects to travel through the document
    ///     rather than to jump about it. Side effect: records a note on the sink when any of a page's
    ///     annotations could not be read; otherwise reads only.
    /// </remarks>
    internal static IReadOnlyList<PdfReviewAnnotation> Extract(
        PdfDocument document, IReadOnlyList<PdfPage> pages, IExtractionSink sink, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(sink);

        var comments = new List<PdfReviewAnnotation>();
        var commentaryDamagedPages = new List<int>();
        var otherDamagedPages = new List<int>();

        // Walk the selected pages in order so comments arrive in document order
        foreach (var page in pages)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var damage = TryReadPageComments(document, page, out var pageComments);
            comments.AddRange(pageComments);
            switch (damage)
            {
                case AnnotationDamage.MayAffectCommentary:
                    commentaryDamagedPages.Add(page.Index + 1);
                    break;
                case AnnotationDamage.NonCommentaryOnly:
                    otherDamagedPages.Add(page.Index + 1);
                    break;
            }
        }

        ReportDamagedAnnotationsNotes(sink, commentaryDamagedPages, otherDamagedPages, pages.Count);
        return comments;
    }

    /// <summary>
    ///     Reads and converts one page's annotations, reporting failure as data rather than as an
    ///     exception.
    /// </summary>
    /// <param name="document">The open document, used to resolve a damaged entry's type.</param>
    /// <param name="page">The page to read.</param>
    /// <param name="comments">
    ///     The reviewer comments read from the page: every comment PdfKit could read, or empty when
    ///     reading the page faulted.
    /// </param>
    /// <returns>
    ///     <see cref="AnnotationDamage.None"/> when every annotation on the page was read;
    ///     <see cref="AnnotationDamage.NonCommentaryOnly"/> when every annotation PdfKit reported as
    ///     damaged is of a type that carries no reviewer commentary; otherwise
    ///     <see cref="AnnotationDamage.MayAffectCommentary"/>, including when reading the page faulted.
    /// </returns>
    /// <remarks>
    ///     PdfKit never throws for malformed annotation data; it skips an entry it cannot read (no
    ///     valid <c>/Rect</c>, a dangling reference, a value that is not a dictionary) and reports it
    ///     as an issue, which is what lets the readable comments on the same page survive. Reading
    ///     and conversion still run inside one guard, so any other fault is attributable to this page
    ///     rather than escaping past it. Containment matters because an unguarded fault would turn a
    ///     PDF whose text and images extracted perfectly into an unreadable document on account of a
    ///     single damaged comment — losing far more than the comment was worth. Reads only.
    /// </remarks>
    private static AnnotationDamage TryReadPageComments(
        PdfDocument document, PdfPage page, out IReadOnlyList<PdfReviewAnnotation> comments)
    {
        try
        {
            var pageNumber = page.Index + 1;
            var (annotations, issues) = page.ReadAnnotations();
            comments = annotations
                .Select(annotation => ToReviewComment(annotation, pageNumber))
                .OfType<PdfReviewAnnotation>()
                .ToList();

            if (issues.Count == 0)
            {
                return AnnotationDamage.None;
            }

            // A damaged annotation of a type that never carries commentary cost no reviewer comment
            return issues.All(issue => IsKnownNonCommentary(document, page, annotations, issue))
                ? AnnotationDamage.NonCommentaryOnly
                : AnnotationDamage.MayAffectCommentary;
        }
#pragma warning disable CA1031 // Any parser fault here is reported as a note, never allowed to abort an otherwise good extraction
        catch (Exception)
#pragma warning restore CA1031
        {
            comments = [];
            return AnnotationDamage.MayAffectCommentary;
        }
    }

    /// <summary>
    ///     Decides whether a damaged annotation entry is known to be of a type that carries no
    ///     reviewer commentary.
    /// </summary>
    /// <param name="document">The open document, used to resolve the entry.</param>
    /// <param name="page">The page whose <c>/Annots</c> array holds the entry.</param>
    /// <param name="annotations">The annotations PdfKit could read from the page.</param>
    /// <param name="issue">The defect PdfKit reported.</param>
    /// <returns>
    ///     <see langword="true"/> only when the entry's <c>/Subtype</c> can be read and is outside the
    ///     commentary table; <see langword="false"/> when the entry could carry commentary or its type
    ///     cannot be determined.
    /// </returns>
    /// <remarks>
    ///     The entry's type comes from the annotation PdfKit returned at the same <c>/Annots</c>
    ///     position when it read the annotation in part, and otherwise from the raw entry itself. An
    ///     entry whose type cannot be read is treated as possible commentary, because claiming that no
    ///     comment was lost must never be a guess. Reads only; a fault while resolving the entry is
    ///     treated as an unknown type.
    /// </remarks>
    private static bool IsKnownNonCommentary(
        PdfDocument document, PdfPage page, IReadOnlyList<PdfAnnotation> annotations, PdfIssue issue)
    {
        var index = AnnotationIndexOf(issue);
        if (index < 0)
        {
            return false;
        }

        var subtype = annotations.FirstOrDefault(annotation => annotation.Index == index)?.Subtype?.Value
                      ?? ReadRawSubtype(document, page, index);
        return subtype is not null && !CommentaryAnnotationTypes.Contains(subtype);
    }

    /// <summary>
    ///     Reads the <c>/Annots</c> position an annotation issue refers to.
    /// </summary>
    /// <param name="issue">The defect PdfKit reported while reading a page's annotations.</param>
    /// <returns>
    ///     The zero-based position of the damaged entry, or <c>-1</c> when the issue concerns the
    ///     <c>/Annots</c> value itself or names no readable position.
    /// </returns>
    /// <remarks>
    ///     PdfKit records the position as the <c>annotationIndex</c> context entry, as invariant
    ///     decimal text, and omits it for a defect of the <c>/Annots</c> array as a whole. Treating an
    ///     absent or unparsable entry as <c>-1</c> keeps such a defect counted as possible commentary
    ///     loss, never as a known non-commentary entry. Pure; reads only the issue.
    /// </remarks>
    private static int AnnotationIndexOf(PdfIssue issue)
    {
        return issue.Context.TryGetValue("annotationIndex", out var text)
               && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
            ? index
            : -1;
    }

    /// <summary>
    ///     Reads the <c>/Subtype</c> of a raw <c>/Annots</c> entry PdfKit could not turn into an annotation.
    /// </summary>
    /// <param name="document">The open document, used to follow references.</param>
    /// <param name="page">The page whose <c>/Annots</c> array holds the entry.</param>
    /// <param name="index">The zero-based position of the entry.</param>
    /// <returns>The subtype name, or <see langword="null"/> when the entry or its type cannot be read.</returns>
    /// <remarks>
    ///     A skipped entry (for example a <c>Link</c> with no valid <c>/Rect</c>) is still usually a
    ///     dictionary that names its type. Any fault while following a damaged reference means the
    ///     type is unknown. Reads only.
    /// </remarks>
    private static string? ReadRawSubtype(PdfDocument document, PdfPage page, int index)
    {
        try
        {
            var entries = page.Dictionary.Get<PdfArray>("Annots", document);
            return entries is not null && index < entries.Count
                ? entries.Get<PdfDictionary>(index, document)?.Get<PdfName>("Subtype", document)?.Value
                : null;
        }
#pragma warning disable CA1031 // An unreadable entry is an unknown type, never a fault that escapes
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>
    ///     Converts an annotation into a reviewer comment, or rejects it.
    /// </summary>
    /// <param name="annotation">The annotation to judge and convert.</param>
    /// <param name="pageNumber">The 1-based number of the page the annotation sits on.</param>
    /// <returns>
    ///     The comment when the annotation's type is in the commentary table and its content carries
    ///     non-whitespace text; otherwise <see langword="null"/>.
    /// </returns>
    /// <remarks>
    ///     Both halves of the test are needed and neither subsumes the other: the table keeps
    ///     navigation and form machinery out even when it carries text, and the content test keeps
    ///     bare highlights and empty popup windows out even though their types are included. The body
    ///     is checked for blankness but not trimmed: <c>manifest.json</c> promises the text as the
    ///     document records it, the same promise every other backend keeps, so leading or trailing
    ///     spaces a reviewer actually typed are kept rather than silently dropped. Pure.
    /// </remarks>
    private static PdfReviewAnnotation? ToReviewComment(PdfAnnotation annotation, int pageNumber)
    {
        var body = annotation.Contents;
        return annotation.Subtype is { } subtype
               && CommentaryAnnotationTypes.Contains(subtype.Value)
               && !string.IsNullOrWhiteSpace(body)
            ? new PdfReviewAnnotation(pageNumber, ReadAuthor(annotation), body)
            : null;
    }

    /// <summary>
    ///     Reads the annotation's author from its <c>/T</c> entry.
    /// </summary>
    /// <param name="annotation">The annotation whose author is read.</param>
    /// <returns>
    ///     The author's name, trimmed, or <see langword="null"/> when the annotation names no author
    ///     or names one with no text in it.
    /// </returns>
    /// <remarks>
    ///     The <c>/T</c> entry is where a reader stores the commenter's name. PdfKit decodes it from a
    ///     literal or a hexadecimal string and yields <see langword="null"/> for any other value
    ///     shape, so a malformed value yields no author rather than a rendering of whatever it was.
    ///     Returning <see langword="null"/> for an absent author is deliberate: Core renders an
    ///     unattributed comment as such, and fabricating a name here would put a claim in the output
    ///     that the document never made. Pure.
    /// </remarks>
    private static string? ReadAuthor(PdfAnnotation annotation)
    {
        var name = annotation.Title;
        return string.IsNullOrWhiteSpace(name) ? null : name.Trim();
    }

    /// <summary>
    ///     Reports plain notes naming the pages whose annotations could not be fully read.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="commentaryDamagedPages">
    ///     The 1-based numbers of the pages with a damaged annotation that could have carried a reviewer comment.
    /// </param>
    /// <param name="otherDamagedPages">
    ///     The 1-based numbers of the pages whose only damaged annotations are of types that carry no commentary.
    /// </param>
    /// <param name="selectedPages">The number of pages the extraction walked.</param>
    /// <remarks>
    ///     An attempted step that could not complete is exactly what an
    ///     <see cref="ExtractionNote"/> exists to carry, and comments lost in silence would leave the
    ///     output looking complete while missing a reviewer's words. The two kinds of damage get
    ///     separate notes so a broken link is never reported as a lost comment. Nothing is reported
    ///     when every page was read, because a document that simply carries no annotations has
    ///     nothing incomplete about it. Side effect: records up to two notes on the sink.
    /// </remarks>
    private static void ReportDamagedAnnotationsNotes(
        IExtractionSink sink, List<int> commentaryDamagedPages, List<int> otherDamagedPages, int selectedPages)
    {
        if (commentaryDamagedPages.Count > 0)
        {
            sink.ReportNote(new ExtractionNote(
                $"Annotations could not be read on {DescribePages(commentaryDamagedPages, selectedPages)}; "
                + "reviewer comments in the unreadable annotations are not included."));
        }

        if (otherDamagedPages.Count > 0)
        {
            sink.ReportNote(new ExtractionNote(
                $"Annotations that carry no reviewer commentary (such as links) could not be fully read on "
                + $"{DescribePages(otherDamagedPages, selectedPages)}; no reviewer comment was affected."));
        }
    }

    /// <summary>
    ///     Formats a bounded "n of m selected pages (pages ...)" phrase.
    /// </summary>
    /// <param name="pageNumbers">The 1-based page numbers to name, in page order.</param>
    /// <param name="selectedPages">The number of pages the extraction walked.</param>
    /// <returns>A phrase such as <c>1 of 2 selected pages (pages 1)</c>.</returns>
    /// <remarks>Invariant formatting keeps the note text byte-identical across locales. Pure.</remarks>
    private static string DescribePages(List<int> pageNumbers, int selectedPages)
    {
        var named = string.Join(
            ", ",
            pageNumbers.Take(MaxNamedPages).Select(number => number.ToString(CultureInfo.InvariantCulture)));
        var pageList = pageNumbers.Count > MaxNamedPages ? $"{named}, and others" : named;
        return $"{pageNumbers.Count.ToString(CultureInfo.InvariantCulture)} of "
               + $"{selectedPages.ToString(CultureInfo.InvariantCulture)} selected pages (pages {pageList})";
    }

    /// <summary>
    ///     How badly reading one page's annotations went, as far as reviewer commentary is concerned.
    /// </summary>
    /// <remarks>
    ///     Kept as three states rather than a flag so the note can tell a possibly lost comment from a
    ///     damaged link, which matter differently to a reader.
    /// </remarks>
    private enum AnnotationDamage
    {
        /// <summary>Every annotation on the page was read.</summary>
        None,

        /// <summary>Only annotations of types that never carry commentary were damaged.</summary>
        NonCommentaryOnly,

        /// <summary>A damaged annotation could have carried a reviewer comment, or the page faulted.</summary>
        MayAffectCommentary
    }
}

/// <summary>
///     One reviewer remark read from a PDF annotation.
/// </summary>
/// <param name="PageNumber">The 1-based page the annotation sits on.</param>
/// <param name="Author">The name the annotation records, or <see langword="null"/> when it records none.</param>
/// <param name="Body">The remark's text, verbatim as the document records it, and never blank.</param>
/// <remarks>
///     Carries the page number rather than a formatted location so the caller owns the wording of the
///     location hint, which is a presentation decision shared across formats rather than a PDF one.
///     Immutable and thread-safe.
/// </remarks>
internal sealed record PdfReviewAnnotation(int PageNumber, string? Author, string Body);
