param([string]$Unity = 'D:\Program Files\Unity\Hub\6000.3.6f1\Editor\Unity.exe')
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$destination = Join-Path $project ('Build/FarViewCheck-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
if (Test-Path -LiteralPath $destination) { throw "Already exists: $destination" }
New-Item -ItemType Directory -Path $destination | Out-Null
foreach ($folder in @('Assets','Packages','ProjectSettings')) {
    & robocopy (Join-Path $project $folder) (Join-Path $destination $folder) /E /COPY:DAT /R:0 /W:0 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw "Copy failed: $folder" }
}
New-Item -ItemType Directory -Path "$destination/Assets/Editor" -Force | Out-Null
foreach ($file in @('GridFilterAudit.cs','GridFilterAudit.compute','FarViewValidation.cs')) {
    Copy-Item (Join-Path $PSScriptRoot "AdaptiveCellValidation/$file") "$destination/Assets/Editor/$file"
}
foreach ($check in @('GridFilterAudit','FarViewValidation')) {
    $log = Join-Path $destination ($check + '.log')
    $arguments = '-batchmode -force-d3d11 -projectPath "{0}" -executeMethod {1}.Run -logFile "{2}"' -f $destination,$check,$log
    $process = Start-Process $Unity -ArgumentList $arguments -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "$check failed; see $log" }
    $marker = if ($check -eq 'GridFilterAudit') { '[GridFilterAudit] OK' } else { '[FarView] OK' }
    if (-not (Select-String -LiteralPath $log -SimpleMatch $marker -Quiet)) { throw "Missing completion marker; see $log" }
    Select-String -LiteralPath $log -Pattern '\[(GridFilterAudit|FarView)\]'
}
Write-Host "Images: $(Join-Path $destination 'FarViewReview')"
