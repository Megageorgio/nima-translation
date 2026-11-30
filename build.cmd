@echo off
rem Builds dist\NimaTranslation-<ver>.zip and dist\NimaTranslation-Setup-<ver>.exe. Extra args go to scripts\build.ps1 (-Version 1.2.3, -NoSetup, -SkipBuild).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build.ps1" %*
exit /b %errorlevel%
