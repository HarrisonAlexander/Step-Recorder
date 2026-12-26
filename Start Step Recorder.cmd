@echo off
rem Starts the Step Recorder app (tray icon, toolbar, library and Studio) from this repository.
rem   "Start Step Recorder.cmd"            update app\steprec.exe to the newest build, then start it
rem   "Start Step Recorder.cmd" --rebuild  run build.ps1 first (tests + publish)
rem Other arguments are passed to the app, e.g. --title "How to submit an expense report" --record-text
setlocal
set "ROOT=%~dp0"
set "APP=%ROOT%app\steprec.exe"
set "NEW=%ROOT%skill\step-recorder\bin\steprec.exe"

if /i "%~1"=="--rebuild" (
    shift
    powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%build.ps1" || goto :failed
)

rem Copy the newest build into app\ when it is newer. A running app locks its exe.
powershell -NoProfile -Command ^
  "$a='%APP%'; $n='%NEW%';" ^
  "if ((Test-Path $n) -and (-not (Test-Path $a) -or (Get-Item $n).LastWriteTime -gt (Get-Item $a).LastWriteTime)) {" ^
  "  try { Copy-Item $n $a -Force -ErrorAction Stop; 'Updated app\steprec.exe to the newest build.' }" ^
  "  catch { Write-Warning 'The Step Recorder app is running the old version. Exit it (tray icon > Exit) and run this again to update.'; exit 2 } }"
if errorlevel 2 (
    pause
    exit /b 1
)

if not exist "%APP%" (
    echo app\steprec.exe not found. Run: "%~nx0" --rebuild
    goto :failed
)

start "" /min "%APP%" app %1 %2 %3 %4 %5 %6 %7 %8 %9
exit /b 0

:failed
pause
exit /b 1
