package DocDownPdfRendering_PageRenderer {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def PageRenderer {
        doc /* Opens the PDF with PdfKit.Core and rasterizes one page to PNG through CanvasNet.Pdf, a fully-managed PDF rasterizer; reports the page count from PdfKit.Core. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Pdf.Rendering/PageRenderer.cs", "src/Shared/Pdf/PdfColorSpaceGuard.cs");
            testFiles = ("test/DemaConsulting.DocDown.Pdf.Rendering.Tests/PageRendererTests.cs");
            designFiles = ("docs/design/docdown-pdf-rendering/page-renderer.md");
            verificationFiles = ("docs/verification/docdown-pdf-rendering/page-renderer.md");
            requirementFiles = ("docs/reqstream/docdown-pdf-rendering/page-renderer.yaml");
        }
    }

    // Rasterizes a PDF page to a surface through CanvasNet.Pdf
    dependency PageRenderer to CanvasNetPdf;

    // Encodes the rendered surface to PNG bytes with CanvasNet's PngCodec
    dependency PageRenderer to CanvasNet;
    // Opens the PDF and reads its page count with PdfKit before handing it to CanvasNet.Pdf
    dependency PageRenderer to PdfKitCore;
    // Used indirectly through CanvasNet's pixel processing
    dependency PageRenderer to SystemNumericsTensors;
    // Shipped through CanvasNet, whose linked-file access is built on it; never invoked on this unit's path
    dependency PageRenderer to FileScope;
    // Shipped through CanvasNet, which draws the text of a rasterized page with its fonts; never named on this unit's path
    dependency PageRenderer to Fonts;
}
