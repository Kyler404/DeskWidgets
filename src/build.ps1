# 一键编译 DeskWidgets.exe（使用 Windows 自带 .NET 4.8 C# 编译器，零依赖）
$ErrorActionPreference = 'Stop'

$srcDir  = Split-Path -Parent $MyInvocation.MyCommand.Path
$rootDir = Split-Path -Parent $srcDir
$outExe  = Join-Path $rootDir 'DeskWidgets.exe'

$fxDir   = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319'
$csc     = Join-Path $fxDir 'csc.exe'
$wpfDir  = Join-Path $fxDir 'WPF'

if (-not (Test-Path $csc)) { throw "未找到 csc.exe: $csc" }

$files = Get-ChildItem -Path $srcDir -Filter '*.cs' -Recurse | ForEach-Object { $_.FullName }

$refs = @(
    'System.dll'
    'System.Core.dll'
    'System.Drawing.dll'
    'System.Management.dll'
    'System.Security.dll'
    'System.Windows.Forms.dll'
    'System.Web.Extensions.dll'
    'System.Xaml.dll'
    'Microsoft.CSharp.dll'
    (Join-Path $wpfDir 'PresentationCore.dll')
    (Join-Path $wpfDir 'PresentationFramework.dll')
    (Join-Path $wpfDir 'WindowsBase.dll')
)

$manifest = Join-Path $srcDir 'app.manifest'

$cscArgs = @(
    '/nologo'
    '/target:winexe'
    '/optimize+'
    '/platform:anycpu'
    '/utf8output'
    "/win32manifest:$manifest"
    "/out:$outExe"
)
foreach ($r in $refs) { $cscArgs += "/r:$r" }
$cscArgs += $files

Write-Host "正在编译 $($files.Count) 个源文件 -> $outExe ..."
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "编译失败，退出码：$LASTEXITCODE" }

Write-Host "编译成功！文件大小：$([math]::Round((Get-Item $outExe).Length / 1KB, 1)) KB"
