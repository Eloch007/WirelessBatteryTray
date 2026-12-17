@echo off
chcp 65001 >nul
title Wireless Battery Tray Installer
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1"
if errorlevel 1 (
  echo.
  echo Installation did not complete. Please read the message above.
) else (
  echo.
  echo You can close this window now.
)
pause >nul
