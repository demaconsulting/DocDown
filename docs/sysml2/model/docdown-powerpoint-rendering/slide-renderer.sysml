package DocDownPowerPointRendering_SlideRenderer {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def SlideRenderer {
        doc /* Rasterizes one slide to PNG through CanvasNet.Pptx, a fully-managed PowerPoint rasterizer; reports the slide count. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.PowerPoint.Rendering/SlideRenderer.cs");
            testFiles = ("test/DemaConsulting.DocDown.PowerPoint.Rendering.Tests/SlideRendererTests.cs");
            designFiles = ("docs/design/docdown-powerpoint-rendering/slide-renderer.md");
            verificationFiles = ("docs/verification/docdown-powerpoint-rendering/slide-renderer.md");
            requirementFiles = ("docs/reqstream/docdown-powerpoint-rendering/slide-renderer.yaml");
        }
    }

    // Rasterizes a slide to a surface through CanvasNet.Pptx
    dependency SlideRenderer to CanvasNetPptx;

    // Used indirectly through CanvasNet.Pptx to draw a slide's native charts from their cached data
    dependency SlideRenderer to CanvasNetCharts;
    // Used indirectly through CanvasNet.Pptx to draw a picture's SVG (preferred over its raster fallback)
    dependency SlideRenderer to CanvasNetSvg;
    // Used indirectly through CanvasNet's pixel processing
    dependency SlideRenderer to SystemNumericsTensors;
    // Shipped through CanvasNet, whose linked-file access is built on it; never invoked on this unit's path
    dependency SlideRenderer to FileScope;
    // Shipped through CanvasNet, which draws the text of a rasterized slide with its fonts; never named on this unit's path
    dependency SlideRenderer to Fonts;

    // Encodes the rendered surface to PNG bytes with CanvasNet's PngCodec
    dependency SlideRenderer to CanvasNet;
}
