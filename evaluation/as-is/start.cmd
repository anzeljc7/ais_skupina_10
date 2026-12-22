@echo off
setlocal
cd /d "%~dp0"
if exist "%USERPROFILE%\miniconda3\python.exe" (
  "%USERPROFILE%\miniconda3\python.exe" app.py --open
) else (
  python app.py --open
)
if errorlevel 1 pause
