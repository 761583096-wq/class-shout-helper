# 班级喊话助手 - 卸载脚本
$targetDir = Join-Path $env:LOCALAPPDATA 'ClassShout'

Get-Process -Name 'ClassShoutClient' -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'ClassShoutClient' -ErrorAction SilentlyContinue
Write-Host '已取消开机自动启动'

$shell = New-Object -ComObject WScript.Shell
$desktopLink = Join-Path ([Environment]::GetFolderPath('Desktop')) '班级喊话助手.lnk'
$startLink = Join-Path ([Environment]::GetFolderPath('Programs')) '班级喊话助手.lnk'
Remove-Item $desktopLink -Force -ErrorAction SilentlyContinue
Remove-Item $startLink -Force -ErrorAction SilentlyContinue
Write-Host '已删除快捷方式'

if (Test-Path $targetDir) {
    Remove-Item $targetDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "已删除程序与配置目录：$targetDir"
}
Write-Host '卸载完成。'
