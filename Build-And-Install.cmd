@echo off
rem BIManage - double-click to build SofTer-Pro (with batch mode) and install it into Revit 2025.
setlocal
cd /d "%~dp0"

tasklist /FI "IMAGENAME eq Revit.exe" | find /I "Revit.exe" >nul
if not errorlevel 1 (
    echo Revit is running. Please close Revit, then run this again.
    pause
    exit /b 1
)

set "DOTNET="
where dotnet >nul 2>nul && set "DOTNET=dotnet"
if not defined DOTNET if exist "%LOCALAPPDATA%\Microsoft\dotnet-sdk8\dotnet.exe" set "DOTNET=%LOCALAPPDATA%\Microsoft\dotnet-sdk8\dotnet.exe"
if not defined DOTNET (
    echo The .NET 8 SDK was not found. Install it from https://dotnet.microsoft.com/download/dotnet/8.0
    pause
    exit /b 1
)

echo Building SofTer-Pro...
"%DOTNET%" build "SofTerPro\SheetOut\SofTerPro.csproj" -c Release -p:Platform=x64
if errorlevel 1 (
    echo.
    echo BUILD FAILED. Copy the red error lines above and send them to Claude.
    pause
    exit /b 1
)

echo.
echo Installing into Revit 2025...
call "SofTerPro\Install-SofTerPro.cmd"
echo.
echo ---- Check ----
set "ADDINS=%APPDATA%\Autodesk\Revit\Addins\2025"
for /f "tokens=2 delims=<>" %%A in ('findstr /i "<Assembly>" "%ADDINS%\SofTerPro.addin"') do set "LOADED=%%A"
echo Revit 2025 will load: %ADDINS%\%LOADED%
for %%F in ("%ADDINS%\%LOADED%") do echo   modified %%~tF, %%~zF bytes
for %%F in ("SofTerPro\SheetOut\bin\x64\Release\SofTerPro.dll") do echo New build:  %%~tF, %%~zF bytes
dir /b "%ADDINS%\*.addin"
echo.
echo Done. Next: add the HealthCheck "Batch Run" button (see docs\TESTING-STEP1.md, step 2).
pause
endlocal
