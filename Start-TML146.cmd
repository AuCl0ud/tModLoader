@echo off
setlocal
set "dev=%~dp0artifacts\tModLoaderDev"
set "saves=%~dp0artifacts\Saves146"
if not exist "%dev%\tModLoader.dll" (
    echo Run Build-TML146.cmd first.
    pause
    exit /b 1
)
if not exist "%saves%\Workshop" mkdir "%saves%\Workshop" || exit /b 1
pushd "%dev%" || exit /b 1
dotnet tModLoader.dll -tmlsavedirectory "%saves%" -steamworkshopfolder "%saves%\Workshop" %*
set "result=%errorlevel%"
popd
if not "%result%"=="0" pause
exit /b %result%
