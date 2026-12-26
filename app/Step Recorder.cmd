@echo off
rem Starts the Step Recorder app (tray icon, toolbar, library) from this folder.
rem Settings: steprec.settings.json next to this file. Extra arguments are passed on,
rem e.g.  "Step Recorder.cmd" --title "How to submit an expense report"
start "" /min "%~dp0steprec.exe" app %*
