# 班级喊话助手 客户端编译脚本（不需要安装 Visual Studio / dotnet SDK）
# 直接使用 Windows 自带的 .NET Framework 4 编译器，目标为 .NET 4.0，Win7 可运行。
param(
    [string]$OutDir = (Join-Path $PSScriptRoot 'out')
)
$ErrorActionPreference = 'Stop'

$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { $csc = "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe" }
if (-not (Test-Path $csc)) { throw '找不到 .NET Framework 4 的 csc.exe' }
Write-Host "编译器：$csc"

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$sources = @('Json.cs', 'Config.cs', 'ApiClient.cs', 'Speaker.cs', 'DeviceIdentity.cs',
             'ShoutEngine.cs', 'OverlayForm.cs', 'MainForm.cs', 'Program.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
# System.Speech.dll 在 GAC_MSIL 里，csc 不能按短名解析，需要完整路径（运行时仍从 GAC 加载）。
$speechDll = Get-ChildItem "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Speech" -Recurse -Filter System.Speech.dll -ErrorAction SilentlyContinue |
    Select-Object -First 1 -ExpandProperty FullName
if (-not $speechDll) { throw '本机缺少 System.Speech.dll（.NET Framework 4 完整版组件）' }
Write-Host "语音程序集：$speechDll"

$refs = @('System.dll', 'System.Core.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', $speechDll) |
    ForEach-Object { "/r:$_" }

$clientExe = Join-Path $OutDir 'ClassShoutClient.exe'
& $csc /nologo /target:winexe /platform:anycpu /optimize+ /utf8output "/out:$clientExe" @refs @sources
if ($LASTEXITCODE -ne 0) { throw "客户端编译失败：$LASTEXITCODE" }
Write-Host "客户端编译成功 -> $OutDir\ClassShoutClient.exe"

# 测试程序：控制台输出，可重复执行
$testSources = @('Json.cs', 'Config.cs', 'ApiClient.cs', 'Speaker.cs', 'DeviceIdentity.cs',
                 'ShoutEngine.cs', 'TestHarness.cs', 'E2E.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$testRefs = @('System.dll', 'System.Core.dll', $speechDll) | ForEach-Object { "/r:$_" }
$testExe = Join-Path $OutDir 'ClassShoutTests.exe'
& $csc /nologo /target:exe /platform:anycpu /optimize+ /utf8output "/out:$testExe" @testRefs @testSources
if ($LASTEXITCODE -ne 0) { throw "测试程序编译失败：$LASTEXITCODE" }
Write-Host "测试程序编译成功 -> $OutDir\ClassShoutTests.exe"
