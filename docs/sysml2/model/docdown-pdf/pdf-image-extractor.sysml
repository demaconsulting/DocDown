package DocDownPdf_PdfImageExtractor {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def PdfImageExtractor {
        doc /* Writes a PDF's embedded images, choosing an encoding per image and accounting honestly for every one it cannot deliver, and describes an image by the caption or alternate description of the figure that draws it, through Core's image-text policy. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Pdf/PdfImageExtractor.cs", "src/Shared/Pdf/PdfColorSpaceGuard.cs");
            testFiles = ("test/DemaConsulting.DocDown.Pdf.Tests/PdfImageExtractorTests.cs");
            designFiles = ("docs/design/docdown-pdf/pdf-image-extractor.md");
            verificationFiles = ("docs/verification/docdown-pdf/pdf-image-extractor.md");
            requirementFiles = ("docs/reqstream/docdown-pdf/pdf-image-extractor.yaml");
        }
    }

    // Enumerates each page's drawn images and their stored bytes and filters through PdfKit, and exports a PNG-compatible image losslessly
    // Also keys each listed image by the location of the drawing operation that painted it, to find its figure's text
    dependency PdfImageExtractor to PdfKitCore;
    // Decodes each listed image to PNG, or passes a JPEG through, with CanvasNet.Pdf's single-image decoder
    dependency PdfImageExtractor to CanvasNetPdf;
    // Supplies the pixel and PNG codec foundation the image decoder builds on
    dependency PdfImageExtractor to CanvasNet;
    // Used indirectly through CanvasNet's pixel processing
    dependency PdfImageExtractor to SystemNumericsTensors;
    // Shipped through CanvasNet, whose linked-file access is built on it; never invoked on this unit's path
    dependency PdfImageExtractor to FileScope;
}
