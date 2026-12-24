package DocDownPdfRendering {
    public import DocDownPdfRendering_PageRenderer::*;
    public import DocDownPdfRendering_PdfPageRenderingExtractor::*;
    public import DocDownPdfRendering_PdfRenderingDocDownBuilderExtensions::*;
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    doc
    /*
     * DemaConsulting.DocDown.Pdf.Rendering is the optional .NET library that rasterizes PDF pages to PNG
     * images for the DocDown output contract. It opens the PDF with DemaConsulting.PdfKit and
     * rasterizes through DemaConsulting.CanvasNet.Pdf, a fully-managed rasterizer built on
     * DemaConsulting.CanvasNet and PdfKit, so the package carries no native asset for any
     * runtime identifier. It is a full superset
     * extractor: it delegates text, embedded-image, and metadata extraction to the managed
     * DemaConsulting.DocDown.Pdf backend and adds rendered pages, so the single-backend engine selection can
     * choose it when page rendering is requested.
     */

    part def DocDownPdfRenderingSystem {
        doc /* The DemaConsulting.DocDown.Pdf.Rendering page-rendering system as a whole. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.DocDown.Pdf.Rendering.Tests/DocDownPdfRenderingTests.cs");
            designFiles = ("docs/design/docdown-pdf-rendering.md");
            verificationFiles = ("docs/verification/docdown-pdf-rendering.md");
            requirementFiles = ("docs/reqstream/docdown-pdf-rendering.yaml");
        }

        part pdfPageRenderingExtractor : PdfPageRenderingExtractor;
        part pageRenderer : PageRenderer;
        part pdfRenderingDocDownBuilderExtensions : PdfRenderingDocDownBuilderExtensions;

        // Runtime OTS packages shipped with this system
        part canvasNet : CanvasNet;
        part canvasNetPdf : CanvasNetPdf;
        part pdfKitCore : PdfKitCore;
        part systemNumericsTensors : SystemNumericsTensors;
        part fileScope : FileScope;
        part fonts : Fonts;
    }
}
