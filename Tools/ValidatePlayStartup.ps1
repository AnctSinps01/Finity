param([string]$Unity = 'D:\Program Files\Unity\Hub\6000.3.6f1\Editor\Unity.exe')
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$destination = Join-Path $project ('Build/PlayStartup-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
if (Test-Path -LiteralPath $destination) { throw "Already exists: $destination" }
Write-Host "Creating isolated Play validation project: $destination"
New-Item -ItemType Directory -Path $destination | Out-Null
foreach ($folder in @('Assets','Packages','ProjectSettings')) {
    & robocopy (Join-Path $project $folder) (Join-Path $destination $folder) /E /COPY:DAT /DCOPY:DAT /R:1 /W:1 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw "Copy failed: $folder ($LASTEXITCODE)" }
}
New-Item -ItemType Directory -Path (Join-Path $destination 'Assets/Editor') -Force | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'AdaptiveCellValidation/PlayModeStartupCheck.cs') (Join-Path $destination 'Assets/Editor/PlayModeStartupCheck.cs')
$log = Join-Path $destination 'PlayStartup.log'
# Intentionally NOT batch mode: exercise the normal editor player loop and
# asynchronous HUD readback with the project's automatic graphics API selection.
$arguments = '-projectPath "{0}" -executeMethod PlayModeStartupCheck.Run -logFile "{1}"' -f $destination,$log
$process = Start-Process -FilePath $Unity -ArgumentList $arguments -PassThru -Wait
if ($process.ExitCode -ne 0) { throw "Unity Play validation failed ($($process.ExitCode)); see $log" }
if (-not (Select-String -LiteralPath $log -SimpleMatch '[PlayModeStartupCheck] OK two real Play startups' -Quiet)) { throw "No completion marker; see $log" }
Select-String -LiteralPath $log -Pattern 'kGfxThreadingMode|Disposing cache immediately|OK two real Play'
Write-Host "Play validation passed. Event log: $(Join-Path $destination 'StartupEvents.log')"
