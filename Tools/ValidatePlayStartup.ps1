param([string]$Unity = 'D:\Program Files\Unity\Hub\6000.3.6f1\Editor\Unity.exe', [switch]$Batch)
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
Copy-Item (Join-Path $PSScriptRoot 'AdaptiveCellValidation/WalkingCheck.cs') (Join-Path $destination 'Assets/Editor/WalkingCheck.cs')
Copy-Item (Join-Path $PSScriptRoot 'AdaptiveCellValidation/BridgeWalkCheck.cs') (Join-Path $destination 'Assets/Editor/BridgeWalkCheck.cs')
Copy-Item (Join-Path $PSScriptRoot 'AdaptiveCellValidation/AtmosphereCheck.cs') (Join-Path $destination 'Assets/Editor/AtmosphereCheck.cs')
Copy-Item (Join-Path $PSScriptRoot 'AdaptiveCellValidation/TransferWalkCheck.cs') (Join-Path $destination 'Assets/Editor/TransferWalkCheck.cs')
Copy-Item (Join-Path $PSScriptRoot 'AdaptiveCellValidation/DistrictWalkCheck.cs') (Join-Path $destination 'Assets/Editor/DistrictWalkCheck.cs')
Copy-Item (Join-Path $PSScriptRoot 'AdaptiveCellValidation/UndergroundCheck.cs') (Join-Path $destination 'Assets/Editor/UndergroundCheck.cs')
$log = Join-Path $destination 'PlayStartup.log'
# Both modes enter the editor player loop. Keep the graphics device for the real render loop.
$arguments = '-projectPath "{0}" -executeMethod PlayModeStartupCheck.Run -logFile "{1}"' -f $destination,$log
if ($Batch) { $arguments = '-batchmode ' + $arguments }
$process = Start-Process -FilePath $Unity -ArgumentList $arguments -WindowStyle Hidden -PassThru
# Unity can launch long-lived Hub and licensing helpers. Wait for the editor only.
$process.WaitForExit()
if ($process.ExitCode -ne 0) { throw "Unity Play validation failed ($($process.ExitCode)); see $log" }
if (-not (Select-String -LiteralPath $log -SimpleMatch '[PlayModeStartupCheck] OK two real Play startups' -Quiet)) { throw "No completion marker; see $log" }
Select-String -LiteralPath $log -Pattern 'kGfxThreadingMode|query survived GPU disposal|OK two real Play|\[Walking\]|\[Bridge\]|\[Transfer\]|\[City\]|\[Underground\]|\[Quarry\]|\[Infill\]|\[Sun\]'
Write-Host "Play validation passed. Event log: $(Join-Path $destination 'StartupEvents.log')"
