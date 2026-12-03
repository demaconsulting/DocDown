package DocDownTool_PathHelpers {
    private import SoftwareItemMetadata::*;

    part def PathHelpers {
        doc /* Creates the missing folder of an output file (the --log and --results files) before the file is written, and lets a folder that cannot be created surface to the caller. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Tool/Utilities/PathHelpers.cs");
            testFiles = ("test/DemaConsulting.DocDown.Tool.Tests/Utilities/PathHelpersTests.cs");
            designFiles = ("docs/design/docdown-tool/utilities/path-helpers.md");
            verificationFiles = ("docs/verification/docdown-tool/utilities/path-helpers.md");
            requirementFiles = ("docs/reqstream/docdown-tool/utilities/path-helpers.yaml");
        }
    }
}
