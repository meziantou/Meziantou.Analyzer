<#
.SYNOPSIS
Build the fuzzing harness, and fuzz the analyzers with Meziantou.FuzzTesting.

.DESCRIPTION
The dotnet-fuzz tool comes from the tool manifest of the repository (dotnet-tools.json).
The findings are saved in <OutputDirectory>/findings, and the corpus to reuse in the next session in <OutputDirectory>/corpus-merged.
#>
param(
    [int]$DurationMinutes = 60,
    [int]$Workers = [Environment]::ProcessorCount,
    [int]$TimeoutSeconds = 30,
    [string]$OutputDirectory,
    [string]$PreviousCorpus,
    [int]$MergeMinutes = 30,
    [int]$MinimizeMinutes = 30
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"
$PSNativeCommandUseErrorActionPreference = $true

$repositoryRoot = (Resolve-Path (Join-Path $PSScriptRoot "../../..")).Path
if (-not $OutputDirectory) {
    $OutputDirectory = Join-Path $repositoryRoot "artifacts/fuzz"
}

$OutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$binDirectory = Join-Path $OutputDirectory "bin"

if (Test-Path $binDirectory) {
    Remove-Item -Recurse -Force $binDirectory
}

$arguments = @(
    "campaign",
    "--tests", (Join-Path $repositoryRoot "tests/Meziantou.Analyzer.Test"),
    "--output", $OutputDirectory,
    "--duration", $DurationMinutes,
    "--workers", $Workers,
    "--timeout", $TimeoutSeconds,
    "--merge-minutes", $MergeMinutes,
    "--minimize-minutes", $MinimizeMinutes
)

if ($PreviousCorpus) {
    $arguments += @("--previous-corpus", $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($PreviousCorpus))
}

# The tool manifest is found from the current directory
Push-Location $repositoryRoot
try {
    dotnet tool restore
    dotnet publish (Join-Path $PSScriptRoot "../Meziantou.Analyzer.Fuzz.csproj") --configuration Release --output $binDirectory
    dotnet (Join-Path $binDirectory "Meziantou.Analyzer.Fuzz.dll") @arguments
}
finally {
    Pop-Location
}
