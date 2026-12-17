package DocDownPdf_PdfIssueNotes {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def PdfIssueNotes {
        doc /* Turns the problems PdfKit records while reading a document into plain notes aggregated per page and per issue code, skipping informational issues and conditions another note already states, and never quoting PdfKit's messages. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Pdf/PdfIssueNotes.cs");
            testFiles = ("test/DemaConsulting.DocDown.Pdf.Tests/PdfIssueNotesTests.cs");
            designFiles = ("docs/design/docdown-pdf/pdf-issue-notes.md");
            verificationFiles = ("docs/verification/docdown-pdf/pdf-issue-notes.md");
            requirementFiles = ("docs/reqstream/docdown-pdf/pdf-issue-notes.yaml");
        }
    }

    // Reads the kind, severity, code, page, and limit name of PdfKit's issue records
    dependency PdfIssueNotes to PdfKitCore;
}
