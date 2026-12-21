using System.Globalization;
using DemaConsulting.DocDown.Office.Tests.TestData;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using D = DocumentFormat.OpenXml.Drawing;
using S = DocumentFormat.OpenXml.Spreadsheet;
using Tc = DocumentFormat.OpenXml.Office2019.Excel.ThreadedComments;
using Xdr = DocumentFormat.OpenXml.Drawing.Spreadsheet;

namespace DemaConsulting.DocDown.Office.Tests.Excel.TestData;

/// <summary>
///     Builds every workbook the test suite needs, at test time, from the Open XML SDK.
/// </summary>
/// <remarks>
///     No binary <c>.xlsx</c> is committed to this repository. Each fixture is synthesized here when
///     the test that needs it runs, which keeps the repository text-only and makes the exact content
///     of every fixture readable in the same place it is asserted against. All members are static and
///     pure apart from their allocations.
/// </remarks>
public static class XlsxFixtures
{
    /// <summary>
    ///     A deliberately long prose block, longer than any spreadsheet display column, used to prove
    ///     the extractor preserves cell text at full length and never truncates it.
    /// </summary>
    public const string LongProse =
        "The coolant loop shall maintain a regulated supply pressure of no less than 40 psi at the "
        + "inlet under all documented operating conditions, including the worst-case simultaneous "
        + "draw of both the primary and secondary outlets, and shall recover to nominal within two "
        + "seconds of a transient, as recorded in the review transcript pasted verbatim into this "
        + "cell so that the requirement quotation survives extraction without being clipped.";

    /// <summary>
    ///     Builds arbitrary bytes for a legacy <c>.xls</c> fixture whose content is never read.
    /// </summary>
    /// <returns>Placeholder bytes.</returns>
    /// <remarks>Used where selection fails before any extractor opens the workbook.</remarks>
    public static byte[] LegacyXlsBytes() => "This is a placeholder for a legacy binary Excel workbook."u8.ToArray();

    /// <summary>
    ///     Builds a workbook with two worksheets: a prose sheet carrying a long requirement quotation
    ///     and a calculations sheet carrying numeric inputs and a formula with its cached value.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] TwoSheetWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();

        AddSheet(workbookPart, sheets, "Requirements", 1U,
        [
            InlineStringCell("A1", "Coolant Pressure Requirement"),
            InlineStringCell("A2", LongProse)
        ]);

        AddSheet(workbookPart, sheets, "Calculations", 2U,
        [
            NumberCell("A1", "2"),
            NumberCell("A2", "3"),
            FormulaCell("A3", "A1+A2", "5")
        ]);

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook with a single empty worksheet, to exercise the empty-sheet path.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] EmptySheetWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        AddSheet(workbookPart, sheets, "Blank", 1U, []);
        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose single worksheet carries one legacy cell comment and no threaded
    ///     comment, representing a workbook authored before threaded comments existed.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] LegacyCommentWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        var worksheetPart = AddSheet(workbookPart, sheets, "Sheet1", 1U,
        [
            InlineStringCell("B7", "40 psi")
        ]);

        AddLegacyComments(worksheetPart, ["Dana Reyes"], [("B7", 0U, "Confirm this against the test report.")]);

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose single worksheet carries one threaded comment and no legacy
    ///     comment at all, representing the threaded part read in isolation.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] ThreadedCommentWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        var worksheetPart = AddSheet(workbookPart, sheets, "Sheet1", 1U,
        [
            InlineStringCell("C3", "12 kg")
        ]);

        AddPersons(workbookPart, [("{AAAA}", "Morgan Patel")]);
        AddThreadedComments(worksheetPart, [("C3", "{AAAA}", "This mass excludes the bracket.")]);

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose single worksheet carries a threaded comment and the
    ///     backward-compatibility legacy comment Excel writes beside it on the same cell, so the
    ///     deduplication rule can be exercised.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     The legacy entry stands in for the placeholder a spreadsheet application writes so older
    ///     readers still see something on the cell. Its text is deliberately different from the
    ///     threaded text, so a test can tell which of the two the reader kept.
    /// </remarks>
    public static byte[] ThreadedAndLegacyCommentWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        var worksheetPart = AddSheet(workbookPart, sheets, "Sheet1", 1U,
        [
            InlineStringCell("D5", "Pending")
        ]);

        AddLegacyComments(worksheetPart, ["Morgan Patel"], [("D5", 0U, "Comment placeholder for older readers.")]);
        AddPersons(workbookPart, [("{AAAA}", "Morgan Patel")]);
        AddThreadedComments(worksheetPart, [("D5", "{AAAA}", "Threaded remark that supersedes the placeholder.")]);

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose single worksheet carries a multi-reply threaded conversation on one
    ///     cell — with its backward-compatibility legacy entry — a plain legacy comment on an earlier
    ///     cell, and a second cell commented only in the threaded part.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     This fixture exists to pin the two halves of the ordering rule that a single-comment
    ///     workbook cannot show. The conversation on <c>B2</c> runs to three turns so a reader can see
    ///     whether replies keep the order they were written in; <c>A1</c> is legacy-only and sits
    ///     before it so the legacy part's cell order is what the walk follows; and <c>Z9</c> is
    ///     threaded-only, placed on a cell that sorts last, so it can only arrive at the end by being
    ///     appended rather than by luck of the sheet layout. Each author is distinct so attribution
    ///     and ordering can be asserted together.
    /// </remarks>
    public static byte[] ThreadedReplyOrderingWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        var worksheetPart = AddSheet(workbookPart, sheets, "Sheet1", 1U,
        [
            InlineStringCell("A1", "Inlet"),
            InlineStringCell("B2", "Pending"),
            InlineStringCell("Z9", "Tail")
        ]);

        AddLegacyComments(
            worksheetPart,
            ["Dana Reyes", "Morgan Patel"],
            [
                ("A1", 0U, "Inlet value is provisional."),
                ("B2", 1U, "Comment placeholder for older readers.")
            ]);

        AddPersons(
            workbookPart,
            [("{AAAA}", "Morgan Patel"), ("{BBBB}", "Sam Whitfield"), ("{CCCC}", "Dana Reyes")]);

        AddThreadedComments(
            worksheetPart,
            [
                ("B2", "{AAAA}", "This mass excludes the bracket."),
                ("B2", "{BBBB}", "Agreed - add the bracket to the next revision."),
                ("B2", "{CCCC}", "Revision issued, closing this."),
                ("Z9", "{BBBB}", "This trailing cell was never reviewed.")
            ]);

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a two-sheet workbook with a comment on each sheet, so comment-to-sheet attribution
    ///     can be proven rather than assumed from a single-sheet case.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] MultiSheetCommentWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();

        var firstPart = AddSheet(workbookPart, sheets, "Inputs", 1U, [InlineStringCell("A1", "Inlet")]);
        AddLegacyComments(firstPart, ["Dana Reyes"], [("A1", 0U, "Inlet value is provisional.")]);

        var secondPart = AddSheet(workbookPart, sheets, "Results", 2U, [InlineStringCell("B2", "Pass")]);
        AddLegacyComments(secondPart, ["Sam Whitfield"], [("B2", 0U, "Rerun after the firmware update.")]);

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose single worksheet carries a cell and one embedded PNG picture with
    ///     an authored description, so the image reader and the sink-write pipeline can be exercised.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] ImageWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();

        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new S.SheetData();
        var row = new S.Row();
        row.AppendChild(InlineStringCell("A1", "Chart data"));
        sheetData.AppendChild(row);
        var worksheet = new S.Worksheet();
        worksheet.AppendChild(sheetData);

        var drawingsPart = worksheetPart.AddNewPart<DrawingsPart>();
        var imagePart = drawingsPart.AddImagePart(ImagePartType.Png);
        using (var stream = imagePart.GetStream(FileMode.Create, FileAccess.Write))
        {
            stream.Write([10, 20, 30, 40, 50], 0, 5);
        }

        var relationshipId = drawingsPart.GetIdOfPart(imagePart);
        drawingsPart.WorksheetDrawing = BuildWorksheetDrawing(relationshipId);

        worksheet.AppendChild(new S.Drawing { Id = worksheetPart.GetIdOfPart(drawingsPart) });
        worksheetPart.Worksheet = worksheet;

        sheets.AppendChild(new S.Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = 1U,
            Name = "Charts"
        });

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose single worksheet carries a cell and one embedded EMF vector
    ///     metafile picture with an authored description, so the vector-passthrough caveat can be
    ///     exercised end to end.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] VectorImageWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();

        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new S.SheetData();
        var row = new S.Row();
        row.AppendChild(InlineStringCell("A1", "Schematic data"));
        sheetData.AppendChild(row);
        var worksheet = new S.Worksheet();
        worksheet.AppendChild(sheetData);

        var drawingsPart = worksheetPart.AddNewPart<DrawingsPart>();
        var imagePart = drawingsPart.AddImagePart(ImagePartType.Emf);
        using (var stream = imagePart.GetStream(FileMode.Create, FileAccess.Write))
        {
            stream.Write([0x01, 0x00, 0x00, 0x00, 0x45, 0x4D, 0x46, 0x20], 0, 8);
        }

        var relationshipId = drawingsPart.GetIdOfPart(imagePart);
        drawingsPart.WorksheetDrawing = BuildWorksheetDrawing(relationshipId);

        worksheet.AppendChild(new S.Drawing { Id = worksheetPart.GetIdOfPart(drawingsPart) });
        worksheetPart.Worksheet = worksheet;

        sheets.AppendChild(new S.Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = 1U,
            Name = "Schematics"
        });

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose single worksheet anchors one line chart with cached category and
    ///     value data, so the chart reader's package walk can be exercised end to end.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     The chart part XML is written directly rather than assembled from the typed chart classes,
    ///     because what this fixture must pin is the exact on-disk grammar a real chart uses — the
    ///     cached <c>c:numCache</c> points the reader recovers. Every value is invented: a fictional
    ///     vessel's pressure over time, belonging to no real document.
    /// </remarks>
    public static byte[] ChartWorkbook() => ChartWorkbookWith(ChartPartXml);

    /// <summary>
    ///     Builds the chart workbook of <see cref="ChartWorkbook"/> with the given chart part XML.
    /// </summary>
    /// <param name="chartXml">The chart part's content, written as raw bytes without being parsed.</param>
    /// <returns>The workbook bytes.</returns>
    private static byte[] ChartWorkbookWith(string chartXml) => Build(workbookPart =>
    {
        var sheets = new S.Sheets();

        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new S.SheetData();
        var row = new S.Row();
        row.AppendChild(InlineStringCell("A1", "Pressure log"));
        sheetData.AppendChild(row);
        var worksheet = new S.Worksheet();
        worksheet.AppendChild(sheetData);

        var drawingsPart = worksheetPart.AddNewPart<DrawingsPart>();
        var chartPart = drawingsPart.AddNewPart<ChartPart>();
        using (var stream = chartPart.GetStream(FileMode.Create, FileAccess.Write))
        using (var writer = new StreamWriter(stream))
        {
            writer.Write(chartXml);
        }

        drawingsPart.WorksheetDrawing = BuildChartDrawing(drawingsPart.GetIdOfPart(chartPart));

        worksheet.AppendChild(new S.Drawing { Id = worksheetPart.GetIdOfPart(drawingsPart) });
        worksheetPart.Worksheet = worksheet;

        sheets.AppendChild(new S.Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = 1U,
            Name = "Pressure"
        });

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose single worksheet's drawing relates to the supplied chart parts and
    ///     anchors graphic frames that cite them in a chosen order.
    /// </summary>
    /// <param name="chartParts">
    ///     The chart parts to relate, in relationship order: chart XML for a classic chart part, or
    ///     <see langword="null"/> for an extended chart part with no content.
    /// </param>
    /// <param name="frames">
    ///     The part index each graphic frame cites, in drawing order; <c>-1</c> cites a relationship
    ///     id the package does not declare.
    /// </param>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     The chart XML is whatever the caller passes, so malformed content can be written into a
    ///     genuine chart part; the part, the relationships, and the frames are built by the Open XML SDK.
    /// </remarks>
    public static byte[] ChartLayoutWorkbook(IReadOnlyList<string?> chartParts, IReadOnlyList<int> frames) =>
        Build(workbookPart =>
        {
            var sheets = new S.Sheets();
            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var worksheet = new S.Worksheet();
            worksheet.AppendChild(new S.SheetData());

            var drawingsPart = worksheetPart.AddNewPart<DrawingsPart>();
            var partIds = new List<string>();
            foreach (var xml in chartParts)
            {
                if (xml is null)
                {
                    partIds.Add(drawingsPart.GetIdOfPart(drawingsPart.AddNewPart<ExtendedChartPart>()));
                    continue;
                }

                var chartPart = drawingsPart.AddNewPart<ChartPart>();
                using var stream = chartPart.GetStream(FileMode.Create, FileAccess.Write);
                using var writer = new StreamWriter(stream);
                writer.Write(xml);
                writer.Flush();
                partIds.Add(drawingsPart.GetIdOfPart(chartPart));
            }

            drawingsPart.WorksheetDrawing = BuildChartDrawing(
                frames.Select(index => index < 0 ? "rIdUndeclared" : partIds[index]).ToList());
            worksheet.AppendChild(new S.Drawing { Id = worksheetPart.GetIdOfPart(drawingsPart) });
            worksheetPart.Worksheet = worksheet;

            sheets.AppendChild(new S.Sheet
            {
                Id = workbookPart.GetIdOfPart(worksheetPart),
                SheetId = 1U,
                Name = "Charts"
            });
            workbookPart.Workbook!.AppendChild(sheets);
        });

    /// <summary>
    ///     The chart part XML of <see cref="ChartWorkbook"/>: an authored title, both axis titles, and
    ///     three cached points.
    /// </summary>
    /// <remarks>
    ///     Entirely invented content describing a fictional pressure vessel, so no confidential
    ///     material from any real workbook can reach this repository.
    /// </remarks>
    public const string ChartPartXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
        + "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" "
        + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><c:chart>"
        + "<c:title><c:tx><c:rich><a:p><a:r><a:t>Tank Pressure Trend</a:t></a:r></a:p></c:rich></c:tx></c:title>"
        + "<c:plotArea><c:lineChart><c:ser><c:tx><c:v>Vessel A</c:v></c:tx>"
        + "<c:cat><c:numRef><c:f>Pressure!$A$2:$A$4</c:f><c:numCache><c:formatCode>General</c:formatCode>"
        + "<c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>0</c:v></c:pt><c:pt idx=\"1\"><c:v>5</c:v></c:pt>"
        + "<c:pt idx=\"2\"><c:v>10</c:v></c:pt></c:numCache></c:numRef></c:cat>"
        + "<c:val><c:numRef><c:f>Pressure!$B$2:$B$4</c:f><c:numCache><c:formatCode>0.0</c:formatCode>"
        + "<c:ptCount val=\"3\"/><c:pt idx=\"0\"><c:v>101.3</c:v></c:pt><c:pt idx=\"1\"><c:v>104.8</c:v></c:pt>"
        + "<c:pt idx=\"2\"><c:v>109.2</c:v></c:pt></c:numCache></c:numRef></c:val></c:ser></c:lineChart>"
        + "<c:catAx><c:title><c:tx><c:rich><a:p><a:r><a:t>Elapsed time (min)</a:t></a:r></a:p></c:rich></c:tx>"
        + "</c:title></c:catAx>"
        + "<c:valAx><c:title><c:tx><c:rich><a:p><a:r><a:t>Pressure (kPa)</a:t></a:r></a:p></c:rich></c:tx>"
        + "</c:title></c:valAx></c:plotArea></c:chart></c:chartSpace>";

    /// <summary>
    ///     Builds a workbook whose single worksheet's drawing carries text shapes: one with a line break
    ///     inside a paragraph and a second paragraph, one with no text, and one nested in a group.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>Every string is invented; the shapes annotate a fictional bearing assembly.</remarks>
    public static byte[] ShapeTextWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();

        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new S.SheetData();
        var row = new S.Row();
        row.AppendChild(InlineStringCell("A1", "Layout"));
        sheetData.AppendChild(row);
        var worksheet = new S.Worksheet();
        worksheet.AppendChild(sheetData);

        var drawingsPart = worksheetPart.AddNewPart<DrawingsPart>();
        var drawing = new Xdr.WorksheetDrawing();
        drawing.AppendChild(ShapeAnchor(
            2U,
            With(new D.Paragraph(), Run("Bearing"), new D.Break(), Run("retainer")),
            With(new D.Paragraph(), Run("Part LX-4120"))));
        drawing.AppendChild(ShapeAnchor(3U, With(new D.Paragraph(), new D.EndParagraphRunProperties())));

        var group = new Xdr.GroupShape(
            new Xdr.NonVisualGroupShapeProperties(
                new Xdr.NonVisualDrawingProperties { Id = 4U, Name = "Group 4" },
                new Xdr.NonVisualGroupShapeDrawingProperties()),
            new Xdr.GroupShapeProperties(),
            BuildShape(5U, With(new D.Paragraph(), Run("Grouped callout"))));
        drawing.AppendChild(new Xdr.OneCellAnchor(
            new Xdr.FromMarker(
                new Xdr.ColumnId("3"), new Xdr.ColumnOffset("0"), new Xdr.RowId("3"), new Xdr.RowOffset("0")),
            new Xdr.Extent { Cx = 100L, Cy = 100L },
            group,
            new Xdr.ClientData()));
        drawingsPart.WorksheetDrawing = drawing;

        worksheet.AppendChild(new S.Drawing { Id = worksheetPart.GetIdOfPart(drawingsPart) });
        worksheetPart.Worksheet = worksheet;

        sheets.AppendChild(new S.Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = 1U,
            Name = "Layout"
        });

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook with two worksheets, each showing its own distinct embedded PNG picture.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] TwoSheetImageWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        for (var index = 1; index <= 2; index++)
        {
            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var sheetData = new S.SheetData();
            var row = new S.Row();
            row.AppendChild(InlineStringCell("A1", "Sheet " + index.ToString(CultureInfo.InvariantCulture)));
            sheetData.AppendChild(row);
            var worksheet = new S.Worksheet();
            worksheet.AppendChild(sheetData);

            var drawingsPart = worksheetPart.AddNewPart<DrawingsPart>();
            var imagePart = drawingsPart.AddImagePart(ImagePartType.Png);
            using (var stream = imagePart.GetStream(FileMode.Create, FileAccess.Write))
            {
                stream.Write([(byte)index, 2, 3], 0, 3);
            }

            drawingsPart.WorksheetDrawing = BuildWorksheetDrawing(drawingsPart.GetIdOfPart(imagePart));
            worksheet.AppendChild(new S.Drawing { Id = worksheetPart.GetIdOfPart(drawingsPart) });
            worksheetPart.Worksheet = worksheet;

            sheets.AppendChild(new S.Sheet
            {
                Id = workbookPart.GetIdOfPart(worksheetPart),
                SheetId = (uint)index,
                Name = "Pictures" + index.ToString(CultureInfo.InvariantCulture)
            });
        }

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook with two worksheets whose drawings both relate to one and the same image
    ///     part, so a single picture file is shown on both sheets.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] SharedImagePartWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        ImagePart? sharedImage = null;
        for (var index = 1; index <= 2; index++)
        {
            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var sheetData = new S.SheetData();
            var row = new S.Row();
            row.AppendChild(InlineStringCell("A1", "Sheet " + index.ToString(CultureInfo.InvariantCulture)));
            sheetData.AppendChild(row);
            var worksheet = new S.Worksheet();
            worksheet.AppendChild(sheetData);

            var drawingsPart = worksheetPart.AddNewPart<DrawingsPart>();
            if (sharedImage is null)
            {
                sharedImage = drawingsPart.AddImagePart(ImagePartType.Png);
                using var stream = sharedImage.GetStream(FileMode.Create, FileAccess.Write);
                stream.Write([9, 8, 7], 0, 3);
            }
            else
            {
                drawingsPart.AddPart(sharedImage);
            }

            drawingsPart.WorksheetDrawing = BuildWorksheetDrawing(drawingsPart.GetIdOfPart(sharedImage));
            worksheet.AppendChild(new S.Drawing { Id = worksheetPart.GetIdOfPart(drawingsPart) });
            worksheetPart.Worksheet = worksheet;

            sheets.AppendChild(new S.Sheet
            {
                Id = workbookPart.GetIdOfPart(worksheetPart),
                SheetId = (uint)index,
                Name = "Shared" + index.ToString(CultureInfo.InvariantCulture)
            });
        }

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose single worksheet carries a shared-string cell, boolean cells, a
    ///     decimal cell, and two merged ranges.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] TypedAndMergedWorkbook() => Build(workbookPart =>
    {
        var sharedStrings = workbookPart.AddNewPart<SharedStringTablePart>();
        sharedStrings.SharedStringTable = With(
            new S.SharedStringTable(), With(new S.SharedStringItem(), new S.Text("Shared header")));
        sharedStrings.SharedStringTable.Save();

        var sheets = new S.Sheets();
        var worksheetPart = AddSheet(workbookPart, sheets, "Typed", 1U,
        [
            TypedCell("A1", "0", S.CellValues.SharedString),
            TypedCell("B1", "1", S.CellValues.Boolean),
            TypedCell("C1", "0", S.CellValues.Boolean),
            NumberCell("D1", "3.14159")
        ]);
        worksheetPart.Worksheet!.AppendChild(With(
            new S.MergeCells(),
            new S.MergeCell { Reference = "A3:B3" },
            new S.MergeCell { Reference = "D4:E5" },
            new S.MergeCell()));

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a valid Open XML spreadsheet package that has no workbook part.
    /// </summary>
    /// <returns>The package bytes.</returns>
    public static byte[] NoWorkbookPartBytes()
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            document.PackageProperties.Title = "No workbook";
        }

        return stream.ToArray();
    }

    /// <summary>The SpreadsheetML namespace, for parts the containment fixtures write as raw XML.</summary>
    private const string SpreadsheetNamespace = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    /// <summary>The content type of a workbook's main part.</summary>
    private const string WorkbookContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";

    /// <summary>
    ///     Builds a workbook with one ordinary worksheet and one whose XML nests 301 levels deep.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     The deep worksheet is past the guard's limit, so it is set aside and read as empty while the
    ///     ordinary sheet is still read. Its part is written as raw XML, because the SDK serializes a DOM
    ///     by recursion. Invented text only.
    /// </remarks>
    public static byte[] DeeplyNestedSheetWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        AddSheet(workbookPart, sheets, "Readable", 1U, [InlineStringCell("A1", "Cell on the readable sheet")]);

        var deepPart = workbookPart.AddNewPart<WorksheetPart>();
        using (var xml = OfficePackageEditor.AsStream(
            $"<x:worksheet xmlns:x=\"{SpreadsheetNamespace}\"><x:sheetData/>{OfficePackageEditor.Nested(300)}</x:worksheet>"))
        {
            deepPart.FeedData(xml);
        }

        sheets.AppendChild(new S.Sheet { Id = workbookPart.GetIdOfPart(deepPart), SheetId = 2U, Name = "Deep" });
        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a two-sheet workbook whose workbook part declares a data-connections relationship to a
    ///     part the package does not contain.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     The shape of a damaged real-world workbook: the relationship names <c>connections.xml</c>, but
    ///     no such entry exists, which makes the Open XML SDK fail the whole relationship map of the
    ///     workbook part. Invented content only.
    /// </remarks>
    public static byte[] RelationshipToMissingPartWorkbook() => OfficePackageEditor.AddRelationship(
        TwoSheetWorkbook(),
        WorkbookContentType,
        "connections.xml",
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/connections",
        System.IO.Packaging.TargetMode.Internal);

    /// <summary>
    ///     Builds a workbook whose workbook part opens with a document type declaration (DTD).
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     The declaration defines one harmless internal entity and nothing references it: the presence
    ///     of a DTD alone is what DocDown refuses.
    /// </remarks>
    public static byte[] WorkbookWithDtd() => OfficePackageEditor.ReplaceFirstPart(
        TwoSheetWorkbook(),
        WorkbookContentType,
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>"
        + "<!DOCTYPE x:workbook [<!ENTITY greeting \"hello\">]>"
        + $"<x:workbook xmlns:x=\"{SpreadsheetNamespace}\"><x:sheets/></x:workbook>");

    /// <summary>
    ///     Builds a workbook whose workbook part nests 301 levels deep.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>The main part is past the guard's limit, so the workbook cannot be read at all.</remarks>
    public static byte[] DeeplyNestedWorkbookPart() => OfficePackageEditor.ReplaceFirstPart(
        TwoSheetWorkbook(),
        WorkbookContentType,
        $"<x:workbook xmlns:x=\"{SpreadsheetNamespace}\">{OfficePackageEditor.Nested(300)}</x:workbook>");

    /// <summary>The content type of a worksheet part.</summary>
    private const string WorksheetContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";

    /// <summary>The content type of a legacy comments part.</summary>
    private const string CommentsContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.comments+xml";

    /// <summary>
    ///     The decompressed size the oversized fixtures exceed: 256 MiB, the guard's per-part cap.
    /// </summary>
    /// <remarks>Written as a literal because the fixtures are also compiled into the fuzz harness, which cannot see the guard.</remarks>
    private const long PartCapBytes = 256L * 1024 * 1024;

    /// <summary>
    ///     Builds the chart workbook with its chart part declaring a DTD whose entity names the chart.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     The chart reader parses chart XML itself rather than through the Open XML SDK, so this proves
    ///     that path refuses a DTD too. The entity expands to
    ///     <see cref="OfficePackageEditor.EntityExpansionText"/>, which must appear in no output.
    /// </remarks>
    public static byte[] ChartWorkbookWithDtd() => ChartWorkbookWith(
        OfficePackageEditor.WithDtd(ChartPartXml.Replace(
            "Tank Pressure Trend", OfficePackageEditor.EntityReference, StringComparison.Ordinal)));

    /// <summary>
    ///     Builds the two-sheet workbook with its first worksheet holding more than 256 MiB of inline-string cells.
    /// </summary>
    /// <returns>The workbook bytes, a few hundred kilobytes, because the repeated cells compress so well.</returns>
    /// <remarks>
    ///     The shape of a decompression bomb: a small file whose worksheet the Open XML SDK would
    ///     materialize whole. Every cell repeats the same invented text and reference, which the guard
    ///     never parses, because it refuses the sheet by size first.
    /// </remarks>
    public static byte[] OversizedSheetWorkbook() => OfficePackageEditor.StreamFirstPart(
        TwoSheetWorkbook(),
        WorksheetContentType,
        stream => OfficePackageEditor.WriteRepeated(
            stream,
            $"<x:worksheet xmlns:x=\"{SpreadsheetNamespace}\"><x:sheetData><x:row r=\"1\">",
            "<x:c r=\"A1\" t=\"inlineStr\"><x:is><x:t>Oversized sheet filler</x:t></x:is></x:c>",
            "</x:row></x:sheetData></x:worksheet>",
            PartCapBytes));

    /// <summary>
    ///     Builds the legacy-comment workbook with its comments part holding more than 256 MiB of comments.
    /// </summary>
    /// <returns>The workbook bytes, a few hundred kilobytes, because the repeated comments compress so well.</returns>
    /// <remarks>
    ///     A comments part is not the workbook's content, so it is set aside with a note while the
    ///     worksheet's cells are still extracted. Invented text only.
    /// </remarks>
    public static byte[] OversizedCommentsWorkbook() => OfficePackageEditor.StreamFirstPart(
        LegacyCommentWorkbook(),
        CommentsContentType,
        stream => OfficePackageEditor.WriteRepeated(
            stream,
            $"<x:comments xmlns:x=\"{SpreadsheetNamespace}\"><x:authors><x:author>Filler</x:author></x:authors><x:commentList>",
            "<x:comment ref=\"B7\" authorId=\"0\"><x:text><x:t>Oversized comment filler</x:t></x:text></x:comment>",
            "</x:commentList></x:comments>",
            PartCapBytes));

    /// <summary>
    ///     Builds a workbook whose single worksheet carries inline-string cells, one of them with
    ///     rich-text runs.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] InlineStringWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        var richCell = new S.Cell { CellReference = "A2", DataType = S.CellValues.InlineString };
        richCell.AppendChild(With(
            new S.InlineString(),
            With(new S.Run(), new S.Text("Rich ")),
            With(new S.Run(), new S.Text("text"))));
        AddSheet(workbookPart, sheets, "Inline", 1U, [InlineStringCell("A1", "Plain inline text"), richCell]);
        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose single worksheet carries two error cells and a date-serial cell.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] ErrorAndDateSerialWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        AddSheet(workbookPart, sheets, "Values", 1U,
        [
            TypedCell("A1", "#DIV/0!", S.CellValues.Error),
            TypedCell("B1", "45292.5", S.CellValues.Number),
            TypedCell("C1", "#N/A", S.CellValues.Error)
        ]);
        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose legacy comment cites an author index the comments part does not
    ///     list and whose threaded comment cites a person identifier the person part does not list.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] UnresolvedAuthorWorkbook() => Build(workbookPart =>
    {
        var sheets = new S.Sheets();
        var worksheetPart = AddSheet(workbookPart, sheets, "Sheet1", 1U,
        [
            InlineStringCell("B7", "40 psi"),
            InlineStringCell("C3", "12 kg")
        ]);

        AddLegacyComments(worksheetPart, ["Dana Reyes"], [("B7", 5U, "Legacy remark with an unlisted author.")]);
        AddPersons(workbookPart, [("{AAAA}", "Morgan Patel")]);
        AddThreadedComments(worksheetPart, [("C3", "{ZZZZ}", "Threaded remark with an unlisted person.")]);

        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose package declares core properties.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    public static byte[] CorePropertiesWorkbook() => Build(workbookPart =>
    {
        var properties = workbookPart.OpenXmlPackage.PackageProperties;
        properties.Creator = "Dana Reyes";
        properties.Title = "Quarterly figures";
        properties.Created = new DateTime(2024, 3, 5, 10, 30, 0, DateTimeKind.Utc);

        var sheets = new S.Sheets();
        AddSheet(workbookPart, sheets, "Sheet1", 1U, [InlineStringCell("A1", "Value")]);
        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Builds a workbook whose shared-string table holds the supplied strings and whose worksheets
    ///     each hold one shared-string cell per index listed for that sheet.
    /// </summary>
    /// <param name="sharedStrings">The shared-string items, in index order.</param>
    /// <param name="sheets">
    ///     For each worksheet, in order, the shared-string index of each cell; the cells are written to
    ///     column A from row 1 down.
    /// </param>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     Exercises the text limits: a long item referenced many times shows reference amplification,
    ///     and many short items show the item limit. Invented text only.
    /// </remarks>
    public static byte[] SharedStringWorkbook(
        IReadOnlyList<string> sharedStrings, IReadOnlyList<IReadOnlyList<int>> sheets) => Build(workbookPart =>
    {
        var table = new S.SharedStringTable();
        foreach (var text in sharedStrings)
        {
            table.AppendChild(With(new S.SharedStringItem(), new S.Text(text)));
        }

        var sharedStringPart = workbookPart.AddNewPart<SharedStringTablePart>();
        sharedStringPart.SharedStringTable = table;
        sharedStringPart.SharedStringTable.Save();

        var sheetList = new S.Sheets();
        for (var sheet = 0; sheet < sheets.Count; sheet++)
        {
            var cells = sheets[sheet]
                .Select((index, row) => TypedCell(
                    $"A{(row + 1).ToString(CultureInfo.InvariantCulture)}",
                    index.ToString(CultureInfo.InvariantCulture),
                    S.CellValues.SharedString))
                .ToList();
            var number = (sheet + 1).ToString(CultureInfo.InvariantCulture);
            AddSheet(workbookPart, sheetList, $"Sheet{number}", (uint)(sheet + 1), cells);
        }

        workbookPart.Workbook!.AppendChild(sheetList);
    });

    /// <summary>
    ///     Builds a workbook of one worksheet whose cells all refer to one long shared string: the shape
    ///     of a shared-string memory bomb, scaled to the supplied size.
    /// </summary>
    /// <param name="length">The length of the one shared string, in characters.</param>
    /// <param name="references">The number of cells referring to it.</param>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     The table is small to decode, but every reference resolves to the whole string, so the text a
    ///     naive reader would emit is <paramref name="length"/> times <paramref name="references"/>
    ///     characters. The string repeats one letter, so the package stays small.
    /// </remarks>
    public static byte[] AmplifiedSharedStringWorkbook(int length, int references) =>
        SharedStringWorkbook([new string('a', length)], [Enumerable.Repeat(0, references).ToList()]);

    /// <summary>
    ///     Builds a workbook whose shared strings carry rich-text runs, a phonetic run, and padded text.
    /// </summary>
    /// <returns>The workbook bytes.</returns>
    /// <remarks>
    ///     Item 0 is two formatted runs, "Rich " and "text"; item 1 is "Base " with the phonetic run
    ///     "reading" and phonetic properties; item 2 is "  padded  " with its spaces preserved. Cells A1,
    ///     A2, and A3 refer to them in order. Invented text only.
    /// </remarks>
    public static byte[] RichTextAndPhoneticSharedStringWorkbook() => Build(workbookPart =>
    {
        var richText = With(
            new S.SharedStringItem(),
            With(
                new S.Run(),
                With(new S.RunProperties(), new S.Bold()),
                new S.Text("Rich ") { Space = SpaceProcessingModeValues.Preserve }),
            With(new S.Run(), new S.Text("text")));
        var phonetic = With(
            new S.SharedStringItem(),
            new S.Text("Base ") { Space = SpaceProcessingModeValues.Preserve },
            With(new S.PhoneticRun { BaseTextStartIndex = 0U, EndingBaseIndex = 4U }, new S.Text("reading")),
            new S.PhoneticProperties { FontId = 1U });
        var padded = With(
            new S.SharedStringItem(), new S.Text("  padded  ") { Space = SpaceProcessingModeValues.Preserve });

        var sharedStringPart = workbookPart.AddNewPart<SharedStringTablePart>();
        sharedStringPart.SharedStringTable = With(new S.SharedStringTable(), richText, phonetic, padded);
        sharedStringPart.SharedStringTable.Save();

        var sheets = new S.Sheets();
        AddSheet(workbookPart, sheets, "Strings", 1U,
        [
            TypedCell("A1", "0", S.CellValues.SharedString),
            TypedCell("A2", "1", S.CellValues.SharedString),
            TypedCell("A3", "2", S.CellValues.SharedString)
        ]);
        workbookPart.Workbook!.AppendChild(sheets);
    });

    /// <summary>
    ///     Appends children to an element and returns it, so fixtures can build small trees inline.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="parent">The element to fill.</param>
    /// <param name="children">The children to append in order.</param>
    /// <returns>The same element.</returns>
    private static T With<T>(T parent, params OpenXmlElement[] children)
        where T : OpenXmlElement
    {
        foreach (var child in children)
        {
            parent.AppendChild(child);
        }

        return parent;
    }

    /// <summary>
    ///     Builds a drawing run holding the supplied text.
    /// </summary>
    /// <param name="text">The run text.</param>
    /// <returns>The run.</returns>
    private static D.Run Run(string text) => With(new D.Run(), new D.Text(text));

    /// <summary>
    ///     Builds a cell holding a stored value of the supplied data type.
    /// </summary>
    /// <param name="reference">The A1-style cell address.</param>
    /// <param name="value">The stored value.</param>
    /// <param name="type">The cell data type.</param>
    /// <returns>The cell.</returns>
    private static S.Cell TypedCell(string reference, string value, S.CellValues type) =>
        With(new S.Cell { CellReference = reference, DataType = type }, new S.CellValue(value));

    /// <summary>
    ///     Builds an anchored shape carrying the supplied paragraphs.
    /// </summary>
    /// <param name="id">The shape identifier.</param>
    /// <param name="paragraphs">The paragraphs of the shape's text body.</param>
    /// <returns>The anchor holding the shape.</returns>
    private static Xdr.OneCellAnchor ShapeAnchor(uint id, params D.Paragraph[] paragraphs) =>
        new(
            new Xdr.FromMarker(
                new Xdr.ColumnId("1"), new Xdr.ColumnOffset("0"), new Xdr.RowId("1"), new Xdr.RowOffset("0")),
            new Xdr.Extent { Cx = 100L, Cy = 100L },
            BuildShape(id, paragraphs),
            new Xdr.ClientData());

    /// <summary>
    ///     Builds a drawing shape carrying the supplied paragraphs.
    /// </summary>
    /// <param name="id">The shape identifier.</param>
    /// <param name="paragraphs">The paragraphs of the shape's text body.</param>
    /// <returns>The shape.</returns>
    private static Xdr.Shape BuildShape(uint id, params D.Paragraph[] paragraphs)
    {
        var body = new Xdr.TextBody(new D.BodyProperties(), new D.ListStyle());
        foreach (var paragraph in paragraphs)
        {
            body.AppendChild(paragraph);
        }

        return new Xdr.Shape(
            new Xdr.NonVisualShapeProperties(
                new Xdr.NonVisualDrawingProperties
                {
                    Id = id,
                    Name = "Shape " + id.ToString(CultureInfo.InvariantCulture)
                },
                new Xdr.NonVisualShapeDrawingProperties()),
            new Xdr.ShapeProperties(),
            body);
    }

    /// <summary>
    ///     Builds a worksheet drawing anchoring one graphic frame that references the chart part.
    /// </summary>
    /// <param name="relationshipId">The relationship id of the chart part.</param>
    /// <returns>The worksheet drawing.</returns>
    /// <remarks>
    ///     The frame is written with the same graphic-data grammar a spreadsheet application emits, so
    ///     the reader's frame walk is exercised rather than only its relationship sweep.
    /// </remarks>
    private static Xdr.WorksheetDrawing BuildChartDrawing(string relationshipId) =>
        BuildChartDrawing([relationshipId]);

    /// <summary>
    ///     Builds a worksheet drawing anchoring one graphic frame per relationship id, in the order given.
    /// </summary>
    /// <param name="relationshipIds">The relationship id each frame cites, in drawing order.</param>
    /// <returns>The worksheet drawing.</returns>
    private static Xdr.WorksheetDrawing BuildChartDrawing(List<string> relationshipIds)
    {
        var worksheetDrawing = new Xdr.WorksheetDrawing();
        for (var index = 0; index < relationshipIds.Count; index++)
        {
            var chartReference = new DocumentFormat.OpenXml.Drawing.Charts.ChartReference
            {
                Id = relationshipIds[index]
            };
            var graphicData = new D.GraphicData { Uri = "http://schemas.openxmlformats.org/drawingml/2006/chart" };
            graphicData.AppendChild(chartReference);
            var graphic = new D.Graphic();
            graphic.AppendChild(graphicData);

            var frame = new Xdr.GraphicFrame();
            frame.AppendChild(new Xdr.NonVisualGraphicFrameProperties(
                new Xdr.NonVisualDrawingProperties
                {
                    Id = (uint)(index + 2),
                    Name = "Chart " + (index + 1).ToString(CultureInfo.InvariantCulture)
                },
                new Xdr.NonVisualGraphicFrameDrawingProperties()));
            frame.AppendChild(new Xdr.Transform());
            frame.AppendChild(graphic);

            worksheetDrawing.AppendChild(new Xdr.OneCellAnchor(
                new Xdr.FromMarker(
                    new Xdr.ColumnId("1"), new Xdr.ColumnOffset("0"),
                    new Xdr.RowId((index + 1).ToString(CultureInfo.InvariantCulture)), new Xdr.RowOffset("0")),
                new Xdr.Extent { Cx = 100L, Cy = 100L },
                frame,
                new Xdr.ClientData()));
        }

        return worksheetDrawing;
    }

    /// <summary>
    ///     Builds a worksheet drawing anchoring one picture that references the embedded image part.
    /// </summary>
    /// <param name="relationshipId">The relationship id of the embedded image part.</param>
    /// <returns>The worksheet drawing.</returns>
    private static Xdr.WorksheetDrawing BuildWorksheetDrawing(string relationshipId)
    {
        var nonVisualPictureProperties = new Xdr.NonVisualPictureProperties(
            new Xdr.NonVisualDrawingProperties { Id = 2U, Name = "Chart", Description = "Sales chart" },
            new Xdr.NonVisualPictureDrawingProperties());

        var blipFill = new Xdr.BlipFill();
        blipFill.AppendChild(new D.Blip { Embed = relationshipId });
        var stretch = new D.Stretch();
        stretch.AppendChild(new D.FillRectangle());
        blipFill.AppendChild(stretch);

        var picture = new Xdr.Picture();
        picture.AppendChild(nonVisualPictureProperties);
        picture.AppendChild(blipFill);
        picture.AppendChild(new Xdr.ShapeProperties());

        var anchor = new Xdr.OneCellAnchor(
            new Xdr.FromMarker(
                new Xdr.ColumnId("2"), new Xdr.ColumnOffset("0"),
                new Xdr.RowId("2"), new Xdr.RowOffset("0")),
            new Xdr.Extent { Cx = 100L, Cy = 100L },
            picture,
            new Xdr.ClientData());

        var worksheetDrawing = new Xdr.WorksheetDrawing();
        worksheetDrawing.AppendChild(anchor);
        return worksheetDrawing;
    }

    /// <summary>
    ///     Builds a workbook and returns its bytes, applying the supplied population action to the
    ///     workbook part.
    /// </summary>
    /// <param name="populate">The action that adds worksheets to the workbook part.</param>
    /// <returns>The workbook bytes.</returns>
    private static byte[] Build(Action<WorkbookPart> populate)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new S.Workbook();
            populate(workbookPart);
            workbookPart.Workbook.Save();
        }

        return stream.ToArray();
    }

    /// <summary>
    ///     Adds a worksheet carrying the supplied cells and registers it in the sheets collection.
    /// </summary>
    /// <param name="workbookPart">The workbook part.</param>
    /// <param name="sheets">The sheets collection to register the sheet in.</param>
    /// <param name="name">The worksheet name.</param>
    /// <param name="sheetId">The worksheet identifier.</param>
    /// <param name="cells">The cells to place in the worksheet's single row.</param>
    /// <returns>The worksheet part, so a caller may attach comment parts to it.</returns>
    private static WorksheetPart AddSheet(
        WorkbookPart workbookPart, S.Sheets sheets, string name, uint sheetId, IReadOnlyList<S.Cell> cells)
    {
        var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
        var sheetData = new S.SheetData();
        foreach (var cell in cells)
        {
            var row = new S.Row();
            row.AppendChild(cell);
            sheetData.AppendChild(row);
        }

        var worksheet = new S.Worksheet();
        worksheet.AppendChild(sheetData);
        worksheetPart.Worksheet = worksheet;

        sheets.AppendChild(new S.Sheet
        {
            Id = workbookPart.GetIdOfPart(worksheetPart),
            SheetId = sheetId,
            Name = name
        });

        return worksheetPart;
    }

    /// <summary>
    ///     Attaches a legacy comments part to a worksheet, with its own author list.
    /// </summary>
    /// <param name="worksheetPart">The worksheet part to attach the comments to.</param>
    /// <param name="authors">The author names, in the order a comment's author index addresses them.</param>
    /// <param name="comments">Each comment as its cell reference, author index, and text.</param>
    /// <remarks>
    ///     A legacy comment names its author by index into the part's own author list, so the list is
    ///     written here exactly as a spreadsheet application writes it, which is what lets the reader's
    ///     index resolution be exercised rather than bypassed.
    /// </remarks>
    private static void AddLegacyComments(
        WorksheetPart worksheetPart,
        IReadOnlyList<string> authors,
        IReadOnlyList<(string Reference, uint AuthorId, string Text)> comments)
    {
        var authorList = new S.Authors();
        foreach (var author in authors)
        {
            authorList.AppendChild(new S.Author(author));
        }

        var commentList = new S.CommentList();
        foreach (var (reference, authorId, text) in comments)
        {
            var commentText = new S.CommentText();
            var run = new S.Run();
            run.AppendChild(new S.Text(text));
            commentText.AppendChild(run);
            commentList.AppendChild(new S.Comment
            {
                Reference = reference,
                AuthorId = authorId,
                CommentText = commentText
            });
        }

        var part = worksheetPart.AddNewPart<WorksheetCommentsPart>();
        part.Comments = new S.Comments(authorList, commentList);
    }

    /// <summary>
    ///     Attaches a person part to the workbook, naming the people threaded comments cite.
    /// </summary>
    /// <param name="workbookPart">The workbook part.</param>
    /// <param name="persons">Each person as the identifier a threaded comment cites and the display name.</param>
    /// <remarks>
    ///     A threaded comment carries only a person identifier, so without this part no threaded
    ///     comment could be attributed; writing it here is what makes the author-resolution path real.
    /// </remarks>
    private static void AddPersons(
        WorkbookPart workbookPart, IReadOnlyList<(string Id, string DisplayName)> persons)
    {
        var personList = new Tc.PersonList();
        foreach (var (id, displayName) in persons)
        {
            personList.AppendChild(new Tc.Person
            {
                Id = id,
                DisplayName = displayName,
                UserId = displayName,
                ProviderId = "None"
            });
        }

        var part = workbookPart.AddNewPart<WorkbookPersonPart>();
        part.PersonList = personList;
    }

    /// <summary>
    ///     Attaches a threaded comments part to a worksheet.
    /// </summary>
    /// <param name="worksheetPart">The worksheet part to attach the comments to.</param>
    /// <param name="comments">Each comment as its cell reference, person identifier, and text.</param>
    private static void AddThreadedComments(
        WorksheetPart worksheetPart,
        IReadOnlyList<(string Reference, string PersonId, string Text)> comments)
    {
        var threadedComments = new Tc.ThreadedComments();
        var index = 0;
        foreach (var (reference, personId, text) in comments)
        {
            threadedComments.AppendChild(new Tc.ThreadedComment
            {
                Ref = reference,
                PersonId = personId,
                Id = $"{{00000000-0000-0000-0000-{index.ToString("D12", CultureInfo.InvariantCulture)}}}",
                DT = new DateTimeValue(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
                ThreadedCommentText = new Tc.ThreadedCommentText(text)
            });
            index++;
        }

        var part = worksheetPart.AddNewPart<WorksheetThreadedCommentsPart>();
        part.ThreadedComments = threadedComments;
    }

    /// <summary>
    ///     Builds an inline-string cell carrying verbatim text.
    /// </summary>
    /// <param name="reference">The A1-style cell address.</param>
    /// <param name="text">The verbatim text.</param>
    /// <returns>The cell.</returns>
    private static S.Cell InlineStringCell(string reference, string text)
    {
        var inline = new S.InlineString();
        inline.AppendChild(new S.Text(text));
        var cell = new S.Cell
        {
            CellReference = reference,
            DataType = S.CellValues.InlineString
        };
        cell.AppendChild(inline);
        return cell;
    }

    /// <summary>
    ///     Builds a numeric cell carrying its value verbatim.
    /// </summary>
    /// <param name="reference">The A1-style cell address.</param>
    /// <param name="value">The numeric value as stored.</param>
    /// <returns>The cell.</returns>
    private static S.Cell NumberCell(string reference, string value) =>
        new()
        {
            CellReference = reference,
            CellValue = new S.CellValue(value)
        };

    /// <summary>
    ///     Builds a formula cell carrying both the formula and its cached computed value.
    /// </summary>
    /// <param name="reference">The A1-style cell address.</param>
    /// <param name="formula">The formula without a leading equals sign.</param>
    /// <param name="cachedValue">The cached computed value.</param>
    /// <returns>The cell.</returns>
    private static S.Cell FormulaCell(string reference, string formula, string cachedValue)
    {
        var cell = new S.Cell { CellReference = reference };
        cell.AppendChild(new S.CellFormula(formula));
        cell.AppendChild(new S.CellValue(cachedValue));
        return cell;
    }
}
