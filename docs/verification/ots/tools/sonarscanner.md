## SonarScanner Verification

This document provides the verification evidence for the `SonarScanner` OTS software item.

### Required Functionality

SonarScanner for .NET submits the static analysis and coverage of every CI build to SonarCloud, where
SonarMark retrieves the quality gate for the Code Quality document.

### Verification Approach

SonarScanner has no self-validation, so it is verified by the evidence of its CI run. After the
`dotnet dotnet-sonarscanner end` step, the CI build job runs
`dotnet fileassert --results artifacts/fileassert-sonarscanner-{os}.trx sonarscanner`, which asserts that the
scanner wrote its `report-task.txt` file with the identifier of the analysis task it submitted to SonarCloud.
The test environment is the CI build job on Windows, Ubuntu, and macOS, with network access to SonarCloud and
a valid `SONAR_TOKEN`.

### Test Scenarios

#### SonarScanner_AnalysisSubmitted

**Scenario**: The CI build job runs the SonarScanner `begin` and `end` steps around the build and tests.

**Expected**: The scanner records the submitted task in `.sonarqube/**/report-task.txt` (`ceTaskId=`).

**Requirement coverage**: `DocDown-OTS-SonarScanner-Analysis`.
