using DemaConsulting.PdfKit;

namespace DemaConsulting.DocDown.Pdf.Rendering.Tests.TestData;

/// <summary>
///     Builds every PDF the rendering test suite needs, at test time, from PdfKit's document writer.
/// </summary>
/// <remarks>
///     <para>
///         No binary PDF is committed to this repository. Each fixture is synthesized here when the
///         test that needs it runs, which keeps the repository text-only, removes any question about
///         the provenance or licensing of a checked-in sample document, and makes the exact content
///         of every fixture readable in the same place it is asserted against.
///     </para>
///     <para>
///         These documents are deliberately built the same way the managed PDF test suite builds its
///         fixtures, so the pages this suite rasterizes are the same pages the base backend extracts
///         text from. All members are static and pure apart from their allocations, and are safe for
///         concurrent use.
///     </para>
/// </remarks>
public static class RenderingFixtures
{
    /// <summary>
    ///     Builds a one-page A4 PDF carrying a short line of text and no images.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>The anchor fixture for the single-page render, determinism, and PNG-validity scenarios.</remarks>
    public static byte[] SimpleText()
    {
        using var document = NewDocument("DocDown Rendering Simple Text", "DocDown Test Suite");
        var content = document.AddPage(PdfPageSize.A4).BeginContent();
        ShowText(content, "Introduction", 18, 700);
        ShowText(content, "The quick brown fox jumps over the lazy dog.", 12, 660);
        content.Finish();
        return document.ToArray();
    }

    /// <summary>
    ///     Builds a multi-page A4 PDF whose pages carry distinguishable text.
    /// </summary>
    /// <param name="pageCount">The number of pages to build. Must be at least one.</param>
    /// <returns>The bytes of the built document.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="pageCount"/> is less than one.</exception>
    /// <remarks>
    ///     Each page's text names its own page number, so the page-range scenario can assert that
    ///     only the requested pages were rasterized.
    /// </remarks>
    public static byte[] MultiPage(int pageCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageCount, 1);

        using var document = NewDocument("DocDown Rendering Multi Page", "DocDown Test Suite");
        for (var number = 1; number <= pageCount; number++)
        {
            var content = document.AddPage(PdfPageSize.A4).BeginContent();
            ShowText(content, $"Page {number} marker text", 12, 700);
            content.Finish();
        }

        return document.ToArray();
    }

    /// <summary>The width, in points, of the visible area of the <see cref="CroppedPage"/> page.</summary>
    /// <remarks>The crop box spans x 200 to 1000, which the 600-point-wide media box limits to 200 to 600.</remarks>
    public const int CroppedVisibleWidth = 400;

    /// <summary>The height, in points, of the visible area of the <see cref="CroppedPage"/> page.</summary>
    /// <remarks>The crop box spans y 300 to 1000, which the 800-point-tall media box limits to 300 to 800.</remarks>
    public const int CroppedVisibleHeight = 500;

    /// <summary>
    ///     Builds a valid PDF that declares no pages.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>A document with no pages parses cleanly; its honest page count is zero.</remarks>
    public static byte[] ZeroPage()
    {
        using var document = NewDocument("DocDown Rendering Empty", "DocDown Test Suite");
        return document.ToArray();
    }

    /// <summary>
    ///     Builds a one-page PDF whose crop box is smaller than its media box and partly outside it.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>
    ///     The media box is 600 by 800 points and the crop box spans (200, 300) to (1000, 1000) — 800
    ///     by 700 points as written. The page a viewer shows is the overlap of the two,
    ///     <see cref="CroppedVisibleWidth"/> by <see cref="CroppedVisibleHeight"/> points, which
    ///     differs from the media box and from the crop box as written in both dimensions, so a
    ///     rendered size can only match it when the page is sized by its crop box limited to its
    ///     media box.
    /// </remarks>
    public static byte[] CroppedPage()
    {
        using var document = NewDocument("DocDown Rendering Cropped", "DocDown Test Suite");
        var page = document.AddPage(PdfPageSize.A4);
        page.MediaBox = new PdfRectangle(0, 0, 600, 800);
        page.CropBox = new PdfRectangle(200, 300, 1000, 1000);
        var content = page.BeginContent();
        ShowText(content, "Cropped page text", 12, 500);
        content.Finish();
        return document.ToArray();
    }

    /// <summary>The width, in points, of the <see cref="WidePage"/> page: 200 inches, the largest page PDF allows.</summary>
    public const int WidePageWidth = 14400;

    /// <summary>The height, in points, of the <see cref="WidePage"/> page.</summary>
    public const int WidePageHeight = 600;

    /// <summary>
    ///     Builds a one-page PDF whose page is far wider than any page image can be at the default DPI.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>
    ///     <see cref="WidePageWidth"/> by <see cref="WidePageHeight"/> points (200 by 8.3 inches): at 150
    ///     DPI that would be 30,000 pixels wide, beyond the rasterizer's 8,192-pixel limit, while its
    ///     height stays small so a reduced-resolution render costs little memory. The largest whole DPI
    ///     that fits is 40, giving an 8,000-pixel-wide image.
    /// </remarks>
    public static byte[] WidePage()
    {
        using var document = NewDocument("DocDown Rendering Wide Page", "DocDown Test Suite");
        var page = document.AddPage(PdfPageSize.A4);
        page.MediaBox = new PdfRectangle(0, 0, WidePageWidth, WidePageHeight);
        var content = page.BeginContent();
        ShowText(content, "Wide page text", 12, 300);
        content.Finish();
        return document.ToArray();
    }

    /// <summary>
    ///     Builds a one-page PDF whose page is a ten-inch by one-inch strip.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>
    ///     An ordinary size at ordinary DPIs, but at the maximum <c>--dpi</c> of 1200 its 10-inch side
    ///     would be 12,000 pixels; the largest whole DPI that fits is 819. Only an inch tall, so the
    ///     reduced render stays small in memory.
    /// </remarks>
    public static byte[] StripPage()
    {
        using var document = NewDocument("DocDown Rendering Strip Page", "DocDown Test Suite");
        var page = document.AddPage(PdfPageSize.A4);
        page.MediaBox = new PdfRectangle(0, 0, 720, 72);
        var content = page.BeginContent();
        ShowText(content, "Strip page text", 12, 30);
        content.Finish();
        return document.ToArray();
    }

    /// <summary>The width, in points, of US Letter, the page size used for a page whose media box is unusable.</summary>
    public const int UsLetterWidth = 612;

    /// <summary>The height, in points, of US Letter.</summary>
    public const int UsLetterHeight = 792;

    /// <summary>The width, in points, of the media box of the second and third <see cref="EmptyPageBoxes"/> pages.</summary>
    public const int FallbackMediaWidth = 600;

    /// <summary>The height, in points, of the media box of the second and third <see cref="EmptyPageBoxes"/> pages.</summary>
    public const int FallbackMediaHeight = 800;

    /// <summary>
    ///     Builds a three-page PDF whose page boxes leave nothing to draw as written.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>
    ///     Page 1 has a media box with no width, which PDF readers replace with US Letter
    ///     (<see cref="UsLetterWidth"/> by <see cref="UsLetterHeight"/> points). Page 2 has an ordinary
    ///     <see cref="FallbackMediaWidth"/>-by-<see cref="FallbackMediaHeight"/>-point media box and an
    ///     empty crop box, and page 3 the same media box with a crop box that does not overlap it; readers
    ///     show both at their media box. Each page draws a line of text, so the document reads.
    /// </remarks>
    public static byte[] EmptyPageBoxes()
    {
        using var document = NewDocument("DocDown Rendering Empty Page Boxes", "DocDown Test Suite");

        // Page 1: a media box with no width
        var emptyMedia = document.AddPage(PdfPageSize.A4);
        emptyMedia.MediaBox = new PdfRectangle(0, 0, 0, UsLetterHeight);

        // Page 2: an empty crop box over an ordinary media box
        var emptyCrop = document.AddPage(PdfPageSize.A4);
        emptyCrop.MediaBox = new PdfRectangle(0, 0, FallbackMediaWidth, FallbackMediaHeight);
        emptyCrop.CropBox = new PdfRectangle(100, 100, 100, 100);
        var emptyCropContent = emptyCrop.BeginContent();
        ShowText(emptyCropContent, "Empty crop box page", 12, 500);
        emptyCropContent.Finish();

        // Page 3: a crop box entirely outside the media box
        var disjointCrop = document.AddPage(PdfPageSize.A4);
        disjointCrop.MediaBox = new PdfRectangle(0, 0, FallbackMediaWidth, FallbackMediaHeight);
        disjointCrop.CropBox = new PdfRectangle(700, 900, 800, 1000);
        var disjointCropContent = disjointCrop.BeginContent();
        ShowText(disjointCropContent, "Disjoint crop box page", 12, 500);
        disjointCropContent.Finish();

        return document.ToArray();
    }
    /// <summary>
    ///     Draws one line of Helvetica text at the left margin.
    /// </summary>
    /// <param name="content">The content stream to draw into.</param>
    /// <param name="text">The text to draw.</param>
    /// <param name="size">The font size in points.</param>
    /// <param name="y">The y coordinate of the baseline, in points.</param>
    /// <remarks>Uses a standard-14 font so no font program is embedded. Side effect: draws.</remarks>
    private static void ShowText(PdfContentBuilder content, string text, double size, double y) =>
        content.BeginText().SetFont(PdfStandardFont.Helvetica, size).MoveText(40, y).ShowText(text).EndText();

    /// <summary>
    ///     Creates a new document with document-information metadata populated.
    /// </summary>
    /// <param name="title">The document title to record.</param>
    /// <param name="author">The document author to record.</param>
    /// <returns>A new <see cref="PdfDocument"/> the caller disposes.</returns>
    /// <remarks>Mirrors the managed PDF suite's fixtures so both suites produce comparable documents.</remarks>
    private static PdfDocument NewDocument(string title, string author)
    {
        var document = PdfDocument.Create();
        document.Info.Title = title;
        document.Info.Author = author;
        return document;
    }
}
