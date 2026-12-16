@echo off
rem BIManage - run one job now (proof of concept; the desktop app will do this on a schedule).
rem Usage: Run-Job.cmd "C:\path\to\job.json" [RevitYear]
setlocal
set "JOB=%~f1"
set "REV=%~2"
if "%REV%"=="" set "REV=2025"
if "%JOB%"=="" (
    echo Usage: Run-Job.cmd "C:\path\to\job.json" [RevitYear]
    exit /b 1
)
if not exist "%JOB%" (
    echo Job file not found: %JOB%
    exit /b 1
)
set "REVIT=C:\Program Files\Autodesk\Revit %REV%\Revit.exe"
if not exist "%REVIT%" (
    echo Revit not found: %REVIT%
    exit /b 1
)
rem Revit inherits this variable; SofTer-Pro sees it at start-up and runs the job.
set "BIMANAGE_JOB=%JOB%"
echo Starting Revit %REV% for job %JOB% ...
start "" /wait "%REVIT%" /nosplash
echo Revit closed. Logs are in the job's log folder (default: outputFolder\_logs).
endlocal
