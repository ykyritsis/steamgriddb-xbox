@echo off
rem Double-click to remove Xbox Library Manager and take back what it changed.
set SGDB_INSTALLER_PAUSE=1
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0uninstall.ps1"
