using System.Globalization;
using System.IO.Compression;
using System.Text;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Visio.Rendering;

namespace DemaConsulting.DocDown.Visio.Rendering.Tests.TestData;

/// <summary>
///     Supplies every Visio drawing the rendering test suite needs.
/// </summary>
/// <remarks>
///     <para>
///         Unlike the PDF rendering suite — which synthesizes every fixture at test time through
///         PdfKit's writer — this suite reads the same real, embedded <c>probe.vsdx</c> the
///         production backend's own self-test reads. CanvasNet.Vsdx renders the full theme and
///         shape geometry a genuine drawing carries, and a drawing a test synthesized with only the
///         handful of parts the Open Packaging reader needs would prove only that the rasterizer
///         agrees with a hand-built document, not that it renders what Visio actually produces. No
///         second binary is committed for this: the bytes are read from the production assembly's
///         own embedded resource through <see cref="SelfTestProbe"/>.
///     </para>
///     <para>
///         The probe carries a single page holding two labeled shapes joined by a glued dynamic
///         connector — simple rectangle-and-line geometry that avoids the spline/bezier/ellipse
///         constructs CanvasNet.Vsdx does not yet rasterize (see
///         docs/design/docdown-visio-rendering.md's Design Constraints). All members are static and
///         pure apart from their allocations, and are safe for concurrent use.
///     </para>
/// </remarks>
public static class VsdxRenderingFixtures
{
    /// <summary>The fully qualified embedded resource name of the production package's probe drawing.</summary>
    private const string ProbeResourceName = "DemaConsulting.DocDown.Visio.Rendering.Resources.probe.vsdx";

    /// <summary>
    ///     Loads the bytes of the embedded single-page probe drawing.
    /// </summary>
    /// <returns>The bytes of the probe drawing.</returns>
    /// <remarks>The anchor fixture for the single-page render, determinism, and PNG-validity scenarios.</remarks>
    public static byte[] Probe() => SelfTestProbe.Load(typeof(VisioPageRenderingExtractor).Assembly, ProbeResourceName);

    /// <summary>
    ///     Loads the probe drawing with its page size rewritten.
    /// </summary>
    /// <param name="widthInches">The page width, in inches; zero for a page with no width.</param>
    /// <param name="heightInches">The page height, in inches.</param>
    /// <returns>The bytes of the probe drawing with the new page size.</returns>
    /// <remarks>
    ///     Only the page sheet's <c>PageWidth</c> and <c>PageHeight</c> cells change, so the shapes stay
    ///     as drawn. A 20-by-1-inch page is an ordinary size at ordinary DPIs but too wide for the image
    ///     size limit at the maximum DPI of 1200, while staying small in memory when rendered.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Thrown when the probe's page-size cells are not found.</exception>
    public static byte[] ProbeWithPageSize(double widthInches, double heightInches)
    {
        const string pagesPart = "visio/pages/pages.xml";
        const string widthCell = "<Cell N='PageWidth' V='8.5'/>";
        const string heightCell = "<Cell N='PageHeight' V='11'/>";
        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(Probe()), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var reader = entry.Open();
                using var writer = target.CreateEntry(entry.FullName).Open();
                if (entry.FullName != pagesPart)
                {
                    reader.CopyTo(writer);
                    continue;
                }

                using var textReader = new StreamReader(reader, Encoding.UTF8);
                var xml = textReader.ReadToEnd();
                if (!xml.Contains(widthCell, StringComparison.Ordinal) || !xml.Contains(heightCell, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The probe's page-size cells were not found.");
                }

                var width = widthInches.ToString(CultureInfo.InvariantCulture);
                var height = heightInches.ToString(CultureInfo.InvariantCulture);
                xml = xml
                    .Replace(widthCell, $"<Cell N='PageWidth' V='{width}'/>", StringComparison.Ordinal)
                    .Replace(heightCell, $"<Cell N='PageHeight' V='{height}'/>", StringComparison.Ordinal);
                writer.Write(Encoding.UTF8.GetBytes(xml));
            }
        }

        return output.ToArray();
    }

    /// <summary>
    ///     Loads the probe drawing with a chain of group shapes, each the only member of the one before,
    ///     added to its page.
    /// </summary>
    /// <param name="levels">The number of nested group shapes; at least one.</param>
    /// <returns>The bytes of the probe drawing with the nested groups.</returns>
    /// <remarks>
    ///     The groups sit in the page's shape list beside the probe's labeled shapes, so the rasterizer
    ///     walks them. CanvasNet.Vsdx refuses group shapes nested too deeply with an exception for the
    ///     page, while the managed reader, which reads iteratively, still extracts the page's text. Each
    ///     group carries a position and size, so nothing but the nesting stops it being drawn. Built as
    ///     text with no recursion. Pure apart from the allocations.
    /// </remarks>
    /// <exception cref="InvalidOperationException">Thrown when the probe's shape list is not found.</exception>
    public static byte[] ProbeWithDeeplyNestedGroups(int levels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(levels, 1);
        const string pagePart = "visio/pages/page1.xml";
        const string shapesEnd = "</Shapes><Connects>";
        var groups = new StringBuilder(levels * 250);
        for (var level = 0; level < levels; level++)
        {
            var id = (level + 100).ToString(CultureInfo.InvariantCulture);
            groups.Append("<Shape ID='").Append(id).Append("' Type='Group'>")
                .Append("<Cell N='PinX' V='4'/><Cell N='PinY' V='3'/><Cell N='Width' V='1'/><Cell N='Height' V='1'/>")
                .Append("<Cell N='LocPinX' V='0.5'/><Cell N='LocPinY' V='0.5'/><Shapes>");
        }

        groups.Insert(groups.Length, "</Shapes></Shape>", levels);

        using var output = new MemoryStream();
        using (var source = new ZipArchive(new MemoryStream(Probe()), ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                using var reader = entry.Open();
                using var writer = target.CreateEntry(entry.FullName).Open();
                if (entry.FullName != pagePart)
                {
                    reader.CopyTo(writer);
                    continue;
                }

                using var textReader = new StreamReader(reader, Encoding.UTF8);
                var xml = textReader.ReadToEnd();
                if (!xml.Contains(shapesEnd, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("The probe's shape list was not found.");
                }

                writer.Write(Encoding.UTF8.GetBytes(xml.Replace(shapesEnd, groups + shapesEnd, StringComparison.Ordinal)));
            }
        }

        return output.ToArray();
    }

    /// <summary>
    ///     Loads the probe drawing with its main-part content type rewritten to a variant's.
    /// </summary>
    /// <param name="contentType">The variant's main-part content type (a template or macro-enabled form).</param>
    /// <returns>The bytes of the retyped probe drawing.</returns>
    public static byte[] ProbeAs(string contentType)
    {
        const string baseContentType = "application/vnd.ms-visio.drawing.main+xml";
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
}
