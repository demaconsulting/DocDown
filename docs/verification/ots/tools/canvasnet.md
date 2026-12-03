## CanvasNet Tool Verification

This document provides the verification evidence for the `CanvasNet Tool` OTS software item.

### Required Functionality

The CanvasNet tool renders the diagram blocks of every release document through its Pandoc filter, and
renders and compares the README hero image.

### Verification Approach

The CI build-docs job (Windows) runs `dotnet canvasnet --validate --results artifacts/canvasnet-self-validation.trx`
before the first document is compiled, exercising the tool's built-in self-validation suite and recording the
results for ReqStream. Every Pandoc step of the job then runs the CanvasNet filter, and FileAssert checks each
generated document.

### Test Scenarios

#### CanvasNetTool_PandocFilter

**Scenario**: Self-validation runs the tool as a Pandoc filter over a document with a diagram block.

**Expected**: The diagram block is rendered into the output.

**Requirement coverage**: `DocDown-OTS-CanvasNetTool-PandocFilter`.

#### CanvasNetTool_RenderMermaid

**Scenario**: Self-validation renders a Mermaid diagram.

**Expected**: The diagram is drawn.

**Requirement coverage**: `DocDown-OTS-CanvasNetTool-PandocFilter`.

#### CanvasNetTool_RenderSvg

**Scenario**: Self-validation renders a drawing to SVG.

**Expected**: A well-formed SVG is written.

**Requirement coverage**: `DocDown-OTS-CanvasNetTool-PandocFilter`.

#### CanvasNetTool_RenderPng

**Scenario**: Self-validation renders a drawing to PNG.

**Expected**: A PNG of the requested size is written.

**Requirement coverage**: `DocDown-OTS-CanvasNetTool-Render`.

#### CanvasNetTool_Compare

**Scenario**: Self-validation compares two images against thresholds.

**Expected**: The comparison result honors the thresholds.

**Requirement coverage**: `DocDown-OTS-CanvasNetTool-Render`.
