using System.Globalization;
using System.Text;

namespace DemaConsulting.DocDown.TestSupport;

/// <summary>
///     Builds PDF documents whose color spaces refer to themselves or nest deeply, assembled byte by
///     byte, for the color-space guard's extraction, rendering, and command-line tests.
/// </summary>
/// <remarks>
///     <para>
///         PDF writers refuse to produce these shapes, so each document is assembled from raw object
///         text with its cross-reference offsets computed from the bytes written. The shapes are those
///         of real crafted files: an ICC-based space whose alternate is the ICC-based space itself, an
///         indexed space whose base is itself, a chain of indexed spaces one level deeper than the
///         guard's limit, and a page whose fill color space (selected by <c>cs</c>) is self-referencing,
///         which is the shape of the file that once made a rasterizer exhaust the stack.
///     </para>
///     <para>
///         Shared by three test projects so the shapes stay identical across the extraction, rendering,
///         and tool levels. All members are static, pure apart from allocation, and safe for concurrent use.
///     </para>
/// </remarks>
public static class ColorSpaceCyclePdf
{
    /// <summary>The number of nested indexed color spaces in <see cref="DeeplyNestedColorSpaceImage"/>: one more than the guard's limit.</summary>
    public const int DeepNestingLevels = 9;

    /// <summary>The text drawn on the ordinary page of the multi-page documents.</summary>
    public const string OrdinaryPageText = "Ordinary page after the color space cycles";

    /// <summary>The 2-by-2, 8-bit, one-component sample data of every fixture image: palette indexes 0 and 1.</summary>
    private static readonly byte[] Samples = [0, 1, 1, 0];

    /// <summary>The image dictionary entries shared by every fixture image, before its color space.</summary>
    private const string ImageEntries = "/Width 2 /Height 2 /BitsPerComponent 8 ";

    /// <summary>A two-entry RGB palette, black then white, as a PDF hexadecimal string.</summary>
    private const string Palette = "<000000FFFFFF>";

    /// <summary>
    ///     Builds a one-page PDF drawing one image whose ICC-based color space names itself as its alternate.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Object 6 is <c>[/ICCBased 7 0 R]</c>; object 7, the profile stream, has <c>/Alternate 6 0 R</c>.</remarks>
    public static byte[] SelfReferencingIccAlternateImage() =>
        SingleImagePage(
            "6 0 R",
            ("6 0 obj\n[/ICCBased 7 0 R]\nendobj\n", null),
            ("7 0 obj\n<< /N 1 /Alternate 6 0 R /Length 4 >>\nstream\n", [0, 0, 0, 0]));

    /// <summary>
    ///     Builds a one-page PDF drawing one image whose indexed color space names itself as its base.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Object 6 is <c>[/Indexed 6 0 R 1 &lt;…&gt;]</c>.</remarks>
    public static byte[] SelfReferencingIndexedBaseImage() =>
        SingleImagePage("6 0 R", ($"6 0 obj\n[/Indexed 6 0 R 1 {Palette}]\nendobj\n", null));

    /// <summary>
    ///     Builds a one-page PDF drawing one image whose color space is a chain of
    ///     <see cref="DeepNestingLevels"/> indexed spaces, each the base of the one before, ending in DeviceRGB.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>The chain has no cycle; it is only one level deeper than the guard allows.</remarks>
    public static byte[] DeeplyNestedColorSpaceImage()
    {
        var chain = new List<(string Header, byte[]? Stream)>();
        for (var level = 0; level < DeepNestingLevels; level++)
        {
            var number = 6 + level;
            var baseSpace = level == DeepNestingLevels - 1
                ? "/DeviceRGB"
                : string.Create(CultureInfo.InvariantCulture, $"{number + 1} 0 R");
            chain.Add((string.Create(CultureInfo.InvariantCulture, $"{number} 0 obj\n[/Indexed {baseSpace} 1 {Palette}]\nendobj\n"), null));
        }

        return SingleImagePage("6 0 R", [.. chain]);
    }

    /// <summary>
    ///     Builds a one-page PDF drawing one image whose indexed color space has an ICC-based base with a DeviceRGB alternate.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     A legal three-level chain (indexed, then ICC-based, then DeviceRGB), the control that the guard
    ///     does not refuse ordinary nesting.
    /// </remarks>
    public static byte[] IndexedOverIccImage() =>
        SingleImagePage(
            "6 0 R",
            ($"6 0 obj\n[/Indexed 7 0 R 1 {Palette}]\nendobj\n", null),
            ("7 0 obj\n[/ICCBased 8 0 R]\nendobj\n", null),
            ("8 0 obj\n<< /N 3 /Alternate /DeviceRGB /Length 4 >>\nstream\n", [0, 0, 0, 0]));

    /// <summary>
    ///     Builds a two-page PDF: page 1 draws an image with a self-referencing ICC alternate and an image
    ///     with a self-referencing indexed base; page 2 is ordinary text.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>Lets a test prove both images are refused and the ordinary page is still produced.</remarks>
    public static byte[] SelfReferencingColorSpaces()
    {
        var content = "q 100 0 0 100 30 400 cm /Im1 Do Q q 100 0 0 100 230 400 cm /Im2 Do Q\n"u8.ToArray();
        var text = Encoding.ASCII.GetBytes($"BT /F1 18 Tf 72 700 Td ({OrdinaryPageText}) Tj ET\n");
        return Assemble(
        [
            ("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n", null),
            ("2 0 obj\n<< /Type /Pages /Kids [3 0 R 10 0 R] /Count 2 >>\nendobj\n", null),
            ("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R "
             + "/Resources << /XObject << /Im1 5 0 R /Im2 6 0 R >> >> >>\nendobj\n", null),
            (StreamHeader(4, string.Empty, content.Length), content),
            (StreamHeader(5, ImageEntries + "/Type /XObject /Subtype /Image /ColorSpace 7 0 R ", Samples.Length), Samples),
            (StreamHeader(6, ImageEntries + "/Type /XObject /Subtype /Image /ColorSpace 9 0 R ", Samples.Length), Samples),
            ("7 0 obj\n[/ICCBased 8 0 R]\nendobj\n", null),
            ("8 0 obj\n<< /N 1 /Alternate 7 0 R /Length 4 >>\nstream\n", [0, 0, 0, 0]),
            ($"9 0 obj\n[/Indexed 9 0 R 1 {Palette}]\nendobj\n", null),
            ("10 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 11 0 R "
             + "/Resources << /Font << /F1 12 0 R >> >> >>\nendobj\n", null),
            (StreamHeader(11, string.Empty, text.Length), text),
            ("12 0 obj\n<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>\nendobj\n", null)
        ]);
    }

    /// <summary>
    ///     Builds a one-page PDF whose page fills a rectangle in a named ICC-based color space whose alternate is itself.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     The page selects <c>/CS0</c> with <c>cs</c> and fills with it; no image is involved, so only a
    ///     check of the page's resources can find the cycle.
    /// </remarks>
    public static byte[] PageColorSpaceSelfReferencingIcc() =>
        FillPage(("6 0 obj\n[/ICCBased 7 0 R]\nendobj\n", null), ("7 0 obj\n<< /N 1 /Alternate 6 0 R /Length 4 >>\nstream\n", [0, 0, 0, 0]));

    /// <summary>
    ///     Builds a one-page PDF whose page fills a rectangle in a named indexed color space whose base is itself.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>As <see cref="PageColorSpaceSelfReferencingIcc"/>, with <c>[/Indexed 6 0 R 1 &lt;…&gt;]</c>.</remarks>
    public static byte[] PageColorSpaceSelfReferencingIndexed() =>
        FillPage(($"6 0 obj\n[/Indexed 6 0 R 1 {Palette}]\nendobj\n", null));

    /// <summary>
    ///     Assembles a one-page PDF drawing one 2-by-2 image with the given color space.
    /// </summary>
    /// <param name="colorSpace">The image's <c>/ColorSpace</c> value, as PDF syntax.</param>
    /// <param name="extraObjects">The objects the color space refers to, numbered from 6 in order.</param>
    /// <returns>The document bytes.</returns>
    private static byte[] SingleImagePage(string colorSpace, params (string Header, byte[]? Stream)[] extraObjects)
    {
        var content = "q 100 0 0 100 30 400 cm /Im1 Do Q\n"u8.ToArray();
        var body = new List<(string Header, byte[]? Stream)>
        {
            ("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n", null),
            ("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n", null),
            ("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 5 0 R "
             + "/Resources << /XObject << /Im1 4 0 R >> >> >>\nendobj\n", null),
            (StreamHeader(4, $"{ImageEntries}/Type /XObject /Subtype /Image /ColorSpace {colorSpace} ", Samples.Length), Samples),
            (StreamHeader(5, string.Empty, content.Length), content)
        };
        body.AddRange(extraObjects);
        return Assemble(body);
    }

    /// <summary>
    ///     Assembles a one-page PDF that fills a rectangle in the color space named <c>/CS0</c>, object 6.
    /// </summary>
    /// <param name="extraObjects">The color space (object 6) and the objects it refers to, numbered from 6 in order.</param>
    /// <returns>The document bytes.</returns>
    private static byte[] FillPage(params (string Header, byte[]? Stream)[] extraObjects)
    {
        var content = "/CS0 cs 1 sc 72 72 200 200 re f\n"u8.ToArray();
        var body = new List<(string Header, byte[]? Stream)>
        {
            ("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n", null),
            ("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n", null),
            ("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R "
             + "/Resources << /ColorSpace << /CS0 6 0 R >> >> >>\nendobj\n", null),
            (StreamHeader(4, string.Empty, content.Length), content),
            ("5 0 obj\nnull\nendobj\n", null)
        };
        body.AddRange(extraObjects);
        return Assemble(body);
    }

    /// <summary>
    ///     Formats the header of a stream object, up to and including the <c>stream</c> keyword.
    /// </summary>
    /// <param name="number">The object number.</param>
    /// <param name="entries">Dictionary entries before <c>/Length</c>, as PDF syntax with a trailing space; may be empty.</param>
    /// <param name="length">The stream's length in bytes.</param>
    /// <returns>The header text.</returns>
    private static string StreamHeader(int number, string entries, int length) =>
        string.Create(CultureInfo.InvariantCulture, $"{number} 0 obj\n<< {entries}/Length {length} >>\nstream\n");

    /// <summary>
    ///     Assembles a PDF from pre-formatted objects, computing the cross-reference offsets.
    /// </summary>
    /// <param name="body">Each object's header text and optional stream payload, in object-number order from 1.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>Offsets come from the bytes actually written, so editing an object never invalidates the table.</remarks>
    private static byte[] Assemble(IReadOnlyList<(string Header, byte[]? Stream)> body)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.ASCII.GetBytes("%PDF-1.7\n"));

        var offsets = new int[body.Count];
        for (var index = 0; index < body.Count; index++)
        {
            offsets[index] = bytes.Count;
            bytes.AddRange(Encoding.ASCII.GetBytes(body[index].Header));
            if (body[index].Stream is { } payload)
            {
                bytes.AddRange(payload);
                bytes.AddRange(Encoding.ASCII.GetBytes("\nendstream\nendobj\n"));
            }
        }

        var startXref = bytes.Count;
        var trailer = new StringBuilder();
        trailer.Append("xref\n0 ").Append(body.Count + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets)
        {
            trailer.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        trailer.Append("trailer\n<< /Size ").Append(body.Count + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(startXref.ToString(CultureInfo.InvariantCulture)).Append("\n%%EOF\n");
        bytes.AddRange(Encoding.ASCII.GetBytes(trailer.ToString()));
        return [.. bytes];
    }
}
