#Requires -Version 7.2
# Offline contract checks only. The plan path never invokes a renderer.
$ErrorActionPreference = 'Stop'
$plan = . (Join-Path $PSScriptRoot 'Invoke-DisplayBlock.ps1')
if (!($plan | ConvertFrom-Json).planOnly) { throw 'The default must be a plan.' }

$positions = @{}
$sequences = @{}
foreach ($number in 1..32) {
    $paths = @(Get-MotionOrder $number)
    if (($paths | Sort-Object -Unique) -join ',' -ne 'composition,disabled,still,wpf') {
        throw 'Each block must contain all four paths.'
    }
    foreach ($index in 0..3) {
        $positions["$index $($paths[$index])"]++
        if ($index -gt 0) { $sequences["$($paths[$index-1]) $($paths[$index])"]++ }
    }
}
if ($positions.Count -ne 16 -or $sequences.Count -ne 12 -or
    ($positions.Values | Where-Object { $_ -ne 8 }) -or ($sequences.Values | Where-Object { $_ -ne 8 })) {
    throw 'Unbalanced path order.'
}
Write-Output 'PASS 32 blocks, 16 positions and 12 ordered pairs balanced'

$sample = @{
    trial = $true; mode = 'window'; eligible = $true; complete = $true; baseline = $false
    path = 'composition'; fixture = 'orbit'; plays = 2; effective = @('composition')
    source = 'AC'; endSource = 'AC'; playStarts = @(100,200)
    windows = @(@{ DpiChanged = $false; DpiScale = 1.0 }, @{ DpiChanged = $false; DpiScale = 1.0 })
}
Assert-MotionTrial $sample 'composition'
$disabled = $sample.Clone()
$disabled.path = 'disabled'
$disabled.effective = @('disabled')
$disabled.windows = @()
Assert-MotionTrial $disabled 'disabled'

function Assert-MotionRejection($Invalid, [string] $Expected) {
    try { Assert-MotionTrial $Invalid $Expected }
    catch { return }
    throw 'Accepted an invalid trial.'
}
$disabled.windows = $sample.windows
Assert-MotionRejection $disabled 'disabled'
foreach ($change in @(
    @{ trial = $false }, @{ mode = 'isolated' }, @{ eligible = $false }, @{ complete = $false },
    @{ baseline = $true }, @{ path = 'still' }, @{ fixture = 'reset' }, @{ plays = 1 },
    @{ effective = @('still') }, @{ effective = @('composition','still') }, @{ source = 'battery' },
    @{ endSource = 'battery' }, @{ playStarts = @(200,100) }, @{ windows = @() }
)) {
    $invalid = $sample.Clone()
    foreach ($key in $change.Keys) { $invalid[$key] = $change[$key] }
    Assert-MotionRejection $invalid 'composition'
}
$sample.windows[1].DpiScale = 1.5
Assert-MotionRejection $sample 'composition'
$sample.windows[1].DpiScale = 1.0
$sample.windows[1].DpiChanged = $true
Assert-MotionRejection $sample 'composition'
Write-Output 'PASS display trial contract, controls and 17 exclusions'
