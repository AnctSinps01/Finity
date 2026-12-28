param([string]$Unity = 'D:\Program Files\Unity\Hub\6000.3.6f1\Editor\Unity.exe')
& "$PSScriptRoot/ValidateFoundation.ps1" -Unity $Unity -Checks FarViewValidation
