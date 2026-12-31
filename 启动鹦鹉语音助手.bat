@echo off
chcp 65001 >nul
cd /d "%~dp0"
if not exist "鹦鹉语音助手.exe" (
    powershell -ExecutionPolicy Bypass -File "%~dp0build.ps1"
)
start "" "%~dp0鹦鹉语音助手.exe"
