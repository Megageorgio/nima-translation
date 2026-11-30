@echo off
chcp 65001 >nul
title Am I Nima translations - uninstall
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -Mode uninstall %*
set RC=%errorlevel%
echo.
echo %* | find /i "NoPause" >nul
if errorlevel 1 pause
exit /b %RC%
