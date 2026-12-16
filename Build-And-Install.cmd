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

rem Find a dotnet that actually has an SDK (a runtime-only dotnet on PATH cannot build).
set "DOTNET="
if exist "%LOCALAPPDATA%\Microsoft\dotnet-sdk8\dotnet.exe" call :trysdk "%LOCALAPPDATA%\Microsoft\dotnet-sdk8\dotnet.exe"
if not defined DOTNET if exist "%ProgramFiles%\dotnet\dotnet.exe" call :trysdk "%ProgramFiles%\dotnet\dotnet.exe"
if not defined DOTNET call :trysdk dotnet
if not defined DOTNET (
    echo No .NET SDK found on this PC.
    echo Install the .NET 8 SDK ^(x64^) from https://dotnet.microsoft.com/download/dotnet/8.0 then run this again.
    pause
    exit /b 1
)
echo Using %DOTNET%

set "OUT=SofTerPro\SheetOut\bin\x64\Release\SofTerPro.dll"
if exist "%OUT%" del /q "%OUT%"

echo Building SofTer-Pro...
"%DOTNET%" build "SofTerPro\SheetOut\SofTerPro.csproj" -c Release -p:Platform=x64
if not exist "%OUT%" (
    echo.
    echo BUILD FAILED. Take a screenshot of the errors above ^(red / "error CS..." lines^) and send it to Claude.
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
goto :eof

:trysdk
"%~1" --list-sdks 2>nul | findstr /r "^[0-9]" >nul
if not errorlevel 1 set "DOTNET=%~1"
goto :eof
