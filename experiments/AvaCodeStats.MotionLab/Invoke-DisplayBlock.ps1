#Requires -Version 7.2
# Without the dedicated-display switch this command only prints a plan.
[CmdletBinding()]
param(
    [ValidateSet('planet','luna','orbit','robot','lineup','reset','boost','refresh')]
    [string] $Fixture = 'orbit',
    [ValidateSet('AC', 'battery')] [string] $Supply = 'AC',
    [ValidateRange(100, 500)] [int] $Scale = 100,
    [ValidateRange(1, 32)] [int] $Block = 1,
    [switch] $DedicatedDisplay
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-MotionOrder([int] $Number) {
    # Over four blocks every path occupies each position once and follows each
    # other path once. Repeat eight times for 32 first and repeat trials.
    $paths = 'disabled','still','wpf','composition'
    foreach ($offset in 0,1,3,2) {
        $paths[($Number - 1 + $offset) % 4]
    }
}

function Assert-MotionTrial($Report, [string] $Expected) {
    if (!$Report.trial -or $Report.mode -ne 'window' -or !$Report.eligible -or !$Report.complete -or
        $Report.baseline -or $Report.path -ne $Expected -or $Report.fixture -ne $Fixture -or
        $Report.plays -ne 2 -or $Report.effective.Count -ne 1 -or $Report.effective[0] -ne $Expected -or
        $Report.source -ne $Supply -or $Report.endSource -ne $Supply -or
        $Report.playStarts.Count -ne 2 -or $Report.playStarts[0] -ge $Report.playStarts[1]) {
        throw "Unmatched $Expected trial. Discard the whole block."
    }
    if ($Expected -eq 'disabled') {
        if ($Report.windows.Count -ne 0) { throw 'A disabled play created a window.' }
        return
    }
    if ($Report.windows.Count -ne 2) { throw 'Missing window.' }
    foreach ($window in $Report.windows) {
        if ($window.DpiChanged -or [Math]::Abs(100 * $window.DpiScale - $Scale) -gt 0.1) {
            throw 'Unexpected display scale. Discard the whole block.'
        }
    }
}

$order = @(Get-MotionOrder $Block)
if (!$DedicatedDisplay) {
    [pscustomobject]@{ planOnly = $true; fixture = $Fixture; supply = $Supply; scale = $Scale; block = $Block; order = $order } |
        ConvertTo-Json -Compress
    return
}

# One explicit block only. No power changes, desktop switches, files or tracers.
$lab = Join-Path $PSScriptRoot 'bin/Release/net10.0-windows10.0.19041.0/AvaCodeStats.MotionLab.dll'
if (!(Test-Path -LiteralPath $lab -PathType Leaf)) { throw 'Build the Release lab first.' }
$probe = dotnet.exe $lab --experimental preflight
if ($LASTEXITCODE -ne 0) { throw 'Preflight failed.' }
$state = ($probe | ConvertFrom-Json).conditions
if (!$state.Ready -or $state.Supply -ne $Supply) { throw 'Display or power conditions are unsuitable.' }

$results = foreach ($path in $order) {
    $json = dotnet.exe $lab --experimental trial window $path $Fixture
    if ($LASTEXITCODE -ne 0) { throw "Failed $path trial. Discard the whole block." }
    $report = $json | ConvertFrom-Json
    Assert-MotionTrial $report $path
    $report
}
[pscustomobject]@{
    planOnly = $false
    fixture = $Fixture
    supply = $Supply
    scale = $Scale
    block = $Block
    order = $order
    trials = $results
} | ConvertTo-Json -Depth 12 -Compress
