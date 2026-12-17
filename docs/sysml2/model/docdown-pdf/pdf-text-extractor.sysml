package DocDownPdf_PdfTextExtractor {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def PdfTextExtractor {
        doc /* Renders PdfKit's layout analysis of the selected pages into markdown in reading order — tagged headings, paragraphs joined across a column break, tables and lists through PdfRegionWriter, and image links at their figures — leaves hidden text (except an OCR layer) and page decorations out, cleans the text, and notes hidden text by reason, OCR layers, scanned pages, unreadable glyphs, flattened table cells, left-out decorations, and pages a layout limit cut short. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Pdf/PdfTextExtractor.cs");
            testFiles = ("test/DemaConsulting.DocDown.Pdf.Tests/PdfTextExtractorTests.cs");
            designFiles = ("docs/design/docdown-pdf/pdf-text-extractor.md");
            verificationFiles = ("docs/verification/docdown-pdf/pdf-text-extractor.md");
            requirementFiles = ("docs/reqstream/docdown-pdf/pdf-text-extractor.yaml");
        }
    }

    // Reads the selected pages of the PdfKit document and normalizes rebuilt text with PdfKit's text normalizer
    dependency PdfTextExtractor to PdfKitCore;
    // Recovers words, blocks, reading order, tagged heading levels, hidden-text marks, regions, figures, decorations, continuations, and page statistics through PdfKit's layout analysis
    dependency PdfTextExtractor to PdfKitLayout;
}
