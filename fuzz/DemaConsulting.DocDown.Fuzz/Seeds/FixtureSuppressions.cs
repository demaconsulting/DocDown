using System.Diagnostics.CodeAnalysis;

// The document fixtures linked from the test projects (see the project file) build Office packages and PDF documents
// whose relationship types, XML namespaces, and link targets are absolute URIs by definition of the formats. In the
// test projects the analyzer treats them as test code; here they are compiled into an executable, so the rule is
// suppressed for the fixture namespaces only, never for the harness code.
[assembly: SuppressMessage(
    "Major Code Smell",
    "S1075:URIs should not be hardcoded",
    Justification = "Format-defined namespace and relationship URIs in the linked test fixtures.",
    Scope = "namespaceanddescendants",
    Target = "~N:DemaConsulting.DocDown.Office.Tests")]
[assembly: SuppressMessage(
    "Major Code Smell",
    "S1075:URIs should not be hardcoded",
    Justification = "Format-defined link targets in the linked test fixtures.",
    Scope = "namespaceanddescendants",
    Target = "~N:DemaConsulting.DocDown.Pdf.Tests")]
