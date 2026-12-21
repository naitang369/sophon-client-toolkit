# 打给玩家用的单文件包（自包含，免装 .NET）
$ErrorActionPreference = "Stop"
$out = Join-Path $PSScriptRoot "publish\win-x64"
Write-Host "Publishing to $out ..."
dotnet publish $PSScriptRoot\ClientDiffDemo.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -o $out
Write-Host ""
Write-Host "Done. Give users this file only:"
Get-Item (Join-Path $out "ClientDiffDemo.exe") | Format-List FullName, Length
Write-Host "Tip: zip ClientDiffDemo.exe for GitHub Releases; do not upload bin/obj."
