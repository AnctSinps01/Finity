param([string]$Unity = 'D:\Program Files\Unity\Hub\6000.3.6f1\Editor\Unity.exe')
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$destination = Join-Path $project ('Build/LocalPrecision-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
if (Test-Path -LiteralPath $destination) { throw "Already exists: $destination" }
New-Item -ItemType Directory -Path $destination | Out-Null
foreach ($folder in @('Assets','Packages','ProjectSettings')) {
    & robocopy (Join-Path $project $folder) (Join-Path $destination $folder) /E /COPY:DAT /R:0 /W:0 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw "Copy failed: $folder" }
}
New-Item -ItemType Directory -Path "$destination/Assets/Editor" -Force | Out-Null
Copy-Item "$PSScriptRoot/AdaptiveCellValidation/LocalPrecisionCheck.cs" "$destination/Assets/Editor/LocalPrecisionCheck.cs"
$log = Join-Path $destination 'Precision.log'
$arguments = '-batchmode -force-d3d11 -projectPath "{0}" -executeMethod LocalPrecisionCheck.Run -logFile "{1}"' -f $destination,$log
$process = Start-Process $Unity -ArgumentList $arguments -Wait -PassThru
if ($process.ExitCode -ne 0) { throw "Precision validation failed; see $log" }
if (-not (Select-String -LiteralPath $log -SimpleMatch '[LocalPrecision] OK' -Quiet)) { throw "Missing completion marker; see $log" }
Select-String -LiteralPath $log -SimpleMatch '[LocalPrecision]'
Write-Host "Images: $destination/Review"
