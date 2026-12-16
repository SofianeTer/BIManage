@echo off
rem SofTer-Pro - installer for Revit (default 2025; works from network drives).
rem Usage: Install-SofTerPro.cmd [uninstall] [year]
rem   e.g. Install-SofTerPro.cmd               install for Revit 2025
rem        Install-SofTerPro.cmd uninstall     remove from Revit 2025
rem        Install-SofTerPro.cmd install 2024   (build with -p:RevitVersion=2024 first)
rem If an old copy is still locked by a Revit process, the new build goes into a fresh
rem folder (SofTerPro.<n>) and the manifest points there; the locked copy is cleaned up later.
setlocal EnableDelayedExpansion
set "ACTION=%~1"
set "REV=%~2"
if "%REV%"=="" set "REV=2025"
if "%ACTION%"=="" set "ACTION=install"
if "%ACTION%"=="2024" set "REV=2024" & set "ACTION=install"
if "%ACTION%"=="2025" set "REV=2025" & set "ACTION=install"
set "ADDINS=%APPDATA%\Autodesk\Revit\Addins\%REV%"
set "HERE=%~dp0"
set "BIN=%HERE%SheetOut\bin\x64\Release"

rem The add-in used to be called SheetOut: remove that copy so Revit does not load both.
del /q "%ADDINS%\SheetOut.addin" 2>nul
if exist "%ADDINS%\SheetOut" rmdir /s /q "%ADDINS%\SheetOut" 2>nul

if /I "%ACTION%"=="uninstall" (
    del /q "%ADDINS%\SofTerPro.addin" 2>nul
    rmdir /s /q "%ADDINS%\SofTerPro" 2>nul
    for /d %%D in ("%ADDINS%\SofTerPro.*") do rmdir /s /q "%%D" 2>nul
    echo SofTer-Pro removed from Revit %REV%.
    goto :eof
)

if not exist "%BIN%\SofTerPro.dll" (
    echo SofTerPro.dll not found. Build the project first - see README.md.
    exit /b 1
)

tasklist /FI "IMAGENAME eq Revit.exe" | find /I "Revit.exe" >nul && echo NOTE: Revit processes are running - if the old DLL is locked, a fresh folder is used.

rem Remember which folder the current manifest points to, so it is not deleted below.
set "CURRENT="
if exist "%ADDINS%\SofTerPro.addin" (
    for /f "tokens=2 delims=<>" %%A in ('findstr /i "<Assembly>" "%ADDINS%\SofTerPro.addin"') do set "CURRENT=%%A"
)

rem 1st choice: the normal folder.
set "DEST=SofTerPro"
if not exist "%ADDINS%\!DEST!" mkdir "%ADDINS%\!DEST!"
xcopy /y /e /i /q "%BIN%\*" "%ADDINS%\!DEST!\" >nul 2>nul
if errorlevel 1 (
    rem Locked by a Revit process that will not exit: use a fresh folder instead.
    set "DEST=SofTerPro.!RANDOM!!RANDOM!"
    echo The SofTerPro folder is locked - installing into !DEST! instead.
    mkdir "%ADDINS%\!DEST!"
    xcopy /y /e /i /q "%BIN%\*" "%ADDINS%\!DEST!\" >nul
    if errorlevel 1 (
        echo.
        echo INSTALL FAILED: the files could not be copied.
        exit /b 1
    )
)
del /q "%ADDINS%\!DEST!\SofTerPro.addin" 2>nul

rem Write the manifest so it points at the folder that was just filled.
> "%ADDINS%\SofTerPro.addin" (
    echo ^<?xml version="1.0" encoding="utf-8"?^>
    echo ^<RevitAddIns^>
    echo   ^<AddIn Type="Application"^>
    echo     ^<Name^>SofTer-Pro^</Name^>
    echo     ^<Assembly^>!DEST!\SofTerPro.dll^</Assembly^>
    echo     ^<AddInId^>B4F7A2D1-6C3E-4E58-A9D0-2F8E51C7B346^</AddInId^>
    echo     ^<FullClassName^>SofTerPro.App^</FullClassName^>
    echo     ^<VendorId^>SOFTER^</VendorId^>
    echo     ^<VendorDescription^>SofTer-Pro - batch exporter for Revit sheets and models^</VendorDescription^>
    echo   ^</AddIn^>
    echo ^</RevitAddIns^>
)

rem Clean up older copies that are no longer in use (locked ones stay until the next run).
for /d %%D in ("%ADDINS%\SofTerPro.*") do (
    if /I not "%%~nxD"=="!DEST!" rmdir /s /q "%%D" 2>nul
)
if /I not "!DEST!"=="SofTerPro" rmdir /s /q "%ADDINS%\SofTerPro" 2>nul

echo SofTer-Pro installed for Revit %REV%:
echo   %ADDINS%\SofTerPro.addin
echo   %ADDINS%\!DEST!\SofTerPro.dll
echo Start Revit %REV% and open the KCD tab ^> Export ^> SofTer-Pro.
endlocal
