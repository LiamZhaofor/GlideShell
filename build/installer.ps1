<#
.SYNOPSIS
  打安装程序：artifacts/GlideShell-<版本>-<rid>-Setup.exe（Inno Setup 6，双击即装，无需管理员）。

.DESCRIPTION
  用 package.ps1 已经发布好的 artifacts/publish/<rid>/GlideShell.exe（不再重新编译），脚本在 build/installer/GlideShell.iss。
  找 ISCC.exe 的顺序：-Iscc 参数、PATH、用户级 / 机器级的 Inno Setup 6 安装目录（winget install JRSoftware.InnoSetup）。

.EXAMPLE
  pwsh build/package.ps1 -Aot
  pwsh build/installer.ps1
#>
param(
    [string]$Rid = "win-x64",
    [string]$Iscc
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$version = ([xml](Get-Content (Join-Path $root "Directory.Build.props"))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$exe = Join-Path $root "artifacts/publish/$Rid/GlideShell.exe"
if (-not (Test-Path $exe)) { throw "找不到 $exe：先运行 package.ps1（或 publish.ps1）" }

if (-not $Iscc) {
    $Iscc = @(
        (Get-Command ISCC.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source),
        (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
        (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
        (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
}
if (-not $Iscc) { throw "找不到 Inno Setup 6 的 ISCC.exe：winget install JRSoftware.InnoSetup，或用 -Iscc 指定" }

$out = Join-Path $root "artifacts"
& $Iscc /Q "/DAppVersion=$version" "/DSourceExe=$exe" "/DOutputDir=$out" (Join-Path $PSScriptRoot "installer/GlideShell.iss")
if ($LASTEXITCODE -ne 0) { throw "ISCC 失败（退出码 $LASTEXITCODE）" }
$setup = Join-Path $out "GlideShell-$version-$Rid-Setup.exe"
if (-not (Test-Path $setup)) { throw "ISCC 没有生成 $setup" }
"{0}  {1:N1} MB" -f $setup, ((Get-Item $setup).Length / 1MB)
