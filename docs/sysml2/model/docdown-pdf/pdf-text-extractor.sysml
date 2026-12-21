package DocDownPdf_PdfTextExtractor {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def PdfTextExtractor {
        doc /* Renders PdfKit's layout analysis of the selected pages into markdown in reading order — declared or inferred headings, paragraphs joined across a column break, tables and lists through PdfRegionWriter, and image links at their figures — leaves hidden text (except the OCR layer of a page shaped like a scan whose page image looks like a genuine scan) and page decorations out, cleans the text, counts for the content inventory the hidden characters by reason, decorations, pages without a text layer, pages with OCR-layer text, and private-use characters, and notes unmapped glyphs, flattened table cells, and pages a layout limit cut short. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Pdf/PdfTextExtractor.cs", "src/Shared/Pdf/PdfColorSpaceGuard.cs");
            testFiles = ("test/DemaConsulting.DocDown.Pdf.Tests/PdfTextExtractorTests.cs");
            designFiles = ("docs/design/docdown-pdf/pdf-text-extractor.md");
            verificationFiles = ("docs/verification/docdown-pdf/pdf-text-extractor.md");
            requirementFiles = ("docs/reqstream/docdown-pdf/pdf-text-extractor.yaml");
        }
    }

    // Reads the selected pages of the PdfKit document, measures the images of a possible OCR-layer page (with the graphics state and clip each was painted under, through PdfKit's content interpreter), and normalizes rebuilt text with PdfKit's text normalizer
    dependency PdfTextExtractor to PdfKitCore;
    // Recovers words, blocks, reading order, declared and inferred heading levels, hidden-text marks, regions, figures, decorations, continuations, and page statistics through PdfKit's layout analysis
    dependency PdfTextExtractor to PdfKitLayout;
    // Decodes a candidate scanned-page image with CanvasNet.Pdf's single-image decoder, to judge whether it shows a page's content
    dependency PdfTextExtractor to CanvasNetPdf;
    // Decodes that image's PNG or JPEG to pixels and gives their luma
    dependency PdfTextExtractor to CanvasNet;
    // Used indirectly through CanvasNet's pixel processing
    dependency PdfTextExtractor to SystemNumericsTensors;
    // Shipped through CanvasNet, whose linked-file access is built on it; never invoked on this unit's path
    dependency PdfTextExtractor to FileScope;
}
