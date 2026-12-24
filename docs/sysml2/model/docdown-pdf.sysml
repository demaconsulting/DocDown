package DocDownPdf {
    public import DocDownPdf_PdfAnnotationExtractor::*;
    public import DocDownPdf_PdfDocDownBuilderExtensions::*;
    public import DocDownPdf_PdfDocumentExtractor::*;
    public import DocDownPdf_PdfImageExtractor::*;
    public import DocDownPdf_PdfIssueNotes::*;
    public import DocDownPdf_PdfRegionWriter::*;
    public import DocDownPdf_PdfTextExtractor::*;
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    doc
    /*
     * DemaConsulting.DocDown.Pdf is a .NET library that extracts text (with its tables and lists), embedded images, document
     * metadata, and reviewer annotations from PDF documents into the DocDown output
     * contract. It reads PDFs through DemaConsulting.PdfKit (with its CJK CMap add-on) and decodes embedded images through
     * DemaConsulting.CanvasNet.Pdf. It is 100% managed and ships no native assets, and page
     * rendering is left to the separate DemaConsulting.DocDown.Pdf.Rendering package.
     */

    part def DocDownPdfSystem {
        doc /* The DemaConsulting.DocDown.Pdf extraction system as a whole. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.DocDown.Pdf.Tests/DocDownPdfTests.cs");
            designFiles = ("docs/design/docdown-pdf.md");
            verificationFiles = ("docs/verification/docdown-pdf.md");
            requirementFiles = ("docs/reqstream/docdown-pdf.yaml");
        }

        part pdfDocumentExtractor : PdfDocumentExtractor;
        part pdfTextExtractor : PdfTextExtractor;
        part pdfImageExtractor : PdfImageExtractor;
        part pdfRegionWriter : PdfRegionWriter;
        part pdfIssueNotes : PdfIssueNotes;
        part pdfAnnotationExtractor : PdfAnnotationExtractor;
        part pdfDocDownBuilderExtensions : PdfDocDownBuilderExtensions;

        // Runtime OTS packages shipped with this system
        part pdfKitCore : PdfKitCore;
        part pdfKitLayout : PdfKitLayout;
        part pdfKitCjk : PdfKitCjk;
        part canvasNet : CanvasNet;
        part canvasNetPdf : CanvasNetPdf;
        part systemNumericsTensors : SystemNumericsTensors;
        part fileScope : FileScope;
        part fonts : Fonts;
    }
}
