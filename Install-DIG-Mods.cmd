@echo off
setlocal DisableDelayedExpansion
set "dig=%GAMEMACRO_DIG_FOLDER%"
if not defined dig set "dig=%~1"
if not defined dig set "dig=C:\Program Files (x86)\Steam\steamapps\common\Dig"
if exist "%dig%\Dig.exe" goto folder_found
:choose_folder
echo DIG not found in "%dig%".
set "dig="
set /p "dig=Enter the folder containing Dig.exe (Enter to cancel): "
if not defined dig goto cancelled
set "dig=%dig:"=%"
if not defined dig goto cancelled
if not exist "%dig%\Dig.exe" goto choose_folder
:folder_found
set "core=%dig%\BepInEx\core"
set "managed=%dig%\Dig_Data\Managed"
set "plugins=%dig%\BepInEx\plugins"
set "compiler=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%compiler%" set "compiler=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%dig%\Dig.exe" (
    echo DIG not found. Choose the folder containing Dig.exe.
    goto failed
)
if not exist "%core%\BepInEx.dll" (
    echo BepInEx 5 x64 must be installed in the DIG folder first.
    goto failed
)
if not exist "%compiler%" (
    echo Windows .NET Framework C# compiler was not found.
    goto failed
)
tasklist /FI "IMAGENAME eq Dig.exe" /NH | findstr /I /L /C:"Dig.exe" >nul
if not errorlevel 1 (
    echo Close DIG before installing the mods.
    goto failed
)
echo Building Clay Only, Blueprint Hint and Teleport 0.1.5 ...
"%compiler%" /nologo /target:library /out:"%~dp0ClayOnly.dll" /reference:"%core%\BepInEx.dll" /reference:"%core%\0Harmony.dll" /reference:"%managed%\netstandard.dll" /reference:"%managed%\UnityEngine.dll" /reference:"%managed%\UnityEngine.CoreModule.dll" "%~dp0ClayOnly.cs"
if errorlevel 1 goto failed
"%compiler%" /nologo /target:library /out:"%~dp0DigTeleport.dll" /reference:"%core%\BepInEx.dll" /reference:"%core%\0Harmony.dll" /reference:"%managed%\netstandard.dll" /reference:"%managed%\UnityEngine.dll" /reference:"%managed%\UnityEngine.CoreModule.dll" /reference:"%managed%\UnityEngine.MathematicsModule.dll" /reference:"%managed%\UnityEngine.PhysicsModule.dll" /reference:"%managed%\UnityEngine.IMGUIModule.dll" "%~dp0DigTeleport.cs"
if errorlevel 1 goto failed
"%compiler%" /nologo /target:library /out:"%~dp0BlueprintHint.dll" /reference:"%core%\BepInEx.dll" /reference:"%core%\0Harmony.dll" /reference:"%managed%\netstandard.dll" /reference:"%managed%\UnityEngine.dll" /reference:"%managed%\UnityEngine.CoreModule.dll" /reference:"%managed%\UnityEngine.MathematicsModule.dll" /reference:"%managed%\UnityEngine.PhysicsModule.dll" /reference:"%managed%\UnityEngine.IMGUIModule.dll" /reference:"%managed%\UnityEngine.TextRenderingModule.dll" /reference:"%managed%\I2.Localization.dll" "%~dp0BlueprintHint.cs" "%~dp0BulgarianLocalization.cs" "%~dp0BackpackLamp.cs" "%~dp0OrderProgress.cs"
if errorlevel 1 goto failed
if not exist "%plugins%\." mkdir "%plugins%"
if not exist "%plugins%\." goto failed
rem Remove the old crashing standalone plugin before installing the replacement.
if exist "%plugins%\BulgarianLocalization.dll" (
    move /Y "%plugins%\BulgarianLocalization.dll" "%dig%\BepInEx\BulgarianLocalization.dll.disabled"
    if errorlevel 1 goto failed
)
copy /Y "%~dp0ClayOnly.dll" "%plugins%\ClayOnly.dll"
if errorlevel 1 goto failed
copy /Y "%~dp0DigTeleport.dll" "%plugins%\DigTeleport.dll"
if errorlevel 1 goto failed
copy /Y "%~dp0BlueprintHint.dll" "%plugins%\BlueprintHint.dll"
if errorlevel 1 goto failed
copy /Y "%~dp0BulgarianTranslations.tsv" "%plugins%\BulgarianTranslations.tsv"
if errorlevel 1 goto failed
if exist "%~dp0Nunito-ExtraBold.ttf" (
    copy /Y "%~dp0Nunito-ExtraBold.ttf" "%plugins%\Nunito-ExtraBold.ttf"
    if errorlevel 1 goto failed
) else (
    echo Optional Nunito-ExtraBold.ttf not supplied. Original font will be retained if absent in plugins.
)
echo Installed Clay Only, Blueprint Hint and Teleport 0.1.5. Start DIG and choose Singleplayer.
pause
exit /b 0

:cancelled
echo Installation cancelled. No mods were copied.
pause
exit /b 1

:failed
echo Installation did not complete. See the message above.
pause
exit /b 1
