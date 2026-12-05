using System.IO.Compression;
using System.Text;
using DemaConsulting.DocDown.Core;
using DemaConsulting.DocDown.Excel;
using DemaConsulting.DocDown.Office.Tests.Excel.TestData;
using DemaConsulting.DocDown.Office.Tests.PowerPoint.TestData;
using DemaConsulting.DocDown.Office.Tests.Visio.TestData;
using DemaConsulting.DocDown.Office.Tests.Word.TestData;
using DemaConsulting.DocDown.PowerPoint;
using DemaConsulting.DocDown.TestSupport;
using DemaConsulting.DocDown.Visio;
using DemaConsulting.DocDown.Word;

namespace DemaConsulting.DocDown.Office.Tests;

/// <summary>
///     Proves the macro-enabled, template, and slide-show Open XML variants of each Office format are
///     extracted by the same backend as the base format.
/// </summary>
/// <remarks>
///     Each case takes a small base-format fixture and rewrites the content type of its main part to
///     the variant's, which is the only structural difference Office makes. Core extraction is
///     covered in depth against the base formats, so these cases only prove the variant is detected
///     by extension, accepted by the reader, and produces the output layout.
/// </remarks>
public class OpenXmlVariantFormatTests
{
    /// <summary>Gets the ambient test cancellation token.</summary>
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Proves each Word variant is extracted by the Word backend.</summary>
    /// <param name="extension">The variant file extension.</param>
    /// <param name="contentType">The variant main-part content type.</param>
    [Theory]
    [InlineData(".docm", "application/vnd.ms-word.document.macroEnabled.main+xml")]
    [InlineData(".dotx", "application/vnd.openxmlformats-officedocument.wordprocessingml.template.main+xml")]
    [InlineData(".dotm", "application/vnd.ms-word.template.macroEnabledTemplate.main+xml")]
    public async Task OpenXmlVariant_Word_ExtractsByVariantExtension(string extension, string contentType)
    {
        var bytes = Retype(DocxFixtures.CleanDocument(), "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml", contentType);
        await AssertExtractedAsync(new DocDownBuilder().AddWord().Build(), "word-openxml", extension, bytes);
    }

    /// <summary>Proves each Excel variant is extracted by the Excel backend.</summary>
    /// <param name="extension">The variant file extension.</param>
    /// <param name="contentType">The variant main-part content type.</param>
    [Theory]
    [InlineData(".xlsm", "application/vnd.ms-excel.sheet.macroEnabled.main+xml")]
    [InlineData(".xltx", "application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml")]
    [InlineData(".xltm", "application/vnd.ms-excel.template.macroEnabled.main+xml")]
    public async Task OpenXmlVariant_Excel_ExtractsByVariantExtension(string extension, string contentType)
    {
        var bytes = Retype(XlsxFixtures.TwoSheetWorkbook(), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml", contentType);
        await AssertExtractedAsync(new DocDownBuilder().AddExcel().Build(), "excel-openxml", extension, bytes);
    }

    /// <summary>Proves each PowerPoint variant is extracted by the PowerPoint backend.</summary>
    /// <param name="extension">The variant file extension.</param>
    /// <param name="contentType">The variant main-part content type.</param>
    [Theory]
    [InlineData(".pptm", "application/vnd.ms-powerpoint.presentation.macroEnabled.main+xml")]
    [InlineData(".potx", "application/vnd.openxmlformats-officedocument.presentationml.template.main+xml")]
    [InlineData(".potm", "application/vnd.ms-powerpoint.template.macroEnabled.main+xml")]
    [InlineData(".ppsx", "application/vnd.openxmlformats-officedocument.presentationml.slideshow.main+xml")]
    [InlineData(".ppsm", "application/vnd.ms-powerpoint.slideshow.macroEnabled.main+xml")]
    public async Task OpenXmlVariant_PowerPoint_ExtractsByVariantExtension(string extension, string contentType)
    {
        var bytes = Retype(PptxFixtures.DeckWithNotes(), "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml", contentType);
        await AssertExtractedAsync(new DocDownBuilder().AddPowerPoint().Build(), "powerpoint-openxml", extension, bytes);
    }

    /// <summary>Proves each Visio template variant is extracted by the Visio backend.</summary>
    /// <param name="extension">The variant file extension.</param>
    /// <param name="contentType">The variant main-part content type.</param>
    [Theory]
    [InlineData(".vstx", "application/vnd.ms-visio.template.main+xml")]
    [InlineData(".vstm", "application/vnd.ms-visio.template.macroEnabled.main+xml")]
    public async Task OpenXmlVariant_Visio_ExtractsByVariantExtension(string extension, string contentType)
    {
        var bytes = Retype(VsdxFixtures.WashSystem(), "application/vnd.ms-visio.drawing.main+xml", contentType);
        await AssertExtractedAsync(new DocDownBuilder().AddVisio().Build(), "visio-openxml", extension, bytes);
    }

    /// <summary>Extracts the bytes under the variant extension and asserts the backend and layout.</summary>
    private static async Task AssertExtractedAsync(DocDownEngine engine, string extractorId, string extension, byte[] bytes)
    {
        using var temp = new TempScratch();
        var input = Path.Join(temp.Path, "sample" + extension);
        await File.WriteAllBytesAsync(input, bytes, Ct);
        var scratch = Path.Join(temp.Path, "out");

        var result = await engine.ExtractAsync(DocumentSource.FromFile(input), scratch, new ExtractionOptions(), Ct);

        Assert.Equal(extractorId, result.SelectedExtractor?.Id);
        Assert.Equal(ExtractionOutcome.Produced, result.Outcome);
        ContractAssert.LayoutPresent(scratch);
    }

    /// <summary>Rewrites the main-part content type of a package from its base-format value to a variant's.</summary>
    private static byte[] Retype(byte[] package, string baseContentType, string contentType)
    {
        using var output = new MemoryStream();
        using (var input = new MemoryStream(package))
        using (var source = new ZipArchive(input, ZipArchiveMode.Read))
        using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var entry in source.Entries)
            {
                var copy = target.CreateEntry(entry.FullName);
                using var reader = entry.Open();
                using var writer = copy.Open();
                if (entry.FullName != "[Content_Types].xml")
                {
                    reader.CopyTo(writer);
                    continue;
                }

                using var textReader = new StreamReader(reader, Encoding.UTF8);
                var xml = textReader.ReadToEnd();
                var retyped = xml.Replace(baseContentType, contentType, StringComparison.Ordinal);
                Assert.NotEqual(xml, retyped);
                writer.Write(Encoding.UTF8.GetBytes(retyped));
            }
        }

        return output.ToArray();
    }
}
