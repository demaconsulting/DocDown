package DocDownVisioRendering_PageRenderer {
    private import SoftwareItemMetadata::*;
    private import OtsDependencies::*;

    part def PageRenderer {
        doc /* Rasterizes one page to PNG through CanvasNet.Vsdx, a fully-managed Visio rasterizer; reports the page count. */

        metadata info : SoftwareInfo {
            sourceFiles = ("src/DemaConsulting.DocDown.Visio.Rendering/PageRenderer.cs");
            testFiles = ("test/DemaConsulting.DocDown.Visio.Rendering.Tests/PageRendererTests.cs");
            designFiles = ("docs/design/docdown-visio-rendering/page-renderer.md");
            verificationFiles = ("docs/verification/docdown-visio-rendering/page-renderer.md");
            requirementFiles = ("docs/reqstream/docdown-visio-rendering/page-renderer.yaml");
        }
    }

    // Rasterizes a Visio page to a surface through CanvasNet.Vsdx
    dependency PageRenderer to CanvasNetVsdx;

    // Encodes the rendered surface to PNG bytes with CanvasNet's PngCodec
    dependency PageRenderer to CanvasNet;
    // Used indirectly through CanvasNet's pixel processing
    dependency PageRenderer to SystemNumericsTensors;
    // Shipped through CanvasNet, whose linked-file access is built on it; never invoked on this unit's path
    dependency PageRenderer to FileScope;
    // Shipped through CanvasNet, which draws the text of a rasterized page with its fonts; never named on this unit's path
    dependency PageRenderer to Fonts;
}
