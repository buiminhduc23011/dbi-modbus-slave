# Mechanical progress gate for the autonomous agent.
# exit 0 = no unchecked Phase A/B items (DONE)
# exit 1 = work remains (agent must continue)
# exit 2 = PROGRESS.md missing
[CmdletBinding()]
param(
    # Optional override, mainly for tests. Defaults to docs/PROGRESS.md.
    [string]$Path
)

$ErrorActionPreference = 'Stop'
try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }
$root = Split-Path $PSScriptRoot -Parent
if (-not $Path) { $Path = Join-Path $root 'docs/PROGRESS.md' }

if (-not (Test-Path -LiteralPath $Path)) {
    Write-Host "agent-check: $Path not found." -ForegroundColor Red
    exit 2
}

$actionable = [System.Collections.Generic.List[string]]::new()
$blocked = [System.Collections.Generic.List[string]]::new()
$scope = ''
$inScope = $false

foreach ($line in Get-Content -LiteralPath $path -Encoding UTF8) {
    if ($line -match '^###\s+(.+?)\s*$') {
        if ($Matches[1] -match '^Phase\s+(A|B)\b') {
            $scope = $Matches[1]
            $inScope = $true
        }
        else {
            $scope = ''
            $inScope = $false
        }
        continue
    }
    if (-not $inScope) { continue }
    if ($line -match '^\s*-\s*\[\s\]\s*(.+?)\s*$') {
        $actionable.Add("[$scope] $($Matches[1])")
    }
    elseif ($line -match '^\s*-\s*\[!\]\s*(.+?)\s*$') {
        $blocked.Add("[$scope] $($Matches[1])")
    }
}

if ($actionable.Count -gt 0) {
    Write-Host "WORK REMAINS: $($actionable.Count) unchecked item(s) in Phase A/B."
    Write-Host "NEXT: $($actionable[0])"
    if ($actionable.Count -gt 1) {
        Write-Host 'Also pending:'
        $actionable | Select-Object -Skip 1 | ForEach-Object { Write-Host "  - $_" }
    }
    if ($blocked.Count -gt 0) {
        Write-Host "Blocked (skip these, continue with the next actionable item):"
        $blocked | ForEach-Object { Write-Host "  - $_" }
    }
    exit 1
}

Write-Host 'DONE: no unchecked Phase A/B items.'
if ($blocked.Count -gt 0) {
    Write-Host "Blocked items still open (move them to HANDOFF.md):"
    $blocked | ForEach-Object { Write-Host "  - $_" }
}
exit 0
