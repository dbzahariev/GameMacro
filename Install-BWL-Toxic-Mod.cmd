@echo off
setlocal DisableDelayedExpansion
set "bwl=%GAMEMACRO_BWL_FOLDER%"
if not defined bwl set "bwl=%~1"
if not defined bwl set "bwl=%ProgramFiles(x86)%\Steam\steamapps\common\Before We Leave"
:check_folder
set "exe="
if exist "%bwl%\Before We Leave.exe" set "exe=%bwl%\Before We Leave.exe"
if exist "%bwl%\BeforeWeLeave.exe" set "exe=%bwl%\BeforeWeLeave.exe"
if defined exe goto found
echo Before We Leave was not found in "%bwl%".
set "bwl="
set /p "bwl=Enter the game folder containing Before We Leave.exe (Enter to cancel): "
if not defined bwl goto cancelled
set "bwl=%bwl:"=%"
if not defined bwl goto cancelled
goto check_folder
:found
for %%I in ("%exe%") do set "managed=%%~dpnI_Data\Managed"
set "core=%bwl%\BepInEx\core"
set "plugins=%bwl%\BepInEx\plugins"
set "compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" set "compiler=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
tasklist /FI "IMAGENAME eq Before We Leave.exe" /NH | findstr /I /L /C:"Before We Leave.exe" >nul
if not errorlevel 1 goto game_open
tasklist /FI "IMAGENAME eq BeforeWeLeave.exe" /NH | findstr /I /L /C:"BeforeWeLeave.exe" >nul
if not errorlevel 1 goto game_open
if not exist "%managed%\Assembly-CSharp.dll" goto wrong_game
if not exist "%core%\BepInEx.dll" goto bepinex_missing
if not exist "%core%\0Harmony.dll" goto bepinex_missing
if not exist "%compiler%" (
    echo Windows .NET Framework C# compiler not found.
    goto failed
)
set "BWL_ASSEMBLY=%managed%\Assembly-CSharp.dll"
set "BWL_EXE=%exe%"
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; if ((Get-FileHash -LiteralPath $env:BWL_ASSEMBLY -Algorithm SHA256).Hash -ne 'f4582a8c9b93df4465640677ed6a8b23a5fb38418e5f70996df75e31c890cb7e') { exit 1 }"
if errorlevel 1 goto wrong_version
set "BWL_NETSTANDARD="
if exist "%managed%\netstandard.dll" set BWL_NETSTANDARD=/reference:"%managed%\netstandard.dll"
echo Compiling Toxic Sludge Protection 0.1.0 ...
"%compiler%" /nologo /target:library /optimize+ /out:"%~dp0ToxicSludgeProtection.dll" /reference:"%core%\BepInEx.dll" /reference:"%core%\0Harmony.dll" %BWL_NETSTANDARD% /reference:"%managed%\UnityEngine.dll" /reference:"%managed%\UnityEngine.CoreModule.dll" "%~dp0ToxicSludgeProtection.cs"
if errorlevel 1 goto failed
if not exist "%plugins%\." mkdir "%plugins%"
if not exist "%plugins%\." goto failed
copy /Y "%~dp0ToxicSludgeProtection.dll" "%plugins%\ToxicSludgeProtection.dll"
if errorlevel 1 goto failed
powershell -NoProfile -Command "$ErrorActionPreference='Stop'; $p=Join-Path $env:LOCALAPPDATA 'GameMacro'; [void](New-Item -ItemType Directory -Force -Path $p); Set-Content -LiteralPath (Join-Path $p 'bwl-executable.txt') -Value $env:BWL_EXE -Encoding UTF8"
if errorlevel 1 goto failed
echo Installed Toxic Sludge Protection. Select Before We Leave - Mods in GameMacro.
echo New protection is OFF by default. Enable it before starting the game.
echo Existing Whale Protection is unchanged.
pause
exit /b 0
:game_open
echo Close Before We Leave before installation.
goto failed
:wrong_game
echo The game folder does not contain its Managed Assembly-CSharp.dll.
goto failed
:wrong_version
echo Unsupported Assembly-CSharp.dll version; no plugin was installed.
goto failed
:bepinex_missing
echo BepInEx 5 for Unity Mono must be installed in this game folder first.
echo Official guide: https://docs.bepinex.dev/articles/user_guide/installation/index.html
goto failed
:cancelled
echo Cancelled. No files copied.
pause
exit /b 1
:failed
echo Installation did not complete successfully. Read the message above.
pause
exit /b 1
