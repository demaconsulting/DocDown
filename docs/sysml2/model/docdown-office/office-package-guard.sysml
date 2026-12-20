package DocDownOffice_OfficePackageGuard {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def OfficePackageGuard {
        doc /* Measures a Word, Excel, or PowerPoint package before the Open XML SDK loads it: streams every XML part to find its deepest element nesting without building a tree, refuses the package when its main part nests beyond the 256-level limit, empties any other part that does in a rewritten copy and reports those parts by role in one note, removes in the same copy every relationship that names a part the package does not contain and reports how many, and hands every other package on unchanged, so neither a part that would overflow the SDK's recursive loader nor a relationship that would fail its relationship map reaches it; when a read has already failed, it also tells the reader whether the package carries a DTD, which DocDown refuses for safety, and supplies the explanation. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Office/OfficePackageGuard.cs");
            testFiles = ("test/DemaConsulting.DocDown.Office.Tests/OfficePackageGuardTests.cs");
            designFiles = ("docs/design/docdown-office/office-package-guard.md");
            verificationFiles = ("docs/verification/docdown-office/office-package-guard.md");
            requirementFiles = ("docs/reqstream/docdown-office/office-package-guard.yaml");
        }
    }

    // Opens the package read-only to stream each part and list its relationships, and rewrites a copy to empty a part or remove a relationship
    dependency OfficePackageGuard to SystemIoPackaging;
}