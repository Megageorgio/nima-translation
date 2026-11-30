@echo off
chcp 65001 >nul
title Am I Nima translations - install
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" -Mode install %*
set RC=%errorlevel%
echo.
echo %* | find /i "NoPause" >nul
if errorlevel 1 pause
exit /b %RC%
