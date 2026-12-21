# Listening test for the controller speaker's loudness over Bluetooth (discussion #32). Restarts the installed app with
# one speaker gain and preamp, so the same sound can be compared by ear between settings, and against the controller on a
# USB cable.
#
#   powershell -ExecutionPolicy Bypass -File tools\speaker-loudness-test.ps1 [-GainDb 3] [-Preamp 2]
#
# GainDb (-12..12): gain on the speaker's mono mix (SpeakerAudioSender.SpeakerGainDb; the app's default is +3).
# Preamp (0..7): the controller's speaker preamp (AudioOutput.Preamp; the app's default is 2). Whether a higher preamp adds
# hiss, static or distortion has not been measured: listen for that too, at loud and at quiet moments.
#
# Suggested order, each with the same game moment, Windows and in-app speaker volume at 100 %:
#   -GainDb 0 -Preamp 2   (0.2.7's level)
#   -GainDb 3 -Preamp 2   (this build's default)
#   -GainDb 3 -Preamp 3, then 4
# The app log's "bt: speaker stream attached (speaker gain ..., preamp ...)" line shows what is in force. Run it again
# without arguments to go back to the defaults.
[CmdletBinding()]
param(
	[ValidateRange(-12, 12)][double]$GainDb = 3,
	[ValidateRange(0, 7)][int]$Preamp = 2,
	[string]$AppPath = (Join-Path $env:LOCALAPPDATA 'Programs\DS5 Untethered\Kopru.App.exe')
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not (Test-Path $AppPath)) {
	Write-Host "ERROR: the app is not at $AppPath (pass -AppPath)." -ForegroundColor Red
	exit 1
}

$running = Get-Process -Name 'Kopru.App' -ErrorAction SilentlyContinue
if ($running) {
	Write-Host 'Closing the running app...'
	$running | ForEach-Object { $_.CloseMainWindow() | Out-Null }
	$running | Wait-Process -Timeout 10 -ErrorAction SilentlyContinue
	Get-Process -Name 'Kopru.App' -ErrorAction SilentlyContinue | Stop-Process -Force
}

# Only this process and the app it starts see the values; nothing is stored.
$env:KOPRU_SPEAKER_GAIN_DB = $GainDb.ToString([Globalization.CultureInfo]::InvariantCulture)
$env:KOPRU_SPEAKER_PREAMP = "$Preamp"
Start-Process -FilePath $AppPath
Write-Host "Started with speaker gain $GainDb dB, preamp $Preamp. Connect the controller and play the same sound."
