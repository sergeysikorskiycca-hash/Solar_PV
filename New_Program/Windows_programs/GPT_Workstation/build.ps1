$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot "GPT_Workstation.csproj"
$output = Join-Path $PSScriptRoot "publish"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK not found. Install the .NET 8 SDK with WPF support."
}

Write-Host "Publishing GPT Workstation..."
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $output

if ($LASTEXITCODE -ne 0) {
    throw "Publish failed with exit code: $LASTEXITCODE"
}

Write-Host "Done: $output\GPT_Workstation.exe"
