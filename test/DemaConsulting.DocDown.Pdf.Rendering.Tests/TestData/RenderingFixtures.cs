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
