<#
    build.ps1 —— 把 TreeChopHelper.cs 编译成 TreeChopHelper.exe

    用 Windows 自带的 .NET Framework 4.x 编译器，不需要装任何依赖。
    用法（在本目录下）：
        powershell -ExecutionPolicy Bypass -File .\build.ps1
    或
        .\build.ps1
#>

$ErrorActionPreference = 'Stop'

# 统一控制台编码为 UTF-8，避免中文提示乱码
try { chcp 65001 > $null } catch { }
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location -LiteralPath $root

$src = Join-Path $root 'TreeChopHelper.cs'
$out = Join-Path $root 'TreeChopHelper.exe'
$manifest = Join-Path $root 'app.manifest'

if (-not (Test-Path -LiteralPath $src)) {
    Write-Host "[错误] 找不到源文件: $src" -ForegroundColor Red
    exit 1
}

if (-not (Test-Path -LiteralPath $manifest)) {
    Write-Host "[错误] 找不到清单文件: $manifest" -ForegroundColor Red
    exit 1
}

# 依次探测 .NET Framework 4.x 的编译器
$compiler = $null
$probes = @(
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'),
    (Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe')
)
foreach ($p in $probes) {
    if (Test-Path -LiteralPath $p) { $compiler = $p; break }
}

if ($null -eq $compiler) {
    Write-Host "[错误] 未找到 .NET Framework 4.x 编译器 (v4.0.30319)。" -ForegroundColor Red
    Write-Host "       请在「启用或关闭 Windows 功能」中确认 .NET Framework 4.x 已启用。" -ForegroundColor DarkGray
    exit 1
}

Write-Host "编译器 : $compiler"
Write-Host "源文件 : $src"
Write-Host "输出   : $out"
Write-Host ''

$compileArgs = @(
    '/nologo'
    '/target:winexe'
    '/optimize+'
    '/codepage:65001'
    '/r:System.dll'
    '/r:System.Drawing.dll'
    '/r:System.Windows.Forms.dll'
    "/win32manifest:$manifest"
    "/out:$out"
    $src
)

& $compiler @compileArgs
$code = $LASTEXITCODE

if ($code -ne 0) {
    Write-Host ''
    Write-Host "[失败] 编译未通过，退出码 $code。" -ForegroundColor Red
    Write-Host "       若提示文件被占用，请先关闭正在运行的 TreeChopHelper.exe 再重试。" -ForegroundColor DarkGray
    exit $code
}

$item = Get-Item -LiteralPath $out
Write-Host ''
Write-Host ('[成功] {0}' -f $item.FullName) -ForegroundColor Green
Write-Host ('       大小 {0:N1} KB   生成于 {1}' -f ($item.Length / 1KB), $item.LastWriteTime) -ForegroundColor Green
Write-Host '       运行方式：右键 exe -> 以管理员身份运行' -ForegroundColor DarkGray
exit 0
