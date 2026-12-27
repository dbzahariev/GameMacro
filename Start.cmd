@echo off
if not exist "%~dp0GameMacro.exe" call "%~dp0Build.cmd" /nomods
if errorlevel 1 exit /b 1
start "" "%~dp0GameMacro.exe"
