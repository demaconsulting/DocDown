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
