using DemaConsulting.PdfKit;

namespace DemaConsulting.DocDown.Tool.Tests.TestData;

/// <summary>
///     Builds the PDF documents the tool tests drive the CLI against, at test time, from PdfKit's
///     document writer.
/// </summary>
/// <remarks>
///     No binary PDF is committed to this repository. The tool tests need only a single, valid,
///     text-bearing PDF to exercise the end-to-end extraction path, so this helper is deliberately
///     minimal — the exhaustive fixture set lives in the PDF test project. All members are static
///     and safe for concurrent use.
/// </remarks>
internal static class ToolPdfFixtures
{
    /// <summary>
    ///     Builds a one-page PDF carrying a short paragraph of text and no images.
    /// </summary>
    /// <returns>The bytes of the built document.</returns>
    public static byte[] SimpleText()
    {
        using var document = PdfDocument.Create();
        document.Info.Title = "DocDown Tool Fixture";
        document.Info.Author = "DocDown Test Suite";
        var content = document.AddPage(PdfPageSize.A4).BeginContent();
        content.BeginText().SetFont(PdfStandardFont.Helvetica, 18).MoveText(40, 700).ShowText("Introduction").EndText();
        content.BeginText().SetFont(PdfStandardFont.Helvetica, 12).MoveText(40, 660)
            .ShowText("The quick brown fox jumps over the lazy dog.").EndText();
        content.Finish();
        return document.ToArray();
    }
}
