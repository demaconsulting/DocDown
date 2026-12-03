package DocDownTool_UtilitiesSubsystem {
    public import DocDownTool_PathHelpers::*;
    private import SoftwareItemMetadata::*;

    part def Utilities {
        doc /* The Utilities subsystem: helpers shared by the tool's other subsystems; today it creates the missing folder of an output file before the file is written. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.DocDown.Tool.Tests/Utilities/UtilitiesTests.cs");
            designFiles = ("docs/design/docdown-tool/utilities.md");
            verificationFiles = ("docs/verification/docdown-tool/utilities.md");
            requirementFiles = ("docs/reqstream/docdown-tool/utilities.yaml");
        }

        part pathHelpers : PathHelpers;
    }
}
