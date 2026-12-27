@echo off
setlocal
cd /d "%~dp0"
set "game=%ProgramFiles(x86)%\Steam\steamapps\common\Oxygen Train"
set "m=%game%\Oxygen Train_Data\Managed"
set "loader=%CD%\BepInEx-x64"
if not exist "%m%\Assembly-CSharp.dll" exit /b 1
if not exist "%loader%\BepInEx\core\BepInEx.dll" exit /b 1
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /noconfig /nostdlib+ /nologo /reference:"%m%\mscorlib.dll" /reference:"%m%\System.dll" /reference:"%m%\System.Core.dll" /reference:"%m%\netstandard.dll" /target:library /optimize+ /out:IronOreFinder.dll /lib:"%m%" /reference:"%loader%\BepInEx\core\BepInEx.dll" /reference:UnityEngine.dll,UnityEngine.CoreModule.dll,UnityEngine.IMGUIModule.dll,UnityEngine.TextRenderingModule.dll,UnityEngine.PhysicsModule.dll,Assembly-CSharp.dll IronOreFinder.cs
if errorlevel 1 exit /b 1
if /i "%~1"=="/build" exit /b 0
tasklist /FI "IMAGENAME eq Oxygen Train.exe" /NH | findstr /I /L /C:"Oxygen Train.exe" >nul
if not errorlevel 1 (
 echo Close Oxygen Train first.
 exit /b 1
)
if not exist "%game%\BepInEx\core\BepInEx.dll" (
 if exist "%game%\winhttp.dll" exit /b 1
 if exist "%game%\doorstop_config.ini" exit /b 1
 xcopy "%loader%\BepInEx\core\*" "%game%\BepInEx\core\" /I /Y /Q || exit /b 1
 for %%F in (doorstop_config.ini .doorstop_version winhttp.dll) do copy /Y "%loader%\%%F" "%game%\" || exit /b 1
)
if not exist "%game%\BepInEx\plugins" mkdir "%game%\BepInEx\plugins"
copy /Y IronOreFinder.dll "%game%\BepInEx\plugins\IronOreFinder.dll" || exit /b 1
fc /b IronOreFinder.dll "%game%\BepInEx\plugins\IronOreFinder.dll"
exit /b %errorlevel%

