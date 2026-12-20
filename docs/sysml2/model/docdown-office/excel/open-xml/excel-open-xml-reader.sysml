package DocDownOffice_ExcelOpenXmlReader {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;
    private import DocDownOffice_OfficePackageGuard::*;

    part def ExcelOpenXmlReader {
        doc /* The one place that touches the Open XML spreadsheet object model: streams the shared-string table and resolves shared strings within the workbook text limits (16,000,000 characters of cell text, 1,048,576 shared strings), skipping whole and counting the cells beyond them, walks each worksheet in workbook order, keeps only cells that carry a value or a formula, never truncates a value, keeps a formula alongside its value and address, reads each worksheet's reviewer comments from both the legacy and the modern threaded grammars and reports a cell carrying both only once by preferring the threaded comment, and delegates the drawing layer to the image, chart, and drawing-text readers. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Office/Excel/OpenXml/ExcelOpenXmlReader.cs");
            testFiles = ("test/DemaConsulting.DocDown.Office.Tests/Excel/OpenXml/ExcelOpenXmlReaderTests.cs");
            designFiles = ("docs/design/docdown-office/excel/open-xml/excel-open-xml-reader.md");
            verificationFiles = ("docs/verification/docdown-office/excel/open-xml/excel-open-xml-reader.md");
            requirementFiles = ("docs/reqstream/docdown-office/excel/open-xml/excel-open-xml-reader.yaml");
        }
    }

    // Opens the workbook package and reads its sheets, cells, and comments through the Open XML SDK
    dependency ExcelOpenXmlReader to OpenXml;

    // Has every part measured before the SDK loads the package, so a part nested too deeply never reaches the SDK
    dependency ExcelOpenXmlReader to OfficePackageGuard;
}
