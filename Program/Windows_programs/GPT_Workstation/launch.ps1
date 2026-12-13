$ErrorActionPreference = "Stop"
$exe = Join-Path $PSScriptRoot "publish\GPT_Workstation.exe"
if (-not (Test-Path $exe)) {
    throw "Сначала выполни build.ps1."
}
Start-Process -FilePath $exe
