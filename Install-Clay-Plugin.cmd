@echo off
setlocal
set "dig=%~1"
if not defined dig set "dig=%ProgramFiles(x86)%\Steam\steamapps\common\Dig"
set "core=%dig%\BepInEx\core"
set "managed=%dig%\Dig_Data\Managed"
set "compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" set "compiler=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%dig%\Dig.exe" (
    echo DIG not found. Drag the Dig folder onto this script.
    pause
    exit /b 1
)
if not exist "%core%\BepInEx.dll" (
    echo Install BepInEx 5 for Windows x64 in the Dig folder first.
    pause
    exit /b 1
)
"%compiler%" /nologo /target:library /out:"%~dp0ClayOnly.dll" /reference:"%core%\BepInEx.dll" /reference:"%core%\0Harmony.dll" /reference:"%managed%\netstandard.dll" /reference:"%managed%\UnityEngine.dll" /reference:"%managed%\UnityEngine.CoreModule.dll" "%~dp0ClayOnly.cs"
if errorlevel 1 (
    pause
    exit /b 1
)
if not exist "%dig%\BepInEx\plugins" mkdir "%dig%\BepInEx\plugins"
copy /Y "%~dp0ClayOnly.dll" "%dig%\BepInEx\plugins\ClayOnly.dll"
if errorlevel 1 (
    echo Could not copy the plugin. Check folder permissions.
    pause
    exit /b 1
)
echo Plugin installed. Start DIG and check BepInEx\LogOutput.log.
pause
