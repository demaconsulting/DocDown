using System.Text;
using DemaConsulting.PdfKit;
using DemaConsulting.PdfKit.Objects;

namespace DemaConsulting.DocDown.Pdf.Tests.TestData;

/// <summary>
///     Builds the PDFs that exercise the fidelity of the PDF backend — CJK text, hidden text,
///     scanned pages, tables, lists, figures, page decorations, paragraph continuations, text
///     clean-up, and parser issues — at test time from PdfKit's document writer.
/// </summary>
/// <remarks>
///     <para>
///         Kept apart from <see cref="PdfFixtures"/>, which builds the documents of the parsing,
///         image, and annotation scenarios, so each fixture file stays a readable size. The same
///         rules apply: no binary PDF is committed, each document is synthesized when the test that
///         needs it runs, and where PdfKit's writer has no typed builder for a construct (a CID font,
///         a font encoding with <c>/Differences</c>, an optional-content group) the objects are
///         added through PdfKit's object model rather than written as raw file syntax.
///     </para>
///     <para>
///         All members are static and pure apart from their allocations, and are safe for
///         concurrent use.
///     </para>
/// </remarks>
public static class PdfFidelityFixtures
{
    /// <summary>The Japanese text <see cref="WithCjkPredefinedCMapText"/> draws.</summary>
    public const string CjkText = "日本語";

    /// <summary>
    ///     Builds a one-page PDF whose only text is drawn with a CID-keyed font that uses the
    ///     predefined CMap <c>UniJIS-UCS2-H</c> and carries no ToUnicode map.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>
    ///     The predefined-CMap case: the font is a <c>Type0</c> font over a <c>CIDFontType0</c>
    ///     descendant of the Adobe-Japan1 character collection, with no embedded program and no
    ///     <c>/ToUnicode</c>, and the content shows the UCS-2 codes of <see cref="CjkText"/>. Only the
    ///     predefined CMap (code to CID) and the collection's CID to Unicode map can turn those codes
    ///     into text, and both come from PdfKit.CJK. A line of Helvetica text precedes it so the page
    ///     is an ordinary text page.
    /// </remarks>
    public static byte[] WithCjkPredefinedCMapText()
    {
        using var document = NewDocument("DocDown CJK Text");
        var page = document.AddPage(PdfPageSize.A4);

        var helvetica = document.AddObject(new PdfDictionary
        {
            ["Type"] = PdfName.Of("Font"),
            ["Subtype"] = PdfName.Of("Type1"),
            ["BaseFont"] = PdfName.Of("Helvetica")
        });
        var descriptor = document.AddObject(new PdfDictionary
        {
            ["Type"] = PdfName.Of("FontDescriptor"),
            ["FontName"] = PdfName.Of("KozMinPr6N-Regular"),
            ["Flags"] = new PdfInteger(4),
            ["FontBBox"] = new PdfArray([new PdfInteger(0), new PdfInteger(-120), new PdfInteger(1000), new PdfInteger(880)]),
            ["ItalicAngle"] = new PdfInteger(0),
            ["Ascent"] = new PdfInteger(880),
            ["Descent"] = new PdfInteger(-120),
            ["CapHeight"] = new PdfInteger(740),
            ["StemV"] = new PdfInteger(80)
        });
        var descendant = document.AddObject(new PdfDictionary
        {
            ["Type"] = PdfName.Of("Font"),
            ["Subtype"] = PdfName.Of("CIDFontType0"),
            ["BaseFont"] = PdfName.Of("KozMinPr6N-Regular"),
            ["CIDSystemInfo"] = new PdfDictionary
            {
                ["Registry"] = PdfString.FromText("Adobe"),
                ["Ordering"] = PdfString.FromText("Japan1"),
                ["Supplement"] = new PdfInteger(6)
            },
            ["FontDescriptor"] = descriptor,
            ["DW"] = new PdfInteger(1000)
        });
        var cjkFont = document.AddObject(new PdfDictionary
        {
            ["Type"] = PdfName.Of("Font"),
            ["Subtype"] = PdfName.Of("Type0"),
            ["BaseFont"] = PdfName.Of("KozMinPr6N-Regular"),
            ["Encoding"] = PdfName.Of("UniJIS-UCS2-H"),
            ["DescendantFonts"] = new PdfArray([descendant])
        });
        page.Resources["Font"] = new PdfDictionary { ["F1"] = helvetica, ["F2"] = cjkFont };

        var codes = string.Concat(CjkText.Select(character => ((int)character).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)));
        page.SetContent(Encoding.ASCII.GetBytes(
            "BT /F1 12 Tf 40 700 Td (A line of Latin text above the Japanese.) Tj ET\n"
            + $"BT /F2 12 Tf 40 650 Td <{codes}> Tj ET\n"));
        return document.ToArray();
    }

    /// <summary>The word <see cref="WithWhiteOnWhiteText"/> paints white inside a visible line.</summary>
    public const string WhiteWordInLine = "Whitewashed";

    /// <summary>The line <see cref="WithWhiteOnWhiteText"/> paints entirely white.</summary>
    public const string WhiteLine = "Concealed paragraph about salaries";

    /// <summary>The line <see cref="WithClippedText"/> draws outside the clipping path.</summary>
    public const string ClippedLine = "Clipped sentence about bonuses outside the visible area";

    /// <summary>The line <see cref="WithHiddenLayerText"/> draws in an optional-content layer that is off.</summary>
    public const string HiddenLayerLine = "Draft remark about budgets lives in a switched off layer";

    /// <summary>The first line of the OCR layer <see cref="WithOcrLayer"/> draws invisibly over its scan.</summary>
    public const string OcrLayerLine = "Recognized invoice number 4711 for Acme";

    /// <summary>The 8x8 opaque PNG the image fixtures embed.</summary>
    private const string PngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAAF0lEQVR4nGNkYGhQYGDARCwgAhsYnBIAaG8CXsbfrCgAAAAASUVORK5CYII=";

    /// <summary>
    ///     Builds a one-page PDF with a white word inside a visible line, a line painted entirely
    ///     white, and a closing visible line.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>
    ///     The white-on-white case: nothing is painted behind the text, so white text is the color
    ///     of the page and PdfKit marks it hidden for that reason. The white word shares its line
    ///     (and so its block) with visible words, which is why hidden text must be left out word by
    ///     word rather than block by block.
    /// </remarks>
    public static byte[] WithWhiteOnWhiteText() => Build("DocDown White Text", content =>
    {
        content.BeginText().SetFont(PdfStandardFont.Helvetica, 12).MoveText(40, 700)
            .ShowText("Visible words before ")
            .SetFillColor(PdfColor.White).ShowText(WhiteWordInLine)
            .SetFillColor(PdfColor.Black).ShowText(" and visible words after.")
            .EndText();
        content.BeginText().SetFont(PdfStandardFont.Helvetica, 12).MoveText(40, 640)
            .SetFillColor(PdfColor.White).ShowText(WhiteLine).SetFillColor(PdfColor.Black)
            .EndText();
        ShowText(content, "The closing line is visible.", 12, 40, 580);
    });

    /// <summary>
    ///     Builds a one-page PDF with a visible line and a line drawn outside the clipping path.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>The clipped-text case: the clip is a 10-point square at the page corner, so the line shows nowhere.</remarks>
    public static byte[] WithClippedText() => Build("DocDown Clipped Text", content =>
    {
        ShowText(content, "The quick brown fox jumps over the lazy dog.", 12, 40, 700);
        content.SaveState().Rectangle(0, 0, 10, 10).Clip().EndPath();
        ShowText(content, ClippedLine, 12, 40, 500);
        content.RestoreState();
    });

    /// <summary>
    ///     Builds a one-page PDF shaped like a scanned page with an OCR text layer: a full-page image
    ///     with lines of text drawn invisibly over it.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>
    ///     Every letter is drawn in text rendering mode 3, so PdfKit classifies the page as an OCR
    ///     layer; that invisible text is the page's only text and must be kept.
    /// </remarks>
    public static byte[] WithOcrLayer() => Build("DocDown Ocr Layer", content =>
    {
        content.DrawImage(PdfImage.FromPng(PngBytes()), 20, 20, 555, 800);
        string[] lines = [OcrLayerLine, "Total amount due 120 euros", "Payable within thirty days"];
        for (var index = 0; index < lines.Length; index++)
        {
            content.BeginText().SetFont(PdfStandardFont.Helvetica, 12)
                .SetTextRenderingMode(PdfTextRenderingMode.Invisible)
                .MoveText(60, 700 - (index * 20)).ShowText(lines[index]).EndText();
        }
    });

    /// <summary>
    ///     Builds a one-page PDF with a visible line and a line inside an optional-content layer
    ///     that is off.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>
    ///     The hidden-layer case: the catalog declares one optional-content group whose default
    ///     state is off, and the second line is drawn inside <c>/OC /OC1 BDC … EMC</c>.
    /// </remarks>
    public static byte[] WithHiddenLayerText()
    {
        using var document = NewDocument("DocDown Hidden Layer");
        var page = document.AddPage(PdfPageSize.A4);
        var group = document.AddObject(new PdfDictionary
        {
            ["Type"] = PdfName.Of("OCG"),
            ["Name"] = PdfString.FromText("Draft notes")
        });
        document.Catalog["OCProperties"] = new PdfDictionary
        {
            ["OCGs"] = new PdfArray([group]),
            ["D"] = new PdfDictionary
            {
                ["ON"] = new PdfArray([]),
                ["OFF"] = new PdfArray([group])
            }
        };
        page.Resources["Font"] = new PdfDictionary { ["F1"] = Helvetica(document) };
        page.Resources["Properties"] = new PdfDictionary { ["OC1"] = group };
        page.SetContent(Encoding.ASCII.GetBytes(
            "BT /F1 12 Tf 40 700 Td (The quick brown fox jumps over the lazy dog.) Tj ET\n"
            + $"/OC /OC1 BDC BT /F1 12 Tf 40 640 Td ({HiddenLayerLine}) Tj ET EMC\n"));
        return document.ToArray();
    }

    /// <summary>
    ///     Gets the PNG the image fixtures embed.
    /// </summary>
    /// <returns>A fresh copy of the PNG bytes.</returns>
    /// <remarks>Pure apart from the allocation.</remarks>
    public static byte[] PngBytes() => Convert.FromBase64String(PngBase64);

    /// <summary>
    ///     Adds a plain Helvetica font.
    /// </summary>
    /// <param name="document">The document to add the font to.</param>
    /// <returns>The reference of the font dictionary.</returns>
    /// <remarks>Side effect: adds the font object.</remarks>
    private static PdfReference Helvetica(PdfDocument document) => document.AddObject(new PdfDictionary
    {
        ["Type"] = PdfName.Of("Font"),
        ["Subtype"] = PdfName.Of("Type1"),
        ["BaseFont"] = PdfName.Of("Helvetica"),
        ["Encoding"] = PdfName.Of("WinAnsiEncoding")
    });

    /// <summary>
    ///     Builds a one-page A4 document with fixed metadata from a content-drawing callback.
    /// </summary>
    /// <param name="title">The document title to record.</param>
    /// <param name="draw">Draws the page content; the content stream is finished after it returns.</param>
    /// <returns>The bytes of the built document.</returns>
    /// <remarks>Shared by the single-page fixtures so each one states only what it draws.</remarks>
    private static byte[] Build(string title, Action<PdfContentBuilder> draw)
    {
        using var document = NewDocument(title);
        var content = document.AddPage(PdfPageSize.A4).BeginContent();
        draw(content);
        content.Finish();
        return document.ToArray();
    }

    /// <summary>
    ///     Draws one line of Helvetica text.
    /// </summary>
    /// <param name="content">The content stream to draw into.</param>
    /// <param name="text">The text to draw.</param>
    /// <param name="size">The font size in points.</param>
    /// <param name="x">The x coordinate of the baseline start, in points.</param>
    /// <param name="y">The y coordinate of the baseline, in points.</param>
    /// <remarks>Uses a standard-14 font so no font program is embedded. Side effect: draws.</remarks>
    private static void ShowText(PdfContentBuilder content, string text, double size, double x, double y) =>
        content.BeginText().SetFont(PdfStandardFont.Helvetica, size).MoveText(x, y).ShowText(text).EndText();

    /// <summary>
    ///     Creates a new document with fixed metadata.
    /// </summary>
    /// <param name="title">The document title to record.</param>
    /// <returns>The new document; the caller disposes it.</returns>
    /// <remarks>Fixed metadata keeps the bytes of every fixture the same on every run.</remarks>
    private static PdfDocument NewDocument(string title)
    {
        var document = PdfDocument.Create();
        document.Info.Title = title;
        document.Info.Author = "DocDown Test Suite";
        return document;
    }
}
