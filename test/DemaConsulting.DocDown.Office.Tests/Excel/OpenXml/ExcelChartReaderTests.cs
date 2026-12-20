using System.Text;
using DemaConsulting.DocDown.Excel.OpenXml;
using DemaConsulting.DocDown.Office.Tests.Excel.TestData;
using DemaConsulting.DocDown.Office.Tests.TestData;
using DocumentFormat.OpenXml.Packaging;

namespace DemaConsulting.DocDown.Office.Tests.Excel.OpenXml;

/// <summary>
///     Unit tests for <see cref="ExcelChartReader"/>, exercising the cached-data parsing rules
///     against hand-written chart XML with no package behind it.
/// </summary>
/// <remarks>
///     Every chart in these tests is invented: the titles, series names, axis labels, and numbers
///     describe a fictional test rig and come from no real document.
/// </remarks>
public class ExcelChartReaderTests
{
    /// <summary>
    ///     Proves chart XML that declares a DTD is refused with an <see cref="System.Xml.XmlException"/>
    ///     rather than parsed, so the entity it defines never becomes the chart's title.
    /// </summary>
    [Fact]
    public void ExcelChartReader_ReadChartData_ChartWithDtd_ThrowsXmlException()
    {
        // Arrange: chart XML whose title is an entity its own DTD defines
        var xml = OfficePackageEditor.WithDtd(XlsxFixtures.ChartPartXml.Replace(
            "Tank Pressure Trend", OfficePackageEditor.EntityReference, StringComparison.Ordinal));

        // Act / Assert: the DTD is prohibited, so reading fails instead of expanding the entity
        Assert.Throws<System.Xml.XmlException>(() => ExcelChartReader.ReadChartData(ToStream(xml)));
    }

    /// <summary>
    ///     Proves a single-series line chart yields its authored title, axis titles, categories, and
    ///     values, which is the whole reason cached data beats a picture of the plot.
    /// </summary>
    [Fact]
    public void ExcelChartReader_ReadChartData_SingleSeries_ReadsTitlesAxesAndValues()
    {
        // Arrange: a line chart with an authored title, both axis titles, and three plotted points
        var xml = ChartXml(
            title: RichTitle("Tank Pressure Trend"),
            categoryAxisTitle: "Elapsed time (min)",
            valueAxisTitle: "Pressure (kPa)",
            series: [SeriesXml("Vessel A", "Sheet1!$B$2:$B$4", ["10", "20", "30"], ["0", "101.3", "102.7"])]);

        // Act: read the chart part
        var data = ExcelChartReader.ReadChartData(ToStream(xml));

        // Assert: the labeling and both cached ranges survive
        Assert.Equal("Tank Pressure Trend", data.Title);
        Assert.False(data.TitleIsAutomatic);
        Assert.Equal(["line"], data.ChartTypes);
        Assert.Equal("Elapsed time (min)", data.CategoryAxisTitle);
        Assert.Equal("Pressure (kPa)", data.ValueAxisTitle);
        Assert.Equal(["10", "20", "30"], data.Categories.Select(point => point.Value));
        var series = Assert.Single(data.Series);
        Assert.Equal("Vessel A", series.Name);
        Assert.Equal("Sheet1!$B$2:$B$4", series.SourceReference);
        Assert.Equal(["0", "101.3", "102.7"], series.Points.Select(point => point.Value));
    }

    /// <summary>
    ///     Proves a chart with no authored title reports the title the application generates from its
    ///     sole series name, flagged as generated so the output never implies an author wrote it.
    /// </summary>
    [Fact]
    public void ExcelChartReader_ReadChartData_AutomaticTitle_ReportsSeriesNameAsGenerated()
    {
        // Arrange: an empty title element, as a chart whose title was never edited carries
        var xml = ChartXml(
            title: "<c:title><c:overlay val=\"0\"/></c:title>",
            categoryAxisTitle: null,
            valueAxisTitle: null,
            series: [SeriesXml("Coolant flow", "Sheet1!$C$2:$C$3", ["1", "2"], ["4", "5"])]);

        // Act: read the chart part
        var data = ExcelChartReader.ReadChartData(ToStream(xml));

        // Assert: the series name stands in as the title and is marked generated
        Assert.Equal("Coolant flow", data.Title);
        Assert.True(data.TitleIsAutomatic);
    }

    /// <summary>
    ///     Proves a deleted automatic title yields no title at all rather than borrowing the series name.
    /// </summary>
    [Fact]
    public void ExcelChartReader_ReadChartData_DeletedAutoTitle_ReportsNoTitle()
    {
        // Arrange: the same empty title, but with the automatic title explicitly deleted
        var xml = ChartXml(
            title: "<c:title/><c:autoTitleDeleted val=\"1\"/>",
            categoryAxisTitle: null,
            valueAxisTitle: null,
            series: [SeriesXml("Coolant flow", null, ["1"], ["4"])]);

        // Act: read the chart part
        var data = ExcelChartReader.ReadChartData(ToStream(xml));

        // Assert: no title is claimed
        Assert.Null(data.Title);
        Assert.False(data.TitleIsAutomatic);
    }

    /// <summary>
    ///     Proves a sparse cache keeps its declared point indices rather than being packed down, so a
    ///     value never silently moves to a row it does not belong to.
    /// </summary>
    [Fact]
    public void ExcelChartReader_ReadChartData_SparseIndices_PreservesDeclaredIndices()
    {
        // Arrange: a series declaring five points but caching only indices 0, 2, and 4
        var values = "<c:ptCount val=\"5\"/>"
            + Point(0, "1.5") + Point(2, "3.5") + Point(4, "5.5");
        var xml = ChartXml(
            title: RichTitle("Sparse run"),
            categoryAxisTitle: null,
            valueAxisTitle: null,
            series: [$"<c:ser><c:tx><c:v>Run A</c:v></c:tx><c:val><c:numRef><c:f>Sheet1!$A$1:$A$5</c:f>"
                + $"<c:numCache>{values}</c:numCache></c:numRef></c:val></c:ser>"]);

        // Act: read the chart part
        var data = ExcelChartReader.ReadChartData(ToStream(xml));

        // Assert: the gaps in the cache survive as gaps in the indices
        var series = Assert.Single(data.Series);
        Assert.Equal([0, 2, 4], series.Points.Select(point => point.Index));
        Assert.Equal(5, series.DeclaredPointCount);
    }

    /// <summary>
    ///     Proves every series of a multi-series chart is read, because a design that assumed one
    ///     series would drop the rest of a comparison chart without a word.
    /// </summary>
    [Fact]
    public void ExcelChartReader_ReadChartData_MultipleSeries_ReadsEverySeries()
    {
        // Arrange: two series over the same categories
        var xml = ChartXml(
            title: RichTitle("Chamber comparison"),
            categoryAxisTitle: "Cycle",
            valueAxisTitle: "Temperature (C)",
            series:
            [
                SeriesXml("Chamber 1", "Sheet1!$B$2:$B$3", ["1", "2"], ["21.0", "22.5"]),
                SeriesXml("Chamber 2", "Sheet1!$C$2:$C$3", ["1", "2"], ["19.5", "20.1"])
            ]);

        // Act: read the chart part
        var data = ExcelChartReader.ReadChartData(ToStream(xml));

        // Assert: both series and both value sets are present
        Assert.Equal(2, data.Series.Count);
        Assert.Equal("Chamber 1", data.Series[0].Name);
        Assert.Equal("Chamber 2", data.Series[1].Name);
        Assert.Equal(["19.5", "20.1"], data.Series[1].Points.Select(point => point.Value));
    }

    /// <summary>
    ///     Proves a series whose reference carries no cache yields no points but keeps its source
    ///     reference, so the emitter can report the loss and still say where the data came from.
    /// </summary>
    [Fact]
    public void ExcelChartReader_ReadChartData_MissingCache_KeepsReferenceAndYieldsNoPoints()
    {
        // Arrange: a series with a formula reference and no cached values at all
        var xml = ChartXml(
            title: RichTitle("Uncached chart"),
            categoryAxisTitle: null,
            valueAxisTitle: null,
            series: ["<c:ser><c:tx><c:v>Run A</c:v></c:tx><c:val><c:numRef><c:f>Sheet1!$A$1:$A$9</c:f>"
                + "</c:numRef></c:val></c:ser>"]);

        // Act: read the chart part
        var data = ExcelChartReader.ReadChartData(ToStream(xml));

        // Assert: nothing is invented, and the reference survives for the reader
        var series = Assert.Single(data.Series);
        Assert.Empty(series.Points);
        Assert.Equal("Sheet1!$A$1:$A$9", series.SourceReference);
    }

    /// <summary>
    ///     Proves values typed directly into a chart (a literal cache with no source range) are read,
    ///     because such data exists nowhere else in the workbook.
    /// </summary>
    [Fact]
    public void ExcelChartReader_ReadChartData_LiteralValues_ReadsPoints()
    {
        // Arrange: a series whose values are literals rather than a reference
        var xml = ChartXml(
            title: RichTitle("Typed data"),
            categoryAxisTitle: null,
            valueAxisTitle: null,
            series: ["<c:ser><c:val><c:numLit><c:ptCount val=\"2\"/>"
                + Point(0, "7") + Point(1, "9") + "</c:numLit></c:val></c:ser>"]);

        // Act: read the chart part
        var data = ExcelChartReader.ReadChartData(ToStream(xml));

        // Assert: the literal points are recovered and no source range is claimed
        var series = Assert.Single(data.Series);
        Assert.Equal(["7", "9"], series.Points.Select(point => point.Value));
        Assert.Null(series.SourceReference);
    }

    /// <summary>
    ///     Proves a scatter series, which spells its values <c>c:yVal</c> and its categories
    ///     <c>c:xVal</c>, is read like any other — the name-driven walk covers plot types this product
    ///     was not written against.
    /// </summary>
    [Fact]
    public void ExcelChartReader_ReadChartData_ScatterSeries_ReadsXAndYValues()
    {
        // Arrange: a scatter chart with x and y caches
        var xml =
            "<?xml version=\"1.0\"?><c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" "
            + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><c:chart><c:plotArea>"
            + "<c:scatterChart><c:ser><c:tx><c:v>Deflection</c:v></c:tx>"
            + "<c:xVal><c:numRef><c:f>Sheet1!$A$1:$A$2</c:f><c:numCache><c:ptCount val=\"2\"/>"
            + Point(0, "0") + Point(1, "5") + "</c:numCache></c:numRef></c:xVal>"
            + "<c:yVal><c:numRef><c:f>Sheet1!$B$1:$B$2</c:f><c:numCache><c:ptCount val=\"2\"/>"
            + Point(0, "0.01") + Point(1, "0.04") + "</c:numCache></c:numRef></c:yVal>"
            + "</c:ser></c:scatterChart></c:plotArea></c:chart></c:chartSpace>";

        // Act: read the chart part
        var data = ExcelChartReader.ReadChartData(ToStream(xml));

        // Assert: both axes of the scatter are recovered under the same model
        Assert.Equal(["scatter"], data.ChartTypes);
        Assert.Equal(["0", "5"], data.Categories.Select(point => point.Value));
        Assert.Equal(["0.01", "0.04"], Assert.Single(data.Series).Points.Select(point => point.Value));
    }

    /// <summary>
    ///     Proves a chart part with no chart element at all yields an empty model rather than throwing,
    ///     so a malformed part degrades the chart and not the whole extraction.
    /// </summary>
    [Fact]
    public void ExcelChartReader_ReadChartData_NoChartElement_YieldsEmptyModel()
    {
        // Arrange: a well-formed chart space carrying no chart
        var xml = "<?xml version=\"1.0\"?><c:chartSpace "
            + "xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"/>";

        // Act: read the chart part
        var data = ExcelChartReader.ReadChartData(ToStream(xml));

        // Assert: nothing is claimed about a chart that is not there
        Assert.Null(data.Title);
        Assert.Empty(data.Series);
        Assert.Empty(data.Categories);
    }

    /// <summary>
    ///     Builds a one-plot-type chart part around the supplied title, axes, and series XML.
    /// </summary>
    /// <param name="title">The title element XML, or an empty string for none.</param>
    /// <param name="categoryAxisTitle">The category axis title text, or <see langword="null"/> for an untitled axis.</param>
    /// <param name="valueAxisTitle">The value axis title text, or <see langword="null"/> for an untitled axis.</param>
    /// <param name="series">The series element XML fragments.</param>
    /// <returns>The chart part XML.</returns>
    private static string ChartXml(
        string title, string? categoryAxisTitle, string? valueAxisTitle, IReadOnlyList<string> series)
    {
        var builder = new StringBuilder();
        builder.Append("<?xml version=\"1.0\"?><c:chartSpace ")
            .Append("xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" ")
            .Append("xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"><c:chart>")
            .Append(title).Append("<c:plotArea><c:lineChart>");
        foreach (var element in series)
        {
            builder.Append(element);
        }

        builder.Append("</c:lineChart>")
            .Append("<c:catAx>").Append(AxisTitleXml(categoryAxisTitle)).Append("</c:catAx>")
            .Append("<c:valAx>").Append(AxisTitleXml(valueAxisTitle)).Append("</c:valAx>")
            .Append("</c:plotArea></c:chart></c:chartSpace>");
        return builder.ToString();
    }

    /// <summary>
    ///     Builds a series with cached categories and values.
    /// </summary>
    /// <param name="name">The series name.</param>
    /// <param name="sourceReference">The value source formula, or <see langword="null"/> for none.</param>
    /// <param name="categories">The cached category values.</param>
    /// <param name="values">The cached series values.</param>
    /// <returns>The series XML fragment.</returns>
    private static string SeriesXml(
        string name, string? sourceReference, IReadOnlyList<string> categories, IReadOnlyList<string> values)
    {
        var builder = new StringBuilder();
        builder.Append("<c:ser><c:tx><c:v>").Append(name).Append("</c:v></c:tx>");
        builder.Append("<c:cat><c:numRef><c:f>Sheet1!$A$2:$A$4</c:f><c:numCache><c:formatCode>General</c:formatCode>")
            .Append("<c:ptCount val=\"").Append(categories.Count).Append("\"/>");
        for (var index = 0; index < categories.Count; index++)
        {
            builder.Append(Point(index, categories[index]));
        }

        builder.Append("</c:numCache></c:numRef></c:cat><c:val><c:numRef><c:f>")
            .Append(sourceReference ?? string.Empty)
            .Append("</c:f><c:numCache><c:formatCode>0.0</c:formatCode><c:ptCount val=\"")
            .Append(values.Count).Append("\"/>");
        for (var index = 0; index < values.Count; index++)
        {
            builder.Append(Point(index, values[index]));
        }

        builder.Append("</c:numCache></c:numRef></c:val></c:ser>");
        return builder.ToString();
    }

    /// <summary>
    ///     Builds one cached point at an explicit index.
    /// </summary>
    /// <param name="index">The point index.</param>
    /// <param name="value">The cached value.</param>
    /// <returns>The point XML fragment.</returns>
    private static string Point(int index, string value) =>
        $"<c:pt idx=\"{index}\"><c:v>{value}</c:v></c:pt>";

    /// <summary>
    ///     Builds an authored rich-text chart title.
    /// </summary>
    /// <param name="text">The title text.</param>
    /// <returns>The title XML fragment.</returns>
    private static string RichTitle(string text) =>
        $"<c:title><c:tx><c:rich><a:p><a:r><a:t>{text}</a:t></a:r></a:p></c:rich></c:tx></c:title>";

    /// <summary>
    ///     Builds an axis title element, or an empty fragment for an untitled axis.
    /// </summary>
    /// <param name="text">The axis title text, or <see langword="null"/>.</param>
    /// <returns>The axis title XML fragment.</returns>
    private static string AxisTitleXml(string? text) =>
        text is null ? string.Empty : $"<c:title><c:tx><c:rich><a:p><a:r><a:t>{text}</a:t></a:r></a:p></c:rich></c:tx></c:title>";

    /// <summary>
    ///     Opens a readable stream over chart XML.
    /// </summary>
    /// <param name="xml">The chart XML.</param>
    /// <returns>The stream.</returns>
    private static MemoryStream ToStream(string xml) => new MemoryStream(Encoding.UTF8.GetBytes(xml));

    /// <summary>
    ///     Proves a worksheet showing a chart yields it with its sheet name, part URI, and cached data, and
    ///     that a missing part or a worksheet without a drawing yields no chart.
    /// </summary>
    [Fact]
    public void ExcelChartReader_Collect_ChartWorkbook_ReturnsChartWithCachedData()
    {
        // Arrange: a workbook whose sheet anchors one chart, and one whose sheet has no drawing
        using var chartStream = new MemoryStream(XlsxFixtures.ChartWorkbook());
        using var chartDocument = SpreadsheetDocument.Open(chartStream, false);
        using var plainStream = new MemoryStream(XlsxFixtures.TwoSheetWorkbook());
        using var plainDocument = SpreadsheetDocument.Open(plainStream, false);

        // Act
        var charts = ExcelChartReader.Collect(chartDocument.WorkbookPart!.WorksheetParts.Single(), "Pressure");
        var none = ExcelChartReader.Collect(plainDocument.WorkbookPart!.WorksheetParts.First(), "Plain");
        var missing = ExcelChartReader.Collect(null, "Absent");

        // Assert: the chart carries its sheet and title, and the others yield nothing
        var chart = Assert.Single(charts);
        Assert.Equal("Pressure", chart.SheetName);
        Assert.Null(chart.ReadFailureReason);
        Assert.Equal("Tank Pressure Trend", chart.Data?.Title);
        Assert.Empty(none);
        Assert.Empty(missing);
    }

    /// <summary>
    ///     Proves a chart part that is not well-formed XML is kept as a chart with no data and a stated
    ///     reason, and does not stop the other chart on the sheet from being read.
    /// </summary>
    [Fact]
    public void ExcelChartReader_Collect_MalformedChartPart_RecordsReasonWithoutThrowing()
    {
        var charts = CollectCharts(["<c:chartSpace", TitledChartXml("Second")], [0, 1]);

        Assert.Equal(2, charts.Count);
        Assert.Null(charts[0].Data);
        Assert.StartsWith("The chart part is not well-formed XML:", charts[0].ReadFailureReason, StringComparison.Ordinal);
        Assert.Null(charts[1].ReadFailureReason);
        Assert.Equal("Second", charts[1].Data?.Title);
    }

    /// <summary>
    ///     Proves a chart drawn with the extended chart grammar is kept with no data and the named
    ///     extended-chart reason.
    /// </summary>
    [Fact]
    public void ExcelChartReader_Collect_ExtendedChartPart_RecordsExtendedChartReason()
    {
        var charts = CollectCharts([null], [0]);

        var chart = Assert.Single(charts);
        Assert.Null(chart.Data);
        Assert.Equal(ExcelChartReader.ExtendedChartReason, chart.ReadFailureReason);
    }

    /// <summary>
    ///     Proves charts are reported in the order the drawing's graphic frames lay them out, not in
    ///     relationship order.
    /// </summary>
    [Fact]
    public void ExcelChartReader_Collect_FramesInReverseOrder_ReturnsChartsInFrameOrder()
    {
        var charts = CollectCharts([TitledChartXml("Part one"), TitledChartXml("Part two")], [1, 0]);

        Assert.Equal(["Part two", "Part one"], charts.Select(chart => chart.Data?.Title));
    }

    /// <summary>
    ///     Proves two frames citing the same chart part yield that chart once.
    /// </summary>
    [Fact]
    public void ExcelChartReader_Collect_TwoFramesCitingOnePart_ReturnsChartOnce()
    {
        var charts = CollectCharts([TitledChartXml("Shared")], [0, 0]);

        var chart = Assert.Single(charts);
        Assert.Equal("Shared", chart.Data?.Title);
    }

    /// <summary>
    ///     Proves a chart part no frame cites is still reported, after the framed charts.
    /// </summary>
    [Fact]
    public void ExcelChartReader_Collect_UnframedChartPart_IsReportedAfterFramedCharts()
    {
        var charts = CollectCharts([TitledChartXml("Orphan"), TitledChartXml("Framed")], [1]);

        Assert.Equal(["Framed", "Orphan"], charts.Select(chart => chart.Data?.Title));
    }

    /// <summary>
    ///     Proves a frame citing a relationship the package does not declare holds no chart and does
    ///     not stop the sweep from reporting the real chart part.
    /// </summary>
    [Fact]
    public void ExcelChartReader_Collect_FrameCitingUndeclaredRelationship_IsIgnored()
    {
        var charts = CollectCharts([TitledChartXml("Real")], [-1]);

        var chart = Assert.Single(charts);
        Assert.Equal("Real", chart.Data?.Title);
    }

    /// <summary>
    ///     Builds a chart part XML whose authored title is the given text.
    /// </summary>
    /// <param name="title">The title text.</param>
    /// <returns>The chart part XML.</returns>
    private static string TitledChartXml(string title) =>
        XlsxFixtures.ChartPartXml.Replace("Tank Pressure Trend", title, StringComparison.Ordinal);

    /// <summary>
    ///     Builds a workbook with the given chart parts and frames, then collects its sheet's charts.
    /// </summary>
    /// <param name="chartParts">The chart parts to relate; <see langword="null"/> is an extended chart part.</param>
    /// <param name="frames">The part index each frame cites; <c>-1</c> cites an undeclared relationship.</param>
    /// <returns>The collected charts.</returns>
    private static IReadOnlyList<ExcelChartModel> CollectCharts(
        IReadOnlyList<string?> chartParts, IReadOnlyList<int> frames)
    {
        using var stream = new MemoryStream(XlsxFixtures.ChartLayoutWorkbook(chartParts, frames));
        using var document = SpreadsheetDocument.Open(stream, false);
        return ExcelChartReader.Collect(document.WorkbookPart!.WorksheetParts.Single(), "Charts");
    }
}
