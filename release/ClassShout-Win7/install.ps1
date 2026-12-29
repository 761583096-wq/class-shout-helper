# 班级喊话助手 - Win7 安装脚本（当前用户安装，无需管理员权限）
# 兼容 PowerShell 2.0（Win7 自带）。
$ErrorActionPreference = 'Stop'

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path   # PS2.0 没有 $PSScriptRoot
$source = Join-Path $scriptDir 'ClassShoutClient.exe'
if (-not (Test-Path $source)) {
    Write-Host '找不到 ClassShoutClient.exe，请把它和本脚本放在同一目录。'
    exit 1
}

$targetDir = Join-Path $env:LOCALAPPDATA 'ClassShout'
if (-not (Test-Path $targetDir)) { New-Item -ItemType Directory -Path $targetDir | Out-Null }
$target = Join-Path $targetDir 'ClassShoutClient.exe'

# 先结束已运行的实例，避免文件被占用
Get-Process -Name 'ClassShoutClient' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

Copy-Item $source $target -Force
Write-Host "程序已安装到：$target"

# 开机自启（当前用户，不动系统项）
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if (-not (Test-Path $runKey)) { New-Item -Path $runKey -Force | Out-Null }
Set-ItemProperty -Path $runKey -Name 'ClassShoutClient' -Value ('"' + $target + '"')
Write-Host '已设置开机自动启动'

# 桌面快捷方式
$shell = New-Object -ComObject WScript.Shell
$desktop = [Environment]::GetFolderPath('Desktop')
$shortcut = $shell.CreateShortcut((Join-Path $desktop '班级喊话助手.lnk'))
$shortcut.TargetPath = $target
$shortcut.WorkingDirectory = $targetDir
$shortcut.Description = '班级喊话助手（手机喊话，电脑朗读）'
$shortcut.Save()
Write-Host '已创建桌面快捷方式：班级喊话助手'

# 开始菜单快捷方式
$programs = [Environment]::GetFolderPath('Programs')
$shortcut2 = $shell.CreateShortcut((Join-Path $programs '班级喊话助手.lnk'))
$shortcut2.TargetPath = $target
$shortcut2.WorkingDirectory = $targetDir
$shortcut2.Save()

Start-Process $target
Write-Host ''
Write-Host '安装完成，程序已启动。首次使用请在窗口里确认班级码（默认 8888）或按提示绑定班级。'
Write-Host '有开关机还原的电脑：请在"解冻/不还原"状态下安装，或安装后把本程序加入还原镜像，否则重启会被删除。'
