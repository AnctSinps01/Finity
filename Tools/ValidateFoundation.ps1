param(
    [string]$Unity = 'D:\Program Files\Unity\Hub\6000.3.6f1\Editor\Unity.exe',
    [ValidateSet('NearFieldCheck','PlanetCellsCheck','MovementValidation','GridRenderCheck','LightingRenderCheck','AdaptiveValidation','LocalPrecisionCheck','FarViewValidation','AtlasCheck','GrowthCheck','AdministrationCheck','UrbanCheck')]
    [string[]]$Checks = @('NearFieldCheck','PlanetCellsCheck','MovementValidation','GridRenderCheck','LightingRenderCheck','AdaptiveValidation','LocalPrecisionCheck','FarViewValidation','AtlasCheck','GrowthCheck','AdministrationCheck','UrbanCheck')
)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$destination = Join-Path $project ('Build/Foundation-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
New-Item -ItemType Directory -Path $destination | Out-Null
Write-Host "Isolated project $destination"
foreach ($folder in @('Assets','Packages','ProjectSettings')) {
    Copy-Item -LiteralPath (Join-Path $project $folder) -Destination $destination -Recurse
}
$editor = New-Item -ItemType Directory -Path "$destination/Assets/Editor" -Force
foreach ($check in $Checks) {
    Copy-Item -LiteralPath "$PSScriptRoot/AdaptiveCellValidation/$check.cs" -Destination $editor.FullName
}
$failed = @()
foreach ($check in $Checks) {
    $log = Join-Path $destination "$check.log"
    $arguments = '-batchmode -force-d3d11 -projectPath "{0}" -executeMethod {1}.Run -logFile "{2}"' -f $destination,$check,$log
    $process = Start-Process -FilePath $Unity -ArgumentList $arguments -WindowStyle Hidden -PassThru
    $process.WaitForExit()
    if ($process.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -Pattern '\[\w+\] OK' -Quiet)) {
        $failed += $check
        Write-Warning "Check failed, see $log"
        Select-String -LiteralPath $log -Pattern 'Exception:|error CS|Shader error' | Select-Object -First 5
        if (Select-String -LiteralPath $log -Pattern 'error CS' -Quiet) { break }
    } else {
        Write-Host "$check passed"
    }
}
if ($failed.Count) { throw "Failed checks $failed" }
