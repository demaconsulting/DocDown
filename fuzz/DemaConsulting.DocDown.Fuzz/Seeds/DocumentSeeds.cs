using System.IO.Compression;
using DemaConsulting.DocDown.Office.Tests.Excel.TestData;
using DemaConsulting.DocDown.Office.Tests.PowerPoint.TestData;
using DemaConsulting.DocDown.Office.Tests.Visio.TestData;
using DemaConsulting.DocDown.Office.Tests.Word.TestData;
using DemaConsulting.DocDown.Pdf.Tests.TestData;
using static DemaConsulting.DocDown.Fuzz.Seeds.SeedGenerator;

namespace DemaConsulting.DocDown.Fuzz.Seeds;

/// <summary>
///     Creates the seeds of the document targets from the fixture builders of the test projects.
/// </summary>
/// <remarks>
///     The fixtures are linked into this executable from the test projects (see the project file), so the seeds have
///     the same shapes the unit tests prove: text, tables, images, comments, tracked changes, charts, masters, and a
///     few deliberately broken documents. The Office packages are re-packed with stored (uncompressed) entries, so the
///     XML of every part is visible to the mutations and to the dictionaries instead of hidden behind deflate.
/// </remarks>
internal static class DocumentSeeds
{
    /// <summary>
    ///     Creates every document seed.
    /// </summary>
    /// <returns>The seeds of the pdf, docx, xlsx, pptx, and vsdx targets.</returns>
    internal static IEnumerable<Seed> All() => Pdf().Concat(Docx()).Concat(Xlsx()).Concat(Pptx()).Concat(Vsdx());

    /// <summary>
    ///     Creates the seeds of the PDF target.
    /// </summary>
    /// <returns>The seeds.</returns>
    private static IEnumerable<Seed> Pdf()
    {
        yield return new Seed("pdf", "simple-text", PdfFixtures.SimpleText());
        yield return new Seed("pdf", "two-pages", PdfFixtures.MultiPage(2));
        yield return new Seed("pdf", "embedded-jpeg", PdfFixtures.WithEmbeddedJpeg());
        yield return new Seed("pdf", "embedded-png", PdfFixtures.WithEmbeddedPng());
        yield return new Seed("pdf", "tagged-headings", PdfFixtures.WithTaggedHeadings());
        yield return new Seed("pdf", "invisible-text", PdfFixtures.WithInvisibleText());
        yield return new Seed("pdf", "annotation-text", PdfFixtures.WithAnnotationAppearanceText());
        yield return new Seed("pdf", "no-text-layer", PdfFixtures.NoTextLayer());
        yield return new Seed("pdf", "malformed", PdfFixtures.Malformed());
    }

    /// <summary>
    ///     Creates the seeds of the Word target.
    /// </summary>
    /// <returns>The seeds.</returns>
    private static IEnumerable<Seed> Docx()
    {
        yield return new Seed("docx", "clean", Stored(DocxFixtures.CleanDocument()));
        yield return new Seed("docx", "image", Stored(DocxFixtures.DocumentWithImage()));
        yield return new Seed("docx", "merged-cells", Stored(DocxFixtures.DocumentWithMergedCells()));
        yield return new Seed("docx", "tracked-changes", Stored(DocxFixtures.DocumentWithTrackedChanges()));
        yield return new Seed("docx", "header-logo", Stored(DocxFixtures.DocumentWithHeaderLogo()));
        yield return new Seed("docx", "chart", Stored(DocxFixtures.DocumentWithChart()));
        yield return new Seed("docx", "truncated-header", Truncated(Stored(DocxFixtures.CleanDocument())));
    }

    /// <summary>
    ///     Creates the seeds of the Excel target.
    /// </summary>
    /// <returns>The seeds.</returns>
    private static IEnumerable<Seed> Xlsx()
    {
        yield return new Seed("xlsx", "two-sheets", Stored(XlsxFixtures.TwoSheetWorkbook()));
        yield return new Seed("xlsx", "threaded-comment", Stored(XlsxFixtures.ThreadedCommentWorkbook()));
        yield return new Seed("xlsx", "image", Stored(XlsxFixtures.ImageWorkbook()));
        yield return new Seed("xlsx", "chart", Stored(XlsxFixtures.ChartWorkbook()));
        yield return new Seed("xlsx", "shape-text", Stored(XlsxFixtures.ShapeTextWorkbook()));
        yield return new Seed("xlsx", "typed-and-merged", Stored(XlsxFixtures.TypedAndMergedWorkbook()));
        yield return new Seed("xlsx", "truncated-header", Truncated(Stored(XlsxFixtures.TwoSheetWorkbook())));
    }

    /// <summary>
    ///     Creates the seeds of the PowerPoint target.
    /// </summary>
    /// <returns>The seeds.</returns>
    private static IEnumerable<Seed> Pptx()
    {
        yield return new Seed("pptx", "notes", Stored(PptxFixtures.DeckWithNotes()));
        yield return new Seed("pptx", "comment", Stored(PptxFixtures.DeckWithComment()));
        yield return new Seed("pptx", "modern-comments", Stored(PptxFixtures.DeckWithModernComments()));
        yield return new Seed("pptx", "image", Stored(PptxFixtures.DeckWithImage()));
        yield return new Seed("pptx", "table", Stored(PptxFixtures.DeckWithTable()));
        yield return new Seed("pptx", "grouped-shapes", Stored(PptxFixtures.DeckWithGroupedShapes()));
        yield return new Seed("pptx", "smart-art", Stored(PptxFixtures.DeckWithSmartArt()));
        yield return new Seed("pptx", "truncated-header", Truncated(Stored(PptxFixtures.DeckWithNotes())));
    }

    /// <summary>
    ///     Creates the seeds of the Visio target.
    /// </summary>
    /// <returns>The seeds.</returns>
    private static IEnumerable<Seed> Vsdx()
    {
        yield return new Seed("vsdx", "wash-system", Stored(VsdxFixtures.WashSystem()));
        yield return new Seed("vsdx", "two-pages", Stored(VsdxFixtures.TwoPages()));
        yield return new Seed("vsdx", "empty-page", Stored(VsdxFixtures.EmptyPage()));
        yield return new Seed("vsdx", "master-typed", Stored(VsdxFixtures.MasterTypedSchematic()));
        yield return new Seed("vsdx", "vector-image", Stored(VsdxFixtures.PageWithVectorImage()));
        yield return new Seed("vsdx", "dangling-master", Stored(VsdxFixtures.DanglingMasterReference()));
        yield return new Seed("vsdx", "truncated-header", Truncated(Stored(VsdxFixtures.WashSystem())));
    }

    /// <summary>
    ///     Keeps only the first bytes of a package, fewer than the 22-byte end of central directory record, so the
    ///     corpus holds an input that is too short to be a zip package at all.
    /// </summary>
    /// <param name="package">The bytes of the zip package; at least 21 bytes long.</param>
    /// <returns>The first 21 bytes: the start of the first local file header.</returns>
    private static byte[] Truncated(byte[] package) => package[..21];

    /// <summary>
    ///     Re-packs a zip package with every entry stored uncompressed, in the original order.
    /// </summary>
    /// <param name="package">The bytes of the zip package.</param>
    /// <returns>The bytes of the re-packed package.</returns>
    private static byte[] Stored(byte[] package)
    {
        using var source = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);
        using var output = new MemoryStream();
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                var copy = target.CreateEntry(entry.FullName, CompressionLevel.NoCompression);
                copy.LastWriteTime = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var from = entry.Open();
                using var to = copy.Open();
                from.CopyTo(to);
            }
        }

        return output.ToArray();
    }
}
