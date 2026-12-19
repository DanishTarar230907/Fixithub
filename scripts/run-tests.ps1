<#
.SYNOPSIS  The one documented command that runs the whole automated suite and writes the passing-test report.
.EXAMPLE   ./scripts/run-tests.ps1
Outputs: TestResults/test-results.trx and docs/TEST_REPORT.md. No containers, Azure, paid AI or internet access are needed.
#>
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
dotnet test FixItHub.Tests --logger "trx;LogFileName=test-results.trx" --results-directory TestResults
$exit = $LASTEXITCODE
[xml]$trx = Get-Content (Join-Path $root 'TestResults/test-results.trx')
$ns = New-Object Xml.XmlNamespaceManager($trx.NameTable); $ns.AddNamespace('t', 'http://microsoft.com/schemas/VisualStudio/TeamTest/2010')
$defs = @{}; foreach ($u in $trx.SelectNodes('//t:UnitTest', $ns)) { $defs[$u.id] = $u.TestMethod.className.Split('.')[-1] }
$c = $trx.TestRun.ResultSummary.Counters
$lines = @('# Automated test report', '', "Generated $(Get-Date -Format 'yyyy-MM-dd HH:mm zzz') by ``scripts/run-tests.ps1`` (.NET $(dotnet --version), xUnit 2.9.3, Moq, bUnit).", '',
  "**Total $($c.total) - Passed $($c.passed) - Failed $($c.failed) - Not executed $($c.notExecuted)**", '', '| Class | Test | Outcome | ms |', '|---|---|---|---|')
foreach ($r in $trx.SelectNodes('//t:UnitTestResult', $ns) | Sort-Object { $defs[$_.testId] }, { $_.testName }) {
  $ms = [int][TimeSpan]::Parse($r.duration).TotalMilliseconds
  $lines += "| $($defs[$r.testId]) | $($r.testName -replace '\|','/') | $($r.outcome) | $ms |"
}
Set-Content -Path (Join-Path $root 'docs/TEST_REPORT.md') -Value $lines -Encoding utf8
Write-Host "Report written to docs/TEST_REPORT.md"
exit $exit
