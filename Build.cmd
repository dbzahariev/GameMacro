@echo off
setlocal
set "compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" set "compiler=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%compiler%" (
    echo Windows .NET Framework C# compiler was not found.
    pause
    exit /b 1
)
"%compiler%" /nologo /codepage:65001 /target:winexe /win32icon:"%~dp0GameMacro.ico" /optimize+ /out:"%~dp0GameMacro.exe" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll "%~dp0GameMacro.cs"
if errorlevel 1 (
    pause
    exit /b 1
)

if /I "%~1"=="/nomods" (
    echo GameMacro built successfully. DIG mods unchanged.
    exit /b 0
)
echo GameMacro built successfully. Installing DIG mods...
call "%~dp0Install-DIG-Mods.cmd"
exit /b %errorlevel%
