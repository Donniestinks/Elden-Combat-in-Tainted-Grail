@echo off
title Elden Ring Combat setup
cd /d "%~dp0"
if not exist "Setup\python\python.exe" (
  echo Some files are missing. Extract the whole zip first, then run this again.
  pause
  exit /b 1
)
"Setup\python\python.exe" -I "Setup\setup.py"
echo.
pause
