package DocDownOffice_OfficePackageGuard {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def OfficePackageGuard {
        doc /* Inspects an Office package before anything parses it: reads every Zip entry, recognizes an XML entry by its content rather than its name, and refuses the package with a plain explanation when any XML entry declares a DTD, which DocDown refuses for safety, finding it without processing it, and refusing the package as well when an entry is still undecided after 1 MiB of whitespace, comments, or declarations; for a Word, Excel, or PowerPoint package it also counts each XML entry's decompressed size and refuses the package when its XML exceeds 1 GiB or its main part, a worksheet, or a structure entry exceeds 256 MiB, streams every XML part to find its deepest element nesting without building a tree, refuses the package when its main part nests beyond the 256-level limit, empties any other part that nests too deeply or exceeds 256 MiB in a rewritten copy (refusing the package when an oversized part's root cannot be read within a bounded probe) and reports those parts by role in one note per reason, removes in the same copy every relationship that names a part the package does not contain and reports how many, and hands every other package on unchanged, so neither a DTD, nor a part that would exhaust memory or overflow the SDK's recursive loader, nor a relationship that would fail its relationship map reaches a parser. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Office/OfficePackageGuard.cs");
            testFiles = ("test/DemaConsulting.DocDown.Office.Tests/OfficePackageGuardTests.cs");
            designFiles = ("docs/design/docdown-office/office-package-guard.md");
            verificationFiles = ("docs/verification/docdown-office/office-package-guard.md");
            requirementFiles = ("docs/reqstream/docdown-office/office-package-guard.yaml");
        }
    }

    // Opens the package read-only to stream each part and list its relationships, and rewrites a copy to remove a relationship
    dependency OfficePackageGuard to SystemIoPackaging;
}