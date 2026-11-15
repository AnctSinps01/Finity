param(
    [string]$Unity = 'D:\Program Files\Unity\Hub\6000.3.6f1\Editor\Unity.exe'
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$destination = Join-Path $project ('Build/LocalCellCheck-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
if (Test-Path -LiteralPath $destination) { throw "Already exists: $destination" }
Write-Host "Creating isolated validation project: $destination"
New-Item -ItemType Directory -Path $destination | Out-Null
foreach ($folder in @('Assets', 'Packages', 'ProjectSettings')) {
    & robocopy (Join-Path $project $folder) (Join-Path $destination $folder) /E /COPY:DAT /DCOPY:DAT /R:1 /W:1 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw "Failed to copy $folder ($LASTEXITCODE)" }
}
New-Item -ItemType Directory -Path (Join-Path $destination 'Assets/Editor') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $destination 'Assets/Finity/Validation') -Force | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'LocalCellValidation/LocalCellValidation.cs') (Join-Path $destination 'Assets/Editor/LocalCellValidation.cs')
Copy-Item (Join-Path $PSScriptRoot 'LocalCellValidation/LocalAudit.compute') (Join-Path $destination 'Assets/Finity/Validation/LocalAudit.compute')
$log = Join-Path $destination 'Validation.log'
$arguments = '-batchmode -projectPath "{0}" -executeMethod LocalCellValidation.Run -logFile "{1}"' -f $destination, $log
$process = Start-Process -FilePath $Unity -ArgumentList $arguments -PassThru -Wait
if ($process.ExitCode -ne 0) { throw "Unity validation failed ($($process.ExitCode)); see $log" }
if (-not (Select-String -LiteralPath $log -SimpleMatch '[LocalCellValidation] OK' -Quiet)) {
    throw "Missing validation completion marker; see $log"
}
Select-String -LiteralPath $log -SimpleMatch '[LocalCellValidation]'
Write-Host "Validation passed. Images: $(Join-Path $destination 'Review')"
