package OtsDependencies {
    private import SoftwareItemMetadata::*;

    doc /* Off-the-shelf (OTS) runtime dependencies of DocDown: the NuGet packages shipped with the DocDown systems. Each is a part of the system that references it, and each unit that uses it declares a dependency on it. */

    part def PdfKitCore {
        doc /* OTS: DemaConsulting.PdfKit.Core. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/pdfkitcore.md");
            verificationFiles = ("docs/verification/ots/pdfkitcore.md");
            requirementFiles = ("docs/reqstream/ots/pdfkitcore.yaml");
        }
    }

    part def PdfKitLayout {
        doc /* OTS: DemaConsulting.PdfKit.Layout. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/pdfkitlayout.md");
            verificationFiles = ("docs/verification/ots/pdfkitlayout.md");
            requirementFiles = ("docs/reqstream/ots/pdfkitlayout.yaml");
        }
    }

    part def PdfKitCjk {
        doc /* OTS: DemaConsulting.PdfKit.CJK. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/pdfkitcjk.md");
            verificationFiles = ("docs/verification/ots/pdfkitcjk.md");
            requirementFiles = ("docs/reqstream/ots/pdfkitcjk.yaml");
        }
    }

    part def OpenXml {
        doc /* OTS: DocumentFormat.OpenXml. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/openxml.md");
            verificationFiles = ("docs/verification/ots/openxml.md");
            requirementFiles = ("docs/reqstream/ots/openxml.yaml");
        }
    }

    part def SystemIoPackaging {
        doc /* OTS: System.IO.Packaging. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/systemiopackaging.md");
            verificationFiles = ("docs/verification/ots/systemiopackaging.md");
            requirementFiles = ("docs/reqstream/ots/systemiopackaging.yaml");
        }
    }

    part def CanvasNet {
        doc /* OTS: DemaConsulting.CanvasNet. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/canvasnet.md");
            verificationFiles = ("docs/verification/ots/canvasnet.md");
            requirementFiles = ("docs/reqstream/ots/canvasnet.yaml");
        }
    }

    part def CanvasNetPdf {
        doc /* OTS: DemaConsulting.CanvasNet.Pdf. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/canvasnetpdf.md");
            verificationFiles = ("docs/verification/ots/canvasnetpdf.md");
            requirementFiles = ("docs/reqstream/ots/canvasnetpdf.yaml");
        }
    }

    part def CanvasNetPptx {
        doc /* OTS: DemaConsulting.CanvasNet.Pptx. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/canvasnetpptx.md");
            verificationFiles = ("docs/verification/ots/canvasnetpptx.md");
            requirementFiles = ("docs/reqstream/ots/canvasnetpptx.yaml");
        }
    }

    part def CanvasNetCharts {
        doc /* OTS: DemaConsulting.CanvasNet.Charts. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/canvasnetcharts.md");
            verificationFiles = ("docs/verification/ots/canvasnetcharts.md");
            requirementFiles = ("docs/reqstream/ots/canvasnetcharts.yaml");
        }
    }

    part def CanvasNetVsdx {
        doc /* OTS: DemaConsulting.CanvasNet.Vsdx. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/canvasnetvsdx.md");
            verificationFiles = ("docs/verification/ots/canvasnetvsdx.md");
            requirementFiles = ("docs/reqstream/ots/canvasnetvsdx.yaml");
        }
    }

    part def CanvasNetSvg {
        doc /* OTS: DemaConsulting.CanvasNet.Svg. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/canvasnetsvg.md");
            verificationFiles = ("docs/verification/ots/canvasnetsvg.md");
            requirementFiles = ("docs/reqstream/ots/canvasnetsvg.yaml");
        }
    }

    part def SystemNumericsTensors {
        doc /* OTS: System.Numerics.Tensors. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/systemnumericstensors.md");
            verificationFiles = ("docs/verification/ots/systemnumericstensors.md");
            requirementFiles = ("docs/reqstream/ots/systemnumericstensors.yaml");
        }
    }

    part def FileScope {
        doc /* OTS: DemaConsulting.FileScope. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/filescope.md");
            verificationFiles = ("docs/verification/ots/filescope.md");
            requirementFiles = ("docs/reqstream/ots/filescope.yaml");
        }
    }

    part def Fonts {
        doc /* OTS: DemaConsulting.Fonts and its font data packages (Liberation, Montserrat, NotoSans, NotoMath, NotoSymbols, NotoEmoji). */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/fonts.md");
            verificationFiles = ("docs/verification/ots/fonts.md");
            requirementFiles = ("docs/reqstream/ots/fonts.yaml");
        }
    }

    part def HelpCards {
        doc /* OTS: DemaConsulting.HelpCards. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/help-cards.md");
            verificationFiles = ("docs/verification/ots/help-cards.md");
            requirementFiles = ("docs/reqstream/ots/help-cards.yaml");
        }
    }

    part def TestResults {
        doc /* OTS: DemaConsulting.TestResults. */

        metadata info : SoftwareInfo {
            designFiles = ("docs/design/ots/testresults.md");
            verificationFiles = ("docs/verification/ots/testresults.md");
            requirementFiles = ("docs/reqstream/ots/testresults.yaml");
        }
    }
}
