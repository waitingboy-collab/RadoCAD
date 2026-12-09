# RadoCAD — компилиране, publish и .msi инсталатор с една команда.
# Употреба (от папката на проекта):   powershell -ExecutionPolicy Bypass -File .\build.ps1
# Резултат: dist\RadoCAD-Setup-<версия>.msi

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
Set-Location $root

# Версията се чете от RadoCAD.csproj
[xml]$csproj = Get-Content (Join-Path $root 'RadoCAD.csproj') -Encoding UTF8
$version = ($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ }) | Select-Object -First 1
if (-not $version) { throw 'Не е намерена <Version> в RadoCAD.csproj' }
Write-Host "== RadoCAD $version ==" -ForegroundColor Cyan

$publishDir = Join-Path $root 'publish'
$distDir    = Join-Path $root 'dist'

# 1. Самостоятелна версия (работи без инсталиран .NET)
Write-Host '-- dotnet publish' -ForegroundColor Cyan
if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }
# Изричен restore за win-x64: след обикновено „dotnet build“ данните от restore са без RID
# и publish понякога спира с NETSDK1047.
dotnet restore (Join-Path $root 'RadoCAD.csproj') -r win-x64
if ($LASTEXITCODE -ne 0) { throw "dotnet restore завърши с грешка ($LASTEXITCODE)" }
dotnet publish (Join-Path $root 'RadoCAD.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "dotnet publish завърши с грешка ($LASTEXITCODE)" }
$publishedIcon = Join-Path $publishDir 'RadoCAD.ico'
if (-not (Test-Path -LiteralPath $publishedIcon -PathType Leaf)) { throw "Липсва $publishedIcon — иконата не е копирана при publish." }

# 2. Инсталатор (WiX v5)
Write-Host '-- WiX инсталатор' -ForegroundColor Cyan
dotnet build (Join-Path $root 'Installer\RadoCAD.Installer.wixproj') -c Release "-p:PublishDir=$publishDir\"
if ($LASTEXITCODE -ne 0) { throw "Компилирането на инсталатора завърши с грешка ($LASTEXITCODE)" }
$msi = Join-Path $root 'Installer\bin\x64\Release\RadoCAD-Setup.msi'
if (-not (Test-Path -LiteralPath $msi -PathType Leaf)) { throw "Липсва $msi — инсталаторът не е създаден." }

# 3. Копиране в dist
New-Item -ItemType Directory -Force $distDir | Out-Null
$target = Join-Path $distDir "RadoCAD-Setup-$version.msi"
Copy-Item $msi $target -Force

$sizeMb = [math]::Round((Get-Item $target).Length / 1MB, 1)
Write-Host "Готово: $target ($sizeMb MB)" -ForegroundColor Green
