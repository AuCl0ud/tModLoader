@echo off
setlocal
cd /d "%~dp0"
if exist "src\tModLoader\Terraria\Terraria.csproj" goto build
if exist "src\tModLoader" (
    echo Incomplete source tree. Check src before running setup-cli manually.
    exit /b 1
)
set "game=%~1"
if not defined game for /f "tokens=2,*" %%a in ('reg query HKCU\Software\Valve\Steam /v SteamPath 2^>nul') do set "game=%%b\steamapps\common\Terraria"
if not exist "%game%\Terraria.exe" (
    echo Usage: Build-TML146.cmd "path to Steam Terraria 1.4.6.2"
    exit /b 1
)
call setup-cli.bat setup --terraria-steam-dir "%game%" --tml-dev-steam-dir "%CD%\artifacts\tModLoaderDev" --patch-mode EXACT --no-prompts --plain-progress
if errorlevel 1 exit /b 1
:build
dotnet build src\tModLoader\Terraria\Terraria.csproj -c Release "-p:tModLoaderSteamPath=%CD%\artifacts\tModLoaderDev"
exit /b %errorlevel%
