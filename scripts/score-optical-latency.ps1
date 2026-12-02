[CmdletBinding()]
param([Parameter(Mandatory)][string]$Measurement)

$ErrorActionPreference = 'Stop'
$data = Get-Content -LiteralPath $Measurement -Raw -Encoding UTF8 | ConvertFrom-Json
if ($data.width -ne 1920 -or $data.height -ne 1080 -or $data.windowCount -ne 10 -or
    [double]$data.refreshHz -lt 59.5 -or !([double]$data.refreshHz -le 60.5)) {
    throw 'The target workload is 1920x1080 at 60 Hz with ten ordinary windows.'
}
$fps = [double]$data.framesPerSecond
if ($data.captureCadenceVerified -isnot [bool] -or !$data.captureCadenceVerified -or $fps -lt 60 -or
    [double]::IsNaN($fps) -or [double]::IsInfinity($fps)) {
    throw 'Use the verified, constant camera capture rate of at least 60 frames per second.'
}
if ($data.events -isnot [array] -or !$data.events.Count) { throw 'The recording must contain annotated events.' }

function Is-FrameNumber($Value) {
    return (($Value -is [int] -or $Value -is [long]) -and $Value -ge 0)
}

$lower = [Collections.Generic.List[double]]::new()
$upper = [Collections.Generic.List[double]]::new()
$observed = [Collections.Generic.List[double]]::new()
$last = -1L
foreach ($trial in $data.events) {
    $inputFrame = $trial.firstInputFrame
    $visibleFrame = $trial.firstVisibleFrame
    $observationEnd = $trial.lastObservationFrame
    if ($null -ne $visibleFrame -and $null -ne $observationEnd) { throw 'Supply either a visible response or its observation cutoff.' }
    $end = if ($null -ne $visibleFrame) { $visibleFrame } else { $observationEnd }
    if (!(Is-FrameNumber $inputFrame) -or !(Is-FrameNumber $end) -or $inputFrame -le $last -or $end -lt $inputFrame) {
        throw 'Use ordered, nonoverlapping trials with nonnegative integer frame numbers.'
    }
    $last = $end
    $frames = [double]([long]$end - [long]$inputFrame)
    $lower.Add([Math]::Max(0, $frames - 1) * 1000 / $fps)
    if ($null -eq $visibleFrame) { $upper.Add([double]::PositiveInfinity) }
    else {
        $observed.Add($frames * 1000 / $fps)
        $upper.Add(($frames + 1) * 1000 / $fps)
    }
}

# Taking the same order statistic of per-trial bounds bounds the sample P95.
$lower.Sort()
$upper.Sort()
$rank = [int][Math]::Ceiling(0.95 * $lower.Count) - 1
$targetMs = 50
$lowMs = $lower[$rank]
$highMs = $upper[$rank]
$decision = if ($highMs -le $targetMs) { 'AtOrBelowTarget' }
            elseif ($lowMs -gt $targetMs) { 'AboveTarget' }
            else { 'Inconclusive' }
$estimate = if ($observed.Count -eq $lower.Count) { $observed.Sort(); [Math]::Round($observed[$rank], 3) }
$finiteUpper = if (![double]::IsPositiveInfinity($highMs)) { [Math]::Round($highMs, 3) }

[pscustomobject]@{
    SampleCount = $lower.Count
    ObservedResponses = $observed.Count
    UnobservedResponses = $lower.Count - $observed.Count
    CameraFramesPerSecond = $fps
    FrameIntervalMs = [Math]::Round(1000 / $fps, 3)
    TargetMs = $targetMs
    P95EstimateMs = $estimate
    P95LowerBoundMs = [Math]::Round($lowMs, 3)
    P95UpperBoundMs = $finiteUpper
    P95Decision = $decision
}
