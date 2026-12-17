package DocDownPdf_PdfIssueNotes {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def PdfIssueNotes {
        doc /* Turns the problems PdfKit records while reading a document into plain notes, one per issue code for the whole document with at most twenty named pages, skipping informational issues and conditions another note already states, words the bounded page lists the other PDF notes share, and describes a damaged document's issues by code, never quoting PdfKit's messages. */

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
