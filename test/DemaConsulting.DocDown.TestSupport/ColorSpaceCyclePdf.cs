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
///         which is the shape of the file that once made a rasterizer exhaust the stack. Further shapes
///         put a cycle in each context a page can reach a color space through (forms, patterns, shadings,
///         soft-mask groups, Type 3 fonts, the page group, an image's soft mask), make names refer to one
///         another in a loop, and build chains whose tail is reached first, against a legal five-step chain.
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
    ///     Builds a one-page PDF with an indexed color space whose base is itself, placed in the given context.
    /// </summary>
    /// <param name="context">Where the page reaches the cyclic space.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     The cyclic space is always object 5, <c>[/Indexed 5 0 R 1 &lt;…&gt;]</c>; the page's content uses
    ///     the context (a form drawn with <c>Do</c>, a pattern selected with <c>scn</c>, a shading painted
    ///     with <c>sh</c>, a graphics state set with <c>gs</c>, Type 3 text shown with <c>Tj</c>, an image
    ///     drawn with <c>Do</c>), so the guard must reach the cycle through that context alone.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">Thrown for a value that is not a defined context.</exception>
    public static byte[] CycleInContext(ColorSpaceCycleContext context)
    {
        var cycle = ($"5 0 obj\n[/Indexed 5 0 R 1 {Palette}]\nendobj\n", (byte[]?)null);
        var fill = "0 0 50 50 re f\n"u8.ToArray();
        var fillInCycle = "/CS0 cs 1 sc 0 0 50 50 re f\n"u8.ToArray();
        const string CycleResources = "/Resources << /ColorSpace << /CS0 5 0 R >> >> ";
        const string Function = "<< /FunctionType 2 /Domain [0 1] /C0 [0] /C1 [1] /N 1 >>";
        const string AxialShading = "<< /ShadingType 2 /ColorSpace 5 0 R /Coords [0 0 100 0] /Function " + Function + " >>";
        return context switch
        {
            ColorSpaceCycleContext.FormResources => ResourcePage(
                string.Empty,
                "/XObject << /Fm1 6 0 R >>",
                "/Fm1 Do\n",
                cycle,
                (StreamHeader(6, "/Type /XObject /Subtype /Form /BBox [0 0 100 100] " + CycleResources, fillInCycle.Length), fillInCycle)),

            ColorSpaceCycleContext.FormGroup => ResourcePage(
                string.Empty,
                "/XObject << /Fm1 6 0 R >>",
                "/Fm1 Do\n",
                cycle,
                (StreamHeader(6, "/Type /XObject /Subtype /Form /BBox [0 0 100 100] /Group << /S /Transparency /CS 5 0 R >> /Resources << >> ", fill.Length), fill)),

            ColorSpaceCycleContext.TilingPatternResources => ResourcePage(
                string.Empty,
                "/Pattern << /P0 6 0 R >>",
                "/Pattern cs /P0 scn 0 0 100 100 re f\n",
                cycle,
                (StreamHeader(
                    6,
                    "/Type /Pattern /PatternType 1 /PaintType 1 /TilingType 1 /BBox [0 0 50 50] /XStep 50 /YStep 50 " + CycleResources,
                    fillInCycle.Length), fillInCycle)),

            ColorSpaceCycleContext.PatternUnderlyingSpace => ResourcePage(
                string.Empty,
                "/ColorSpace << /CS0 [/Pattern 5 0 R] >> /Pattern << /P0 6 0 R >>",
                "/CS0 cs 1 /P0 scn 0 0 100 100 re f\n",
                cycle,
                (StreamHeader(
                    6,
                    "/Type /Pattern /PatternType 1 /PaintType 2 /TilingType 1 /BBox [0 0 50 50] /XStep 50 /YStep 50 /Resources << >> ",
                    fill.Length), fill)),

            ColorSpaceCycleContext.ShadingPattern => ResourcePage(
                string.Empty,
                "/Pattern << /P0 << /Type /Pattern /PatternType 2 /Shading " + AxialShading + " >> >>",
                "/Pattern cs /P0 scn 0 0 100 100 re f\n",
                cycle),

            ColorSpaceCycleContext.Shading => ResourcePage(
                string.Empty,
                "/Shading << /Sh0 " + AxialShading + " >>",
                "/Sh0 sh\n",
                cycle),

            ColorSpaceCycleContext.SoftMaskGroup => ResourcePage(
                string.Empty,
                "/ExtGState << /GS0 << /SMask << /S /Luminosity /G 6 0 R >> >> >>",
                "/GS0 gs 0 0 100 100 re f\n",
                cycle,
                (StreamHeader(6, "/Type /XObject /Subtype /Form /BBox [0 0 100 100] /Group << /S /Transparency /CS 5 0 R >> /Resources << >> ", fill.Length), fill)),

            ColorSpaceCycleContext.Type3FontResources => Type3FontPage(cycle, CycleResources),

            ColorSpaceCycleContext.PageGroup => ResourcePage(
                "/Group << /S /Transparency /CS 5 0 R >> ",
                string.Empty,
                "0 0 100 100 re f\n",
                cycle),

            ColorSpaceCycleContext.ImageSoftMask => ResourcePage(
                string.Empty,
                "/XObject << /Im1 6 0 R >>",
                "q 100 0 0 100 30 400 cm /Im1 Do Q\n",
                cycle,
                (StreamHeader(6, ImageEntries + "/Type /XObject /Subtype /Image /ColorSpace /DeviceGray /SMask 7 0 R ", Samples.Length), Samples),
                (StreamHeader(7, ImageEntries + "/Type /XObject /Subtype /Image /ColorSpace 5 0 R ", Samples.Length), Samples)),

            _ => throw new ArgumentOutOfRangeException(nameof(context), context, "Not a defined color-space cycle context.")
        };
    }

    /// <summary>
    ///     Builds a one-page PDF whose page fills in a named color space whose names refer to one another in a loop.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     The page's <c>/ColorSpace</c> resources are <c>&lt;&lt; /A /B /B /A &gt;&gt;</c>: no array and no
    ///     object reference is involved, only names, and the content selects <c>/A</c>.
    /// </remarks>
    public static byte[] NameLoopPage() =>
        ResourcePage(string.Empty, "/ColorSpace << /A /B /B /A >>", "/A cs 1 sc 0 0 50 50 re f\n");

    /// <summary>
    ///     Builds a one-page PDF whose resources name an indexed chain of the given length, its tail first.
    /// </summary>
    /// <param name="links">The number of indexed spaces in the chain, each the base of the one before; at least 1.</param>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     <para>
    ///         Link <c>i</c> is object <c>5 + i</c>, <c>[/Indexed (link i + 1) 1 &lt;…&gt;]</c>; the last link's
    ///         base is DeviceRGB. The page's <c>/ColorSpace</c> dictionary names every seventh link counting
    ///         back from the last (link <c>links − 7</c>, then <c>links − 14</c>, and so on), and finally
    ///         the head, in that order, so the tail of the chain is walked before the links above it.
    ///     </para>
    ///     <para>
    ///         Each named part on its own takes at most seven steps below what was walked before; only a check
    ///         that measures the whole chain through what it already walked refuses it. The page draws a
    ///         plain rectangle and never uses the spaces.
    ///     </para>
    /// </remarks>
    public static byte[] TailFirstChainPage(int links)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(links, 1);

        var chain = new List<(string Header, byte[]? Stream)>(links);
        for (var link = 0; link < links; link++)
        {
            chain.Add((IndexedLink(5 + link, link == links - 1 ? null : 6 + link), null));
        }

        var names = new StringBuilder("/ColorSpace << ");
        for (var link = links - 7; link > 0; link -= 7)
        {
            names.Append(CultureInfo.InvariantCulture, $"/C{link} {5 + link} 0 R ");
        }

        names.Append("/C0 5 0 R >>");
        return ResourcePage(string.Empty, names.ToString(), "0 0 50 50 re f\n", [.. chain]);
    }

    /// <summary>
    ///     Builds a one-page PDF drawing one image whose own color space is the last eight links of a
    ///     fifteen-link indexed chain and whose soft mask's color space is the whole chain.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     Link <c>i</c> (0 to 14) is object <c>6 + i</c>, ending in DeviceRGB. The image (object 4) uses link 7,
    ///     which takes exactly eight steps and so is within the limit; its soft mask (object 21) uses link 0,
    ///     which takes fifteen. The image's own color space is checked first, so the soft mask's chain reaches
    ///     a tail the check has already walked.
    /// </remarks>
    public static byte[] SoftMaskSpanningChainImage()
    {
        const int Links = 15;
        var objects = new List<(string Header, byte[]? Stream)>();
        for (var link = 0; link < Links; link++)
        {
            objects.Add((IndexedLink(6 + link, link == Links - 1 ? null : 7 + link), null));
        }

        objects.Add((StreamHeader(6 + Links, ImageEntries + "/Type /XObject /Subtype /Image /ColorSpace 6 0 R ", Samples.Length), Samples));
        return SingleImagePage("13 0 R /SMask 21 0 R", [.. objects]);
    }

    /// <summary>
    ///     Builds a one-page PDF whose resources name a legal five-step color-space chain.
    /// </summary>
    /// <returns>The document bytes.</returns>
    /// <remarks>
    ///     <c>/CS0</c> is a pattern space (step 1) whose underlying space is a DeviceN space (step 2) whose
    ///     <c>/Colorants</c> entry is a separation space (step 3) whose alternate is an ICC-based space (step 4)
    ///     whose <c>/Alternate</c> is a CalRGB space (step 5). This is the deepest shape real documents use, within
    ///     the limit of eight. The page draws a plain rectangle.
    /// </remarks>
    public static byte[] FiveStepChainPage() =>
        ResourcePage(
            string.Empty,
            "/ColorSpace << /CS0 5 0 R >>",
            "0 0 50 50 re f\n",
            ("5 0 obj\n[/Pattern 6 0 R]\nendobj\n", null),
            ("6 0 obj\n[/DeviceN [/Spot] /DeviceGray 7 0 R << /Colorants << /Spot 8 0 R >> >>]\nendobj\n", null),
            ("7 0 obj\n<< /FunctionType 2 /Domain [0 1] /C0 [1] /C1 [0] /N 1 >>\nendobj\n", null),
            ("8 0 obj\n[/Separation /Spot 9 0 R 12 0 R]\nendobj\n", null),
            ("9 0 obj\n[/ICCBased 10 0 R]\nendobj\n", null),
            ("10 0 obj\n<< /N 3 /Alternate 11 0 R /Length 4 >>\nstream\n", [0, 0, 0, 0]),
            ("11 0 obj\n[/CalRGB << /WhitePoint [0.9505 1 1.089] >>]\nendobj\n", null),
            ("12 0 obj\n<< /FunctionType 2 /Domain [0 1] /C0 [1 1 1] /C1 [0 0 0] /N 1 >>\nendobj\n", null));

    /// <summary>
    ///     Formats one indexed color space object whose base is the next link, or DeviceRGB for the last link.
    /// </summary>
    /// <param name="number">The object number.</param>
    /// <param name="next">The next link's object number, or null for the last link.</param>
    /// <returns>The object text.</returns>
    private static string IndexedLink(int number, int? next) =>
        next is { } following
            ? string.Create(CultureInfo.InvariantCulture, $"{number} 0 obj\n[/Indexed {following} 0 R 1 {Palette}]\nendobj\n")
            : string.Create(CultureInfo.InvariantCulture, $"{number} 0 obj\n[/Indexed /DeviceRGB 1 {Palette}]\nendobj\n");

    /// <summary>
    ///     Assembles the Type 3 font context: a page showing one glyph whose procedure fills in the cyclic space.
    /// </summary>
    /// <param name="cycle">The cyclic space, object 5.</param>
    /// <param name="fontResources">The font's <c>/Resources</c> entry, naming the cyclic space as <c>/CS0</c>.</param>
    /// <returns>The document bytes.</returns>
    private static byte[] Type3FontPage((string Header, byte[]? Stream) cycle, string fontResources)
    {
        var glyph = "1000 0 d0 /CS0 cs 1 sc 0 0 1000 1000 re f\n"u8.ToArray();
        return ResourcePage(
            string.Empty,
            "/Font << /F1 6 0 R >>",
            "BT /F1 12 Tf 72 72 Td (a) Tj ET\n",
            cycle,
            ("6 0 obj\n<< /Type /Font /Subtype /Type3 /FontBBox [0 0 1000 1000] /FontMatrix [0.001 0 0 0.001 0 0] "
             + "/CharProcs << /a 7 0 R >> /Encoding << /Type /Encoding /Differences [97 /a] >> "
             + "/FirstChar 97 /LastChar 97 /Widths [1000] " + fontResources + ">>\nendobj\n", null),
            (StreamHeader(7, string.Empty, glyph.Length), glyph));
    }

    /// <summary>
    ///     Assembles a one-page PDF with the given page entries, resources, and content.
    /// </summary>
    /// <param name="pageEntries">Extra page dictionary entries, as PDF syntax with a trailing space; may be empty.</param>
    /// <param name="resources">The entries of the page's <c>/Resources</c> dictionary, as PDF syntax; may be empty.</param>
    /// <param name="content">The page's content stream, as PDF syntax.</param>
    /// <param name="extraObjects">The objects the page refers to, numbered from 5 in order.</param>
    /// <returns>The document bytes.</returns>
    private static byte[] ResourcePage(string pageEntries, string resources, string content, params (string Header, byte[]? Stream)[] extraObjects)
    {
        var contentBytes = Encoding.ASCII.GetBytes(content);
        var body = new List<(string Header, byte[]? Stream)>
        {
            ("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n", null),
            ("2 0 obj\n<< /Type /Pages /Kids [3 0 R] /Count 1 >>\nendobj\n", null),
            ("3 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R "
             + pageEntries + "/Resources << " + resources + " >> >>\nendobj\n", null),
            (StreamHeader(4, string.Empty, contentBytes.Length), contentBytes)
        };
        body.AddRange(extraObjects);
        return Assemble(body);
    }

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
