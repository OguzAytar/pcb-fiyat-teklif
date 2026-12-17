# Sürüm paketi üretir: artifacts\installer\PcbFiyatTeklif-Setup-<sürüm>.exe ve artifacts\PcbFiyatTeklif-<sürüm>-portable.zip
# Kullanım: powershell -ExecutionPolicy Bypass -File build.ps1 [-Version 1.2.0]
param([string]$Version = "1.2.0")
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

$publish = "artifacts\publish"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish src\FiyatHesaplama.Wpf -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:Version=$Version -o $publish -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish başarısız" }

# Yapay zeka bağlantısı (MCP sunucusu): ayrı konsol exe, aynı klasöre (PDF için yazı tipi arşivini paylaşır).
dotnet publish src\FiyatHesaplama.Mcp -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:Version=$Version -o $publish -nologo
if ($LASTEXITCODE -ne 0) { throw "dotnet publish (MCP) başarısız" }

$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 bulunamadı" }
& $iscc "/DAppVersion=$Version" "installer\setup.iss"
if ($LASTEXITCODE -ne 0) { throw "ISCC başarısız" }

$zip = "artifacts\PcbFiyatTeklif-$Version-portable.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$publish\PcbFiyatTeklif.exe", "$publish\PcbFiyatTeklif.Mcp.exe", "$publish\questpdf_fonts_lato.br" -DestinationPath $zip
Get-ChildItem artifacts\installer, $zip | Select-Object Name, Length
