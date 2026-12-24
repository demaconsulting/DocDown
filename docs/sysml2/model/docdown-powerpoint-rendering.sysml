package DocDownPowerPointRendering {
    public import DocDownPowerPointRendering_PowerPointPageRenderingExtractor::*;
    public import DocDownPowerPointRendering_PowerPointRenderingDocDownBuilderExtensions::*;
    public import DocDownPowerPointRendering_SlideRenderer::*;
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    doc
    /*
     * DemaConsulting.DocDown.PowerPoint.Rendering is the optional .NET library that rasterizes PowerPoint slides
     * to PNG images for the DocDown output contract. It rasterizes through
     * DemaConsulting.CanvasNet.Pptx, a fully-managed rasterizer whose dependencies are
     * DemaConsulting.CanvasNet, DemaConsulting.CanvasNet.Charts, and DemaConsulting.CanvasNet.Svg
     * (with System.Numerics.Tensors and DemaConsulting.FileScope under CanvasNet), so the package carries no
     * native asset for any runtime identifier. It is a full superset extractor: it delegates
     * text, embedded-image, and metadata extraction to the managed DemaConsulting.DocDown.Office PowerPoint
     * backend and adds rendered slides, so the single-backend engine selection can choose it when
     * page rendering is requested.
     */

    part def DocDownPowerPointRenderingSystem {
        doc /* The DemaConsulting.DocDown.PowerPoint.Rendering slide-rendering system as a whole. */

        metadata info : SoftwareInfo {
            testFiles = ("test/DemaConsulting.DocDown.PowerPoint.Rendering.Tests/DocDownPowerPointRenderingTests.cs");
            designFiles = ("docs/design/docdown-powerpoint-rendering.md");
            verificationFiles = ("docs/verification/docdown-powerpoint-rendering.md");
            requirementFiles = ("docs/reqstream/docdown-powerpoint-rendering.yaml");
        }

        part powerPointPageRenderingExtractor : PowerPointPageRenderingExtractor;
        part slideRenderer : SlideRenderer;
        part powerPointRenderingDocDownBuilderExtensions : PowerPointRenderingDocDownBuilderExtensions;

        // Runtime OTS packages shipped with this system
        part canvasNet : CanvasNet;
        part canvasNetPptx : CanvasNetPptx;
        part canvasNetCharts : CanvasNetCharts;
        part canvasNetSvg : CanvasNetSvg;
        part systemNumericsTensors : SystemNumericsTensors;
        part fileScope : FileScope;
        part fonts : Fonts;
    }
}
