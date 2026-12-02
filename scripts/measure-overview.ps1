[CmdletBinding(DefaultParameterSetName = 'Benchmark')]
param(
    [string]$OutputPath,
    [Parameter(ParameterSetName = 'Benchmark')][switch]$SimpleTheme,
    [Parameter(Mandatory, ParameterSetName = 'Soak')][ValidateRange(1, 90)][int]$SoakMinutes
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
if (-not $OutputPath) {
    $extension = if ($SoakMinutes) { 'jsonl' } else { 'json' }
    $OutputPath = Join-Path $taskRoot "artifacts/overview-load/$(Get-Date -Format 'yyyyMMdd-HHmmss').$extension"
}
$taskOutput = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $taskOutput) { throw 'Choose a new report path; existing measurements are preserved.' }
& (Join-Path $PSScriptRoot 'build.ps1') -Configuration Release
Push-Location $taskRoot
try {
    $taskRevision = (git rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0) { throw 'Cannot identify measurement source.' }
    $taskModified = [bool](git status --porcelain --untracked-files=no)
    $taskArguments = @('run', '--project', 'tools/BorderlessFlatWindow.Lab', '--configuration', 'Release', '--no-build', '--')
    if ($SoakMinutes) {
        dotnet @taskArguments overview-soak $taskOutput $SoakMinutes
        $result = $LASTEXITCODE
        if (Test-Path -LiteralPath $taskOutput -PathType Leaf) {
            @{ Event = 'Source'; SourceRevision = $taskRevision; TrackedSourcesModified = $taskModified } |
                ConvertTo-Json -Compress | Add-Content -LiteralPath $taskOutput -Encoding utf8
        }
        if ($result -ne 0) { throw "Overview soak failed: $result" }
        return
    }
    $taskArguments += @('benchmark', $taskOutput)
    if ($SimpleTheme) { $taskArguments += '--simple' }
    dotnet @taskArguments
    if ($LASTEXITCODE -ne 0) { throw "Overview benchmark failed: $LASTEXITCODE" }
    $taskReport = Get-Content -LiteralPath $taskOutput -Raw | ConvertFrom-Json
    $taskReport | Add-Member -NotePropertyName SourceRevision -NotePropertyValue $taskRevision
    $taskReport | Add-Member -NotePropertyName TrackedSourcesModified -NotePropertyValue $taskModified
    $taskReport | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $taskOutput -Encoding utf8
} finally { Pop-Location }
