@echo off
chcp 65001 >nul
setlocal
title 应用音量放大器 (App Amplifier)
cd /d "%~dp0"

if not exist "AppAmplifier.exe" (
  echo 未找到 AppAmplifier.exe。
  echo 请先完整解压发布包压缩文件后再运行此启动脚本。
  pause
  exit /b 1
)

set "APO_FOUND="
if exist "C:\Program Files\EqualizerAPO\Editor.exe" set "APO_FOUND=1"
if exist "C:\Program Files (x86)\EqualizerAPO\Editor.exe" set "APO_FOUND=1"
reg query "HKLM\SOFTWARE\EqualizerAPO" >nul 2>&1 && set "APO_FOUND=1"

if not defined APO_FOUND (
  echo 未检测到 Equalizer APO。
  echo 应用音量放大器仍可在受限的“比例模式”下运行，但缺少 Equalizer APO 提供设备余量时，
  echo 无法直接将单个应用的音量放大到 100%% 以上。
  echo.
  choice /C YN /M "是否打开 Equalizer APO 官方下载页面"
  if not errorlevel 2 start "" "https://sourceforge.net/projects/equalizerapo/"
  echo.
  choice /C YN /M "是否立即以受限比例模式启动应用音量放大器"
  if errorlevel 2 exit /b 2
)

start "" "AppAmplifier.exe"
exit /b 0
