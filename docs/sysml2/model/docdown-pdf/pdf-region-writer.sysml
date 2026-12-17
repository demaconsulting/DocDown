package DocDownPdf_PdfRegionWriter {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def PdfRegionWriter {
        doc /* Renders the tables and lists PdfKit's layout analysis finds on a page as GitHub-flavored markdown tables (header row first, merged cells flattened and counted, pipes escaped, caption before the table) and markdown lists (ordered or unordered, meaningful labels kept, nested lists indented). */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Pdf/PdfRegionWriter.cs");
            testFiles = ("test/DemaConsulting.DocDown.Pdf.Tests/PdfRegionWriterTests.cs");
            designFiles = ("docs/design/docdown-pdf/pdf-region-writer.md");
            verificationFiles = ("docs/verification/docdown-pdf/pdf-region-writer.md");
            requirementFiles = ("docs/reqstream/docdown-pdf/pdf-region-writer.yaml");
        }
    }

    // Reads the table and list regions, rows, cells, spans, items, labels, and numbering of PdfKit's layout analysis
    dependency PdfRegionWriter to PdfKitLayout;
}
