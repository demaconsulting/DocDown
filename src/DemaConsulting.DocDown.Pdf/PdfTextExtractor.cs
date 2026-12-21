using System.Globalization;
using System.Text;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Pdf.Shared;
using DemaConsulting.PdfKit;
using DemaConsulting.PdfKit.Layout;
using DemaConsulting.PdfKit.Objects;
using JpegCodec = DemaConsulting.CanvasNet.Codecs.JpegCodec;
using PdfImageDecodeOptions = DemaConsulting.CanvasNet.Pdf.PdfImageDecodeOptions;
using PdfImageDecoder = DemaConsulting.CanvasNet.Pdf.PdfImageDecoder;
using PdfImageDecodeStatus = DemaConsulting.CanvasNet.Pdf.PdfImageDecodeStatus;
using PdfKitImageExtractor = DemaConsulting.PdfKit.PdfImageExtractor;
using PngCodec = DemaConsulting.CanvasNet.Codecs.PngCodec;
using Rgba32 = DemaConsulting.CanvasNet.Canvas.Rgba32;
using Surface = DemaConsulting.CanvasNet.Canvas.Surface;

namespace DemaConsulting.DocDown.Pdf;

/// <summary>
///     Turns PdfKit's layout analysis of the selected pages into markdown in reading order —
///     headings, paragraphs, tables, lists, and the links to the images extracted from each page —
///     counts the page content it deliberately left out, and records plain notes for the content it
///     could not read faithfully.
/// </summary>
/// <remarks>
///     <para>
///         A PDF stores positioned glyphs, not text: the order they appear in the content stream is
///         the order the producer chose to draw them, which for a two-column page is routinely not
///         the order a human reads them. This unit therefore never renders the raw content-order
///         text. It hands the selected pages to PdfKit's layout analysis
///         (<see cref="PdfLayoutAnalyzer"/>), which groups letters into words, lines, and blocks,
///         finds the tables, lists, figures, and page decorations, and orders the body as a reader
///         would read it — from the document's tagged structure when that structure is usable, and
///         from the page geometry otherwise.
///     </para>
///     <para>
///         The markdown is the text a reader of the page sees: the text of the glyphs the page
///         draws, never a replacement text the PDF supplies for them (<c>/ActualText</c>), which
///         is not drawn. Text PdfKit marks as hidden (white on white, also inside a stroked box or
///         a ruled cell or crossed by a line, made the color of the page by a blend mode — such as
///         white text under Multiply, while black text under Multiply stays readable and is kept —
///         and in any color space PdfKit can convert, too faint against its background, clipped
///         away, in a layer that is off, drawn
///         invisibly, smaller than <see cref="MinimumLegibleSize"/>, drawn with a glyph that paints
///         nothing, and so on) is left out word by word. A glyph whose own text is longer than
///         <see cref="MaxGlyphTextLength"/>, that is drawn under a soft mask or a blend mode PdfKit
///         cannot evaluate (<see cref="OmittedUndeterminedReasons"/>), that is sheared so far that
///         its height across its baseline is below <see cref="MinimumLegibleSize"/>, or that is
///         drawn over most of the glyph before it (<see cref="MaxGlyphOverlapShare"/>) is left out
///         letter by letter. All are counted, by reason, in the content inventory, without ever
///         quoting them.
///         The one exception is the OCR text layer of a scanned page, which is that page's only
///         text: it is kept only on a page that one image looking like a genuine scan (a raster image
///         of real content, opaque and drawn whole) nearly covers and that carries almost
///         no visible text, and only where its sole hidden reason is the invisible rendering mode
///         or lying under that page image, drawn after it.
///         Running headers, footers, page numbers, and <c>/Artifact</c> content are page furniture
///         rather than document text, so they are left out and counted in the inventory too, as are
///         the pages with no text layer, the pages whose text came from an OCR layer, and the
///         private-use characters. Tables and lists are written as markdown
///         tables and lists (see <see cref="PdfRegionWriter"/>), a figure's image link is placed
///         where the figure is read, a paragraph a column break splits is joined again (a page
///         break is not crossed, so every passage stays under its own page marker), and the text is
///         cleaned of ligatures and line-end hyphenation and normalized to NFC.
///     </para>
///     <para>
///         Headings come from two sources, and the document's own declaration always wins. A
///         tagged PDF marks its headings, and the levels PdfKit derives from those tags are
///         honored. An untagged page declares none, so the level PdfKit infers from the page's
///         font statistics is used instead (<see cref="PdfLayoutOptions.InferHeadings"/>): a short
///         line set clearly larger than the body text, or a bold body-sized line that introduces
///         regular text, ranked by size across the analyzed pages. PdfKit's rule is deliberately
///         conservative (a missed heading is better than a false one). PdfKit leaves the letters it
///         marks hidden out of the body size but counts the letters whose visibility it leaves
///         undetermined, which DocDown leaves out itself (text under a soft mask, or under a blend
///         mode PdfKit cannot evaluate), so an inferred heading is kept only when the block also
///         stands out from the body text of the letters DocDown writes (<see cref="IsVisiblyHeading"/>),
///         and body text is never promoted, however much hidden text the page carries. Every level is
///         clamped to markdown's six.
///     </para>
///     <para>
///         The layout and text options are stated in full (<see cref="LayoutOptions"/> and
///         <see cref="BlockTextOptions"/>) so the content contract is visible here rather than
///         inherited from a library default. Stateless and thread-safe; the per-page state lives for
///         the duration of a single call.
///     </para>
/// </remarks>
internal static class PdfTextExtractor
{
    /// <summary>The markdown level an unnumbered heading tag (<c>H</c>) is written at.</summary>
    /// <remarks>
    ///     An unnumbered heading has no declared rank, and the document title already owns level
    ///     one, so it is written one level below.
    /// </remarks>
    private const int UnnumberedHeadingLevel = 2;

    /// <summary>The deepest heading level markdown can express.</summary>
    /// <remarks>A deeper tagged level is clamped here rather than dropped.</remarks>
    private const int DeepestHeadingLevel = 6;

    /// <summary>
    ///     The smallest ratio of a block's visible font size to the visible body size at which a
    ///     heading PdfKit inferred is kept for its size alone.
    /// </summary>
    /// <remarks>
    ///     PdfKit's own "larger" rule, applied again to the visible letters only (see
    ///     <see cref="IsVisiblyHeading"/>): PdfKit's body size counts the letters whose visibility it
    ///     leaves undetermined, so filler in a small size that DocDown leaves out as possibly hidden
    ///     makes visible body text look larger than the body.
    /// </remarks>
    internal const double InferredHeadingMinSizeRatio = 1.15;

    /// <summary>
    ///     The smallest ratio of a block's visible font size to the visible body size at which a bold
    ///     heading PdfKit inferred at body size is kept.
    /// </summary>
    /// <remarks>PdfKit's own "bold at body size" rule, applied again to the visible letters only.</remarks>
    internal const double InferredBoldHeadingMinSizeRatio = 0.95;

    /// <summary>The smallest share of a block's visible letters that must be bold for a bold heading at body size to be kept.</summary>
    /// <remarks>PdfKit's own "bold throughout" threshold, applied again to the visible letters only.</remarks>
    internal const double InferredBoldHeadingMinBoldShare = 0.9;

    /// <summary>
    ///     The share of the visible body-sized letters that must be bold for the body text to count
    ///     as bold, which rules out a bold heading at body size.
    /// </summary>
    /// <remarks>PdfKit's own "regular body" threshold (under half bold), applied again to the visible letters only.</remarks>
    internal const double BoldBodyMinBoldShare = 0.5;

    /// <summary>The hidden reason of the text layer OCR puts over a scanned image.</summary>
    /// <remarks>
    ///     Such a layer is drawn invisibly (text rendering mode 3). Only text hidden for this one
    ///     reason, and for no other, can be kept, and only on a page that qualifies as a scanned page
    ///     (see <see cref="PageTextReader"/>); text with any other hidden reason is omitted there as
    ///     on any other page, except text a scan's page image covers (<see cref="CoveredReason"/>).
    /// </remarks>
    private const PdfHiddenReasons OcrLayerReason = PdfHiddenReasons.InvisibleRenderMode;

    /// <summary>The hidden reason of the text layer a producer draws under a scanned page's image.</summary>
    /// <remarks>
    ///     Some producers draw a scanned page's recognized text first, in an ordinary rendering mode,
    ///     and the page image over it, so PdfKit marks every letter covered by later opaque paint
    ///     (<see cref="PdfHiddenReasons.Occluded"/>) rather than invisible. Text hidden for this
    ///     reason alone, or for it and <see cref="OcrLayerReason"/>, is kept only on a page that
    ///     qualifies as a scanned page and only when that page's image is what covers it (see
    ///     <see cref="PageTextReader"/>).
    /// </remarks>
    private const PdfHiddenReasons CoveredReason = PdfHiddenReasons.Occluded;

    /// <summary>
    ///     The undetermined hidden-text reasons whose text is left out as if it were hidden.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         PdfKit sorts its reasons into definite ones, which make a glyph hidden
    ///         (<see cref="PdfLetter.IsHidden"/>), and undetermined ones, for a glyph it cannot decide
    ///         about from the content alone (<see cref="PdfLetter.IsVisibilityUndetermined"/>); a glyph
    ///         with only undetermined reasons is not hidden, so PdfKit's own hidden-text handling
    ///         keeps it. A soft mask (<see cref="PdfHiddenReasons.SoftMasked"/>) can hide the text it
    ///         is in effect for entirely, and PdfKit does not evaluate it; a blend mode PdfKit cannot
    ///         evaluate (<see cref="PdfHiddenReasons.BlendModeUnevaluated"/>: an unknown mode name, or
    ///         a mode other than Normal over a backdrop it cannot see) can turn text into the color of
    ///         what lies behind it. Text under either is suspect, so it is left out and counted here
    ///         (see <see cref="PageTextReader"/>), as for a definite reason.
    ///     </para>
    ///     <para>
    ///         Near-white or near-black text over a backdrop PdfKit cannot see
    ///         (<see cref="PdfHiddenReasons.BackdropUnknown"/>) is not listed: that is ordinary text
    ///         on pictures and diagrams, which a reader sees, so it is kept and its flag is never
    ///         counted.
    ///     </para>
    /// </remarks>
    private const PdfHiddenReasons OmittedUndeterminedReasons = PdfHiddenReasons.SoftMasked | PdfHiddenReasons.BlendModeUnevaluated;

    /// <summary>The hidden-text reasons whose text is left out and counted: every definite reason and <see cref="OmittedUndeterminedReasons"/>.</summary>
    private const PdfHiddenReasons OmittedReasons = PdfHiddenReasons.Definite | OmittedUndeterminedReasons;

    /// <summary>The text that stands for a glyph without Unicode text.</summary>
    /// <remarks>
    ///     Stated once so the layout options and a word rebuilt letter by letter (see
    ///     <see cref="PageTextReader"/>) write the same character for it.
    /// </remarks>
    private const string UnmappedCharacter = "\uFFFD";

    /// <summary>
    ///     The smallest share of the page's visible area (its crop box, as displayed) that the visible
    ///     part of one image must cover for the page to count as a scanned page whose invisible text
    ///     can be kept.
    /// </summary>
    /// <remarks>
    ///     A scanner writes the whole page as one image, so a genuine scan covers nearly all of it;
    ///     80 percent leaves room for the margins a producer trims, while a page that merely carries a
    ///     picture or a logo stays far below it. Without such an image, invisible text is never kept.
    /// </remarks>
    internal const double OcrPageMinImageCoverage = 0.8;

    /// <summary>
    ///     The distance, in points, by which a letter's box may extend beyond a scanned page's image
    ///     and still count as lying under it.
    /// </summary>
    /// <remarks>
    ///     PdfKit marks a glyph covered only when the bounds of the later image contain its whole box,
    ///     and both boxes are computed from the same transformations, so a letter the page image
    ///     covers lies inside it up to rounding; half a point absorbs that rounding while staying far
    ///     below the size of any letter, so a letter beside the image never counts as under it.
    /// </remarks>
    internal const double CoverContainmentTolerance = 0.5;

    /// <summary>
    ///     The fewest source pixels a scanned page's image must have along each side.
    /// </summary>
    /// <remarks>
    ///     A scanner samples the page at tens of pixels per inch at the very least, so a genuine page
    ///     image has hundreds or thousands of pixels a side. An image of a few pixels stretched over
    ///     the page (a 1×1 white image is the classic) shows no page at all, only a flat color that
    ///     hides what is under it, so an image narrower or shorter than this is never a scan. Sixteen
    ///     leaves a wide margin below any real scan while ruling out every flat-color stretch.
    /// </remarks>
    internal const int CoverMinSourcePixels = 16;

    /// <summary>
    ///     The smallest standard deviation, in 8-bit luma levels (0 to 255), of the grid-cell luma of a
    ///     scanned page's image (see <see cref="CoverLumaGridSize"/>).
    /// </summary>
    /// <remarks>
    ///     A scan of a page with text on it mixes paper and ink, so its luma spreads widely; a blank
    ///     white, gray, or colored image that only hides what is under it barely spreads at all. Eight
    ///     levels (about 3 percent of the range) sits well above the sensor noise and JPEG ringing of
    ///     a flat area, a few levels at most, and far below the spread of any page with a line of
    ///     text. See also <see cref="CoverMinFarFromModeShare"/>.
    /// </remarks>
    internal const double CoverMinLumaStandardDeviation = 8;

    /// <summary>
    ///     The distance, in 8-bit luma levels, from the most common cell luma at which a grid cell of a
    ///     scanned page's image counts as content rather than background.
    /// </summary>
    /// <remarks>
    ///     The most common luma of a scan is its paper. Ink, pictures, and rules differ from it by far
    ///     more than 32 levels (an eighth of the range), while noise, compression artifacts, and the
    ///     faint unevenness of paper stay within it.
    /// </remarks>
    internal const int CoverFarFromModeLevels = 32;

    /// <summary>
    ///     The smallest share of the grid cells of a scanned page's image that must lie more than
    ///     <see cref="CoverFarFromModeLevels"/> from its most common cell luma.
    /// </summary>
    /// <remarks>
    ///     The standard deviation alone can be raised by a near-uniform image with a few extreme
    ///     pixels; requiring 1 percent of the cells to be content as well rules that out. A page
    ///     carrying even a few lines of text puts several percent of its area in ink, so a genuine
    ///     scan with an OCR layer clears it easily; a nearly blank scan has no OCR text worth keeping.
    /// </remarks>
    internal const double CoverMinFarFromModeShare = 0.01;

    /// <summary>
    ///     The most cells along each side of the grid a candidate page image's luma is averaged over to
    ///     judge its content.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The image is divided into at most 256 by 256 cells of whole pixels and each cell's luma
    ///         is the mean of every pixel it covers (<see cref="LumaCellGrid"/>), so the cost beyond
    ///         decoding is bounded whatever the image's resolution, while every pixel still counts.
    ///     </para>
    ///     <para>
    ///         Averaging rather than point sampling is what makes the check trustworthy: a blank image
    ///         with dots placed exactly on a regular sample grid (every 16th pixel of a 4,096-pixel
    ///         image) looks like content to point samples yet renders blank. Averaged, each dot is
    ///         diluted by the paper around it into a cell barely darker than paper, so the cells stay
    ///         near-uniform; a page with text keeps whole strokes in its cells and so its spread.
    ///     </para>
    /// </remarks>
    internal const int CoverLumaGridSize = 256;

    /// <summary>
    ///     The largest share of a scanned page's image, on the displayed page, that may be hidden from
    ///     a reader by the clip or by later opaque paint.
    /// </summary>
    /// <remarks>
    ///     A scan's image is drawn whole and never painted over, so its visible fraction within the
    ///     crop box is 1 up to floating-point rounding and the rounding of a clip rectangle written
    ///     with a few decimals. One hundredth of a percent absorbs both, while an image clipped or
    ///     painted over to hide text beneath it loses far more than that: what hides that text is then
    ///     the clip or the paint, not the image.
    /// </remarks>
    internal const double CoverUnclippedTolerance = 0.0001;

    /// <summary>
    ///     The most pixels a candidate page image may have and still be decoded to judge its content: 8,192 by 8,192.
    /// </summary>
    /// <remarks>
    ///     The pixels of the largest surface CanvasNet can draw into, and the budget its PDF image decoder
    ///     applies by default, named here so the raw-sample path and the decoder path share one budget.
    ///     A 600 dpi scan of a Letter, A4, or Legal page has under 43 million pixels, well inside it. An
    ///     image over it is never decoded and never qualifies (see <see cref="CoverContentChecks.HasPageContent"/>).
    /// </remarks>
    internal const long CoverMaxPixels = 8192L * 8192;

    /// <summary>
    ///     The most bytes of raw samples a candidate page image's general-purpose filters may decode to: 64 MiB.
    /// </summary>
    /// <remarks>
    ///     PdfKit's own limit on a stream's decoded output (<c>PdfStream.DefaultMaxDecodedBytes</c>),
    ///     checked here from the image's dictionary (width × height × components × bits per component)
    ///     before anything is decompressed, so an image whose samples could not be decoded within it is
    ///     refused without inflating any of its data. A 600 dpi grayscale scan of a Letter or A4 page is
    ///     about 35 MB of samples.
    /// </remarks>
    internal const long CoverMaxSampleBytes = 64L * 1024 * 1024;

    /// <summary>
    ///     The most pixels the cover check may decode, in all, for one document: 64 times
    ///     <see cref="CoverMaxPixels"/>, 4,294,967,296 pixels.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Each candidate page image is decoded at most once per document (an image drawn on many
    ///         pages is judged once, by its object identity), but a document can still draw many
    ///         different images each just within <see cref="CoverMaxPixels"/>, so the decoding is
    ///         bounded in total too. Each decode is charged its image's pixels before it starts; once the
    ///         budget cannot pay for an image, that image is not decoded and does not qualify, so the
    ///         pages it is drawn on keep no OCR text and their hidden text is left out and counted as on
    ///         any other page: the safe failure.
    ///     </para>
    ///     <para>
    ///         The budget covers 64 decodes of the largest image the check admits, or more than 500 pages
    ///         scanned at 300 dpi on Letter or A4 paper (about 8.7 million pixels a page), so real scanned
    ///         documents keep their OCR text, while a crafted document cannot make the check decode
    ///         without bound.
    ///     </para>
    /// </remarks>
    internal const long CoverMaxDocumentDecodePixels = 64 * CoverMaxPixels;

    /// <summary>The decoder options a candidate page image is decoded with to judge its content (see <see cref="CoverContentChecks.HasPageContent"/>).</summary>
    /// <remarks>
    ///     A JPEG that is faithful on its own is returned as itself and decoded once by CanvasNet's JPEG
    ///     codec, rather than decoded and re-encoded as a PNG first. Masks are left out, because an image
    ///     with any mask never gets this far. The pixel budget is <see cref="CoverMaxPixels"/>, the same one
    ///     the raw-sample path checks, so an image too large to decode does not qualify on either path.
    /// </remarks>
    private static readonly PdfImageDecodeOptions CoverDecodeOptions = new()
    {
        AllowJpegPassthrough = true,
        ApplyMasks = false,
        MaxPixels = CoverMaxPixels
    };

    /// <summary>
    ///     The largest share of the page's letters that may be visible on a page whose invisible
    ///     text is kept as an OCR layer.
    /// </summary>
    /// <remarks>
    ///     A scanned page's text is all in its invisible layer; a few visible letters (a stamp, a
    ///     page number added after scanning) are allowed, but a page that also carries meaningful
    ///     visible text is a text page, and invisible text beside visible text is the shape of a
    ///     planted instruction, so it is omitted. See also <see cref="OcrPageVisibleLetterAllowance"/>.
    /// </remarks>
    internal const double OcrPageMaxVisibleLetterShare = 0.05;

    /// <summary>
    ///     The number of visible letters below which a page's visible text is never meaningful
    ///     enough to disqualify its OCR layer, whatever share of the page's letters they are.
    /// </summary>
    /// <remarks>
    ///     A short OCR layer (a scanned slip with a few words) and a visible page number would
    ///     otherwise exceed <see cref="OcrPageMaxVisibleLetterShare"/> on proportion alone.
    /// </remarks>
    internal const int OcrPageVisibleLetterAllowance = 20;

    /// <summary>
    ///     The most characters (Unicode scalar values) the text of one drawn glyph may hold for that
    ///     text to be written.
    /// </summary>
    /// <remarks>
    ///     A font's ToUnicode map gives each glyph its text, and one glyph legitimately stands for
    ///     several letters only as a ligature, the longest of which expands to three (<c>ffi</c>,
    ///     <c>ffl</c>); four leaves room for a decomposed accent on such a ligature. A map can give
    ///     one visible glyph (a period) a whole sentence, which a reader of the page never sees, so a
    ///     glyph whose text is longer than this is left out of every text built from the page and
    ///     counted as hidden.
    /// </remarks>
    internal const int MaxGlyphTextLength = 4;

    /// <summary>
    ///     The smallest size, in points, at which drawn text is treated as readable, measured both
    ///     across and along the baseline.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Body text is 8 points or more and footnotes rarely go below 6, while text a reader sees
    ///         only as a smudge or a hairline is a way to plant content no one reads. PdfKit compares
    ///         the smaller of the glyph's two em sizes on the page with this size
    ///         (<see cref="PdfTextExtractionOptions.MinimumVisibleFontSize"/>): the vertical one, its
    ///         height, and the horizontal one, which includes horizontal scaling (<c>Tz</c>) and the
    ///         text matrix, so a glyph squeezed along its baseline to a sliver is caught although it
    ///         keeps its full height. Text below it is left out and counted under
    ///         <see cref="PdfHiddenReasons.BelowMinimumSize"/>.
    ///     </para>
    ///     <para>
    ///         PdfKit measures the lengths of the em vectors, so a text matrix that shears the glyph's
    ///         vertical axis toward its baseline (<c>1 0 0.9 0.2 … Tm</c>) keeps both lengths while it
    ///         draws the glyph flat. <see cref="GlyphGeometry.HeightAcrossBaseline"/> therefore
    ///         measures the vertical em size perpendicular to the baseline as well, and a glyph whose
    ///         height measured that way is below this size is left out by <see cref="PageTextReader"/>
    ///         and counted under the same reason.
    ///     </para>
    /// </remarks>
    internal const double MinimumLegibleSize = 3;

    /// <summary>
    ///     The largest share of a glyph's width that the box of the glyph before it along the same
    ///     baseline (<see cref="SameBaselineTolerance"/>) may cover for the glyph to be written.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Negative character spacing (<c>Tc</c>) can pull the glyphs of a line together until
    ///         each is drawn over the one before it and the line reads as an ink blob, while every
    ///         glyph keeps its full size; 12-point Courier at <c>-6.5 Tc</c> covers 90 percent of each
    ///         glyph's box. Ordinary typography stays far below half: tight tracking such as
    ///         <c>-0.3 Tc</c> at 10 points covers at most about 14 percent of the narrowest Helvetica
    ///         letter, and the deepest letter kerning pairs, such as "AV", "To", or "Tr", cover about
    ///         a third of a narrow letter at most. Half lies between the two, so a letter or digit
    ///         whose box the glyph before it covers by more than this share of its width is left out
    ///         by <see cref="PageTextReader"/> and counted as one of the glyphs drawn on top of each
    ///         other (see <see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>).
    ///     </para>
    ///     <para>
    ///         Only letters and digits are compared, because a kerned period or comma after a "P" or
    ///         an accent a producer places over its letter legitimately overlaps more than half of a
    ///         narrow box and carries no words. A redraw of a glyph, the same text drawn again within
    ///         <see cref="MaxRedrawOffset"/> of it, is left out only with that glyph: drawing the same
    ///         glyph twice, slightly offset, is how a producer makes text look bold, and PdfKit writes
    ///         such text once.
    ///     </para>
    /// </remarks>
    internal const double MaxGlyphOverlapShare = 0.5;

    /// <summary>
    ///     The largest distance, as a share of the larger point size of the two glyphs, between the
    ///     origin of a glyph and the origin of an earlier glyph with the same text on the same baseline,
    ///     along the baseline and across it, for the glyph to be a redraw of the earlier one.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A producer makes text look bold by drawing each glyph again a fraction of a point to the
    ///         side: 0.3 points is 2.5 percent of 12-point text and under 4 percent of 8-point text. A
    ///         letter repeated under large negative character spacing is drawn much further along:
    ///         12-point Courier at <c>-6.5 Tc</c> advances each glyph 0.7 points, almost 6 percent of
    ///         its size, while still covering 90 percent of the glyph before it. Five percent lies
    ///         between the two. The distance is measured against the point size rather than the
    ///         glyph's width, because a narrow letter's width is so small that a 0.3-point redraw of
    ///         a Helvetica "l" is a larger share of it (11 percent) than the Courier repetition is of
    ///         a Courier glyph (under 10 percent).
    ///     </para>
    ///     <para>
    ///         A redraw is measured from the glyph it repeats, the last glyph of the line that is not
    ///         itself a redraw, not from the glyph just before it, so a chain of same-text glyphs each
    ///         drawn a little further along is a redraw only while it stays within this distance of
    ///         where it began and the rest is compared by the overlap rule
    ///         (<see cref="MaxGlyphOverlapShare"/>). A redraw is written once, as PdfKit writes it.
    ///     </para>
    /// </remarks>
    internal const double MaxRedrawOffset = 0.05;

    /// <summary>
    ///     The largest distance between the baselines of two glyphs, as a share of the smaller point
    ///     size of the two, for them to lie on the same line when glyphs are compared for overlap.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Glyphs are compared along the page's baselines rather than within PdfKit's blocks (see
    ///         <see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>), because a payload drawn one
    ///         glyph per text object or per tagged element can be laid out as one block per glyph,
    ///         and the first glyph of a block has no glyph before it. A quarter of the point size
    ///         absorbs rounding and a slight rise or fall while staying far below the distance between
    ///         two lines of text, which is at least the point size.
    ///     </para>
    ///     <para>
    ///         Measured against the smaller size, so a large heading and the small text set close
    ///         under it never share a line. A glyph raised or lowered further, such as a superscript,
    ///         lies on a line of its own and is compared there.
    ///     </para>
    /// </remarks>
    internal const double SameBaselineTolerance = 0.25;

    /// <summary>
    ///     The largest angle, in degrees, between the baselines of two glyphs for them to run in the
    ///     same writing direction when glyphs are compared for overlap.
    /// </summary>
    /// <remarks>
    ///     A glyph's baseline is the bottom edge of its box in page space, so rotated, vertical, and
    ///     mirrored text each form lines of their own and are never ordered along another direction's
    ///     baseline. One degree absorbs rounding in the text matrix.
    /// </remarks>
    internal const double SameDirectionTolerance = 1.0;

    /// <summary>
    ///     The relative tolerance within which a glyph's height across its baseline counts as equal
    ///     to <see cref="MinimumLegibleSize"/>.
    /// </summary>
    /// <remarks>
    ///     The height is computed from the corners of the glyph's box, so rounding can put an
    ///     upright glyph drawn at exactly the minimum a few units in the last place below it,
    ///     which PdfKit's own check keeps.
    /// </remarks>
    private const double SizeTolerance = 1e-9;

    /// <summary>
    ///     The smallest contrast ratio, in the WCAG 2.x sense, at which drawn text is treated as
    ///     readable against what lies behind it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         The ratio runs from 1 (the same color) to 21 (black on white). Text whose ratio with its
    ///         background is below this value is marked hidden by PdfKit under
    ///         <see cref="PdfHiddenReasons.LowContrast"/>, so it is left out and counted as too faint
    ///         against the background; text the very color of its background is marked
    ///         <see cref="PdfHiddenReasons.SameColorAsBackground"/> instead.
    ///     </para>
    ///     <para>
    ///         On a white page, 1.12 omits gray text lighter than about 0.949 (about 95 percent
    ///         lightness and above), which a reader sees, if at all, as a faint tint rather than as
    ///         text, while it keeps 0.94 gray (ratio about 1.14), the 0.85 gray of a light watermark
    ///         (about 1.42), and the 0.60 to 0.70 gray of ordinary de-emphasized text (about 2.1 to
    ///         2.9). It is slightly stricter than PdfKit's default of 1.1, which lets gray up to about
    ///         0.957 through, so text at 95 percent lightness is caught; it stays far below the WCAG
    ///         reading minimums of 3 and 4.5, which would leave out legitimate watermarks and
    ///         light-gray captions.
    ///     </para>
    /// </remarks>
    internal const double MinimumLegibleContrast = 1.12;

    /// <summary>
    ///     The layout options every analysis starts from; the page selection is applied per call.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Stated in full, even where a value equals PdfKit's default, because these values are
    ///         the content contract of this backend. Tagged structure is used where it is usable
    ///         (<see cref="PdfLayoutMode.Automatic"/>, with PdfKit's default structure-coverage
    ///         threshold, which is what a null <see cref="PdfLayoutOptions.Reading"/> selects).
    ///         Tables and lists come from the tags of a tagged page and from ruling lines, aligned
    ///         whitespace, and list labels on an untagged one. <c>/Artifact</c> content is set apart
    ///         as decorations, and images become figures, so an image's link can be placed where the
    ///         figure is read and its caption offered as its description. A page laid out from
    ///         geometry gets heading levels inferred from its font statistics
    ///         (<see cref="PdfLayoutOptions.InferHeadings"/>), kept only where its visible letters
    ///         confirm them (<see cref="IsVisiblyHeading"/>); a tagged page keeps only the levels
    ///         its structure declares. Every grouping, reading order, and header-and-footer option
    ///         keeps PdfKit's stated default.
    ///     </para>
    ///     <para>
    ///         The text-extraction options mark hidden text rather than drop it, so this unit can
    ///         leave it out word by word, count it, and keep the OCR layer of a scanned page;
    ///         invisible text is therefore extracted. Text whose visibility PdfKit leaves undetermined
    ///         is not hidden to PdfKit and is kept by its own handling, so this unit decides about it
    ///         itself (<see cref="OmittedUndeterminedReasons"/>). Annotation appearance text is not mixed into
    ///         the body. Replacement text (a marked-content <c>/ActualText</c> entry) is not applied,
    ///         so every word, line, and block holds the text of the glyphs the page actually draws:
    ///         a replacement is supplied text that is never drawn, and one visible glyph can carry a
    ///         replacement of any length, which would put text no reader of the page sees into the
    ///         paragraphs, captions, cells, image link text, and file names while every letter it
    ///         stands for counts as visible. A glyph whose own text a replacement would have repaired
    ///         is then written as it decodes, and one with no Unicode text is stated in the
    ///         unmapped-glyph note. Glyphs smaller than <see cref="MinimumLegibleSize"/> on the page
    ///         are marked hidden, so text a reader sees only as a smudge is left out and counted.
    ///         Glyphs whose contrast with their background is below
    ///         <see cref="MinimumLegibleContrast"/> are marked hidden too, so text a reader sees only
    ///         as a faint tint is left out and counted as well.
    ///         The ligature and normalization options are set to the same choices
    ///         <see cref="BlockTextOptions"/> states, so the page, block, and word text PdfKit builds
    ///         from the analysis is cleaned alike; the remaining limits and replacements are PdfKit's
    ///         defaults, stated here.
    ///     </para>
    /// </remarks>
    private static readonly PdfLayoutOptions LayoutOptions = PdfLayoutOptions.Default with
    {
        Mode = PdfLayoutMode.Automatic,
        Reading = null,
        RegionDetection = PdfLayoutRegionDetection.TaggedThenGeometric,
        StructuredRegions = true,
        GeometricRegions = PdfGeometricRegionOptions.Default with
        {
            DetectRuledTables = true,
            DetectWhitespaceTables = true,
            DetectLists = true
        },
        HonorArtifacts = true,
        IncludeImages = true,
        InferHeadings = true,
        MaxLettersPerPage = 250_000,
        Words = PdfWordOptions.Default,
        Lines = PdfLineOptions.Default,
        Blocks = PdfBlockOptions.Default,
        Figures = PdfFigureOptions.Default,
        ReadingOrder = PdfReadingOrderOptions.Default,
        HeadersFooters = PdfHeaderFooterOptions.Default,
        Text = new PdfTextExtractionOptions
        {
            HiddenText = PdfHiddenTextHandling.Mark,
            IncludeInvisibleText = true,
            AnnotationAppearances = PdfAnnotationAppearanceKinds.None,
            ApplyActualText = false,
            ExpandLigatures = true,
            UnicodeNormalization = PdfUnicodeNormalization.NFC,
            MinimumVisibleFontSize = MinimumLegibleSize,
            MinimumContrast = MinimumLegibleContrast,
            UnmappedCharacter = UnmappedCharacter,
            OptionalContent = null,
            MaxIssues = 1000,
            MaxTextLength = 16_000_000
        }
    };

    /// <summary>The options a block's text is read with.</summary>
    /// <remarks>
    ///     A block's lines are joined into one paragraph, because its line breaks come from the
    ///     page's physical layout rather than the author's paragraphing; a hyphen that breaks a word
    ///     at a line end is removed; ligature characters (U+FB00 to U+FB06) are expanded into their
    ///     letters; and the text is normalized to NFC, which composes a letter and its combining
    ///     accent while keeping compatibility characters such as superscripts (NFKC would turn
    ///     "x²" into "x2").
    /// </remarks>
    private static readonly PdfBlockTextOptions BlockTextOptions = new()
    {
        LineBreaks = false,
        Dehyphenate = true,
        ExpandLigatures = true,
        UnicodeNormalization = PdfUnicodeNormalization.NFC
    };

    /// <summary>The options the visible text of a block that holds hidden letters is read with.</summary>
    /// <remarks>
    ///     <see cref="BlockTextOptions"/> with every hidden letter left out
    ///     (<see cref="PdfBlockTextOptions.ExcludeHiddenText"/>), so PdfKit joins, de-hyphenates, and
    ///     cleans the visible text of such a block exactly as it cleans a block with nothing hidden.
    ///     It leaves out every letter PdfKit marks hidden (a definite reason), an OCR layer's included,
    ///     and knows nothing of the glyphs this unit leaves out itself, those whose visibility PdfKit
    ///     leaves undetermined included, so it is used only for a block that keeps no OCR word and
    ///     holds no such glyph (see <see cref="PageTextReader"/>).
    /// </remarks>
    private static readonly PdfBlockTextOptions VisibleBlockTextOptions = BlockTextOptions with
    {
        ExcludeHiddenText = true
    };

    /// <summary>
    ///     Runs PdfKit's layout analysis over the selected pages.
    /// </summary>
    /// <param name="document">The open document the pages belong to. Must not be null.</param>
    /// <param name="pages">The pages to analyze, already restricted to any requested range. Must not be null.</param>
    /// <param name="cancellationToken">A token to observe for cancellation; it is passed into the analysis.</param>
    /// <returns>The analyzed pages in document order, or <see langword="null"/> when no page is selected.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="document"/> or <paramref name="pages"/> is <see langword="null"/>.</exception>
    /// <remarks>
    ///     The selected pages are analyzed in one call, which lets PdfKit recognize the headers and
    ///     footers that repeat across them and join a table that continues onto the next page. An
    ///     empty selection is not analyzed, because a null page list would mean every page to
    ///     PdfKit. Pure apart from reading the document.
    /// </remarks>
    internal static PdfLayoutDocument? Analyze(
        PdfDocument document, IReadOnlyList<PdfPage> pages, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pages);

        if (pages.Count == 0)
        {
            return null;
        }

        return PdfLayoutAnalyzer.Analyze(
            document,
            LayoutOptions with { PageIndexes = pages.Select(page => page.Index).ToArray() },
            cancellationToken);
    }

    /// <summary>
    ///     Collects the caption and alternate description of every figure that draws an image.
    /// </summary>
    /// <param name="layout">The analyzed pages, or <see langword="null"/> when none were analyzed.</param>
    /// <returns>The figure text, keyed by the page and drawing operation of the figure's image.</returns>
    /// <remarks>
    ///     The key identifies the very drawing operation the image extractor lists, so a caption is
    ///     offered for the image it belongs to rather than for one guessed from its position. A
    ///     caption is read as visible, cleaned text, with every kind of hidden text left out — an
    ///     OCR layer included, because a caption is never the text of a scanned page. A tagged
    ///     figure's alternate description (<c>/Alt</c>) is the author's own description of the image,
    ///     not page text, so it is offered as it is, as the Word backend offers a picture's
    ///     description. Pure.
    /// </remarks>
    internal static IReadOnlyDictionary<PdfImageDrawKey, PdfFigureText> CollectFigureText(PdfLayoutDocument? layout)
    {
        var figureText = new Dictionary<PdfImageDrawKey, PdfFigureText>();
        if (layout is null)
        {
            return figureText;
        }

        foreach (var page in layout.Pages)
        {
            var reader = new PageTextReader(page, PageCover.None);
            foreach (var figure in page.Figures)
            {
                if (figure.Image is not { } image || PdfImageDrawKey.Of(page.PageIndex, image) is not { } key)
                {
                    continue;
                }

                var caption = reader.VisibleText(figure.CaptionBlocks);
                figureText.TryAdd(key, new PdfFigureText(
                    caption.Length > 0 ? caption : null,
                    string.IsNullOrWhiteSpace(figure.AlternateDescription) ? null : figure.AlternateDescription));
            }
        }

        return figureText;
    }

    /// <summary>
    ///     Builds the markdown for the analyzed pages and records the notes about what it left out.
    /// </summary>
    /// <param name="document">The open document the pages belong to, which resolves a candidate page image's objects when its samples are decoded. Must not be null.</param>
    /// <param name="layout">The analyzed pages, or <see langword="null"/> when no page was selected.</param>
    /// <param name="pages">The selected pages the layout was analyzed from, measured for a scanned page's image. Must not be null.</param>
    /// <param name="documentTitle">The document title to head the output with, or <see langword="null"/> when unknown.</param>
    /// <param name="images">The images extracted from the same pages, linked under the page they came from. Must not be null.</param>
    /// <param name="sink">The sink the notes are recorded on. Must not be null.</param>
    /// <param name="cancellationToken">A token to observe for cancellation; it is checked between pages.</param>
    /// <returns>The rendered markdown together with the counts it emitted.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="document"/>, <paramref name="pages"/>, <paramref name="images"/>, or <paramref name="sink"/> is <see langword="null"/>.</exception>
    /// <remarks>
    ///     <para>
    ///         Emits a <c>&lt;!-- docdown:page N --&gt;</c> marker before each page's content, so a
    ///         consumer can map any passage back to its source page, then the page's body in reading
    ///         order: a table or list where it is read, a figure's image link where the figure is
    ///         read, and every other block as a heading or paragraph. An image that no figure placed
    ///         is linked at the end of its page.
    ///     </para>
    ///     <para>
    ///         Counts, for the content inventory, the hidden characters left out by reason, the page
    ///         decorations left out, the pages with no text layer, the pages whose text is a kept OCR
    ///         layer, and the private-use characters; and records, for the document, a note counting
    ///         the glyphs without Unicode text, a note naming the pages a text limit cut short, and a
    ///         note counting the table cells markdown flattened. Each note and count names at most
    ///         <see cref="PdfIssueNotes.MaxNamedPages"/> pages. Side effect: records those notes on
    ///         the sink; otherwise reads only.
    ///     </para>
    /// </remarks>
    internal static PdfTextResult Extract(
        PdfDocument document, PdfLayoutDocument? layout, IReadOnlyList<PdfPage> pages, string? documentTitle,
        IReadOnlyList<PdfExtractedImage> images, IExtractionSink sink, CancellationToken cancellationToken) =>
        Extract(document, layout, pages, documentTitle, images, sink, CoverMaxDocumentDecodePixels, cancellationToken);

    /// <summary>
    ///     Builds the markdown for the analyzed pages within a supplied budget of pixels the cover check
    ///     may decode, and records the notes about what it left out.
    /// </summary>
    /// <param name="document">The open document the pages belong to. Must not be null.</param>
    /// <param name="layout">The analyzed pages, or <see langword="null"/> when no page was selected.</param>
    /// <param name="pages">The selected pages the layout was analyzed from. Must not be null.</param>
    /// <param name="documentTitle">The document title to head the output with, or <see langword="null"/> when unknown.</param>
    /// <param name="images">The images extracted from the same pages. Must not be null.</param>
    /// <param name="sink">The sink the notes are recorded on. Must not be null.</param>
    /// <param name="coverDecodePixelBudget">
    ///     The most pixels the cover check may decode for the document; at least 0. The production path
    ///     uses <see cref="CoverMaxDocumentDecodePixels"/>.
    /// </param>
    /// <param name="cancellationToken">A token to observe for cancellation; it is checked between pages.</param>
    /// <returns>The rendered markdown together with the counts it emitted.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="document"/>, <paramref name="pages"/>, <paramref name="images"/>, or <paramref name="sink"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="coverDecodePixelBudget"/> is negative.</exception>
    /// <remarks>
    ///     As <see cref="Extract(PdfDocument, PdfLayoutDocument?, IReadOnlyList{PdfPage}, string?, IReadOnlyList{PdfExtractedImage}, IExtractionSink, CancellationToken)"/>;
    ///     this overload exists so unit tests can prove the document's decode budget, and that an image
    ///     drawn on many pages is judged once, with small images. One set of content checks
    ///     (<see cref="CoverContentChecks"/>) serves every page of the document.
    /// </remarks>
    internal static PdfTextResult Extract(
        PdfDocument document, PdfLayoutDocument? layout, IReadOnlyList<PdfPage> pages, string? documentTitle,
        IReadOnlyList<PdfExtractedImage> images, IExtractionSink sink, long coverDecodePixelBudget,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(pages);
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentOutOfRangeException.ThrowIfNegative(coverDecodePixelBudget);

        var markdown = new StringBuilder();

        // Head the document with its own title when the PDF declares one, so content.md is self-identifying
        if (!string.IsNullOrWhiteSpace(documentTitle))
        {
            markdown.Append("# ").Append(documentTitle.Trim()).Append("\n\n");
        }

        var tally = new DocumentTally();
        if (layout is null)
        {
            return tally.ToResult(markdown.ToString());
        }

        // Every page's reader is made first, so its overlap set, computed once, serves both its own
        // text and the visible body style, which an inferred heading on an earlier page may need
        var sourcePages = pages.ToDictionary(page => page.Index);
        var readers = new List<PageTextReader>(layout.Pages.Count);
        var contentChecks = new CoverContentChecks(coverDecodePixelBudget);
        foreach (var page in layout.Pages)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Only a page PdfKit classifies as an OCR layer, or one with text covered by later paint,
            // can keep hidden text, so only such a page is measured for the scanned image that must
            // lie over or under that text
            var cover = (page.ContentKind == PdfLayoutContentKind.OcrLayer || HasCoveredLetter(page))
                        && sourcePages.TryGetValue(page.PageIndex, out var sourcePage)
                ? MeasureCover(document, sourcePage, contentChecks, cancellationToken)
                : PageCover.None;
            readers.Add(new PageTextReader(page, cover));
        }

        // The visible body style walks every letter of the analyzed pages, but only an inferred
        // heading needs it, so it is measured at the first one and never for a document without one
        var visibleBody = new Lazy<VisibleStyle>(
            () => VisibleStyle.OfPages(layout.Pages.Zip(readers, (page, reader) => (page, reader.Overlapped))),
            LazyThreadSafetyMode.None);
        for (var index = 0; index < layout.Pages.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = layout.Pages[index];
            var reader = readers[index];
            var pageNumber = page.PageIndex + 1;
            if (page.IsTruncated)
            {
                tally.TruncatedPageIndexes.Add(page.PageIndex);
            }

            // Mark the page boundary before its content so passages remain traceable to a source page
            markdown.Append("<!-- docdown:page ")
                .Append(pageNumber.ToString(CultureInfo.InvariantCulture))
                .Append(" -->\n\n");

            AppendPage(markdown, page, reader, images, visibleBody, tally);
            tally.RecordPage(page, reader);
        }

        ReportUnmappedGlyphsNote(sink, tally.UnmappedGlyphCount, tally.UnmappedGlyphPageIndexes);
        ReportTruncatedPagesNote(sink, tally.TruncatedPageIndexes, layout.Pages.Count);
        ReportFlattenedTableCellsNote(sink, tally.FlattenedCellCount);
        return tally.ToResult(markdown.ToString());
    }

    /// <summary>
    ///     Appends one page's body in reading order.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="page">The analyzed page to render.</param>
    /// <param name="reader">The page's visible-text reader, which tallies the hidden text it leaves out.</param>
    /// <param name="images">All extracted images, filtered here by page.</param>
    /// <param name="visibleBody">
    ///     The body style of the analyzed pages' visible letters, which an inferred heading must stand
    ///     out from; measured when first read.
    /// </param>
    /// <param name="tally">The running document counts.</param>
    /// <remarks>
    ///     Every block a region holds, every caption block of a table, and every later part of a
    ///     paragraph already joined is consumed, so no text is written twice. A region is written
    ///     where its first item (or its caption, when the caption comes first) is read. Decorations
    ///     are never written; they are only counted. Side effect: appends to
    ///     <paramref name="markdown"/> and updates <paramref name="tally"/>.
    /// </remarks>
    private static void AppendPage(
        StringBuilder markdown, PdfLayoutPage page, PageTextReader reader, IReadOnlyList<PdfExtractedImage> images,
        Lazy<VisibleStyle> visibleBody, DocumentTally tally)
    {
        tally.DecorationCount += page.Decorations.Count;

        var consumed = new HashSet<PdfLayoutItem>(ReferenceEqualityComparer.Instance);
        var regionsByStart = MapRegionsByStart(page, consumed);
        var pageImages = images.Where(image => image.PageNumber == page.PageIndex + 1).ToList();
        var placed = new HashSet<PdfExtractedImage>(ReferenceEqualityComparer.Instance);

        foreach (var item in page.Items)
        {
            if (regionsByStart.Remove(item.ReadingIndex, out var regions))
            {
                AppendRegions(markdown, page.PageIndex, regions, reader, tally);
            }

            if (consumed.Contains(item))
            {
                continue;
            }

            switch (item)
            {
                case PdfLayoutFigure figure:
                    AppendFigureImages(markdown, page, figure, pageImages, placed);
                    break;

                case PdfLayoutBlock block:
                    AppendBlock(markdown, page, block, reader, consumed, visibleBody, tally);
                    break;

                default:
                    break;
            }
        }

        // A region whose start the walk did not meet is still written rather than lost
        foreach (var regions in regionsByStart.OrderBy(entry => entry.Key).Select(entry => entry.Value))
        {
            AppendRegions(markdown, page.PageIndex, regions, reader, tally);
        }

        // An image no figure placed (a scanned page's background, an image inside a table) closes its page
        foreach (var image in pageImages.Where(image => !placed.Contains(image)))
        {
            AppendImageLink(markdown, image);
        }
    }

    /// <summary>
    ///     Maps each region of a page to the reading index it is written at, and consumes its items.
    /// </summary>
    /// <param name="page">The page whose regions are mapped.</param>
    /// <param name="consumed">The set of items that must not be written again, filled here.</param>
    /// <returns>The regions, keyed by the reading index of their first item or caption block.</returns>
    /// <remarks>
    ///     A table's caption found from geometry is a body block of its own and may be read before
    ///     the table, so the table is written there, caption first. Side effect: fills
    ///     <paramref name="consumed"/>.
    /// </remarks>
    private static Dictionary<int, List<PdfLayoutRegion>> MapRegionsByStart(
        PdfLayoutPage page, HashSet<PdfLayoutItem> consumed)
    {
        var regionsByStart = new Dictionary<int, List<PdfLayoutRegion>>();
        foreach (var region in page.Regions)
        {
            var start = region.FirstItemIndex;
            consumed.UnionWith(region.ContentItems);
            if (region is PdfLayoutTable table)
            {
                consumed.UnionWith(table.CaptionBlocks);
                start = table.CaptionBlocks
                    .Select(block => block.ReadingIndex)
                    .Where(index => index >= 0)
                    .Append(start)
                    .Min();
            }

            if (!regionsByStart.TryGetValue(start, out var regions))
            {
                regions = [];
                regionsByStart[start] = regions;
            }

            regions.Add(region);
        }

        return regionsByStart;
    }

    /// <summary>
    ///     Appends tables and lists as markdown.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="pageIndex">The zero-based index of the page the regions are on.</param>
    /// <param name="regions">The regions to append, in reading order.</param>
    /// <param name="reader">The page's visible-text reader.</param>
    /// <param name="tally">The running document counts.</param>
    /// <remarks>
    ///     A table is counted once however many pages it spans, by its <see cref="TableKey"/>; a
    ///     region with no visible text writes nothing. Side effect: appends to
    ///     <paramref name="markdown"/> and updates <paramref name="tally"/>.
    /// </remarks>
    private static void AppendRegions(
        StringBuilder markdown, int pageIndex, List<PdfLayoutRegion> regions, PageTextReader reader,
        DocumentTally tally)
    {
        foreach (var region in regions)
        {
            switch (region)
            {
                case PdfLayoutTable table:
                    var rendered = PdfRegionWriter.WriteTable(table, reader.VisibleText);
                    tally.FlattenedCellCount += rendered.FlattenedCells;
                    if (rendered.Markdown.Length > 0)
                    {
                        markdown.Append(rendered.Markdown).Append('\n');
                        tally.TableKeys.Add(
                            TableKey(table.Source, table.StructurePath, pageIndex, table.FirstItemIndex));
                    }

                    break;

                case PdfLayoutList list:
                    var items = PdfRegionWriter.WriteList(list, reader.VisibleText);
                    tally.FlattenedCellCount += items.FlattenedRegions;
                    if (items.Markdown.Length > 0)
                    {
                        markdown.Append(items.Markdown).Append('\n');
                        tally.ListItemCount += items.ItemCount;
                    }

                    break;

                default:
                    break;
            }
        }
    }

    /// <summary>
    ///     Gets the identity a written table is counted by, so the parts of one table count once and
    ///     separate tables never share a count.
    /// </summary>
    /// <param name="source">Where the table comes from: the tagged structure or the page's geometry.</param>
    /// <param name="structurePath">The table's <see cref="PdfLayoutRegion.StructurePath"/>, which may be empty.</param>
    /// <param name="pageIndex">The zero-based index of the page the table part is on.</param>
    /// <param name="firstItemIndex">The reading index of the table part's first item on that page.</param>
    /// <returns>The key; equal for two parts only when they belong to the same table.</returns>
    /// <remarks>
    ///     A tagged table is keyed by its structure path, which its parts share on every page, so a
    ///     table continuing across pages counts once. A geometric table has no structure element, so
    ///     it is keyed in its own namespace by the synthetic path PdfKit gives each geometric region
    ///     (shared only by the parts PdfKit joined into one table across pages) or, when that path
    ///     is empty, by its own region: its page and the reading index of its first item, which no
    ///     other region of the flat geometric layout of that page shares. Pure.
    /// </remarks>
    internal static string TableKey(PdfLayoutSource source, string? structurePath, int pageIndex, int firstItemIndex)
    {
        if (source == PdfLayoutSource.Structure)
        {
            return $"structure:{structurePath}";
        }

        return string.IsNullOrEmpty(structurePath)
            ? string.Create(CultureInfo.InvariantCulture, $"region:{pageIndex}:{firstItemIndex}")
            : $"geometric:{structurePath}";
    }

    /// <summary>
    ///     Appends one block as a heading or paragraph, joined with the parts of the same paragraph
    ///     that a column break split from it on this page.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="page">The page the block is on.</param>
    /// <param name="block">The block to append.</param>
    /// <param name="reader">The page's visible-text reader.</param>
    /// <param name="consumed">The items already written, to which joined parts are added.</param>
    /// <param name="visibleBody">
    ///     The body style of the analyzed pages' visible letters, which an inferred heading must stand
    ///     out from; measured when first read.
    /// </param>
    /// <param name="tally">The running document counts.</param>
    /// <remarks>
    ///     A later part is joined only when it is on the same page and read after this block, so a
    ///     paragraph broken by a page break stays split across the two page markers. Side effect:
    ///     appends to <paramref name="markdown"/>, updates <paramref name="consumed"/> and
    ///     <paramref name="tally"/>.
    /// </remarks>
    private static void AppendBlock(
        StringBuilder markdown, PdfLayoutPage page, PdfLayoutBlock block, PageTextReader reader,
        HashSet<PdfLayoutItem> consumed, Lazy<VisibleStyle> visibleBody, DocumentTally tally)
    {
        var text = reader.VisibleText([block]);
        var current = block;
        while (current.NextPart is { } next
               && next.PageIndex == page.PageIndex
               && next.ReadingIndex > current.ReadingIndex
               && !consumed.Contains(next))
        {
            text = TextJoiner.JoinParts(text, reader.VisibleText([next]));
            consumed.Add(next);
            current = next;
        }

        if (text.Length == 0)
        {
            return;
        }

        // Write a heading the document declared, or, on an untagged page, the one PdfKit inferred
        // and the visible letters confirm
        if (HeadingLevelOf(block, visibleBody, reader.Overlapped) is { } level)
        {
            markdown.Append('#', level).Append(' ').Append(text).Append("\n\n");
            tally.HeadingCount++;
            return;
        }

        markdown.Append(text).Append("\n\n");
        tally.ParagraphCount++;
    }

    /// <summary>
    ///     Appends the link of the extracted image a figure draws.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="page">The page the figure is on.</param>
    /// <param name="figure">The figure whose image is linked.</param>
    /// <param name="pageImages">The images extracted from this page.</param>
    /// <param name="placed">The images already linked, to which this one is added.</param>
    /// <remarks>
    ///     The image is found by the drawing operation that painted it, never by position. A figure
    ///     whose image was not written (disabled, skipped, or undecodable) links nothing. Side
    ///     effect: appends to <paramref name="markdown"/> and updates <paramref name="placed"/>.
    /// </remarks>
    private static void AppendFigureImages(
        StringBuilder markdown, PdfLayoutPage page, PdfLayoutFigure figure, List<PdfExtractedImage> pageImages,
        HashSet<PdfExtractedImage> placed)
    {
        if (figure.Image is not { } image || PdfImageDrawKey.Of(page.PageIndex, image) is not { } key)
        {
            return;
        }

        foreach (var extracted in pageImages.Where(extracted => extracted.DrawKey == key && placed.Add(extracted)))
        {
            AppendImageLink(markdown, extracted);
        }
    }

    /// <summary>
    ///     Appends one image link.
    /// </summary>
    /// <param name="markdown">The builder to append to.</param>
    /// <param name="image">The extracted image.</param>
    /// <remarks>
    ///     Uses the relative path the sink returned rather than constructing any path, which is what
    ///     keeps every link resolvable and every artifact contained. Side effect: appends.
    /// </remarks>
    private static void AppendImageLink(StringBuilder markdown, PdfExtractedImage image) =>
        markdown.Append("![").Append(image.AltText).Append("](").Append(image.RelativePath).Append(")\n\n");

    /// <summary>
    ///     Reads the markdown heading level of a block: the level its tagged structure declares, or
    ///     the level PdfKit inferred for it on an untagged page when its visible letters confirm it.
    /// </summary>
    /// <param name="block">The block to inspect.</param>
    /// <param name="visibleBody">
    ///     The body style of the analyzed pages' visible letters, read only for a heading PdfKit
    ///     inferred, so a document without one never measures it.
    /// </param>
    /// <param name="overlapped">The letters of the block's page drawn over the glyph before them (<see cref="PageTextReader.Overlapped"/>).</param>
    /// <returns>The markdown level (1 to 6), or <see langword="null"/> when the block is not a heading.</returns>
    /// <remarks>
    ///     PdfKit reports one heading level per block (<see cref="PdfLayoutItem.HeadingLevel"/>):
    ///     on a page laid out from its tags, the numbered level of a heading tag (<c>H1</c> to
    ///     <c>H6</c> and deeper); on a page laid out from geometry, the level it inferred from the
    ///     font statistics (<see cref="PdfLayoutHeadingSource.FontStatistics"/>). The structure always
    ///     wins: a block of a tagged page never carries an inferred level. An inferred level is kept
    ///     only when <see cref="IsVisiblyHeading"/> confirms it from the visible letters; a declared
    ///     one always is. Either level is used as is, clamped to markdown's levels one to six. A
    ///     tagged block without a numbered level is still a heading when its tag is the unnumbered
    ///     <c>H</c> (level two) or <c>Title</c> (level one). Pure apart from measuring
    ///     <paramref name="visibleBody"/> on its first read.
    /// </remarks>
    private static int? HeadingLevelOf(PdfLayoutBlock block, Lazy<VisibleStyle> visibleBody, IReadOnlySet<PdfLetter> overlapped)
    {
        if (block.HeadingLevel is { } level && level >= 1)
        {
            if (block.HeadingSource == PdfLayoutHeadingSource.FontStatistics && !IsVisiblyHeading(block, visibleBody.Value, overlapped))
            {
                return null;
            }

            return Math.Clamp(level, 1, DeepestHeadingLevel);
        }

        return block.StructureType?.Value switch
        {
            "H" => UnnumberedHeadingLevel,
            "Title" => 1,
            _ => null
        };
    }

    /// <summary>
    ///     Decides whether a block's visible letters stand out from the visible body text as a heading
    ///     does, which confirms a heading PdfKit inferred.
    /// </summary>
    /// <param name="block">The block PdfKit inferred as a heading.</param>
    /// <param name="visibleBody">The body style of the analyzed pages' visible letters.</param>
    /// <param name="overlapped">The letters of the block's page drawn over the glyph before them (<see cref="PageTextReader.Overlapped"/>).</param>
    /// <returns>
    ///     <see langword="true"/> when the block's visible font size is at least
    ///     <see cref="InferredHeadingMinSizeRatio"/> times the visible body size, or when it is at
    ///     least <see cref="InferredBoldHeadingMinSizeRatio"/> times that size, at least
    ///     <see cref="InferredBoldHeadingMinBoldShare"/> of its visible letters are bold, and the
    ///     visible body text is regular (under <see cref="BoldBodyMinBoldShare"/> of its body-sized
    ///     letters bold); <see langword="false"/> when no letter of the analyzed pages is visible.
    /// </returns>
    /// <remarks>
    ///     PdfKit takes the body size from the letters of the analyzed pages it does not mark hidden,
    ///     but counts the letters whose visibility it leaves undetermined, so forty lines of 4-point
    ///     filler under a soft mask that hides them make 12-point body text three times the body size
    ///     and its short lines headings. These are PdfKit's own two style rules, the larger size and
    ///     the bold line at body size, measured again with the letters DocDown leaves out (those
    ///     PdfKit marks hidden and those <see cref="PageTextReader"/> leaves out itself) not counted,
    ///     so hidden text can only take an inferred heading away, never add one. PdfKit's other
    ///     conditions (a short line, no closing punctuation, a following regular block) are its own
    ///     and are not repeated. Pure.
    /// </remarks>
    private static bool IsVisiblyHeading(PdfLayoutBlock block, VisibleStyle visibleBody, IReadOnlySet<PdfLetter> overlapped)
    {
        var style = VisibleStyle.OfBlock(block, overlapped);
        if (visibleBody.FontSize <= 0 || style.FontSize <= 0)
        {
            return false;
        }

        var ratio = style.FontSize / visibleBody.FontSize;
        return ratio >= InferredHeadingMinSizeRatio
               || (ratio >= InferredBoldHeadingMinSizeRatio
                   && style.BoldShare >= InferredBoldHeadingMinBoldShare
                   && visibleBody.DominantSizeBoldShare < BoldBodyMinBoldShare);
    }

    /// <summary>
    ///     Decides whether any letter of a page is covered by paint drawn after it.
    /// </summary>
    /// <param name="page">The analyzed page.</param>
    /// <returns>
    ///     <see langword="true"/> when PdfKit marks a letter of the page
    ///     <see cref="PdfHiddenReasons.Occluded"/>, whatever its other reasons.
    /// </returns>
    /// <remarks>
    ///     Such a page may carry an OCR layer drawn under its scanned image, so it is measured for that
    ///     image (<see cref="MeasureCover"/>); a page with no covered letter and no OCR layer is not,
    ///     which keeps the extra walk of its images off ordinary pages. Pure.
    /// </remarks>
    private static bool HasCoveredLetter(PdfLayoutPage page) =>
        PageLetters(page).Any(letter => (letter.HiddenReasons & CoveredReason) != 0);

    /// <summary>
    ///     Lists every letter of a page: its body blocks, its decorations, and its figures.
    /// </summary>
    /// <param name="page">The analyzed page.</param>
    /// <returns>The page's letters, whitespace included.</returns>
    /// <remarks>
    ///     The one list the scanned-page qualification counts (see <see cref="PageTextReader"/>), so
    ///     its visible letters, its letters under the page image, and its covered letters are counted
    ///     from the same letters. Pure.
    /// </remarks>
    private static IEnumerable<PdfLetter> PageLetters(PdfLayoutPage page) =>
        page.Blocks
            .Concat(page.Decorations.Select(decoration => decoration.Block))
            .SelectMany(block => block.Letters)
            .Concat(page.Figures.SelectMany(figure => figure.Letters));

    /// <summary>
    ///     Measures the images of a page that could be its scanned image: every drawn image that
    ///     qualifies as one, and the largest share of the page's visible area the visible part of such
    ///     an image covers.
    /// </summary>
    /// <param name="document">The open document the page belongs to, which resolves a candidate image's objects when its samples are decoded.</param>
    /// <param name="page">The page to measure.</param>
    /// <param name="contentChecks">The document's content checks (<see cref="CoverContentChecks"/>), which judge each candidate image once within the document's decode budget.</param>
    /// <param name="cancellationToken">A token to observe for cancellation; it is passed into the content run and the image decoding.</param>
    /// <returns>
    ///     The share, from 0 to 1, of the displayed page (its crop box) the visible part of the largest
    ///     qualifying image covers, and the qualifying images, each with its bounds on the displayed
    ///     page and the location of the operation that drew it; <see cref="PageCover.None"/> when the
    ///     page has no area or no image qualifies.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         PdfKit's layout analysis sets a page-sized image apart as a page background rather than
    ///         a figure, so the page's drawn images are listed here directly, together with the
    ///         graphics state and clip each was painted under (<see cref="CoverPaintRecorder"/>). An
    ///         image PdfKit marks as hidden for any reason (clipped out entirely, outside the crop
    ///         box, transparent, in a layer that is off, covered by later content) does not count.
    ///     </para>
    ///     <para>
    ///         A visible image counts only for the part a reader can see. Its display bounds are first
    ///         clipped to the displayed page, so an image drawn beyond the page edges counts only for
    ///         the part of the page it covers. Its whole area is then weighted by
    ///         <see cref="PdfPageImage.VisibleFraction"/>, the share of its bounds inside both the clip
    ///         and the crop box that no later opaque rectangle or image covers. The smaller of the two
    ///         areas is used, because the visible fraction already leaves out the part beyond the crop
    ///         box and the clipped bounds alone ignore the clip. An image whose visible part covers
    ///         less than <see cref="OcrPageMinImageCoverage"/> of the page is not a scan.
    ///     </para>
    ///     <para>
    ///         An image that covers enough of the page must also look like a genuine scan
    ///         (<see cref="IsScanLikeImage"/>): a raster image, not a stencil mask, of at least
    ///         <see cref="CoverMinSourcePixels"/> a side; fully opaque; drawn whole, so a reader sees
    ///         all of its part on the page; and showing a page's content rather than a flat color. Only
    ///         such an image is a page's scanned image, whether the page's OCR layer is drawn invisibly
    ///         over it or under it. A qualifying image is kept with its bounds clipped to the displayed
    ///         page and the path of its drawing operation (<see cref="PdfContentLocation.GetPath"/>), so
    ///         the text it covers can be told from text something else covers (see
    ///         <see cref="PageTextReader"/>). Pure apart from reading and decoding the page.
    ///     </para>
    /// </remarks>
    private static PageCover MeasureCover(
        PdfDocument document, PdfPage page, CoverContentChecks contentChecks, CancellationToken cancellationToken)
    {
        var pageWidth = page.DisplayWidth;
        var pageHeight = page.DisplayHeight;
        if (pageWidth <= 0 || pageHeight <= 0)
        {
            return PageCover.None;
        }

        var largest = 0.0;
        var covers = new List<CoverImage>();
        var (images, marks) = CoverPaintRecorder.ListImages(page, cancellationToken);
        foreach (var (image, paint) in images)
        {
            // A hidden image shows a reader nothing, so it is not a scan whatever its size
            if (image.IsHidden || image.DisplayBounds is not { } bounds || image.Location is not { Scope: not null } location)
            {
                continue;
            }

            // The part of the image's bounds on the displayed page
            var left = Math.Max(bounds.X, 0);
            var top = Math.Max(bounds.Y, 0);
            var right = Math.Min(bounds.Right, pageWidth);
            var bottom = Math.Min(bounds.Bottom, pageHeight);
            var width = right - left;
            var height = bottom - top;
            if (width <= 0 || height <= 0)
            {
                continue;
            }

            // The part a reader can see: no more than the share of the image inside the clip and crop box
            var onPage = width * height;
            var visible = Math.Clamp(image.VisibleFraction, 0, 1) * bounds.Width * bounds.Height;
            var coverage = Math.Min(onPage, visible) / (pageWidth * pageHeight);
            if (coverage < OcrPageMinImageCoverage
                || !IsScanLikeImage(document, image, paint, onPage, visible, contentChecks, cancellationToken))
            {
                continue;
            }

            // Keep the paint drawn after the image, which a letter under it must be clear of to be its OCR text
            var path = location.GetPath();
            var laterPaint = marks.Where(mark => IsDrawnAfter(mark.Path, path)).Select(mark => mark.Bounds).ToList();
            largest = Math.Max(largest, coverage);
            covers.Add(new CoverImage(left, top, right, bottom, path, laterPaint));
        }

        return covers.Count == 0 ? PageCover.None : new PageCover(largest, covers);
    }

    /// <summary>
    ///     Decides whether a page-sized image looks like a genuine scan of the page.
    /// </summary>
    /// <param name="document">The open document the image belongs to.</param>
    /// <param name="image">The image, as PdfKit lists it.</param>
    /// <param name="paint">How the image was painted (<see cref="CoverPaintRecorder"/>), or <see langword="null"/> when that is not known.</param>
    /// <param name="onPage">The area of the image's bounds on the displayed page, in square points.</param>
    /// <param name="visible">The area of the image a reader can see, in square points.</param>
    /// <param name="contentChecks">The document's content checks, which judge the image's samples once within the document's decode budget.</param>
    /// <param name="cancellationToken">A token to observe for cancellation; it is passed into the decoding.</param>
    /// <returns><see langword="true"/> when the image meets every condition of a scan's page image; otherwise <see langword="false"/>.</returns>
    /// <remarks>
    ///     <para>
    ///         Text hidden under, or drawn invisibly over, a page-sized image is kept only because a
    ///         scan's OCR layer is shaped that way, so the image must be what a scan's page image is,
    ///         and each condition shuts out a way to hide text with an image that is not:
    ///     </para>
    ///     <list type="bullet">
    ///         <item><description>
    ///             A raster image, not a stencil mask (<see cref="PdfPageImage.IsImageMask"/>), which
    ///             paints a single color and shows no page.
    ///         </description></item>
    ///         <item><description>
    ///             At least <see cref="CoverMinSourcePixels"/> source pixels a side, so a tiny image
    ///             stretched over the page does not count.
    ///         </description></item>
    ///         <item><description>
    ///             Fully opaque: no soft mask, explicit or color-key mask, or JPEG 2000 opacity, and
    ///             painted at fill alpha 1 in the Normal blend mode with no soft mask in effect, also
    ///             through any group it is drawn in. A translucent image does not cover what is under
    ///             it, so a fill under it, not the image, hides that text.
    ///         </description></item>
    ///         <item><description>
    ///             Drawn whole: an axis-aligned rectangle (<see cref="IsAxisAlignedRectangle"/>), under
    ///             rectangular clips only, with all of its part on the page visible to within
    ///             <see cref="CoverUnclippedTolerance"/>, so no strip or hole of it is clipped away or
    ///             painted over where something else could hide text.
    ///         </description></item>
    ///         <item><description>
    ///             Showing content: its decoded samples are not near-uniform (<see cref="CoverContentChecks.HasPageContent"/>),
    ///             so a blank white or colored image does not count. An image that cannot be decoded
    ///             does not qualify.
    ///         </description></item>
    ///     </list>
    ///     <para>
    ///         The checks run from the cheapest to the costliest, so only an image that passes every
    ///         other check is decoded. Pure apart from decoding the image.
    ///     </para>
    /// </remarks>
    private static bool IsScanLikeImage(
        PdfDocument document, PdfPageImage image, CoverPaint? paint, double onPage, double visible,
        CoverContentChecks contentChecks, CancellationToken cancellationToken)
    {
        // A raster image of a real page's resolution, not a stencil mask or a stretched dot
        if (image.IsImageMask || image.Width < CoverMinSourcePixels || image.Height < CoverMinSourcePixels)
        {
            return false;
        }

        // Fully opaque: no mask of its own and no transparency in the state it is painted in
        if (image.SoftMask is not null || image.Mask is not null || image.SMaskInData != 0
            || paint is not { IsTranslucent: false })
        {
            return false;
        }

        // Drawn whole: upright and with all of its part on the page visible to the reader
        if (paint.IsUnderIrregularClip
            || image.Quad is not { } quad
            || !IsAxisAlignedRectangle([quad.BottomLeft, quad.BottomRight, quad.TopRight, quad.TopLeft])
            || visible < onPage * (1 - CoverUnclippedTolerance))
        {
            return false;
        }

        // Showing a page's content rather than a flat color, judged once per image of the document
        return contentChecks.ShowsPageContent(document, image, cancellationToken);
    }

    /// <summary>
    ///     Decides whether a closed polygon, given by its vertices in drawing order, is a simple rectangle
    ///     whose edges run along the page axes.
    /// </summary>
    /// <param name="vertices">
    ///     The vertices, in page space, in the order the outline visits them: four, or five when the
    ///     last repeats the first to close the outline. The edge from the last vertex back to the first
    ///     closes the outline.
    /// </param>
    /// <returns>
    ///     <see langword="true"/> when the outline is a closed, non-self-intersecting, axis-aligned
    ///     rectangle: four vertices in order (a fifth only as the closing repeat of the first), each of
    ///     the four edges horizontal or vertical and the two kinds alternating, every vertex on a corner
    ///     of the vertices' bounds and every corner taken, all within
    ///     <see cref="CoverContainmentTolerance"/>; also when the bounds have no width or height.
    ///     Otherwise <see langword="false"/>.
    /// </returns>
    /// <remarks>
    ///     <para>
    ///         Visiting the four corners of the bounds is not enough: a bow-tie, which visits them
    ///         diagonally, crosses itself and fills only two opposite triangles of its bounds, so its
    ///         bounds claim visible area it hides. Alternating horizontal and vertical edges admit only
    ///         the rectangle, in either winding direction, from any starting corner. A rotated or skewed
    ///         image or clip has edges off the axes, so its bounds take in area the image or clip does
    ///         not.
    ///     </para>
    ///     <para>
    ///         The tolerance is the half point that already absorbs the rounding of coordinates written
    ///         with a few decimals and carried through the transformations, far below any strip that
    ///         could hide a letter. A rectangle without area hides everything it clips, so it passes:
    ///         nothing under it is seen, and the visible fraction PdfKit measures is then zero. Pure.
    ///     </para>
    /// </remarks>
    private static bool IsAxisAlignedRectangle(IReadOnlyList<PdfPoint> vertices)
    {
        // Four vertices, or five whose last only closes the outline on the first
        if (vertices.Count == 5 && IsSamePoint(vertices[4], vertices[0]))
        {
            vertices = [vertices[0], vertices[1], vertices[2], vertices[3]];
        }

        if (vertices.Count != 4)
        {
            return false;
        }

        var minX = vertices.Min(point => point.X);
        var maxX = vertices.Max(point => point.X);
        var minY = vertices.Min(point => point.Y);
        var maxY = vertices.Max(point => point.Y);
        if (maxX - minX <= CoverContainmentTolerance || maxY - minY <= CoverContainmentTolerance)
        {
            return true;
        }

        // Each edge, the closing one included, must run along one axis, alternating between the two
        var firstHorizontal = IsHorizontalEdge(vertices[0], vertices[1]);
        for (var index = 0; index < 4; index++)
        {
            var from = vertices[index];
            var to = vertices[(index + 1) % 4];
            var horizontal = index % 2 == 0 ? firstHorizontal : !firstHorizontal;
            if (horizontal ? !IsHorizontalEdge(from, to) : !IsVerticalEdge(from, to))
            {
                return false;
            }
        }

        // Each vertex must sit on a corner of the bounds, and the four corners must all be taken
        var corners = 0;
        foreach (var point in vertices)
        {
            var onLeft = Math.Abs(point.X - minX) <= CoverContainmentTolerance;
            var onRight = Math.Abs(point.X - maxX) <= CoverContainmentTolerance;
            var onBottom = Math.Abs(point.Y - minY) <= CoverContainmentTolerance;
            var onTop = Math.Abs(point.Y - maxY) <= CoverContainmentTolerance;
            if (!(onLeft || onRight) || !(onBottom || onTop))
            {
                return false;
            }

            var corner = (onRight ? 1 : 0) | (onTop ? 2 : 0);
            corners |= 1 << corner;
        }

        return corners == 0b1111;
    }

    /// <summary>
    ///     Decides whether two points coincide within <see cref="CoverContainmentTolerance"/>.
    /// </summary>
    /// <param name="first">The first point.</param>
    /// <param name="second">The second point.</param>
    /// <returns><see langword="true"/> when both coordinates agree within the tolerance.</returns>
    /// <remarks>Pure.</remarks>
    private static bool IsSamePoint(PdfPoint first, PdfPoint second) =>
        Math.Abs(first.X - second.X) <= CoverContainmentTolerance && Math.Abs(first.Y - second.Y) <= CoverContainmentTolerance;

    /// <summary>
    ///     Decides whether an edge runs horizontally with some length.
    /// </summary>
    /// <param name="from">The edge's start.</param>
    /// <param name="to">The edge's end.</param>
    /// <returns>
    ///     <see langword="true"/> when its ends agree in y within <see cref="CoverContainmentTolerance"/>
    ///     and differ in x by more than it.
    /// </returns>
    /// <remarks>Pure.</remarks>
    private static bool IsHorizontalEdge(PdfPoint from, PdfPoint to) =>
        Math.Abs(from.Y - to.Y) <= CoverContainmentTolerance && Math.Abs(from.X - to.X) > CoverContainmentTolerance;

    /// <summary>
    ///     Decides whether an edge runs vertically with some length.
    /// </summary>
    /// <param name="from">The edge's start.</param>
    /// <param name="to">The edge's end.</param>
    /// <returns>
    ///     <see langword="true"/> when its ends agree in x within <see cref="CoverContainmentTolerance"/>
    ///     and differ in y by more than it.
    /// </returns>
    /// <remarks>Pure.</remarks>
    private static bool IsVerticalEdge(PdfPoint from, PdfPoint to) =>
        Math.Abs(from.X - to.X) <= CoverContainmentTolerance && Math.Abs(from.Y - to.Y) > CoverContainmentTolerance;

    /// <summary>
    ///     Decides whether one drawing operation comes after another in the page's content.
    /// </summary>
    /// <param name="later">The path of the operation expected to come later (<see cref="PdfContentLocation.GetPath"/>).</param>
    /// <param name="earlier">The path of the operation expected to come earlier.</param>
    /// <returns>
    ///     <see langword="true"/> when the first index at which the paths differ is larger in
    ///     <paramref name="later"/>; <see langword="false"/> when the paths are equal or one is a prefix
    ///     of the other.
    /// </returns>
    /// <remarks>
    ///     A path runs from the page's operation down to the operation inside the form that operation
    ///     drew, so comparing the paths index by index orders operations as the page runs them. One
    ///     path that is a prefix of the other names an operation and the content it runs itself (a
    ///     form, or a Type 3 glyph's procedure), which is neither before nor after it, so it is not
    ///     ordered and never counts as drawn after. Pure.
    /// </remarks>
    private static bool IsDrawnAfter(int[] later, int[] earlier)
    {
        var length = Math.Min(later.Length, earlier.Length);
        for (var index = 0; index < length; index++)
        {
            if (later[index] != earlier[index])
            {
                return later[index] > earlier[index];
            }
        }

        return false;
    }

    /// <summary>
    ///     Reports one note for the document counting the glyphs that have no Unicode text.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="unmappedGlyphCount">The number of glyphs without a Unicode mapping on the selected pages.</param>
    /// <param name="pageIndexes">The zero-based indexes of the pages those glyphs are on.</param>
    /// <remarks>
    ///     A glyph without a Unicode mapping has no text at all, so DocDown could not read it: its
    ///     text in content.md is missing or wrong. That is a step DocDown attempted and could not
    ///     complete, so it is a note rather than a count; one note covers the whole document, naming
    ///     at most <see cref="PdfIssueNotes.MaxNamedPages"/> pages. Nothing is reported when every
    ///     glyph was mapped. Side effect: records a note on the sink.
    /// </remarks>
    private static void ReportUnmappedGlyphsNote(IExtractionSink sink, int unmappedGlyphCount, SortedSet<int> pageIndexes)
    {
        if (unmappedGlyphCount == 0)
        {
            return;
        }

        var counted = unmappedGlyphCount == 1
            ? "1 glyph has"
            : string.Format(CultureInfo.InvariantCulture, "{0} glyphs have", unmappedGlyphCount);
        sink.ReportNote(new ExtractionNote(
            $"{counted} no Unicode mapping ({PdfIssueNotes.DescribePages(pageIndexes)}); "
            + "their text in content.md may be missing or wrong."));
    }

    /// <summary>
    ///     Reports a plain note naming the pages whose text a limit cut short.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="truncatedPageIndexes">The zero-based indexes of the pages PdfKit flagged as truncated.</param>
    /// <param name="selectedPages">The number of pages the extraction walked.</param>
    /// <remarks>
    ///     A page the layout analysis could not read to the end still contributes the text found
    ///     before the limit, so the output looks complete while missing the rest of the page.
    ///     Nothing is reported when no page was truncated. Side effect: records a note on the sink.
    /// </remarks>
    private static void ReportTruncatedPagesNote(IExtractionSink sink, SortedSet<int> truncatedPageIndexes, int selectedPages)
    {
        if (truncatedPageIndexes.Count == 0)
        {
            return;
        }

        sink.ReportNote(new ExtractionNote(
            $"The text of {truncatedPageIndexes.Count.ToString(CultureInfo.InvariantCulture)} of "
            + $"{selectedPages.ToString(CultureInfo.InvariantCulture)} selected pages was cut short by a "
            + $"text-extraction limit ({PdfIssueNotes.DescribePages(truncatedPageIndexes)}); only the text "
            + "found before the limit is included."));
    }

    /// <summary>
    ///     Reports when markdown table rendering could not preserve merged or nested table structure.
    /// </summary>
    /// <param name="sink">The sink to report through.</param>
    /// <param name="flattenedCellCount">The number of cells flattened across all tables.</param>
    /// <remarks>
    ///     Worded exactly as the Word backend words the same fact, so a reader meets one sentence for
    ///     one condition whatever the source format. Side effect: records a note on the sink.
    /// </remarks>
    private static void ReportFlattenedTableCellsNote(IExtractionSink sink, int flattenedCellCount)
    {
        if (flattenedCellCount == 0)
        {
            return;
        }

        var flattenedText = flattenedCellCount.ToString(CultureInfo.InvariantCulture);
        sink.ReportNote(new ExtractionNote(
            $"{flattenedText} merged or nested table cells were flattened because GitHub-flavored markdown cannot represent that table structure."));
    }

    /// <summary>
    ///     Composes the text of a word from the glyphs DocDown keeps, writing each redraw once.
    /// </summary>
    /// <param name="pdfKitText">The word's text as PdfKit gives it; must not be null.</param>
    /// <param name="kept">The word's glyphs DocDown keeps, in drawing order; must not be null, may be empty.</param>
    /// <param name="lettersOmitted">Whether DocDown left out any other glyph of the word letter by letter.</param>
    /// <returns>
    ///     <paramref name="pdfKitText"/> when no glyph was left out and no kept glyph is a redraw of the
    ///     kept glyph written before it; otherwise each kept glyph's own text joined, a glyph without
    ///     Unicode text written as <see cref="UnmappedCharacter"/> as PdfKit writes it, and a redraw
    ///     (<see cref="GlyphGeometry.IsRedraw"/>) left out; empty when <paramref name="kept"/> is empty
    ///     and a glyph was left out.
    /// </returns>
    /// <remarks>
    ///     DocDown's rule that a redraw for a bold effect is written once must not depend on PdfKit
    ///     collapsing the redraw itself: a word whose every glyph repeats the one before it within the
    ///     redraw distance (a whole-word run such as <c>AAAAAAAA</c>) has nothing else to leave out,
    ///     yet must be written as one letter. So the redraw decision is applied to every word, and
    ///     PdfKit's text is kept only for a word with neither a glyph left out nor a redraw. Pure and
    ///     thread-safe.
    /// </remarks>
    internal static string ComposeWordText(string pdfKitText, IReadOnlyList<PdfLetter> kept, bool lettersOmitted)
    {
        // Join the kept glyphs, skipping each redraw of the glyph written before it
        var builder = new StringBuilder();
        var collapsed = false;
        PdfLetter? written = null;
        foreach (var letter in kept)
        {
            if (written is not null && GlyphGeometry.IsRedraw(letter, written))
            {
                collapsed = true;
                continue;
            }

            builder.Append(letter.Text ?? UnmappedCharacter);
            written = letter;
        }

        // Keep PdfKit's own text for a word DocDown changed nothing in
        return !lettersOmitted && !collapsed ? pdfKitText : builder.ToString();
    }

    /// <summary>
    ///     The images of a page that could be its scanned image, as <see cref="MeasureCover"/> measures them.
    /// </summary>
    /// <param name="LargestCoverage">
    ///     The share, from 0 to 1, of the displayed page the visible part of the largest image that looks
    ///     like a scan covers; 0 when the page was not measured or no image qualifies.
    /// </param>
    /// <param name="Images">
    ///     The images that qualify as the page's scanned image: their visible part covers at least
    ///     <see cref="OcrPageMinImageCoverage"/> of the page and they look like a genuine scan (<see cref="IsScanLikeImage"/>).
    /// </param>
    /// <remarks>Immutable.</remarks>
    private sealed record PageCover(double LargestCoverage, IReadOnlyList<CoverImage> Images)
    {
        /// <summary>Gets the measurement of a page that was not measured: no coverage and no images, which keeps no hidden text.</summary>
        public static PageCover None { get; } = new(0, []);
    }

    /// <summary>
    ///     One image that qualifies as its page's scanned image (<see cref="MeasureCover"/>).
    /// </summary>
    /// <param name="Left">The left edge of its bounds on the displayed page, in points from the page's left edge.</param>
    /// <param name="Top">The top edge of its bounds on the displayed page, in points from the page's top edge.</param>
    /// <param name="Right">The right edge of its bounds on the displayed page.</param>
    /// <param name="Bottom">The bottom edge of its bounds on the displayed page.</param>
    /// <param name="Path">The path of the operation that drew it (<see cref="PdfContentLocation.GetPath"/>).</param>
    /// <param name="LaterPaint">
    ///     The display bounds of every paint of the page drawn after it (<see cref="PaintMark"/>): filled
    ///     or stroked paths, images, and shadings.
    /// </param>
    /// <remarks>
    ///     The bounds are clipped to the displayed page, in display space (origin top-left, y downward),
    ///     the space of <see cref="PdfLetter.DisplayBounds"/>. The path is not copied and is never changed.
    /// </remarks>
    private sealed record CoverImage(
        double Left, double Top, double Right, double Bottom, int[] Path, IReadOnlyList<PdfDisplayRectangle> LaterPaint)
    {
        /// <summary>
        ///     Decides whether the image's bounds contain a letter's box.
        /// </summary>
        /// <param name="box">The letter's bounds on the displayed page (<see cref="PdfLetter.DisplayBounds"/>).</param>
        /// <returns>
        ///     <see langword="true"/> when every edge of <paramref name="box"/> lies inside the image's
        ///     bounds, or beyond them by at most <see cref="CoverContainmentTolerance"/>.
        /// </returns>
        /// <remarks>Pure.</remarks>
        public bool Contains(PdfDisplayRectangle box) =>
            box.X >= Left - CoverContainmentTolerance
            && box.Y >= Top - CoverContainmentTolerance
            && box.Right <= Right + CoverContainmentTolerance
            && box.Bottom <= Bottom + CoverContainmentTolerance;

        /// <summary>
        ///     Decides whether any paint drawn after the image overlaps a letter's box.
        /// </summary>
        /// <param name="box">The letter's bounds on the displayed page (<see cref="PdfLetter.DisplayBounds"/>).</param>
        /// <returns>
        ///     <see langword="true"/> when the bounds of a paint in <see cref="LaterPaint"/> and
        ///     <paramref name="box"/> share any area, or the paint's bounds reach inside a box without area.
        /// </returns>
        /// <remarks>
        ///     Where later paint lies over the letter, a reader sees that paint there and not the image,
        ///     so the image alone no longer stands for the letter. Any overlap counts, whatever the paint's
        ///     color or opacity, because only the letters the image alone covers are its OCR text. Pure.
        /// </remarks>
        public bool IsPaintedOver(PdfDisplayRectangle box) =>
            LaterPaint.Any(paint =>
                (paint.X < box.Right && paint.Right > box.X && paint.Y < box.Bottom && paint.Bottom > box.Y)
                || (paint.X <= box.X && paint.Right >= box.Right && paint.Y <= box.Y && paint.Bottom >= box.Bottom));
    }

    /// <summary>
    ///     One paint of a page, as <see cref="CoverPaintRecorder"/> records it: a filled or stroked path,
    ///     an image, or a shading.
    /// </summary>
    /// <param name="Path">The path of the operation that drew it (<see cref="PdfContentLocation.GetPath"/>).</param>
    /// <param name="Bounds">
    ///     Its bounds on the displayed page, in display space: the path's bounds (a stroke's widened by its
    ///     line width), the image's, or a shading's clip, each limited to the bounds of the clip in effect.
    /// </param>
    /// <remarks>Immutable; the path is not copied and is never changed.</remarks>
    private sealed record PaintMark(int[] Path, PdfDisplayRectangle Bounds);

    /// <summary>
    ///     Judges candidate page images for content (<see cref="CoverContentChecks.HasPageContent"/>) for one document,
    ///     each image once, within a budget of decoded pixels.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A document can draw one large image on every page, so the result for an image is kept by
    ///         its object identity (<see cref="PdfPageImage.ObjectId"/>) and every later page that draws
    ///         it reuses the verdict without decoding it again; the decoded samples depend only on the
    ///         image object, never on the page that draws it. An inline image has no object identity,
    ///         so it is judged each time it is met.
    ///     </para>
    ///     <para>
    ///         Every decode, cached or not, is charged its image's pixels before it starts. An image the
    ///         remaining budget cannot pay for is not decoded and is judged to show no content, which
    ///         fails closed: its page keeps no OCR text. That verdict is not cached, because it says
    ///         nothing about the image. Not thread-safe; one instance per extraction.
    ///     </para>
    /// </remarks>
    private sealed class CoverContentChecks
    {
        /// <summary>The verdict for each image already judged, by object identity.</summary>
        private readonly Dictionary<PdfObjectId, bool> _verdicts = [];

        /// <summary>The pixels the check may still decode.</summary>
        private long _remainingPixels;

        /// <summary>
        ///     Initializes a new instance of the <see cref="CoverContentChecks"/> class.
        /// </summary>
        /// <param name="budgetPixels">The most pixels the checks may decode in all; at least 0.</param>
        public CoverContentChecks(long budgetPixels) => _remainingPixels = budgetPixels;

        /// <summary>
        ///     Decides whether an image shows a page's content, reusing the verdict for an image already judged.
        /// </summary>
        /// <param name="document">The open document the image belongs to.</param>
        /// <param name="image">The image to judge.</param>
        /// <param name="cancellationToken">A token to observe for cancellation; it is passed into the decoding.</param>
        /// <returns>
        ///     The verdict of <see cref="CoverContentChecks.HasPageContent"/>, from the cache when the image was judged
        ///     before; <see langword="false"/> without decoding when the image is over
        ///     <see cref="CoverMaxPixels"/> or the remaining budget cannot pay for its pixels.
        /// </returns>
        /// <remarks>Side effect: charges the budget and records the verdict.</remarks>
        public bool ShowsPageContent(PdfDocument document, PdfPageImage image, CancellationToken cancellationToken)
        {
            if (image.ObjectId is { } known && _verdicts.TryGetValue(known, out var verdict))
            {
                return verdict;
            }

            // An image over the per-image budget is refused from its dictionary, costing nothing
            var pixels = (long)image.Width * image.Height;
            if (pixels > CoverMaxPixels)
            {
                return false;
            }

            // The document's decode budget is spent: fail closed without decoding
            if (pixels > _remainingPixels)
            {
                return false;
            }

            _remainingPixels -= pixels;
            verdict = HasPageContent(document, image, cancellationToken);
            if (image.ObjectId is { } id)
            {
                _verdicts[id] = verdict;
            }

            return verdict;
        }

        /// <summary>
        ///     Decides whether an image's decoded samples show a page's content rather than a near-uniform color.
        /// </summary>
        /// <param name="document">The open document the image belongs to.</param>
        /// <param name="image">The image to decode.</param>
        /// <param name="cancellationToken">A token to observe for cancellation; it is passed into the decoding.</param>
        /// <returns>
        ///     <see langword="true"/> when the luma of the image, averaged over the cells of a grid of at
        ///     most <see cref="CoverLumaGridSize"/> cells a side, has a standard deviation of at least
        ///     <see cref="CoverMinLumaStandardDeviation"/> and at least <see cref="CoverMinFarFromModeShare"/>
        ///     of the cells lie more than <see cref="CoverFarFromModeLevels"/> from the most common cell luma;
        ///     <see langword="false"/> otherwise, and when the image cannot be decoded.
        /// </returns>
        /// <remarks>
        ///     <para>
        ///         The samples are what a reader sees, so they are decoded rather than judged from the
        ///         image's dictionary: a tint transform, a palette, or a decode array can turn varied stored
        ///         data into a flat color. 8-bit DeviceGray or DeviceRGB samples with no decode array are
        ///         already the colors drawn once PdfKit undoes the general-purpose filters
        ///         (<see cref="PdfPageImage.Decode"/>), so they are read directly; every other image is
        ///         decoded by CanvasNet.Pdf (<see cref="PdfImageDecoder"/>), which returns a PNG or the
        ///         image's own JPEG, and CanvasNet decodes that file to pixels.
        ///     </para>
        ///     <para>
        ///         Both paths share one budget, checked from the image's dictionary before any data is
        ///         decompressed: an image of more than <see cref="CoverMaxPixels"/> pixels, or whose raw
        ///         samples would exceed <see cref="CoverMaxSampleBytes"/>, never qualifies, so a small,
        ///         highly compressed stream cannot make the check inflate a huge image. Data that decodes to
        ///         more than its dictionary declares is still stopped by PdfKit's own decode limit, which is
        ///         the same number.
        ///     </para>
        ///     <para>
        ///         An image that cannot be decoded (an unsupported filter or color space, damaged data, or
        ///         more pixels than the decoder or a surface allows) shows a reader nothing DocDown can
        ///         judge, so it never qualifies; neither does an image whose color spaces refer to themselves
        ///         or nest beyond <see cref="PdfColorSpaceGuard.MaxColorSpaceNesting"/> steps, which is not
        ///         handed to the decoder at all (see <see cref="PdfColorSpaceGuard"/>): a scan whose OCR layer is lost that way is the safe
        ///         failure. Pure apart from decoding.
        ///     </para>
        /// </remarks>
        private static bool HasPageContent(PdfDocument document, PdfPageImage image, CancellationToken cancellationToken)
        {
            // One pixel budget for both paths, checked from the dictionary before anything is decompressed
            if ((long)image.Width * image.Height > CoverMaxPixels)
            {
                return false;
            }

            // An image whose color spaces refer to themselves or nest too deeply is never handed to the
            // decoder, so it shows nothing DocDown can judge (the image extractor notes it)
            if (PdfColorSpaceGuard.Inspect(image, document) != ColorSpaceFinding.None)
            {
                return false;
            }

            // Raw 8-bit gray or RGB samples are the drawn colors once the general-purpose filters are undone
            var family = image.ColorSpace?.Family;
            if (image.BitsPerComponent == 8 && image.DecodeArray is null
                && family is PdfColorSpaceFamily.DeviceGray or PdfColorSpaceFamily.DeviceRgb)
            {
                // The samples must fit the decode budget before any of them is inflated
                var components = family == PdfColorSpaceFamily.DeviceRgb ? 3 : 1;
                if ((long)image.Width * image.Height * components * image.BitsPerComponent / 8 > CoverMaxSampleBytes)
                {
                    return false;
                }

                PdfStreamDecodeResult raw;
                try
                {
                    raw = image.Decode();
                }
                catch (PdfException)
                {
                    // Damaged or unsupported data shows nothing DocDown can judge
                    return false;
                }

                if (raw.IsComplete)
                {
                    return LumaSpread.OfSamples(raw.Data.Span, image.Width, image.Height, components)?.IsPageContent ?? false;
                }
            }

            // Every other image is decoded by CanvasNet.Pdf to a PNG or its own JPEG, then to pixels
            var result = PdfImageDecoder.Decode(document, image, CoverDecodeOptions, cancellationToken);
            if (result.Data is not { Length: > 0 } data)
            {
                return false;
            }

            try
            {
                using var stream = new MemoryStream(data, writable: false);
                using var surface = result.Status == PdfImageDecodeStatus.Passthrough ? JpegCodec.Load(stream) : PngCodec.Load(stream);
                return LumaSpread.OfSurface(surface).IsPageContent;
            }
            catch (InvalidDataException)
            {
                // A file CanvasNet cannot read back shows nothing DocDown can judge
                return false;
            }
        }
    }

    /// <summary>
    ///     How one image of a page was painted: the facts of its graphics state and clip that PdfKit's
    ///     image listing does not carry.
    /// </summary>
    /// <param name="IsTranslucent">
    ///     Whether it was painted at a fill alpha below 1, in a blend mode other than Normal, or with a
    ///     soft mask in effect, directly or through a form or group it is drawn in.
    /// </param>
    /// <param name="IsUnderIrregularClip">
    ///     Whether a clip in effect when it was painted is not an axis-aligned rectangle: a curved,
    ///     rotated, or multi-part path, or a text clip.
    /// </param>
    /// <remarks>Immutable.</remarks>
    private sealed record CoverPaint(bool IsTranslucent, bool IsUnderIrregularClip);

    /// <summary>
    ///     Lists the images of a page with PdfKit's image extractor and records, for each, how it was painted.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         PdfKit lists a page's images (<see cref="PdfKitImageExtractor"/>) with their own masks,
    ///         bounds, visible fraction, and hidden reasons, but not the fill alpha, blend mode, soft
    ///         mask, or clip shape they were painted under, which decide whether an image covers what is
    ///         under it. This device runs the page once, passes every event the extractor listens to on
    ///         to it unchanged (so the listing is exactly what <see cref="PdfKitImageExtractor.Extract"/>
    ///         returns, which runs a default interpreter the same way), and records those facts for each
    ///         painted image, in the same content order.
    ///     </para>
    ///     <para>
    ///         The transparency of a form or group carries to everything drawn in it, so the translucency
    ///         of each invoking state is kept on a stack of content runs; the clip shape follows the
    ///         graphics state, so it is kept on a stack mirrored from PdfKit's save and restore events
    ///         (<see cref="PdfStateEvent"/>) and restored when a form ends. Not thread-safe; one instance
    ///         per page run.
    ///     </para>
    /// </remarks>
    private sealed class CoverPaintRecorder : PdfContentDevice
    {
        /// <summary>The PdfKit extractor every listened-to event is passed on to.</summary>
        private readonly PdfKitImageExtractor _extractor;

        /// <summary>The page being run, which maps paint bounds to display space.</summary>
        private readonly PdfPage _page;

        /// <summary>How each painted image was painted, in content order, with the path of its drawing operation.</summary>
        private readonly List<(int[] Path, CoverPaint Paint)> _paints = [];

        /// <summary>Every visible paint of the page, in content order: filled or stroked paths, images, and shadings.</summary>
        private readonly List<PaintMark> _marks = [];

        /// <summary>The clip shape saved by each stored save, innermost last.</summary>
        private readonly Stack<bool> _savedClips = new();

        /// <summary>The translucency and clip shape in effect when each open content run began, innermost last.</summary>
        private readonly Stack<(bool Translucent, bool IrregularClip, int SavedClips)> _scopes = new();

        /// <summary>Whether the content run being interpreted is drawn translucently, through any form or group around it.</summary>
        private bool _translucentScope;

        /// <summary>Whether a clip in effect is not an axis-aligned rectangle.</summary>
        private bool _irregularClip;

        /// <summary>
        ///     Initializes a new instance of the <see cref="CoverPaintRecorder"/> class for a page.
        /// </summary>
        /// <param name="page">The page whose images are listed.</param>
        /// <remarks>Creates the PdfKit extractor for the page; runs nothing.</remarks>
        private CoverPaintRecorder(PdfPage page)
        {
            _page = page;
            _extractor = new PdfKitImageExtractor(page);
        }

        /// <summary>
        ///     Lists a page's drawn images, each with how it was painted, and every visible paint of the page.
        /// </summary>
        /// <param name="page">The page to list.</param>
        /// <param name="cancellationToken">A token to observe for cancellation; it is passed into the content run.</param>
        /// <returns>
        ///     Each image PdfKit lists, in content order, with how it was painted, or with
        ///     <see langword="null"/> when its paint could not be matched to it by its drawing location
        ///     (which then makes it fail every check that needs the paint); and every paint of the page
        ///     (<see cref="PaintMark"/>), in content order, the images among them.
        /// </returns>
        /// <remarks>Runs the page's content once with a default interpreter. Pure apart from reading the page.</remarks>
        public static (IReadOnlyList<(PdfPageImage Image, CoverPaint? Paint)> Images, IReadOnlyList<PaintMark> Marks) ListImages(
            PdfPage page, CancellationToken cancellationToken)
        {
            var recorder = new CoverPaintRecorder(page);
            new PdfContentInterpreter(recorder).Run(page, null, cancellationToken);
            var images = recorder._extractor.GetResult();
            var listed = new List<(PdfPageImage, CoverPaint?)>(images.Count);
            for (var index = 0; index < images.Count; index++)
            {
                // Pair by content order, and only where the two drawing locations agree
                var image = images[index];
                var paint = index < recorder._paints.Count
                            && image.Location is { } location
                            && location.GetPath().AsSpan().SequenceEqual(recorder._paints[index].Path)
                    ? recorder._paints[index].Paint
                    : null;
                listed.Add((image, paint));
            }

            return (listed, recorder._marks);
        }

        /// <inheritdoc/>
        /// <remarks>Passes the event on, then records the translucency of the run that begins and the clip it begins under.</remarks>
        public override void BeginContent(in PdfContentScopeEvent e)
        {
            _extractor.BeginContent(in e);
            _scopes.Push((_translucentScope, _irregularClip, _savedClips.Count));
            _translucentScope |= IsTranslucent(e.InvokingState);
        }

        /// <inheritdoc/>
        /// <remarks>Passes the event on, then restores the translucency and clip shape of the run that invoked the one that ends.</remarks>
        public override void EndContent(in PdfContentScopeEvent e)
        {
            _extractor.EndContent(in e);
            if (_scopes.TryPop(out var scope))
            {
                (_translucentScope, _irregularClip) = (scope.Translucent, scope.IrregularClip);
                while (_savedClips.Count > scope.SavedClips)
                {
                    _savedClips.Pop();
                }
            }
        }

        /// <inheritdoc/>
        /// <remarks>Passes the event on, then notes a clip that is not an axis-aligned rectangle.</remarks>
        public override void Clip(in PdfClipEvent e)
        {
            _extractor.Clip(in e);
            if (e.Kind == PdfClipKind.Text || !IsRectangularPath(e.Path))
            {
                _irregularClip = true;
            }
        }

        /// <inheritdoc/>
        /// <remarks>Passes the event on, then saves the clip shape when PdfKit stored the state.</remarks>
        public override void SaveState(in PdfStateEvent e)
        {
            _extractor.SaveState(in e);
            if (e.IsStored)
            {
                _savedClips.Push(_irregularClip);
            }
        }

        /// <inheritdoc/>
        /// <remarks>Passes the event on, then restores the clip shape when PdfKit restored a stored state.</remarks>
        public override void RestoreState(in PdfStateEvent e)
        {
            _extractor.RestoreState(in e);
            if (e.IsApplied && _savedClips.TryPop(out var saved))
            {
                _irregularClip = saved;
            }
        }

        /// <inheritdoc/>
        /// <remarks>Passes the event on, then records how the image was painted and where it paints.</remarks>
        public override void PaintImage(in PdfImageEvent e)
        {
            _extractor.PaintImage(in e);
            var path = e.Location.GetPath();
            _paints.Add((path, new CoverPaint(_translucentScope || IsTranslucent(e.State), _irregularClip)));
            if (!e.IsOptionalContentHidden && !e.IsClippedOut)
            {
                RecordMark(path, e.Bounds, e.State);
            }
        }

        /// <inheritdoc/>
        /// <remarks>
        ///     Passes the event on: a later fill can cover an image, which the extractor tracks. Then
        ///     records where a filled or stroked path paints, a stroke widened by its line width.
        /// </remarks>
        public override void PaintPath(in PdfPathEvent e)
        {
            _extractor.PaintPath(in e);
            if (e.IsOptionalContentHidden || (!e.IsFilled && !e.IsStroked) || e.Path.GetBounds() is not { } bounds)
            {
                return;
            }

            if (e.IsStroked)
            {
                // The line's full width in page space, at least a point, on every side: wider than the stroke reaches
                var transform = e.State.Transform;
                var scale = Math.Max(Math.Sqrt((transform.A * transform.A) + (transform.B * transform.B)),
                    Math.Sqrt((transform.C * transform.C) + (transform.D * transform.D)));
                var reach = Math.Max(e.State.LineWidth * scale, 1);
                bounds = new PdfRectangle(bounds.Left - reach, bounds.Bottom - reach, bounds.Right + reach, bounds.Top + reach);
            }

            RecordMark(e.Location.GetPath(), bounds, e.State);
        }

        /// <inheritdoc/>
        /// <remarks>
        ///     Passes the event on: the extractor tracks a shading as paint. Then records where it
        ///     paints: its clip's bounds, or the whole page when no clip bounds are known.
        /// </remarks>
        public override void PaintShading(in PdfShadingEvent e)
        {
            _extractor.PaintShading(in e);
            if (!e.IsOptionalContentHidden)
            {
                RecordMark(e.Location.GetPath(), null, e.State);
            }
        }

        /// <inheritdoc/>
        /// <remarks>Passes the issue on, so the extractor sees every defect it would see on its own.</remarks>
        public override void ReportIssue(PdfContentIssue issue) => _extractor.ReportIssue(issue);

        /// <summary>
        ///     Records where one paint of the page lies on the displayed page.
        /// </summary>
        /// <param name="path">The path of the drawing operation (<see cref="PdfContentLocation.GetPath"/>).</param>
        /// <param name="bounds">The paint's bounds in page space, or <see langword="null"/> for paint that fills its whole clip (a shading).</param>
        /// <param name="state">The graphics state it was painted in, whose clip bounds limit it.</param>
        /// <remarks>
        ///     The bounds are limited to the clip's bounds when those are known, and mapped to display space
        ///     (<see cref="PdfPage.ToDisplay(PdfQuadrilateral)"/>), the space of <see cref="PdfLetter.DisplayBounds"/>.
        ///     Paint whose bounds cannot be mapped is recorded over the whole displayed page, so a fault
        ///     can only take text away, never let it through. Side effect: adds to the recorded paints.
        /// </remarks>
        private void RecordMark(int[] path, PdfRectangle? bounds, PdfGraphicsState state)
        {
            var area = (bounds, state.ClipBounds) switch
            {
                ({ } paint, { } clip) => Intersect(paint, clip),
                ({ } paint, null) => paint,
                (null, { } clip) => clip,
                _ => (PdfRectangle?)null
            };

            var whole = new PdfDisplayRectangle(0, 0, Math.Max(_page.DisplayWidth, 0), Math.Max(_page.DisplayHeight, 0));
            if (bounds is not null && area is null)
            {
                // Paint wholly outside its clip shows nothing
                return;
            }

            try
            {
                _marks.Add(new PaintMark(path, area is { } rectangle ? _page.ToDisplay(rectangle) : whole));
            }
            catch (ArgumentOutOfRangeException)
            {
                _marks.Add(new PaintMark(path, whole));
            }
        }

        /// <summary>
        ///     Intersects two page-space rectangles.
        /// </summary>
        /// <param name="first">The first rectangle.</param>
        /// <param name="second">The second rectangle.</param>
        /// <returns>Their intersection, or <see langword="null"/> when they do not overlap.</returns>
        /// <remarks>Pure.</remarks>
        private static PdfRectangle? Intersect(PdfRectangle first, PdfRectangle second)
        {
            var left = Math.Max(first.Left, second.Left);
            var bottom = Math.Max(first.Bottom, second.Bottom);
            var right = Math.Min(first.Right, second.Right);
            var top = Math.Min(first.Top, second.Top);
            return left <= right && bottom <= top ? new PdfRectangle(left, bottom, right, top) : null;
        }

        /// <summary>
        ///     Decides whether a graphics state draws translucently.
        /// </summary>
        /// <param name="state">The state, or <see langword="null"/> for none (the run a page starts with).</param>
        /// <returns>
        ///     <see langword="true"/> when its fill alpha is below 1, its blend mode is not Normal, or a
        ///     soft mask is in effect; <see langword="false"/> otherwise and for <see langword="null"/>.
        /// </returns>
        /// <remarks>
        ///     An image is painted with the fill alpha. A blend mode is Normal when it is the name
        ///     <c>Normal</c> or its deprecated synonym <c>Compatible</c>, or an array whose first name is
        ///     one of them; anything else is treated as not Normal. Pure.
        /// </remarks>
        private static bool IsTranslucent(PdfGraphicsState? state) =>
            state is not null
            && (state.FillAlpha < 1 || state.RawSoftMask is not null || !IsNormalBlendMode(state.RawBlendMode));

        /// <summary>
        ///     Decides whether a blend mode is the Normal blend mode.
        /// </summary>
        /// <param name="mode">The blend mode as the graphics state holds it (<see cref="PdfGraphicsState.RawBlendMode"/>).</param>
        /// <returns><see langword="true"/> for <c>Normal</c> or <c>Compatible</c>, alone or first in an array; otherwise <see langword="false"/>.</returns>
        /// <remarks>Pure.</remarks>
        private static bool IsNormalBlendMode(PdfObject mode)
        {
            var name = mode is PdfArray { Count: > 0 } array ? array[0] as PdfName : mode as PdfName;
            return name?.Value is "Normal" or "Compatible";
        }

        /// <summary>
        ///     Decides whether a clipping path is one axis-aligned rectangle.
        /// </summary>
        /// <param name="path">The clipping path, in page space.</param>
        /// <returns>
        ///     <see langword="true"/> when the path is one rectangle segment, or one subpath of a move and
        ///     three or four straight lines with an optional close, whose vertices, in drawing order,
        ///     outline a closed, non-self-intersecting, axis-aligned rectangle
        ///     (<see cref="IsAxisAlignedRectangle"/>); otherwise <see langword="false"/>.
        /// </returns>
        /// <remarks>
        ///     The intersection of axis-aligned rectangles is the rectangle PdfKit tracks as the clip's
        ///     bounds, so the visible fraction PdfKit measures from those bounds is exact; any other clip
        ///     (a curve, a rotated rectangle, a self-intersecting bow-tie through the four corners of its
        ///     bounds, two subpaths that can cut a hole) can hide part of an image its bounds say is
        ///     visible. Pure.
        /// </remarks>
        private static bool IsRectangularPath(PdfPath path)
        {
            var segments = path.Segments;
            if (segments.Count == 1 && segments[0].Kind == PdfPathSegmentKind.Rectangle)
            {
                var rectangle = segments[0];
                return IsAxisAlignedRectangle([rectangle.Point1, rectangle.Point2, rectangle.Point3, rectangle.Point4]);
            }

            // One subpath of straight lines: a move, three or four lines, and an optional close
            var points = new List<PdfPoint>(5);
            for (var index = 0; index < segments.Count; index++)
            {
                var segment = segments[index];
                var expected = index == 0 ? PdfPathSegmentKind.MoveTo : PdfPathSegmentKind.LineTo;
                if (segment.Kind == PdfPathSegmentKind.ClosePath && index == segments.Count - 1)
                {
                    break;
                }

                if (segment.Kind != expected || points.Count == 5)
                {
                    return false;
                }

                points.Add(segment.Point1);
            }

            return IsAxisAlignedRectangle(points);
        }
    }

    /// <summary>
    ///     The spread of the luma of an image, measured on the cells of an area-averaged grid.
    /// </summary>
    /// <param name="StandardDeviation">The standard deviation of the cells' average luma, in 8-bit levels.</param>
    /// <param name="FarFromModeShare">The share of the cells more than <see cref="CoverFarFromModeLevels"/> from the most common cell luma.</param>
    /// <remarks>Immutable.</remarks>
    private sealed record LumaSpread(double StandardDeviation, double FarFromModeShare)
    {
        /// <summary>
        ///     Gets a value indicating whether the cells show a page's content rather than a near-uniform color.
        /// </summary>
        /// <remarks>
        ///     True when the standard deviation is at least <see cref="CoverMinLumaStandardDeviation"/>
        ///     and the far share at least <see cref="CoverMinFarFromModeShare"/>.
        /// </remarks>
        public bool IsPageContent =>
            StandardDeviation >= CoverMinLumaStandardDeviation && FarFromModeShare >= CoverMinFarFromModeShare;

        /// <summary>
        ///     Measures raw 8-bit gray or RGB samples, row by row with no padding.
        /// </summary>
        /// <param name="samples">The samples.</param>
        /// <param name="width">The image width in samples; at least 1.</param>
        /// <param name="height">The image height in samples; at least 1.</param>
        /// <param name="components">The components per sample: 1 for gray, 3 for RGB.</param>
        /// <returns>
        ///     The spread of the luma of the image's grid cells, or <see langword="null"/> when the data is
        ///     shorter than the image needs.
        /// </returns>
        /// <remarks>Pure.</remarks>
        public static LumaSpread? OfSamples(ReadOnlySpan<byte> samples, int width, int height, int components)
        {
            if ((long)width * height * components > samples.Length)
            {
                return null;
            }

            // Feed the cell grid one row of luma at a time: gray rows are read in place, RGB rows
            // are converted into a single reused row buffer
            var grid = new LumaCellGrid(width, height);
            byte[] row = components == 1 ? [] : new byte[width];
            for (var y = 0; y < height; y++)
            {
                var source = samples.Slice(y * width * components, width * components);
                if (components == 1)
                {
                    grid.AddRow(source);
                    continue;
                }

                for (var x = 0; x < width; x++)
                {
                    var offset = x * components;
                    row[x] = (byte)Surface.Luma(new Rgba32(source[offset], source[offset + 1], source[offset + 2], byte.MaxValue));
                }

                grid.AddRow(row);
            }

            return Of(grid.Finish());
        }

        /// <summary>
        ///     Measures the pixels of a decoded image.
        /// </summary>
        /// <param name="surface">The decoded pixels.</param>
        /// <returns>The spread of the luma of the image's grid cells.</returns>
        /// <remarks>The image was decoded with its masks left out, so every pixel is opaque. Pure.</remarks>
        public static LumaSpread OfSurface(Surface surface)
        {
            // Feed the cell grid one row of luma at a time through a single reused row buffer
            var grid = new LumaCellGrid(surface.Width, surface.Height);
            var row = new byte[surface.Width];
            for (var y = 0; y < surface.Height; y++)
            {
                for (var x = 0; x < surface.Width; x++)
                {
                    row[x] = (byte)Math.Clamp(Surface.Luma(surface[x, y]), 0, 255);
                }

                grid.AddRow(row);
            }

            return Of(grid.Finish());
        }

        /// <summary>
        ///     Measures the spread of a luma histogram.
        /// </summary>
        /// <param name="histogram">The count of samples at each of the 256 luma levels.</param>
        /// <returns>The spread; zero for an empty histogram.</returns>
        /// <remarks>Pure.</remarks>
        private static LumaSpread Of(long[] histogram)
        {
            long count = 0;
            double sum = 0;
            double squares = 0;
            var mode = 0;
            for (var level = 0; level < histogram.Length; level++)
            {
                count += histogram[level];
                sum += (double)level * histogram[level];
                squares += (double)level * level * histogram[level];
                mode = histogram[level] > histogram[mode] ? level : mode;
            }

            if (count == 0)
            {
                return new LumaSpread(0, 0);
            }

            // Content is what lies far from the most common luma, the paper of a scan
            var far = 0L;
            for (var level = 0; level < histogram.Length; level++)
            {
                far += Math.Abs(level - mode) > CoverFarFromModeLevels ? histogram[level] : 0;
            }

            var mean = sum / count;
            var variance = Math.Max(0, (squares / count) - (mean * mean));
            return new LumaSpread(Math.Sqrt(variance), (double)far / count);
        }
    }

    /// <summary>
    ///     Averages an image's luma over the cells of a grid of at most <see cref="CoverLumaGridSize"/>
    ///     cells a side, fed one source row at a time, and counts the cells at each average luma.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Every source pixel falls in exactly one cell: column <c>x</c> in grid column
    ///         <c>x × columns / width</c> (rounded down) and row <c>y</c> in grid row
    ///         <c>y × rows / height</c>, so each cell is a box of whole pixels and its luma is the mean
    ///         of all of them, a box filter. A cell's luma is what a reader sees of that patch of the
    ///         page; point samples are not, because an image can put its only content exactly where
    ///         a regular grid samples it. An image no larger than the grid has one pixel a cell, so
    ///         every pixel is measured.
    ///     </para>
    ///     <para>
    ///         Only one row of running sums, one per grid column, is held, so the cost beyond the
    ///         decoded image is bounded by the grid whatever the image's resolution. Mutable: built,
    ///         fed every row in order, then read once.
    ///     </para>
    /// </remarks>
    private sealed class LumaCellGrid
    {
        /// <summary>The image height in pixels.</summary>
        private readonly int _height;

        /// <summary>The number of grid rows.</summary>
        private readonly int _rows;

        /// <summary>The first source column of each grid column, followed by the image width.</summary>
        private readonly int[] _columnStarts;

        /// <summary>The luma sum of each grid column within the current grid row.</summary>
        private readonly long[] _sums;

        /// <summary>The number of grid cells at each of the 256 average luma levels.</summary>
        private readonly long[] _histogram = new long[256];

        /// <summary>The source row the next <see cref="AddRow"/> call supplies.</summary>
        private int _nextRow;

        /// <summary>The grid row the running sums belong to.</summary>
        private int _gridRow;

        /// <summary>The number of source rows summed into the current grid row.</summary>
        private int _rowsInCell;

        /// <summary>
        ///     Initializes a new instance of the <see cref="LumaCellGrid"/> class for an image.
        /// </summary>
        /// <param name="width">The image width in pixels; at least 1.</param>
        /// <param name="height">The image height in pixels; at least 1.</param>
        public LumaCellGrid(int width, int height)
        {
            _height = height;
            _rows = Math.Min(height, CoverLumaGridSize);
            var columns = Math.Min(width, CoverLumaGridSize);
            _sums = new long[columns];

            // Column c covers the source columns x with floor(x * columns / width) == c
            _columnStarts = new int[columns + 1];
            for (var column = 0; column <= columns; column++)
            {
                _columnStarts[column] = (int)((((long)column * width) + columns - 1) / columns);
            }
        }

        /// <summary>
        ///     Completes the last grid row and returns the number of cells at each average luma level.
        /// </summary>
        /// <returns>The number of grid cells at each of the 256 average luma levels.</returns>
        /// <remarks>Side effect: completes the current grid row; call once, after every row is fed.</remarks>
        public long[] Finish()
        {
            Flush();
            return _histogram;
        }

        /// <summary>
        ///     Adds the next source row of luma.
        /// </summary>
        /// <param name="luma">The luma of each pixel of the row, at least the image width long.</param>
        /// <remarks>Side effect: updates the running sums, and the histogram when a grid row is complete.</remarks>
        public void AddRow(ReadOnlySpan<byte> luma)
        {
            // A source row past the current grid row completes that grid row first
            var gridRow = (int)((long)_nextRow * _rows / _height);
            if (gridRow != _gridRow)
            {
                Flush();
                _gridRow = gridRow;
            }

            for (var column = 0; column < _sums.Length; column++)
            {
                long sum = 0;
                for (var x = _columnStarts[column]; x < _columnStarts[column + 1]; x++)
                {
                    sum += luma[x];
                }

                _sums[column] += sum;
            }

            _rowsInCell++;
            _nextRow++;
        }

        /// <summary>
        ///     Counts the average luma of each cell of the current grid row and clears the running sums.
        /// </summary>
        /// <remarks>Side effect: updates the histogram and resets the running sums; does nothing with no rows summed.</remarks>
        private void Flush()
        {
            if (_rowsInCell == 0)
            {
                return;
            }

            for (var column = 0; column < _sums.Length; column++)
            {
                var pixels = (long)(_columnStarts[column + 1] - _columnStarts[column]) * _rowsInCell;
                _histogram[(int)((_sums[column] + (pixels / 2)) / pixels)]++;
                _sums[column] = 0;
            }

            _rowsInCell = 0;
        }
    }

    /// <summary>
    ///     Reads the visible text of a page's blocks and tallies the hidden text it leaves out.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         One instance per page, because whether invisible text is kept depends on the page and
    ///         the tallies feed that page's counts. Under PdfKit's hidden-text marking a word is
    ///         either wholly hidden or wholly visible, so hidden text is left out word by word, which
    ///         also keeps the visible words of a block that mixes both.
    ///     </para>
    ///     <para>
    ///         Other glyphs are left out here, letter by letter, because PdfKit does not
    ///         mark them hidden and they can sit inside an otherwise visible word: a glyph whose text is
    ///         longer than <see cref="MaxGlyphTextLength"/> (a ToUnicode map can give one visible
    ///         period a whole sentence), counted as text longer than the glyph; a glyph whose
    ///         visibility PdfKit leaves undetermined for a reason in
    ///         <see cref="OmittedUndeterminedReasons"/> (a soft mask, or a blend mode PdfKit cannot
    ///         evaluate), counted under that reason; a glyph sheared so far that its height across its
    ///         baseline is below <see cref="MinimumLegibleSize"/>, counted as too small to read; and a
    ///         letter or digit drawn over more than <see cref="MaxGlyphOverlapShare"/> of the glyph
    ///         before it, counted as one of the glyphs drawn on top of each other.
    ///     </para>
    ///     <para>
    ///         Hidden text is kept only on a page that is shaped like a scan with an OCR layer, and
    ///         every condition must hold, because hidden text on any other page is the shape of a
    ///         planted instruction: the visible part of one drawn image that looks like a genuine scan
    ///         (<see cref="IsScanLikeImage"/>) covers at least <see cref="OcrPageMinImageCoverage"/> of the
    ///         page; the page's visible letters, the
    ///         letters this reader would write (<see cref="IsVisibleLetter"/>), are
    ///         fewer than <see cref="OcrPageVisibleLetterAllowance"/> or at most
    ///         <see cref="OcrPageMaxVisibleLetterShare"/> of its letters; and most of its letters are
    ///         its OCR layer — PdfKit classifies the page as an OCR layer (at least half of its
    ///         letters are invisible), or at least half of its letters lie under that page image
    ///         (<see cref="CoveredLetters"/>). Even then, only a word each of whose letters is
    ///         hidden for <see cref="OcrLayerReason"/> alone or lies under the page image is kept,
    ///         and none of its glyphs left out letter by letter is. Not thread-safe.
    ///     </para>
    ///     <para>
    ///         A letter lies under the page image when its only reason to be left out is
    ///         <see cref="CoveredReason"/>, alone or with <see cref="OcrLayerReason"/>, and an image
    ///         that qualifies as the page's scanned image (<see cref="MeasureCover"/>) contains its box
    ///         (within <see cref="CoverContainmentTolerance"/>) and is drawn after it. PdfKit does not
    ///         say what covers a glyph, and those two facts are what makes that image cover it, so a
    ///         letter covered by an opaque rectangle, by a small, blank, translucent, or clipped image, or
    ///         by anything drawn over a page image painted before the text stays left out.
    ///     </para>
    /// </remarks>
    private sealed class PageTextReader
    {
        /// <summary>Whether the page qualifies as a scanned page whose OCR text is kept.</summary>
        private readonly bool _keepsOcrLayer;

        /// <summary>The letters of the page that lie under its scanned image (<see cref="CoveredLetters"/>), compared by reference.</summary>
        private readonly HashSet<PdfLetter> _coveredLetters;

        /// <summary>The hidden characters left out, by single reason, in reason order.</summary>
        private readonly SortedDictionary<PdfHiddenReasons, int> _hiddenByReason = [];

        /// <summary>
        ///     Initializes a new instance of the <see cref="PageTextReader"/> class.
        /// </summary>
        /// <param name="page">The page whose blocks are read.</param>
        /// <param name="cover">
        ///     The page's images that could be its scanned image (<see cref="MeasureCover"/>);
        ///     <see cref="PageCover.None"/> when they were not measured, which keeps no hidden text.
        /// </param>
        /// <remarks>
        ///     Compares the page's glyphs for overlap once (<see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>),
        ///     finds the letters under the page image once (<see cref="CoveredLetters"/>), and reads its
        ///     content kind and letters to decide whether it is a scanned page.
        /// </remarks>
        public PageTextReader(PdfLayoutPage page, PageCover cover)
        {
            Overlapped = GlyphGeometry.OverlappedLetters(page);
            _coveredLetters = CoveredLetters(page, cover.Images);
            _keepsOcrLayer = cover.LargestCoverage >= OcrPageMinImageCoverage
                             && HasNoMeaningfulVisibleText(page, Overlapped)
                             && (page.ContentKind == PdfLayoutContentKind.OcrLayer || IsMostlyCovered(page, _coveredLetters));
        }

        /// <summary>
        ///     Gets the letters of the page drawn over most of the glyph before them on their baseline
        ///     (<see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>), compared by reference.
        /// </summary>
        /// <remarks>
        ///     The one overlap set of the page, which every check of visible text on it reads
        ///     (<see cref="IsVisibleLetter"/>), so the text written, the OCR-page qualification, and
        ///     the style a heading is measured from (<see cref="VisibleStyle"/>) leave out the same glyphs.
        /// </remarks>
        public IReadOnlySet<PdfLetter> Overlapped { get; }

        /// <summary>Gets the number of hidden characters left out so far.</summary>
        /// <remarks>A character hidden for several reasons is counted once here and once per reason in the breakdown.</remarks>
        public int HiddenCharacterCount { get; private set; }

        /// <summary>Gets the hidden characters left out so far, by single reason, in reason order.</summary>
        public IReadOnlyDictionary<PdfHiddenReasons, int> HiddenCharactersByReason => _hiddenByReason;

        /// <summary>Gets the number of glyphs left out so far because their text is longer than <see cref="MaxGlyphTextLength"/>.</summary>
        /// <remarks>Each is also counted in <see cref="HiddenCharacterCount"/>, once.</remarks>
        public int OverlongGlyphCount { get; private set; }

        /// <summary>Gets the number of letters and digits left out so far because they are drawn over most of the glyph before them.</summary>
        /// <remarks>Each is also counted in <see cref="HiddenCharacterCount"/>, once.</remarks>
        public int OverlappedGlyphCount { get; private set; }

        /// <summary>Gets the number of OCR-layer characters kept so far, drawn invisibly or under the page image.</summary>
        /// <remarks>Always zero on a page that does not qualify as a scanned page.</remarks>
        public int KeptOcrCharacterCount { get; private set; }

        /// <summary>
        ///     Finds the letters of a page that lie under one of its scanned-page images.
        /// </summary>
        /// <param name="page">The analyzed page.</param>
        /// <param name="covers">The page's images that cover at least <see cref="OcrPageMinImageCoverage"/> of it (<see cref="MeasureCover"/>).</param>
        /// <returns>
        ///     The letters, compared by reference, whose reasons to be left out
        ///     (<see cref="OmittedReasons"/>) are exactly <see cref="CoveredReason"/> or
        ///     <see cref="CoveredReason"/> and <see cref="OcrLayerReason"/>, and that one of
        ///     <paramref name="covers"/> contains and is drawn after; empty when there are no covers.
        /// </returns>
        /// <remarks>
        ///     PdfKit marks a glyph covered when a later opaque rectangle or image contains its box, but
        ///     does not say which, so the image that covers a letter is inferred from the two facts
        ///     that make an image cover it: its bounds on the displayed page contain the letter's box,
        ///     within <see cref="CoverContainmentTolerance"/>, and its drawing operation comes after the
        ///     letter's (<see cref="IsDrawnAfter"/>). A letter without a drawing location is never
        ///     under the image. Pure.
        /// </remarks>
        private static HashSet<PdfLetter> CoveredLetters(PdfLayoutPage page, IReadOnlyList<CoverImage> covers)
        {
            var covered = new HashSet<PdfLetter>(ReferenceEqualityComparer.Instance);
            if (covers.Count == 0)
            {
                return covered;
            }

            foreach (var letter in PageLetters(page))
            {
                var reasons = letter.HiddenReasons & OmittedReasons;
                if ((reasons != CoveredReason && reasons != (CoveredReason | OcrLayerReason)) || letter.Location.Scope is null)
                {
                    continue;
                }

                var path = letter.Location.GetPath();
                var box = letter.DisplayBounds;
                if (covers.Any(cover => cover.Contains(box) && IsDrawnAfter(cover.Path, path) && !cover.IsPaintedOver(box)))
                {
                    covered.Add(letter);
                }
            }

            return covered;
        }

        /// <summary>
        ///     Decides whether at least half of a page's letters lie under its scanned image.
        /// </summary>
        /// <param name="page">The analyzed page.</param>
        /// <param name="covered">The page's letters under its scanned image (<see cref="CoveredLetters"/>).</param>
        /// <returns>
        ///     <see langword="true"/> when the letters of <paramref name="covered"/> that are not
        ///     whitespace are at least one and at least half of the page's letters that are not whitespace.
        /// </returns>
        /// <remarks>
        ///     DocDown's counterpart, for text under the page image, of PdfKit's rule that a page whose
        ///     letters are at least half invisible is an OCR layer
        ///     (<see cref="PdfLayoutContentKind.OcrLayer"/>): PdfKit classifies a page whose OCR layer
        ///     is drawn under its image as a text page, because covered letters are not invisible.
        ///     Whitespace is not counted, as in <see cref="HasNoMeaningfulVisibleText"/>. Pure.
        /// </remarks>
        private static bool IsMostlyCovered(PdfLayoutPage page, IReadOnlySet<PdfLetter> covered)
        {
            if (covered.Count == 0)
            {
                return false;
            }

            var letters = 0;
            var under = 0;
            foreach (var letter in PageLetters(page).Where(letter => !string.IsNullOrWhiteSpace(letter.Text)))
            {
                letters++;
                under += covered.Contains(letter) ? 1 : 0;
            }

            return under > 0 && 2 * under >= letters;
        }

        /// <summary>
        ///     Decides whether a page carries no meaningful visible text.
        /// </summary>
        /// <param name="page">The analyzed page.</param>
        /// <param name="overlapped">The letters of the page drawn over the glyph before them (<see cref="Overlapped"/>).</param>
        /// <returns>
        ///     <see langword="true"/> when the page's visible letters are fewer than
        ///     <see cref="OcrPageVisibleLetterAllowance"/> or at most
        ///     <see cref="OcrPageMaxVisibleLetterShare"/> of all its letters.
        /// </returns>
        /// <remarks>
        ///     Every letter of the page is counted — body blocks, figures, and decorations — and
        ///     whitespace is not. A letter is visible text only when <see cref="IsVisibleLetter"/>
        ///     holds for it, the same check that decides which letters this reader writes and which
        ///     <see cref="VisibleStyle"/> measures, so no glyph DocDown leaves out itself (of
        ///     undetermined visibility, with text longer than the glyph, sheared below the minimum
        ///     size, or drawn over the glyph before it) can make a scanned page look like a page of
        ///     visible text and take its OCR layer away. A figure's tagged letters are compared for
        ///     overlap along their baselines with the rest of the page. Pure.
        /// </remarks>
        private static bool HasNoMeaningfulVisibleText(PdfLayoutPage page, IReadOnlySet<PdfLetter> overlapped)
        {
            var letters = 0;
            var visible = 0;
            foreach (var letter in PageLetters(page).Where(letter => !string.IsNullOrWhiteSpace(letter.Text)))
            {
                letters++;
                visible += IsVisibleLetter(letter, overlapped) ? 1 : 0;
            }

            return visible < OcrPageVisibleLetterAllowance || visible <= letters * OcrPageMaxVisibleLetterShare;
        }

        /// <summary>
        ///     Decides whether a letter is drawn visibly and written.
        /// </summary>
        /// <param name="letter">The letter to check.</param>
        /// <param name="overlapped">The letters of the letter's page drawn over the glyph before them (<see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>).</param>
        /// <returns>
        ///     <see langword="true"/> for a letter with text other than whitespace that PdfKit does not
        ///     mark hidden and that passes every glyph check of <see cref="OmissionOf"/>.
        /// </returns>
        /// <remarks>
        ///     The single check of visible text: the reader writes a letter that is not hidden only when
        ///     it passes <see cref="OmissionOf"/>, <see cref="HasNoMeaningfulVisibleText"/> counts the
        ///     letters for which this holds, and <see cref="VisibleStyle"/> measures a heading from them.
        ///     Internal so that <see cref="VisibleStyle"/> can use it. Pure.
        /// </remarks>
        internal static bool IsVisibleLetter(PdfLetter letter, IReadOnlySet<PdfLetter> overlapped) =>
            !string.IsNullOrWhiteSpace(letter.Text)
            && !letter.IsHidden
            && OmissionOf(letter, overlapped) == GlyphOmissions.None;

        /// <summary>
        ///     Reads blocks as one line of visible, cleaned text.
        /// </summary>
        /// <param name="blocks">The blocks to read, in reading order.</param>
        /// <returns>Their visible text joined with spaces, whitespace collapsed; empty when none is visible.</returns>
        /// <remarks>Side effect: tallies the hidden characters left out.</remarks>
        public string VisibleText(IReadOnlyList<PdfLayoutBlock> blocks) =>
            TextJoiner.Collapse(string.Join(" ", blocks.Select(BlockText)));

        /// <summary>
        ///     Reads one block's visible text.
        /// </summary>
        /// <param name="block">The block to read.</param>
        /// <returns>The block's visible text, its lines joined into one paragraph.</returns>
        /// <remarks>
        ///     <para>
        ///         PdfKit reads every block that holds no glyph this unit leaves out itself
        ///         (<see cref="OmissionOf"/>): a block with nothing hidden, or whose hidden text is all a
        ///         kept OCR layer, with <see cref="BlockTextOptions"/>; a block whose hidden letters are
        ///         all left out with <see cref="VisibleBlockTextOptions"/>, which drops them before the
        ///         lines are joined and cleaned.
        ///     </para>
        ///     <para>
        ///         PdfKit has no equivalent for the two remaining cases, so their block is rebuilt here
        ///         from its visible words, line by line, with the same joining, de-hyphenation,
        ///         ligature, and normalization rules: a block holding a glyph this unit leaves out itself
        ///         (text longer than <see cref="MaxGlyphTextLength"/>, of undetermined visibility that
        ///         is left out, sheared below the minimum size, or drawn over the glyph before it), and a
        ///         block of a scanned page that mixes kept OCR words with hidden words that are left out.
        ///         Side effect: tallies.
        ///     </para>
        /// </remarks>
        private string BlockText(PdfLayoutBlock block)
        {
            var overlapped = Overlapped;
            if (!block.Letters.Any(letter => OmissionOf(letter, overlapped) != GlyphOmissions.None))
            {
                // Nothing hidden, or only a kept OCR layer: PdfKit's text as it stands
                if (!block.IsHidden || IsKept(block.HiddenReasons, block.Letters))
                {
                    if (block.IsHidden)
                    {
                        KeptOcrCharacterCount += CountHiddenLetters(block.Letters);
                    }

                    return block.GetText(BlockTextOptions);
                }

                // Hidden letters, none of them kept: PdfKit's text with every hidden letter left out
                if (!HoldsKeptWord(block))
                {
                    TallyLetters(block.Letters.Where(letter => letter.IsHidden), overlapped);
                    return block.GetText(VisibleBlockTextOptions);
                }
            }

            var lines = block.Lines.Select(line => LineText(line, overlapped)).Where(text => text.Length > 0).ToList();
            return PdfTextNormalizer.Normalize(TextJoiner.JoinLines(lines), true, PdfUnicodeNormalization.NFC);
        }

        /// <summary>
        ///     Decides whether a block holds a hidden word that is kept as OCR text.
        /// </summary>
        /// <param name="block">The block to inspect.</param>
        /// <returns>
        ///     <see langword="true"/> when the page keeps its OCR layer and a word of the block is hidden
        ///     only as that layer is (<see cref="IsKept"/>).
        /// </returns>
        /// <remarks>
        ///     Such a block cannot be read with <see cref="VisibleBlockTextOptions"/>, which would drop
        ///     the kept word with the hidden words that are left out. Pure.
        /// </remarks>
        private bool HoldsKeptWord(PdfLayoutBlock block) =>
            _keepsOcrLayer
            && block.Lines.SelectMany(line => line.Words).Any(word => word.IsHidden && IsKept(word.HiddenReasons, word.Letters));

        /// <summary>
        ///     Rebuilds one line from its visible words.
        /// </summary>
        /// <param name="line">The line to read.</param>
        /// <param name="overlapped">The letters of the line's page drawn over the glyph before them (<see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>).</param>
        /// <returns>The visible words, separated as the line separates them.</returns>
        /// <remarks>
        ///     Used only for a block PdfKit cannot read with the right letters left out (see
        ///     <see cref="BlockText"/>). The separator before each word is taken from the line's own
        ///     text — one space, or none for words that touch — so a line without hidden words reads
        ///     exactly as PdfKit joins it. A hidden word is left out whole unless it is kept as OCR
        ///     text, and a word that keeps some glyphs and leaves others out letter by letter is
        ///     rebuilt from the glyphs it keeps. Side effect: tallies the words and glyphs left out.
        /// </remarks>
        private string LineText(PdfLayoutLine line, IReadOnlySet<PdfLetter> overlapped)
        {
            var source = line.Text;
            var builder = new StringBuilder(source.Length);
            var position = 0;
            foreach (var word in line.Words)
            {
                var start = word.Text.Length > 0 ? source.IndexOf(word.Text, position, StringComparison.Ordinal) : -1;
                var separator = start >= position ? source[position..start] : " ";
                if (start >= 0)
                {
                    position = start + word.Text.Length;
                }

                if (word.IsHidden && !IsKept(word.HiddenReasons, word.Letters))
                {
                    TallyLetters(
                        word.Letters.Where(letter => letter.IsHidden || OmissionOf(letter, overlapped) != GlyphOmissions.None),
                        overlapped);
                    continue;
                }

                var text = WordText(word, overlapped);
                if (text.Length == 0)
                {
                    continue;
                }

                if (builder.Length > 0)
                {
                    builder.Append(separator.Length == 0 ? string.Empty : " ");
                }

                builder.Append(text);
            }

            return builder.ToString();
        }

        /// <summary>
        ///     Reads the text of a word that is visible or kept as OCR text.
        /// </summary>
        /// <param name="word">The word to read.</param>
        /// <param name="overlapped">The letters of the word's page drawn over the glyph before them (<see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>).</param>
        /// <returns>The word's text without the glyphs left out letter by letter; empty when none is left.</returns>
        /// <remarks>
        ///     A word with no glyph to leave out and no redraw is read as PdfKit gives it. Otherwise
        ///     each kept glyph's own text is joined, a glyph without Unicode text written as
        ///     <see cref="UnmappedCharacter"/> as PdfKit writes it, and a redraw of the kept glyph
        ///     written last (<see cref="GlyphGeometry.IsRedraw"/>) is not written again, so text drawn
        ///     twice for a bold effect is written once, also when every glyph of the word is such a
        ///     redraw (<see cref="ComposeWordText"/>). Side effect: tallies the glyphs left out and
        ///     the invisible characters kept.
        /// </remarks>
        private string WordText(PdfLayoutWord word, IReadOnlySet<PdfLetter> overlapped)
        {
            var kept = new List<PdfLetter>(word.Letters.Count);
            var omitted = new List<PdfLetter>();
            foreach (var letter in word.Letters)
            {
                (OmissionOf(letter, overlapped) == GlyphOmissions.None ? kept : omitted).Add(letter);
            }

            TallyLetters(omitted, overlapped);
            if (word.IsHidden)
            {
                KeptOcrCharacterCount += CountHiddenLetters(kept);
            }

            return ComposeWordText(word.Text, kept, omitted.Count > 0);
        }

        /// <summary>
        ///     Decides whether hidden text is kept as OCR text.
        /// </summary>
        /// <param name="reasons">The union of the reasons the text's letters are hidden or undetermined.</param>
        /// <param name="letters">The text's letters.</param>
        /// <returns>
        ///     <see langword="true"/> only on a page that qualifies as a scanned page, for text whose
        ///     sole reason to be left out is the invisible rendering mode of an OCR layer, or each of
        ///     whose letters is visible, hidden for that reason alone, or under the page image
        ///     (<see cref="IsKeptLetter"/>).
        /// </returns>
        /// <remarks>
        ///     The reasons of the whole text are compared first, so text with no letter under the page
        ///     image is decided exactly as by the reasons alone; the letters are compared one by one
        ///     only on a page with letters under its image, because their union of reasons
        ///     (<see cref="CoveredReason"/> beside <see cref="OcrLayerReason"/> on different letters)
        ///     does not say which letter is covered by what. An undetermined reason that does not
        ///     leave text out (a backdrop PdfKit cannot see, which a visible stamp or signature over a
        ///     scan can raise) is not compared, so it never takes an OCR word off the scanned page. Pure.
        /// </remarks>
        private bool IsKept(PdfHiddenReasons reasons, IEnumerable<PdfLetter> letters) =>
            _keepsOcrLayer
            && ((reasons & OmittedReasons) == OcrLayerReason || (_coveredLetters.Count > 0 && letters.All(IsKeptLetter)));

        /// <summary>
        ///     Decides whether a letter of hidden text on a scanned page may be kept with it.
        /// </summary>
        /// <param name="letter">The letter to check.</param>
        /// <returns>
        ///     <see langword="true"/> when the letter has no reason to be left out
        ///     (<see cref="OmittedReasons"/>), has <see cref="OcrLayerReason"/> alone, or lies under the
        ///     page image (<see cref="CoveredLetters"/>).
        /// </returns>
        /// <remarks>Pure.</remarks>
        private bool IsKeptLetter(PdfLetter letter)
        {
            var reasons = letter.HiddenReasons & OmittedReasons;
            return reasons == PdfHiddenReasons.None || reasons == OcrLayerReason || _coveredLetters.Contains(letter);
        }

        /// <summary>
        ///     Counts the hidden letters of kept text, without its whitespace.
        /// </summary>
        /// <param name="letters">The letters of the kept word or block.</param>
        /// <returns>The number of hidden letters that are not whitespace.</returns>
        /// <remarks>Pure.</remarks>
        private static int CountHiddenLetters(IEnumerable<PdfLetter> letters) =>
            letters.Count(letter => letter.IsHidden && !string.IsNullOrWhiteSpace(letter.Text));

        /// <summary>
        ///     Decides which of the glyph checks PdfKit's hidden-text marking does not settle leave a letter out.
        /// </summary>
        /// <param name="letter">The letter to check.</param>
        /// <param name="overlapped">The letters of the letter's page drawn over the glyph before them (<see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>).</param>
        /// <returns>The checks the letter fails; <see cref="GlyphOmissions.None"/> when it passes them all.</returns>
        /// <remarks>
        ///     <para>
        ///         A letter whose visibility PdfKit leaves undetermined for a reason in
        ///         <see cref="OmittedUndeterminedReasons"/> (see <see cref="IsOmittedUndetermined"/>) is
        ///         not hidden to PdfKit, so it is left out here, letter by letter, like the glyphs below.
        ///     </para>
        ///     <para>
        ///         A letter's text is too long when it holds more than <see cref="MaxGlyphTextLength"/>
        ///         Unicode scalar values, so a supplementary-plane character counts once. Scalar values
        ///         rather than grapheme clusters are counted, because one cluster can carry an unbounded
        ///         run of invisible tag characters.
        ///     </para>
        ///     <para>
        ///         A letter is too small across its baseline when its height measured perpendicular to
        ///         the baseline (<see cref="GlyphGeometry.HeightAcrossBaseline"/>) is below
        ///         <see cref="MinimumLegibleSize"/>, which PdfKit's own size check does not see for a
        ///         sheared glyph. These three checks are the letter's own (<see cref="OwnOmissionOf"/>).
        ///         A letter is drawn over the glyph before it when it is in
        ///         <paramref name="overlapped"/>, which compares only letters that pass them.
        ///     </para>
        ///     <para>
        ///         Internal so that <see cref="VisibleStyle"/> measures a heading from the same letters
        ///         this reader writes. Pure.
        ///     </para>
        /// </remarks>
        internal static GlyphOmissions OmissionOf(PdfLetter letter, IReadOnlySet<PdfLetter> overlapped) =>
            OwnOmissionOf(letter) | (overlapped.Contains(letter) ? GlyphOmissions.DrawnOverPreviousGlyph : GlyphOmissions.None);

        /// <summary>
        ///     Decides which of the glyph checks that judge a letter by itself, without its neighbors, leave it out.
        /// </summary>
        /// <param name="letter">The letter to check.</param>
        /// <returns>
        ///     The checks of <see cref="OmissionOf"/> other than <see cref="GlyphOmissions.DrawnOverPreviousGlyph"/>
        ///     the letter fails; <see cref="GlyphOmissions.None"/> when it passes them all.
        /// </returns>
        /// <remarks>
        ///     Computed first, before any overlap: a letter that fails one of these checks is left out
        ///     whatever its neighbors, so the overlap comparison
        ///     (<see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>) leaves it out too, and a
        ///     glyph DocDown never writes cannot be the glyph a legitimate neighbor is judged drawn over.
        ///     Internal so that <see cref="GlyphGeometry"/> can use it. Pure.
        /// </remarks>
        internal static GlyphOmissions OwnOmissionOf(PdfLetter letter)
        {
            var omissions = IsOmittedUndetermined(letter) ? GlyphOmissions.VisibilityUndetermined : GlyphOmissions.None;
            if (letter.Text is { Length: > MaxGlyphTextLength } text && text.EnumerateRunes().Count() > MaxGlyphTextLength)
            {
                omissions |= GlyphOmissions.TextLongerThanGlyph;
            }

            if (GlyphGeometry.HeightAcrossBaseline(letter) < MinimumLegibleSize * (1 - SizeTolerance))
            {
                omissions |= GlyphOmissions.ShearedBelowMinimumSize;
            }

            return omissions;
        }

        /// <summary>
        ///     Decides whether a letter is left out for an undetermined reason.
        /// </summary>
        /// <param name="letter">The letter to check.</param>
        /// <returns>
        ///     <see langword="true"/> when PdfKit leaves the letter's visibility undetermined and one of
        ///     its reasons is in <see cref="OmittedUndeterminedReasons"/>; <see langword="false"/> for a
        ///     hidden letter, which PdfKit never also reports as undetermined.
        /// </returns>
        /// <remarks>Pure.</remarks>
        private static bool IsOmittedUndetermined(PdfLetter letter) =>
            letter.IsVisibilityUndetermined && (letter.HiddenReasons & OmittedUndeterminedReasons) != 0;

        /// <summary>
        ///     Counts letters left out, each once in the total and once per reason.
        /// </summary>
        /// <param name="letters">The letters left out, hidden by PdfKit or failing a glyph check.</param>
        /// <param name="overlapped">The letters of their page drawn over the glyph before them (<see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>).</param>
        /// <remarks>
        ///     Explicit spaces are not counted. Only the reasons that leave text out
        ///     (<see cref="OmittedReasons"/>) are counted, so an undetermined flag that keeps text, such
        ///     as an unknown backdrop, is never listed as a reason for an omission. A glyph sheared below
        ///     the minimum size is counted under <see cref="PdfHiddenReasons.BelowMinimumSize"/>, as
        ///     PdfKit counts a glyph too small to read; a glyph whose text is too long and a glyph drawn
        ///     over the glyph before it are each counted under their own reason. Side effect: updates
        ///     the tally.
        /// </remarks>
        private void TallyLetters(IEnumerable<PdfLetter> letters, IReadOnlySet<PdfLetter> overlapped)
        {
            foreach (var letter in letters)
            {
                if (letter.Text is { } text && string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                var omissions = OmissionOf(letter, overlapped);
                var reasons = letter.HiddenReasons & OmittedReasons;
                if ((omissions & GlyphOmissions.ShearedBelowMinimumSize) != 0)
                {
                    reasons |= PdfHiddenReasons.BelowMinimumSize;
                }

                HiddenCharacterCount++;
                foreach (var reason in SingleReasons(reasons))
                {
                    _hiddenByReason[reason] = _hiddenByReason.GetValueOrDefault(reason) + 1;
                }

                if ((omissions & GlyphOmissions.TextLongerThanGlyph) != 0)
                {
                    OverlongGlyphCount++;
                }

                if ((omissions & GlyphOmissions.DrawnOverPreviousGlyph) != 0)
                {
                    OverlappedGlyphCount++;
                }
            }
        }

        /// <summary>
        ///     Splits a combination of hidden reasons into its single flags.
        /// </summary>
        /// <param name="reasons">The combination.</param>
        /// <returns>Each single flag set in <paramref name="reasons"/>, lowest first.</returns>
        /// <remarks>Pure.</remarks>
        private static IEnumerable<PdfHiddenReasons> SingleReasons(PdfHiddenReasons reasons)
        {
            var remaining = (long)reasons;
            while (remaining != 0)
            {
                var lowest = remaining & -remaining;
                yield return (PdfHiddenReasons)lowest;
                remaining &= ~lowest;
            }
        }
    }

    /// <summary>
    ///     The font style of a group of blocks as a reader sees it: measured from their visible
    ///     letters only.
    /// </summary>
    /// <param name="FontSize">The most common point size of the visible letters, rounded to 0.1 point, the smaller among equally common sizes; 0 when no letter is visible.</param>
    /// <param name="BoldShare">The share of the visible letters, from 0 to 1, that are in a bold word.</param>
    /// <param name="DominantSizeBoldShare">The share of the visible letters of <paramref name="FontSize"/>, from 0 to 1, that are in a bold word.</param>
    /// <remarks>
    ///     Measured as PdfKit measures a block's font statistics (the size as drawn on the page,
    ///     rounded to 0.1 point, weighted by letter count, whitespace not counted), except that a
    ///     letter PdfKit marks hidden or <see cref="PageTextReader"/> leaves out itself is not
    ///     counted. Hidden text is never kept here, not even a scanned page's OCR layer, whose text is
    ///     invisible and which PdfKit never infers a heading for. Boldness is PdfKit's per word, read
    ///     from the word's visible letters. Immutable.
    /// </remarks>
    private readonly record struct VisibleStyle(double FontSize, double BoldShare, double DominantSizeBoldShare)
    {
        /// <summary>
        ///     Measures the visible letters of the body blocks of pages.
        /// </summary>
        /// <param name="pages">
        ///     The pages whose body blocks are measured, each with the letters of the page drawn over the
        ///     glyph before them (<see cref="PageTextReader.Overlapped"/>).
        /// </param>
        /// <returns>Their visible style; all zero when no letter is visible.</returns>
        /// <remarks>
        ///     Each page's overlap set is the one its <see cref="PageTextReader"/> computed, so the
        ///     glyphs are not compared again and the style counts exactly the letters the readers
        ///     write. Pure.
        /// </remarks>
        public static VisibleStyle OfPages(IEnumerable<(PdfLayoutPage Page, IReadOnlySet<PdfLetter> Overlapped)> pages) =>
            Of(pages.SelectMany(entry => entry.Page.Blocks.Select(block => (block, entry.Overlapped))));

        /// <summary>
        ///     Measures the visible letters of one block.
        /// </summary>
        /// <param name="block">The block to measure.</param>
        /// <param name="overlapped">The letters of the block's page drawn over the glyph before them (<see cref="PageTextReader.Overlapped"/>).</param>
        /// <returns>Its visible style; all zero when no letter is visible.</returns>
        /// <remarks>Pure.</remarks>
        public static VisibleStyle OfBlock(PdfLayoutBlock block, IReadOnlySet<PdfLetter> overlapped) =>
            Of([(block, overlapped)]);

        /// <summary>
        ///     Measures the visible letters of blocks.
        /// </summary>
        /// <param name="blocks">The blocks to measure, each with the letters of its page drawn over the glyph before them.</param>
        /// <returns>Their visible style; all zero when no letter is visible.</returns>
        /// <remarks>Pure.</remarks>
        private static VisibleStyle Of(IEnumerable<(PdfLayoutBlock Block, IReadOnlySet<PdfLetter> Overlapped)> blocks)
        {
            var bySize = new Dictionary<double, (int Letters, int Bold)>();
            var letters = 0;
            var bold = 0;
            foreach (var (block, overlapped) in blocks)
            {
                foreach (var word in block.Lines.SelectMany(line => line.Words))
                {
                    foreach (var letter in word.Letters.Where(letter => PageTextReader.IsVisibleLetter(letter, overlapped)))
                    {
                        var size = Math.Round(letter.PointSize, 1);
                        var (sizeLetters, sizeBold) = bySize.GetValueOrDefault(size);
                        bySize[size] = (sizeLetters + 1, sizeBold + (word.IsBold ? 1 : 0));
                        letters++;
                        bold += word.IsBold ? 1 : 0;
                    }
                }
            }

            if (letters == 0)
            {
                return default;
            }

            var dominant = bySize.OrderByDescending(entry => entry.Value.Letters).ThenBy(entry => entry.Key).First();
            return new VisibleStyle(
                dominant.Key,
                (double)bold / letters,
                (double)dominant.Value.Bold / dominant.Value.Letters);
        }
    }

    /// <summary>
    ///     Measures the geometry of drawn glyphs that PdfKit's hidden-text marking does not judge: the
    ///     height of a sheared glyph across its baseline, and glyphs drawn over the glyph before them.
    /// </summary>
    /// <remarks>
    ///     Every measure is taken from the glyph's box (<see cref="PdfLetter.Quad"/>), in page space:
    ///     its bottom edge runs along the baseline for the glyph's width, from the origin to the
    ///     advance, and its left edge runs along the glyph's vertical axis from the font's descent to
    ///     its ascent, so a shear, a rotation, or a mirror in the text matrix shows in the angle between
    ///     the two. A box without width or height cannot be measured, so its glyph is judged by
    ///     PdfKit's checks alone. Stateless and thread-safe.
    /// </remarks>
    private static class GlyphGeometry
    {
        /// <summary>
        ///     Measures a glyph's em size perpendicular to its baseline.
        /// </summary>
        /// <param name="letter">The glyph to measure.</param>
        /// <returns>
        ///     The glyph's point size times the sine of the angle between the edges of its box, in
        ///     points; the point size itself for a box without width or height.
        /// </returns>
        /// <remarks>
        ///     <see cref="PdfLetter.PointSize"/> is the length of the glyph's vertical em vector, which a
        ///     shear toward the baseline leaves long while it draws the glyph flat. The sine of the angle
        ///     between the baseline and the vertical axis is the share of that length that stands
        ///     perpendicular to the baseline, so the product is the height the glyph is drawn at: equal
        ///     to the point size for upright, rotated, or mirrored text, about 98 percent of it for a
        ///     12-degree italic slant, and 2.4 points for 12-point text under <c>1 0 0.9 0.2 … Tm</c>.
        ///     Pure.
        /// </remarks>
        internal static double HeightAcrossBaseline(PdfLetter letter)
        {
            var quad = letter.Quad;
            var alongX = quad.BottomRight.X - quad.BottomLeft.X;
            var alongY = quad.BottomRight.Y - quad.BottomLeft.Y;
            var acrossX = quad.TopLeft.X - quad.BottomLeft.X;
            var acrossY = quad.TopLeft.Y - quad.BottomLeft.Y;
            var along = Math.Sqrt((alongX * alongX) + (alongY * alongY));
            var across = Math.Sqrt((acrossX * acrossX) + (acrossY * acrossY));
            if (along <= 0 || across <= 0)
            {
                return letter.PointSize;
            }

            var sine = Math.Abs((alongX * acrossY) - (alongY * acrossX)) / (along * across);
            return letter.PointSize * Math.Min(sine, 1);
        }

        /// <summary>
        ///     Finds the letters and digits of a page that are drawn over most of the glyph before them.
        /// </summary>
        /// <param name="page">The page whose glyphs are checked: every letter of its body blocks, decorations, and figures.</param>
        /// <returns>
        ///     The letters whose box the box of the previous compared glyph on the same baseline covers
        ///     by more than <see cref="MaxGlyphOverlapShare"/> of their width, compared by reference.
        /// </returns>
        /// <remarks>
        ///     <para>
        ///         The page's glyphs are grouped into lines by their baselines (<see cref="BaselineLines"/>)
        ///         and compared in order along each line, whichever block, decoration, or figure PdfKit
        ///         put them in, so a glyph that starts a block is still compared with the glyph drawn
        ///         before it on its baseline. Glyphs of two columns or table cells that share a baseline
        ///         follow one another on that line, but their boxes do not meet across the gap between
        ///         them, so neither is counted as drawn over the other.
        ///     </para>
        ///     <para>
        ///         Only a glyph PdfKit does not mark hidden, whose text starts with a letter or a digit,
        ///         whose box has width and height, and that passes DocDown's own checks of it alone
        ///         takes part (<see cref="IsCompared"/>), as the glyph checked and as the glyph before
        ///         the next: a hidden glyph or one DocDown leaves out for its own sake is left out
        ///         anyway and must not decide its neighbor's fate, an OCR
        ///         layer's invisible glyphs paint nothing to overlap, and punctuation and accents
        ///         overlap their neighbors legitimately (see <see cref="MaxGlyphOverlapShare"/>). A
        ///         redraw for a bold effect (<see cref="IsRedraw"/>) of the last compared glyph that is
        ///         not itself a redraw is in the result only when that glyph is too; every other glyph
        ///         is checked against the glyph just before it. Pure.
        ///     </para>
        /// </remarks>
        internal static HashSet<PdfLetter> OverlappedLetters(PdfLayoutPage page)
        {
            var letters = page.Blocks
                .Concat(page.Decorations.Select(decoration => decoration.Block))
                .SelectMany(block => block.Letters)
                .Concat(page.Figures.SelectMany(figure => figure.Letters));
            var overlapped = new HashSet<PdfLetter>(ReferenceEqualityComparer.Instance);
            foreach (var line in BaselineLines(letters))
            {
                PdfLetter? previous = null;
                PdfLetter? original = null;
                foreach (var letter in line)
                {
                    if (original is not null && IsRedraw(letter, original))
                    {
                        // A redraw shares the fate of the glyph it repeats: kept with a kept glyph, as a
                        // bold effect, and left out with one that is drawn over its own neighbor
                        if (overlapped.Contains(original))
                        {
                            overlapped.Add(letter);
                        }
                    }
                    else
                    {
                        if (previous is not null && CoveredShare(letter.Quad, previous.Quad) > MaxGlyphOverlapShare)
                        {
                            overlapped.Add(letter);
                        }

                        original = letter;
                    }

                    previous = letter;
                }
            }

            return overlapped;
        }

        /// <summary>
        ///     Groups the compared glyphs of a page into lines by their baselines.
        /// </summary>
        /// <param name="letters">The page's letters, in the order PdfKit gives them.</param>
        /// <returns>
        ///     The lines, each its compared glyphs (<see cref="IsCompared"/>) in order along its
        ///     baseline; glyphs at the same place along it keep the order PdfKit gave them.
        /// </returns>
        /// <remarks>
        ///     <para>
        ///         A glyph's baseline is the bottom edge of its box in page space. Glyphs run in the same
        ///         writing direction when their baselines point within <see cref="SameDirectionTolerance"/>
        ///         degrees of one another, so rotated, vertical, and mirrored text never shares a line
        ///         with upright text. Within one direction, measured along the baseline of the glyph
        ///         the direction starts with, glyphs lie on the same line when their baselines are within
        ///         <see cref="SameBaselineTolerance"/> of the smaller point size of the glyph and the
        ///         line's first glyph (the lowest of its baselines in that direction's frame).
        ///     </para>
        ///     <para>
        ///         Each line is ordered by where each glyph's origin lies along the baseline, not by the
        ///         order PdfKit read the glyphs in, so the glyph before a glyph is its neighbor on the
        ///         page wherever in the content either was drawn. Pure.
        ///     </para>
        /// </remarks>
        private static IEnumerable<List<PdfLetter>> BaselineLines(IEnumerable<PdfLetter> letters)
        {
            var glyphs = letters
                .Where(IsCompared)
                .Select((letter, index) => (Letter: letter, Index: index, Angle: BaselineAngle(letter.Quad)))
                .OrderBy(glyph => glyph.Angle)
                .ToList();
            var start = 0;
            while (start < glyphs.Count)
            {
                // One writing direction: every glyph within the tolerance of the direction's first angle
                var end = start + 1;
                while (end < glyphs.Count && glyphs[end].Angle - glyphs[start].Angle <= SameDirectionTolerance)
                {
                    end++;
                }

                var radians = glyphs[start].Angle * Math.PI / 180;
                var (alongX, alongY) = (Math.Cos(radians), Math.Sin(radians));
                var placed = glyphs
                    .GetRange(start, end - start)
                    .Select(glyph => (
                        glyph.Letter,
                        glyph.Index,
                        Across: (alongX * glyph.Letter.Quad.BottomLeft.Y) - (alongY * glyph.Letter.Quad.BottomLeft.X),
                        Along: (alongX * glyph.Letter.Quad.BottomLeft.X) + (alongY * glyph.Letter.Quad.BottomLeft.Y)))
                    .OrderBy(glyph => glyph.Across)
                    .ToList();
                var first = 0;
                while (first < placed.Count)
                {
                    // One line: every glyph whose baseline is within the tolerance of the line's first
                    var anchor = placed[first];
                    var next = first + 1;
                    while (next < placed.Count
                           && placed[next].Across - anchor.Across
                              <= SameBaselineTolerance * Math.Min(anchor.Letter.PointSize, placed[next].Letter.PointSize))
                    {
                        next++;
                    }

                    yield return placed
                        .GetRange(first, next - first)
                        .OrderBy(glyph => glyph.Along)
                        .ThenBy(glyph => glyph.Index)
                        .Select(glyph => glyph.Letter)
                        .ToList();
                    first = next;
                }

                start = end;
            }
        }

        /// <summary>
        ///     Measures the direction of a glyph's baseline in page space.
        /// </summary>
        /// <param name="quad">The glyph's box, which has width.</param>
        /// <returns>
        ///     The angle of the box's bottom edge from the page's x axis, counterclockwise in degrees,
        ///     from minus <see cref="SameDirectionTolerance"/> (exclusive) to 360 minus it (inclusive),
        ///     so baselines just either side of the x axis sort together.
        /// </returns>
        /// <remarks>Pure.</remarks>
        private static double BaselineAngle(PdfQuadrilateral quad)
        {
            var angle = Math.Atan2(quad.BottomRight.Y - quad.BottomLeft.Y, quad.BottomRight.X - quad.BottomLeft.X) * 180 / Math.PI;
            angle = angle < 0 ? angle + 360 : angle;
            return angle > 360 - SameDirectionTolerance ? angle - 360 : angle;
        }

        /// <summary>
        ///     Decides whether a glyph is a redraw of an earlier glyph for a bold effect.
        /// </summary>
        /// <param name="letter">The glyph to check.</param>
        /// <param name="original">The earlier glyph on the same baseline it may repeat.</param>
        /// <returns>
        ///     <see langword="true"/> when both have the same text, other than whitespace, and the
        ///     origin of <paramref name="original"/>'s box lies within <see cref="MaxRedrawOffset"/> of
        ///     the larger point size of the two from the origin of <paramref name="letter"/>'s box,
        ///     both along <paramref name="letter"/>'s baseline and across it; <see langword="false"/>
        ///     for a box without width.
        /// </returns>
        /// <remarks>
        ///     The text alone does not make a redraw: a letter repeated under large negative character
        ///     spacing (<c>AAAA</c> at <c>-6.5 Tc</c>) also repeats the text of the glyph before it, but
        ///     is drawn too far along to be one glyph made bold. Pure.
        /// </remarks>
        internal static bool IsRedraw(PdfLetter letter, PdfLetter original)
        {
            if (string.IsNullOrWhiteSpace(letter.Text) || !string.Equals(letter.Text, original.Text, StringComparison.Ordinal))
            {
                return false;
            }

            var quad = letter.Quad;
            var alongX = quad.BottomRight.X - quad.BottomLeft.X;
            var alongY = quad.BottomRight.Y - quad.BottomLeft.Y;
            var width = Math.Sqrt((alongX * alongX) + (alongY * alongY));
            if (width <= 0)
            {
                return false;
            }

            var offsetX = original.Quad.BottomLeft.X - quad.BottomLeft.X;
            var offsetY = original.Quad.BottomLeft.Y - quad.BottomLeft.Y;
            var along = ((offsetX * alongX) + (offsetY * alongY)) / width;
            var across = ((alongX * offsetY) - (alongY * offsetX)) / width;
            var tolerance = MaxRedrawOffset * Math.Max(letter.PointSize, original.PointSize);
            return Math.Abs(along) <= tolerance && Math.Abs(across) <= tolerance;
        }

        /// <summary>
        ///     Decides whether a letter takes part in the overlap comparison.
        /// </summary>
        /// <param name="letter">The letter to check.</param>
        /// <returns>
        ///     <see langword="true"/> for a letter PdfKit does not mark hidden, whose text starts with a
        ///     letter or a digit, whose box has width and height, and that passes every glyph check
        ///     DocDown makes of it alone (<see cref="PageTextReader.OwnOmissionOf"/>).
        /// </returns>
        /// <remarks>
        ///     The text is classified by its first Unicode scalar value, so a letter or digit outside the
        ///     Basic Multilingual Plane, such as a Mathematical Alphanumeric Symbol, which UTF-16 writes
        ///     as a surrogate pair, is compared like any other. A letter DocDown leaves out for its own
        ///     sake (of undetermined visibility that is left out, with text longer than the glyph, or
        ///     sheared below the minimum size) is never written, so it is not compared either: it
        ///     can neither be judged drawn over its neighbor nor become the glyph a legitimate neighbor
        ///     is judged drawn over. Those checks do not depend on the overlap, so they are decided
        ///     first and the overlap is compared over the letters that remain. Pure.
        /// </remarks>
        private static bool IsCompared(PdfLetter letter) =>
            !letter.IsHidden
            && letter.Text is { Length: > 0 } text
            && StartsWithLetterOrDigit(text)
            && Determinant(letter.Quad) != 0
            && PageTextReader.OwnOmissionOf(letter) == GlyphOmissions.None;

        /// <summary>
        ///     Decides whether a text starts with a letter or a digit.
        /// </summary>
        /// <param name="text">The text to check.</param>
        /// <returns>
        ///     <see langword="true"/> when the first Unicode scalar value of <paramref name="text"/> is a
        ///     letter or a digit; <see langword="false"/> for empty text and for text that starts with an
        ///     unpaired surrogate, which reads as the replacement character.
        /// </returns>
        /// <remarks>Pure.</remarks>
        private static bool StartsWithLetterOrDigit(string text)
        {
            var runes = text.EnumerateRunes();
            return runes.MoveNext() && Rune.IsLetterOrDigit(runes.Current);
        }

        /// <summary>
        ///     Measures how much of a glyph's width another glyph's box covers.
        /// </summary>
        /// <param name="glyph">The box of the glyph that may be covered.</param>
        /// <param name="other">The box of the glyph drawn before it.</param>
        /// <returns>
        ///     The share of <paramref name="glyph"/>'s width, from 0 to 1, that <paramref name="other"/>
        ///     spans along the baseline, or 0 when the two boxes do not meet across it.
        /// </returns>
        /// <remarks>
        ///     <paramref name="other"/>'s corners are expressed in the frame of
        ///     <paramref name="glyph"/>'s box, in which that box is the unit square: the first coordinate
        ///     runs along the baseline in units of the glyph's width, the second along its vertical axis
        ///     in units of its height. The share is the overlap of the two boxes' extents along the
        ///     baseline, counted only when their extents across it overlap too, so a glyph raised or
        ///     lowered off the line is still compared while one on another line is not. Pure.
        /// </remarks>
        private static double CoveredShare(PdfQuadrilateral glyph, PdfQuadrilateral other)
        {
            var determinant = Determinant(glyph);
            var alongX = glyph.BottomRight.X - glyph.BottomLeft.X;
            var alongY = glyph.BottomRight.Y - glyph.BottomLeft.Y;
            var acrossX = glyph.TopLeft.X - glyph.BottomLeft.X;
            var acrossY = glyph.TopLeft.Y - glyph.BottomLeft.Y;
            double alongMin = double.MaxValue, alongMax = double.MinValue, acrossMin = double.MaxValue, acrossMax = double.MinValue;
            foreach (var corner in new[] { other.BottomLeft, other.BottomRight, other.TopRight, other.TopLeft })
            {
                var x = corner.X - glyph.BottomLeft.X;
                var y = corner.Y - glyph.BottomLeft.Y;
                var u = ((x * acrossY) - (y * acrossX)) / determinant;
                var v = ((alongX * y) - (alongY * x)) / determinant;
                alongMin = Math.Min(alongMin, u);
                alongMax = Math.Max(alongMax, u);
                acrossMin = Math.Min(acrossMin, v);
                acrossMax = Math.Max(acrossMax, v);
            }

            var acrossOverlap = Math.Min(1, acrossMax) - Math.Max(0, acrossMin);
            return acrossOverlap > 0 ? Math.Max(0, Math.Min(1, alongMax) - Math.Max(0, alongMin)) : 0;
        }

        /// <summary>
        ///     Computes the signed area of the parallelogram a glyph's box spans.
        /// </summary>
        /// <param name="quad">The glyph's box.</param>
        /// <returns>The cross product of its bottom and left edges; 0 for a box without width or height.</returns>
        /// <remarks>Pure.</remarks>
        private static double Determinant(PdfQuadrilateral quad) =>
            ((quad.BottomRight.X - quad.BottomLeft.X) * (quad.TopLeft.Y - quad.BottomLeft.Y))
            - ((quad.BottomRight.Y - quad.BottomLeft.Y) * (quad.TopLeft.X - quad.BottomLeft.X));
    }

    /// <summary>
    ///     The glyph checks DocDown makes itself, beyond PdfKit's hidden-text marking, that leave a
    ///     glyph out of the text.
    /// </summary>
    /// <remarks>A glyph can fail several, so the values are flags.</remarks>
    [Flags]
    private enum GlyphOmissions
    {
        /// <summary>The glyph passes every check.</summary>
        None = 0,

        /// <summary>The glyph's text is longer than <see cref="MaxGlyphTextLength"/>.</summary>
        TextLongerThanGlyph = 1,

        /// <summary>
        ///     PdfKit leaves the glyph's visibility undetermined for a reason in
        ///     <see cref="OmittedUndeterminedReasons"/>, so it is not hidden to PdfKit but is left out.
        /// </summary>
        VisibilityUndetermined = 2,

        /// <summary>
        ///     The glyph's height across its baseline (<see cref="GlyphGeometry.HeightAcrossBaseline"/>)
        ///     is below <see cref="MinimumLegibleSize"/>; counted under
        ///     <see cref="PdfHiddenReasons.BelowMinimumSize"/>.
        /// </summary>
        ShearedBelowMinimumSize = 4,

        /// <summary>
        ///     The glyph is a letter or digit drawn over more than <see cref="MaxGlyphOverlapShare"/> of
        ///     the glyph before it (<see cref="GlyphGeometry.OverlappedLetters(PdfLayoutPage)"/>).
        /// </summary>
        DrawnOverPreviousGlyph = 8
    }

    /// <summary>
    ///     The counts gathered while the document's pages are rendered.
    /// </summary>
    /// <remarks>Not thread-safe; lives for one call of <see cref="Extract(PdfDocument, PdfLayoutDocument?, IReadOnlyList{PdfPage}, string?, IReadOnlyList{PdfExtractedImage}, IExtractionSink, long, CancellationToken)"/>.</remarks>
    private sealed class DocumentTally
    {
        /// <summary>Gets or sets the number of headings written.</summary>
        public int HeadingCount { get; set; }

        /// <summary>Gets or sets the number of paragraphs written.</summary>
        public int ParagraphCount { get; set; }

        /// <summary>Gets or sets the number of list items written.</summary>
        public int ListItemCount { get; set; }

        /// <summary>Gets or sets the number of table cells flattened.</summary>
        public int FlattenedCellCount { get; set; }

        /// <summary>Gets or sets the number of page decoration blocks left out.</summary>
        public int DecorationCount { get; set; }

        /// <summary>Gets the number of glyphs without a Unicode mapping.</summary>
        public int UnmappedGlyphCount { get; private set; }

        /// <summary>Gets the zero-based indexes of the pages with a glyph without a Unicode mapping.</summary>
        public SortedSet<int> UnmappedGlyphPageIndexes { get; } = [];

        /// <summary>Gets the identities (<see cref="TableKey"/>) of the tables written, so a table spanning pages counts once.</summary>
        public HashSet<string> TableKeys { get; } = new(StringComparer.Ordinal);

        /// <summary>Gets the zero-based indexes of the pages a text limit cut short, in page order.</summary>
        public SortedSet<int> TruncatedPageIndexes { get; } = [];

        /// <summary>Gets the hidden characters left out, by single reason, in reason order.</summary>
        private SortedDictionary<PdfHiddenReasons, int> HiddenByReason { get; } = [];

        /// <summary>Gets or sets the number of hidden characters left out.</summary>
        private int HiddenCharacterCount { get; set; }

        /// <summary>Gets or sets the number of glyphs left out because their text is longer than <see cref="MaxGlyphTextLength"/>.</summary>
        private int OverlongGlyphCount { get; set; }

        /// <summary>Gets or sets the number of letters and digits left out because they are drawn over most of the glyph before them.</summary>
        private int OverlappedGlyphCount { get; set; }

        /// <summary>Gets the zero-based indexes of the pages with hidden characters left out.</summary>
        private SortedSet<int> HiddenPageIndexes { get; } = [];

        /// <summary>Gets the zero-based indexes of the pages with no text layer.</summary>
        private SortedSet<int> ImageOnlyPageIndexes { get; } = [];

        /// <summary>Gets the zero-based indexes of the pages whose OCR-layer text was kept.</summary>
        private SortedSet<int> OcrPageIndexes { get; } = [];

        /// <summary>Gets or sets the number of OCR-layer characters kept, drawn invisibly or under the page image.</summary>
        private int KeptOcrCharacterCount { get; set; }

        /// <summary>Gets or sets the number of private-use characters.</summary>
        private int PrivateUseCount { get; set; }

        /// <summary>Gets the zero-based indexes of the pages with private-use characters.</summary>
        private SortedSet<int> PrivateUsePageIndexes { get; } = [];

        /// <summary>
        ///     Adds the counts of one rendered page.
        /// </summary>
        /// <param name="page">The analyzed page, whose content kind and statistics are read.</param>
        /// <param name="reader">The page's visible-text reader, after the page was rendered.</param>
        /// <remarks>Side effect: updates the counts.</remarks>
        public void RecordPage(PdfLayoutPage page, PageTextReader reader)
        {
            if (reader.HiddenCharacterCount > 0)
            {
                HiddenCharacterCount += reader.HiddenCharacterCount;
                OverlongGlyphCount += reader.OverlongGlyphCount;
                OverlappedGlyphCount += reader.OverlappedGlyphCount;
                HiddenPageIndexes.Add(page.PageIndex);
                foreach (var (reason, count) in reader.HiddenCharactersByReason)
                {
                    HiddenByReason[reason] = HiddenByReason.GetValueOrDefault(reason) + count;
                }
            }

            if (reader.KeptOcrCharacterCount > 0)
            {
                KeptOcrCharacterCount += reader.KeptOcrCharacterCount;
                OcrPageIndexes.Add(page.PageIndex);
            }

            if (page.ContentKind == PdfLayoutContentKind.ImageOnly)
            {
                ImageOnlyPageIndexes.Add(page.PageIndex);
            }

            if (page.Statistics.PrivateUseCount > 0)
            {
                PrivateUseCount += page.Statistics.PrivateUseCount;
                PrivateUsePageIndexes.Add(page.PageIndex);
            }

            if (page.Statistics.UnmappedGlyphCount > 0)
            {
                UnmappedGlyphCount += page.Statistics.UnmappedGlyphCount;
                UnmappedGlyphPageIndexes.Add(page.PageIndex);
            }
        }

        /// <summary>
        ///     Builds the result of the rendering.
        /// </summary>
        /// <param name="markdown">The rendered markdown.</param>
        /// <returns>The result.</returns>
        /// <remarks>Pure.</remarks>
        public PdfTextResult ToResult(string markdown) => new(
            markdown, HeadingCount, ParagraphCount, TableKeys.Count, ListItemCount, TruncatedPageIndexes.ToHashSet())
        {
            PageFeatures = BuildPageFeatures()
        };

        /// <summary>
        ///     States a hidden-text reason in plain words.
        /// </summary>
        /// <param name="reason">A single hidden-text reason.</param>
        /// <returns>A short phrase such as <c>clipped out of view</c>.</returns>
        /// <remarks>A reason PdfKit adds later gets a generic phrase. Pure.</remarks>
        private static string DescribeHiddenReason(PdfHiddenReasons reason) => reason switch
        {
            PdfHiddenReasons.InvisibleRenderMode => "drawn invisibly",
            PdfHiddenReasons.ClippedOut => "clipped out of view",
            PdfHiddenReasons.OutsideCropBox => "outside the visible page area",
            PdfHiddenReasons.OptionalContentHidden => "in a layer that is turned off",
            PdfHiddenReasons.Transparent => "fully transparent",
            PdfHiddenReasons.ZeroSize => "of zero size",
            PdfHiddenReasons.BelowMinimumSize => "too small to read",
            PdfHiddenReasons.SameColorAsBackground => "same color as the background",
            PdfHiddenReasons.Occluded => "covered by something drawn over it",
            PdfHiddenReasons.SoftMasked => "possibly hidden by a soft mask",
            PdfHiddenReasons.BlendModeUnevaluated => "possibly hidden by a blend mode",
            PdfHiddenReasons.LowContrast => "too faint against the background",
            PdfHiddenReasons.GlyphDrawsNothing => "glyph draws nothing",
            _ => "hidden for another reason"
        };

        /// <summary>
        ///     States each reason hidden characters were left out, with its count.
        /// </summary>
        /// <returns>
        ///     PdfKit's reasons in reason order, then the glyphs whose text is longer than the glyph,
        ///     then the glyphs drawn on top of each other, each as a phrase such as
        ///     <c>clipped out of view: 3</c>.
        /// </returns>
        /// <remarks>Pure.</remarks>
        private IEnumerable<string> DescribeHiddenCounts()
        {
            foreach (var (reason, count) in HiddenByReason)
            {
                yield return string.Format(CultureInfo.InvariantCulture, "{0}: {1}", DescribeHiddenReason(reason), count);
            }

            if (OverlongGlyphCount > 0)
            {
                yield return string.Format(CultureInfo.InvariantCulture, "glyph text longer than the glyph: {0}", OverlongGlyphCount);
            }

            if (OverlappedGlyphCount > 0)
            {
                yield return string.Format(CultureInfo.InvariantCulture, "glyphs drawn on top of each other: {0}", OverlappedGlyphCount);
            }
        }

        /// <summary>
        ///     Builds the content-inventory counts of what the pages left out or how they were read.
        /// </summary>
        /// <returns>The counts, in a fixed order.</returns>
        /// <remarks>
        ///     The hidden-character count is always stated, a zero included, because DocDown looked for
        ///     hidden text on every page and "none was left out" is itself the reassurance a reader of
        ///     the output needs; the other counts are stated only when they are not zero, as the Word
        ///     backend states a skipped table of contents. None of these is a note: each records
        ///     something DocDown did on purpose or a fact about the page, not a step it could not
        ///     complete. Pure.
        /// </remarks>
        private List<ContentFeature> BuildPageFeatures()
        {
            var features = new List<ContentFeature>
            {
                new("hidden characters omitted", HiddenCharacterCount, "hidden character omitted", LookedFor: true)
                {
                    Detail = HiddenCharacterCount == 0
                        ? null
                        : string.Join(", ", DescribeHiddenCounts()) + $"; {PdfIssueNotes.DescribePages(HiddenPageIndexes)}"
                }
            };

            if (DecorationCount > 0)
            {
                features.Add(new ContentFeature("page decoration blocks omitted", DecorationCount, "page decoration block omitted")
                {
                    Detail = "running headers, footers, page numbers, margin text, and other page furniture"
                });
            }

            if (ImageOnlyPageIndexes.Count > 0)
            {
                features.Add(new ContentFeature("pages without a text layer", ImageOnlyPageIndexes.Count, "page without a text layer")
                {
                    Detail = $"{PdfIssueNotes.DescribePages(ImageOnlyPageIndexes)}; likely scanned, and DocDown performs no OCR"
                });
            }

            if (OcrPageIndexes.Count > 0)
            {
                features.Add(new ContentFeature("pages with OCR-layer text", OcrPageIndexes.Count, "page with OCR-layer text")
                {
                    Detail = string.Format(
                        CultureInfo.InvariantCulture,
                        "{0}; {1} OCR-layer {2} kept as the page text, only as accurate as that OCR",
                        PdfIssueNotes.DescribePages(OcrPageIndexes),
                        KeptOcrCharacterCount,
                        KeptOcrCharacterCount == 1 ? "character" : "characters")
                });
            }

            if (PrivateUseCount > 0)
            {
                features.Add(new ContentFeature("private-use characters", PrivateUseCount, "private-use character")
                {
                    Detail = $"{PdfIssueNotes.DescribePages(PrivateUsePageIndexes)}; no standard meaning, so their text may be wrong"
                });
            }

            return features;
        }
    }

    /// <summary>
    ///     Joins pieces of PDF text by the core of the rule PdfKit joins the lines of a block with.
    /// </summary>
    /// <remarks>
    ///     Used to rebuild a block PdfKit cannot read with the right letters left out (one holding a
    ///     glyph this unit leaves out itself, or mixing kept OCR words with omitted hidden words) and
    ///     to join the parts of a paragraph a column break split. It applies the soft-hyphen,
    ///     broken-word, and compound-word rules; it does not weigh the document's own words or
    ///     PdfKit's list of compound prefixes when it removes a line-end hyphen, and it joins a
    ///     hyphen or dash between digits with a space, so at such a line end it can differ from a
    ///     block PdfKit joined itself. Stateless and thread-safe.
    /// </remarks>
    private static class TextJoiner
    {
        /// <summary>
        ///     Joins the lines of one block into one paragraph.
        /// </summary>
        /// <param name="lines">The lines, top to bottom.</param>
        /// <returns>The paragraph.</returns>
        /// <remarks>See <see cref="JoinParts"/> for the rule applied at each line end. Pure.</remarks>
        internal static string JoinLines(IEnumerable<string> lines) =>
            lines.Aggregate(string.Empty, JoinParts);

        /// <summary>
        ///     Joins two consecutive pieces of one paragraph.
        /// </summary>
        /// <param name="first">The earlier piece.</param>
        /// <param name="second">The later piece.</param>
        /// <returns>The joined text.</returns>
        /// <remarks>
        ///     A soft hyphen at the end of the earlier piece is removed and the pieces touch; a hyphen
        ///     after a letter is removed when the later piece starts with a lowercase letter (a word
        ///     broken at the line end) and kept, touching, before any other letter (a compound word);
        ///     anything else is joined with one space. Pure.
        /// </remarks>
        internal static string JoinParts(string first, string second)
        {
            first = first.TrimEnd();
            second = second.TrimStart();
            if (first.Length == 0 || second.Length == 0)
            {
                return first + second;
            }

            var last = first[^1];
            if (last == '\u00AD')
            {
                return first[..^1] + second;
            }

            if ((last == '-' || last == '\u2010') && first.Length >= 2 && char.IsLetter(first[^2]) && char.IsLetter(second[0]))
            {
                return char.IsLower(second[0]) ? first[..^1] + second : first + second;
            }

            return first + " " + second;
        }

        /// <summary>
        ///     Collapses whitespace into single spaces and trims the text.
        /// </summary>
        /// <param name="text">The text to collapse, which may be <see langword="null"/>.</param>
        /// <returns>The collapsed text, which may be empty.</returns>
        /// <remarks>
        ///     A block's line breaks come from the page's physical layout, not from the author's
        ///     paragraphing, so preserving them would encode page geometry into the markdown. Pure.
        /// </remarks>
        internal static string Collapse(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            var builder = new StringBuilder(text.Length);
            var pendingSpace = false;
            foreach (var character in text)
            {
                if (char.IsWhiteSpace(character))
                {
                    pendingSpace = builder.Length > 0;
                    continue;
                }

                if (pendingSpace)
                {
                    builder.Append(' ');
                    pendingSpace = false;
                }

                builder.Append(character);
            }

            return builder.ToString();
        }
    }
}

/// <summary>
///     The outcome of rendering a document's text.
/// </summary>
/// <param name="Markdown">The rendered markdown, which may contain only page markers.</param>
/// <param name="HeadingCount">
///     The number of markdown headings emitted: declared by the tagged structure, or inferred from the
///     font statistics of an untagged page.
/// </param>
/// <param name="ParagraphCount">The number of markdown paragraphs emitted from page text blocks.</param>
/// <param name="TableCount">The number of tables written, a table spanning pages counted once.</param>
/// <param name="ListItemCount">The number of list items written, nested ones included.</param>
/// <param name="TruncatedPageIndexes">The zero-based indexes of the pages a text-extraction limit cut short.</param>
/// <remarks>
///     Returned from the text-rendering pass so the extractor can report the content inventory, and
///     skip the issues the truncation note already covers, from the same facts that produced
///     <paramref name="Markdown"/>, rather than scanning markdown after the fact. Immutable and
///     thread-safe.
/// </remarks>
internal sealed record PdfTextResult(
    string Markdown, int HeadingCount, int ParagraphCount, int TableCount, int ListItemCount,
    IReadOnlySet<int> TruncatedPageIndexes)
{
    /// <summary>
    ///     Gets the content-inventory counts of what the pages left out on purpose and how they were
    ///     read: hidden characters omitted, page decorations omitted, pages without a text layer,
    ///     pages with OCR-layer text, and private-use characters.
    /// </summary>
    /// <remarks>Reported by the extractor after the structural counts; never null.</remarks>
    public IReadOnlyList<ContentFeature> PageFeatures { get; init; } = [];
}
