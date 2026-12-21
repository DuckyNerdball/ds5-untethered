# Renders every main page (the Overview with one and two controllers, Games, Controller, Light, each Settings tab) on common
# monitors (1280x720, 1366x768, 1920x1080, 2560x1440, 2560x1080, 3840x2160) in English and Turkish, headless, and checks
# each picture (nothing outside its card, button contents inside their button, nothing into the window's edge). Then the
# same pages with display scaling (1080p at 125 % and 150 %, 1440p at 150 %, 4K at 150 % and 200 %): nothing cut that is
# whole at 100 %.
#
# Writes to artifacts\monitor-sheet (git-ignored):
#   {page}-{w}x{h}-{lang}.png   every frame
#   {page}-sheet.png            one contact sheet per page (a row per language, a column per size)
#   report.md                   per size: problems, and how much of the page's width and height the content uses
#   display-scaling\report.md   per screen: hairlines that fall between two pixel rows
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File tools\monitor-sheet.ps1 [-OutDir path] [-NoBuild]
[CmdletBinding()]
param(
	[string]$OutDir = '',
	[switch]$NoBuild
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'tests\Kopru.App.Tests\Kopru.App.Tests.csproj'
if (-not $OutDir) {
	$OutDir = Join-Path $root 'artifacts\monitor-sheet'
} elseif (-not [IO.Path]::IsPathRooted($OutDir)) {
	$OutDir = [IO.Path]::GetFullPath((Join-Path (Get-Location) $OutDir))
}
if (Test-Path $OutDir) {
	Get-ChildItem -Path $OutDir -Recurse -File -Include '*.png', 'report.md' | Remove-Item -Force
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$savedSheet = $env:KOPRU_MONITOR_SHEET_DIR
$savedScaling = $env:KOPRU_SCALING_REPORT_DIR
$failed = 0
try {
	$env:KOPRU_MONITOR_SHEET_DIR = $OutDir
	$env:KOPRU_SCALING_REPORT_DIR = Join-Path $OutDir 'display-scaling'
	$args = @('test', $project, '--filter', 'FullyQualifiedName~MonitorSheetTests|FullyQualifiedName~DisplayScalingTests')
	if ($NoBuild) { $args += '--no-build' }
	& dotnet @args
	$failed = $LASTEXITCODE
	$files = Get-ChildItem -Path $OutDir -Recurse -File
	Write-Host "Monitor sheet written to: $OutDir ($($files.Count) files; contact sheets *-sheet.png, report.md, display-scaling\report.md)"
} finally {
	$env:KOPRU_MONITOR_SHEET_DIR = $savedSheet
	$env:KOPRU_SCALING_REPORT_DIR = $savedScaling
}
exit $failed
