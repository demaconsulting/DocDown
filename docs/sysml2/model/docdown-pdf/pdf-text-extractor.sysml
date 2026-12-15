package DocDownPdf_PdfTextExtractor {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def PdfTextExtractor {
        doc /* Renders a PDF page's glyphs into markdown paragraphs in reading order, with image links and page markers, and notes pages a layout limit cut short. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Pdf/PdfTextExtractor.cs");
            testFiles = ("test/DemaConsulting.DocDown.Pdf.Tests/PdfTextExtractorTests.cs");
            designFiles = ("docs/design/docdown-pdf/pdf-text-extractor.md");
            verificationFiles = ("docs/verification/docdown-pdf/pdf-text-extractor.md");
            requirementFiles = ("docs/reqstream/docdown-pdf/pdf-text-extractor.yaml");
        }
    }

    // Reads the selected pages of the PdfKit document
    dependency PdfTextExtractor to PdfKitCore;
    // Recovers words, blocks, reading order, and tagged heading levels through PdfKit's layout analysis
    dependency PdfTextExtractor to PdfKitLayout;
}
