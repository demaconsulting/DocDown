package DocDownPdf_PdfDocumentExtractor {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def PdfDocumentExtractor {
        doc /* Orchestrates a PDF extraction: availability, CJK CMap registration, metadata, delegation (layout analysis before images, so figure captions describe images), the content inventory including the comment and comment-author counts taken from a single annotation pass shared with the review comments, the parser-issue notes, and the repair note. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Pdf/PdfDocumentExtractor.cs");
            testFiles = ("test/DemaConsulting.DocDown.Pdf.Tests/PdfDocumentExtractorTests.cs");
            designFiles = ("docs/design/docdown-pdf/pdf-document-extractor.md");
            verificationFiles = ("docs/verification/docdown-pdf/pdf-document-extractor.md");
            requirementFiles = ("docs/reqstream/docdown-pdf/pdf-document-extractor.yaml");
        }
    }

    // Opens the PDF with PdfKit for page access, its document-information dictionary, and the self-test
    dependency PdfDocumentExtractor to PdfKitCore;
    // Registers the predefined CJK CMaps with PdfKit before any page is read
    dependency PdfDocumentExtractor to PdfKitCjk;
    // Reads the layout analysis's issues to report them as notes
    dependency PdfDocumentExtractor to PdfKitLayout;
}
