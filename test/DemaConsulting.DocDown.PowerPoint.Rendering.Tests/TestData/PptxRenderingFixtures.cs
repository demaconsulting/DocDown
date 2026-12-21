using System.IO.Compression;
using System.Text;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.PowerPoint.Rendering;
using DocumentFormat.OpenXml.Packaging;
using D = DocumentFormat.OpenXml.Drawing;
using P = DocumentFormat.OpenXml.Presentation;

namespace DemaConsulting.DocDown.PowerPoint.Rendering.Tests.TestData;

/// <summary>
///     Supplies every PowerPoint presentation the rendering test suite needs.
/// </summary>
/// <remarks>
///     <para>
///         Unlike the PDF rendering suite — which synthesizes every fixture at test time through
///         PdfKit's writer — this suite reads the same real, embedded <c>probe.pptx</c> the
///         production backend's own self-test reads. CanvasNet.Pptx renders the full theme, layout,
///         and master inheritance chain a genuine deck carries, and a deck a test synthesized with
///         only the handful of parts the Open XML reader needs would prove only that the rasterizer
///         agrees with a hand-built document, not that it renders what PowerPoint actually produces.
///         No second binary is committed for this: the bytes are read from the production
///         assembly's own embedded resource through <see cref="SelfTestProbe"/>.
///     </para>
///     <para>
///         The probe carries two slides, each with a title and body text and no speaker notes.
///         <see cref="ProbeWithGraphicsSlides"/> appends to that real deck — so the added slides still
///         inherit its genuine theme, master, and layout — three slides carrying the graphics a
///         rendered slide must show: scalable vector pictures and a native chart. All members are
///         static and pure apart from their allocations, and are safe for concurrent use.
///     </para>
/// </remarks>
public static class PptxRenderingFixtures
{
    /// <summary>The zero-based index of the slide whose picture carries an SVG and a PNG fallback.</summary>
    public const int SvgWithFallbackSlideIndex = 2;

    /// <summary>The zero-based index of the slide whose picture carries only an SVG.</summary>
    public const int SvgOnlySlideIndex = 3;

    /// <summary>The zero-based index of the slide carrying a native column chart.</summary>
    public const int ChartSlideIndex = 4;

    /// <summary>The caption text of the slide whose picture carries an SVG and a PNG fallback.</summary>
    public const string SvgWithFallbackCaption = "Office vector picture with raster fallback";

    /// <summary>The caption text of the slide whose picture carries only an SVG.</summary>
    public const string SvgOnlyCaption = "Vector picture without raster fallback";

    /// <summary>The caption text of the slide carrying the chart.</summary>
    public const string ChartCaption = "Quarterly revenue chart";

    /// <summary>The zero-based index of the slide <see cref="ProbeWithUnsupportedPresetGeometry"/> appends.</summary>
    public const int UnsupportedShapeSlideIndex = 2;

    /// <summary>The caption text of the slide carrying a preset geometry the rasterizer does not draw.</summary>
    public const string UnsupportedShapeCaption = "Slide with an unsupported shape";

    /// <summary>The cached values of the chart's one series, in category order.</summary>
    /// <remarks>Strictly increasing, so a rendered chart drawn from them has bars rising left to right.</remarks>
    public static IReadOnlyList<int> ChartValues { get; } = [4, 7, 9];

    /// <summary>The fully qualified embedded resource name of the production package's probe deck.</summary>
    private const string ProbeResourceName = "DemaConsulting.DocDown.PowerPoint.Rendering.Resources.probe.pptx";

    /// <summary>An 8x8 solid red PNG: the raster fallback of the Office-shaped vector picture.</summary>
    /// <remarks>
    ///     Deliberately a different color from the SVG, and red appears nowhere else on the slide, so
    ///     red pixels in a render can only come from this fallback — which must not be drawn when the
    ///     picture's SVG is.
    /// </remarks>
    private const string RedPngBase64 =
        "iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAAEUlEQVR42mP4z8CAFTEMLQkAKP8/wc53yE8AAAAASUVORK5CYII=";

    /// <summary>A square SVG filled solid blue: the vector asset of both vector pictures.</summary>
    /// <remarks>Blue appears nowhere else on those slides, so blue pixels in a render can only come from this SVG.</remarks>
    private const string BlueSquareSvg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"100\" viewBox=\"0 0 100 100\">"
        + "<rect x=\"0\" y=\"0\" width=\"100\" height=\"100\" fill=\"#0000FF\"/></svg>";

    /// <summary>The namespace declarations every added slide part opens with.</summary>
    private const string SlideNamespaces =
        "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" "
        + "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" "
        + "xmlns:p=\"http://schemas.openxmlformats.org/presentationml/2006/main\"";

    /// <summary>
    ///     Loads the bytes of the embedded two-slide probe presentation.
    /// </summary>
    /// <returns>The bytes of the probe presentation.</returns>
    /// <remarks>The anchor fixture for the single-slide render, determinism, and PNG-validity scenarios.</remarks>
    public static byte[] Probe() => SelfTestProbe.Load(typeof(PowerPointPageRenderingExtractor).Assembly, ProbeResourceName);

    /// <summary>
    ///     Builds the probe presentation with three graphics slides appended.
    /// </summary>
    /// <returns>The bytes of the five-slide presentation.</returns>
    /// <remarks>
    ///     <para>
    ///         The added slides reuse the probe's first slide layout and each carry a caption text box:
    ///     </para>
    ///     <list type="bullet">
    ///         <item>
    ///             <description>
    ///                 <see cref="SvgWithFallbackSlideIndex"/>: a picture shaped as PowerPoint writes an
    ///                 inserted SVG — an <c>a:blip</c> naming a red PNG fallback, with the blue SVG in an
    ///                 <c>svgBlip</c> extension.
    ///             </description>
    ///         </item>
    ///         <item>
    ///             <description>
    ///                 <see cref="SvgOnlySlideIndex"/>: a picture whose <c>a:blip</c> names no raster and
    ///                 carries only the blue SVG, so the slide can show it only by drawing the SVG.
    ///             </description>
    ///         </item>
    ///         <item>
    ///             <description>
    ///                 <see cref="ChartSlideIndex"/>: a native clustered column chart whose one series
    ///                 holds the cached values <see cref="ChartValues"/> for three categories.
    ///             </description>
    ///         </item>
    ///     </list>
    ///     <para>
    ///         The parts are written as raw XML, so the exact markup each case depends on is stated here
    ///         verbatim. Pure apart from the allocations.
    ///     </para>
    /// </remarks>
    public static byte[] ProbeWithGraphicsSlides()
    {
        using var stream = new MemoryStream();
        stream.Write(Probe());
        using (var document = PresentationDocument.Open(stream, isEditable: true))
        {
            var presentationPart = document.PresentationPart!;
            var layout = presentationPart.SlideParts.First().SlideLayoutPart!;

            // The Office-shaped vector picture: a raster fallback plus the SVG in its extension
            AddSlide(presentationPart, layout, slidePart =>
            {
                var fallback = AddImage(slidePart, ImagePartType.Png, Convert.FromBase64String(RedPngBase64));
                var vector = AddImage(slidePart, ImagePartType.Svg, Encoding.UTF8.GetBytes(BlueSquareSvg));
                return Caption(SvgWithFallbackCaption) + VectorPicture($" r:embed=\"{fallback}\"", vector);
            });

            // The vector-only picture: the blip names no raster at all
            AddSlide(presentationPart, layout, slidePart =>
            {
                var vector = AddImage(slidePart, ImagePartType.Svg, Encoding.UTF8.GetBytes(BlueSquareSvg));
                return Caption(SvgOnlyCaption) + VectorPicture(string.Empty, vector);
            });

            // The native chart, drawn from the values cached in its own part
            AddSlide(presentationPart, layout, slidePart =>
            {
                var chartPart = slidePart.AddNewPart<ChartPart>();
                using (var chartStream = chartPart.GetStream(FileMode.Create, FileAccess.Write))
                {
                    chartStream.Write(Encoding.UTF8.GetBytes(ChartXml()));
                }

                return Caption(ChartCaption) + ChartFrame(slidePart.GetIdOfPart(chartPart));
            });

            presentationPart.Presentation!.Save();
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Loads the probe presentation with its main-part content type rewritten to a variant's.
    /// </summary>
    /// <param name="contentType">The variant's main-part content type (a template, slide show, or macro-enabled form).</param>
    /// <returns>The bytes of the retyped probe presentation.</returns>
    public static byte[] ProbeAs(string contentType)
    {
        const string baseContentType = "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";
        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(Probe()), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var reader = entry.Open();
                using var writer = target.CreateEntry(entry.FullName).Open();
                if (entry.FullName != "[Content_Types].xml")
                {
                    reader.CopyTo(writer);
                    continue;
                }

                using var textReader = new StreamReader(reader, Encoding.UTF8);
                var xml = textReader.ReadToEnd();
                if (!xml.Contains(baseContentType, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The probe's main-part content type was not found.");
                }

                writer.Write(Encoding.UTF8.GetBytes(xml.Replace(baseContentType, contentType, StringComparison.Ordinal)));
            }
        }

        return output.ToArray();
    }

    /// <summary>
    ///     Builds the probe presentation with one slide appended whose XML nests 303 levels deep.
    /// </summary>
    /// <returns>The bytes of the three-slide presentation.</returns>
    /// <remarks>
    ///     The appended slide carries a caption and, inside a slide extension that renderers ignore, 300
    ///     nested synthetic elements: past the managed reader's depth limit, so that reader sets the slide
    ///     aside with a note, while the rasterizer, which ignores the extension, still renders it. The
    ///     nesting is written as raw XML, because the SDK serializes a DOM by recursion. Pure apart from
    ///     the allocations.
    /// </remarks>
    public static byte[] ProbeWithDeeplyNestedSlide()
    {
        using var stream = new MemoryStream();
        stream.Write(Probe());
        using (var document = PresentationDocument.Open(stream, isEditable: true))
        {
            var presentationPart = document.PresentationPart!;
            var layout = presentationPart.SlideParts.First().SlideLayoutPart!;
            AddSlide(
                presentationPart,
                layout,
                _ => Caption("Deeply nested slide"),
                "<p:extLst><p:ext uri=\"{00000000-0000-0000-0000-000000000000}\">"
                + NestedElements(300)
                + "</p:ext></p:extLst>");
            presentationPart.Presentation!.Save();
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Builds the probe presentation with one slide appended whose shape tree nests group shapes
    ///     <paramref name="levels"/> deep.
    /// </summary>
    /// <param name="levels">The number of nested <c>p:grpSp</c> group shapes; at least one.</param>
    /// <returns>The bytes of the three-slide presentation.</returns>
    /// <remarks>
    ///     The appended slide (slide 3) carries a caption and a chain of group shapes, each the only
    ///     child of the one before, directly in the shape tree, where the rasterizer walks them (unlike
    ///     the nesting of <see cref="ProbeWithDeeplyNestedSlide"/>, which sits in an extension the
    ///     rasterizer ignores). CanvasNet.Pptx refuses group shapes nested too deeply with an exception
    ///     for that slide, so slides 1 and 2 still render. The managed reader's depth guard sets the
    ///     slide's content aside. Built as text with no recursion. Pure apart from the allocations.
    /// </remarks>
    public static byte[] ProbeWithDeeplyNestedGroupSlide(int levels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(levels, 1);
        // The group transform is written through the SDK's typed model, so its markup is well formed; its
        // namespace declarations are dropped, because the slide's root element already declares both prefixes
        var groupProperties = new P.GroupShapeProperties
        {
            TransformGroup = new D.TransformGroup
            {
                Offset = new D.Offset { X = 914400, Y = 1828800 },
                Extents = new D.Extents { Cx = 914400, Cy = 914400 },
                ChildOffset = new D.ChildOffset { X = 914400, Y = 1828800 },
                ChildExtents = new D.ChildExtents { Cx = 914400, Cy = 914400 }
            }
        }.OuterXml;
        groupProperties = System.Text.RegularExpressions.Regex.Replace(
            groupProperties, " xmlns:[a-z]+=\"[^\"]*\"", string.Empty, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1));
        var groups = new StringBuilder(levels * (groupProperties.Length + 120));
        for (var level = 0; level < levels; level++)
        {
            var id = (level + 10).ToString(System.Globalization.CultureInfo.InvariantCulture);
            groups.Append("<p:grpSp><p:nvGrpSpPr><p:cNvPr id=\"").Append(id).Append("\" name=\"Group ").Append(id)
                .Append("\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>").Append(groupProperties);
        }

        groups.Insert(groups.Length, "</p:grpSp>", levels);

        using var stream = new MemoryStream();
        stream.Write(Probe());
        using (var document = PresentationDocument.Open(stream, isEditable: true))
        {
            var presentationPart = document.PresentationPart!;
            var layout = presentationPart.SlideParts.First().SlideLayoutPart!;
            AddSlide(presentationPart, layout, _ => Caption("Deeply nested groups") + groups);
            presentationPart.Presentation!.Save();
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Builds the probe presentation with one slide appended whose only shape uses a preset
    ///     geometry the rasterizer does not draw.
    /// </summary>
    /// <returns>The bytes of the three-slide presentation.</returns>
    /// <remarks>
    ///     The appended slide (slide 3) carries a caption and a <c>smileyFace</c> preset shape, one of
    ///     the preset geometries CanvasNet.Pptx does not draw (its <c>pptx-preset-geometry</c> feature),
    ///     so the rasterizer leaves that shape out of slide 3 and reports it, while still drawing the rest
    ///     of the slide. Pure apart from the allocations.
    /// </remarks>
    public static byte[] ProbeWithUnsupportedPresetGeometry()
    {
        using var stream = new MemoryStream();
        stream.Write(Probe());
        using (var document = PresentationDocument.Open(stream, isEditable: true))
        {
            var presentationPart = document.PresentationPart!;
            var layout = presentationPart.SlideParts.First().SlideLayoutPart!;
            AddSlide(presentationPart, layout, _ =>
                Caption(UnsupportedShapeCaption)
                + "<p:sp><p:nvSpPr><p:cNvPr id=\"3\" name=\"Smiley\"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>"
                + PresetShapeProperties(1828800, 1371600, 1828800, 1828800, D.ShapeTypeValues.SmileyFace)
                + "</p:sp>");
            presentationPart.Presentation!.Save();
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Loads the probe presentation with its slide size rewritten.
    /// </summary>
    /// <param name="widthEmu">The slide width, in EMUs (914,400 per inch); zero for a slide with no width.</param>
    /// <param name="heightEmu">The slide height, in EMUs.</param>
    /// <returns>The bytes of the two-slide presentation with the new slide size.</returns>
    /// <remarks>
    ///     Only the presentation's <c>p:sldSz</c> changes, so the slides keep their real theme, master,
    ///     and layout. A 20-by-1-inch banner is an ordinary size at ordinary DPIs but too wide for the
    ///     image size limit at the maximum DPI of 1200, while staying small in memory when rendered.
    ///     Pure apart from the allocations.
    /// </remarks>
    public static byte[] ProbeWithSlideSize(int widthEmu, int heightEmu)
    {
        using var stream = new MemoryStream();
        stream.Write(Probe());
        using (var document = PresentationDocument.Open(stream, isEditable: true))
        {
            var presentation = document.PresentationPart!.Presentation!;
            presentation.SlideSize!.Cx = widthEmu;
            presentation.SlideSize.Cy = heightEmu;
            presentation.Save();
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Builds a run of nested synthetic elements in a namespace no Office vocabulary knows.
    /// </summary>
    /// <param name="levels">The number of nested elements; at least one.</param>
    /// <returns>The XML text, adding exactly <paramref name="levels"/> levels wherever it is placed.</returns>
    /// <remarks>Built as text with no recursion, so any depth can be produced. Pure.</remarks>
    private static string NestedElements(int levels)
    {
        var builder = new StringBuilder("<d:n xmlns:d=\"urn:docdown:test:nesting\">");
        builder.Insert(builder.Length, "<d:n>", levels - 1);
        builder.Insert(builder.Length, "</d:n>", levels);
        return builder.ToString();
    }

    /// <summary>
    ///     Adds a slide on the given layout whose shape tree holds the shapes the callback writes.
    /// </summary>
    /// <param name="presentationPart">The presentation to add the slide to.</param>
    /// <param name="layout">The slide layout the new slide uses.</param>
    /// <param name="shapes">Adds the slide's related parts and returns the shape-tree XML that uses them.</param>
    /// <param name="trailer">Raw XML placed after the slide's color mapping, or empty for none.</param>
    /// <remarks>Appends the slide to the end of the slide list, after every existing slide.</remarks>
    private static void AddSlide(
        PresentationPart presentationPart, SlideLayoutPart layout, Func<SlidePart, string> shapes, string trailer = "")
    {
        var slidePart = presentationPart.AddNewPart<SlidePart>();
        slidePart.AddPart(layout);
        var xml = $"<p:sld {SlideNamespaces}><p:cSld><p:spTree>"
                  + "<p:nvGrpSpPr><p:cNvPr id=\"1\" name=\"\"/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>"
                  + shapes(slidePart)
                  + "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr>"
                  + trailer
                  + "</p:sld>";
        using (var slideStream = slidePart.GetStream(FileMode.Create, FileAccess.Write))
        {
            slideStream.Write(Encoding.UTF8.GetBytes(xml));
        }

        var slideIds = presentationPart.Presentation!.SlideIdList!;
        var nextId = slideIds.Elements<P.SlideId>().Max(slideId => slideId.Id!.Value) + 1;
        slideIds.AppendChild(new P.SlideId { Id = nextId, RelationshipId = presentationPart.GetIdOfPart(slidePart) });
    }

    /// <summary>
    ///     Adds an image part to a slide.
    /// </summary>
    /// <param name="slidePart">The slide the image belongs to.</param>
    /// <param name="type">The image part type.</param>
    /// <param name="bytes">The image bytes.</param>
    /// <returns>The relationship id that embeds the image.</returns>
    private static string AddImage(SlidePart slidePart, PartTypeInfo type, byte[] bytes)
    {
        var imagePart = slidePart.AddImagePart(type);
        using (var imageStream = imagePart.GetStream(FileMode.Create, FileAccess.Write))
        {
            imageStream.Write(bytes);
        }

        return slidePart.GetIdOfPart(imagePart);
    }

    /// <summary>
    ///     Builds a caption text box across the top of the slide.
    /// </summary>
    /// <param name="text">The caption text.</param>
    /// <returns>The shape XML.</returns>
    /// <remarks>Black text, so it never matches the colors the graphics assertions look for.</remarks>
    private static string Caption(string text) =>
        "<p:sp><p:nvSpPr><p:cNvPr id=\"2\" name=\"Caption\"/><p:cNvSpPr txBox=\"1\"/><p:nvPr/></p:nvSpPr>"
        + RectangleShapeProperties(914400, 228600, 9144000, 457200)
        + $"<p:txBody><a:bodyPr/><a:lstStyle/><a:p><a:r><a:rPr lang=\"en-US\" sz=\"2400\"/><a:t>{text}</a:t></a:r></a:p></p:txBody></p:sp>";

    /// <summary>
    ///     Builds a four-inch-square picture carrying an SVG in an <c>svgBlip</c> extension.
    /// </summary>
    /// <param name="rasterEmbed">The <c>r:embed</c> attribute of the raster blip, with a leading space, or empty for none.</param>
    /// <param name="vectorEmbed">The relationship id of the SVG part.</param>
    /// <returns>The picture XML.</returns>
    /// <remarks>The extension URI and namespace are the ones PowerPoint writes for an inserted SVG.</remarks>
    private static string VectorPicture(string rasterEmbed, string vectorEmbed) =>
        "<p:pic><p:nvPicPr><p:cNvPr id=\"3\" name=\"Vector\" descr=\"Blue square\"/><p:cNvPicPr/><p:nvPr/></p:nvPicPr>"
        + $"<p:blipFill><a:blip{rasterEmbed}><a:extLst><a:ext uri=\"{{96DAC541-7B7A-43D3-8B79-37D633B846F1}}\">"
        + "<svg:svgBlip xmlns:svg=\"http://schemas.microsoft.com/office/drawing/2016/SVG/main\" "
        + $"r:embed=\"{vectorEmbed}\"/></a:ext></a:extLst></a:blip><a:stretch><a:fillRect/></a:stretch></p:blipFill>"
        + RectangleShapeProperties(1828800, 1371600, 3657600, 3657600)
        + "</p:pic>";

    /// <summary>
    ///     Builds the shape properties of a rectangle at a position and size.
    /// </summary>
    /// <param name="x">The left edge, in EMUs.</param>
    /// <param name="y">The top edge, in EMUs.</param>
    /// <param name="width">The width, in EMUs.</param>
    /// <param name="height">The height, in EMUs.</param>
    /// <returns>The <c>p:spPr</c> XML.</returns>
    /// <remarks>Written through the Open XML SDK's typed model, so the transform and geometry markup is well formed.</remarks>
    private static string RectangleShapeProperties(long x, long y, long width, long height) =>
        PresetShapeProperties(x, y, width, height, D.ShapeTypeValues.Rectangle);

    /// <summary>
    ///     Builds the shape properties of a preset-geometry shape at a position and size.
    /// </summary>
    /// <param name="x">The left edge, in EMUs.</param>
    /// <param name="y">The top edge, in EMUs.</param>
    /// <param name="width">The width, in EMUs.</param>
    /// <param name="height">The height, in EMUs.</param>
    /// <param name="preset">The preset geometry the shape is drawn with.</param>
    /// <returns>The <c>p:spPr</c> XML.</returns>
    /// <remarks>Written through the Open XML SDK's typed model, so the transform and geometry markup is well formed.</remarks>
    private static string PresetShapeProperties(long x, long y, long width, long height, D.ShapeTypeValues preset) =>
        new P.ShapeProperties(
            new D.Transform2D(new D.Offset { X = x, Y = y }, new D.Extents { Cx = width, Cy = height }),
            new D.PresetGeometry { Preset = preset, AdjustValueList = new D.AdjustValueList() }).OuterXml;

    /// <summary>
    ///     Builds the graphic frame that places the chart part on the slide.
    /// </summary>
    /// <param name="chartId">The relationship id of the chart part.</param>
    /// <returns>The graphic frame XML.</returns>
    private static string ChartFrame(string chartId) =>
        "<p:graphicFrame><p:nvGraphicFramePr><p:cNvPr id=\"3\" name=\"Revenue Chart\"/><p:cNvGraphicFramePr/><p:nvPr/>"
        + "</p:nvGraphicFramePr>"
        + new P.Transform(new D.Offset { X = 914400, Y = 914400 }, new D.Extents { Cx = 7315200, Cy = 4572000 }).OuterXml
        + "<a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\">"
        + $"<c:chart xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" r:id=\"{chartId}\"/>"
        + "</a:graphicData></a:graphic></p:graphicFrame>";

    /// <summary>
    ///     Builds the chart part: one clustered column series over three categories, with cached values.
    /// </summary>
    /// <returns>The chart-space XML.</returns>
    /// <remarks>
    ///     The values and category names are held in the series' caches, the copy a reader draws from
    ///     without the embedded workbook, which this fixture deliberately does not carry.
    /// </remarks>
    private static string ChartXml()
    {
        var points = string.Concat(ChartValues.Select(
            (value, index) => $"<c:pt idx=\"{index}\"><c:v>{value}</c:v></c:pt>"));
        return "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" "
               + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" "
               + "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">"
               + "<c:chart><c:autoTitleDeleted val=\"1\"/><c:plotArea><c:layout/>"
               + "<c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/><c:varyColors val=\"0\"/>"
               + "<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/>"
               + "<c:tx><c:strRef><c:f>Sheet1!$B$1</c:f><c:strCache><c:ptCount val=\"1\"/>"
               + "<c:pt idx=\"0\"><c:v>Revenue</c:v></c:pt></c:strCache></c:strRef></c:tx>"
               + "<c:cat><c:strRef><c:f>Sheet1!$A$2:$A$4</c:f><c:strCache><c:ptCount val=\"3\"/>"
               + "<c:pt idx=\"0\"><c:v>Q1</c:v></c:pt><c:pt idx=\"1\"><c:v>Q2</c:v></c:pt><c:pt idx=\"2\"><c:v>Q3</c:v></c:pt>"
               + "</c:strCache></c:strRef></c:cat>"
               + "<c:val><c:numRef><c:f>Sheet1!$B$2:$B$4</c:f><c:numCache><c:formatCode>General</c:formatCode>"
               + $"<c:ptCount val=\"{ChartValues.Count}\"/>{points}</c:numCache></c:numRef></c:val></c:ser>"
               + "<c:gapWidth val=\"50\"/><c:axId val=\"1\"/><c:axId val=\"2\"/></c:barChart>"
               + "<c:catAx><c:axId val=\"1\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/>"
               + "<c:axPos val=\"b\"/><c:crossAx val=\"2\"/></c:catAx>"
               + "<c:valAx><c:axId val=\"2\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/>"
               + "<c:axPos val=\"l\"/><c:crossAx val=\"1\"/></c:valAx>"
               + "</c:plotArea><c:plotVisOnly val=\"1\"/></c:chart></c:chartSpace>";
    }
}
