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
///         PdfPig's writer — this suite reads the same real, embedded <c>probe.vsdx</c> the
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
