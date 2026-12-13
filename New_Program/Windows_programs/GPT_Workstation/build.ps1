$ErrorActionPreference = "Stop"
$project = Join-Path $PSScriptRoot "GPT_Workstation.csproj"
$output = Join-Path $PSScriptRoot "publish"

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw ".NET SDK не найден. Установи .NET 8 SDK с поддержкой WPF."
}

Write-Host "Публикация GPT Workstation..."
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $output

if ($LASTEXITCODE -ne 0) {
    throw "Публикация завершилась с ошибкой: $LASTEXITCODE"
}

Write-Host "Готово: $output\GPT_Workstation.exe"
