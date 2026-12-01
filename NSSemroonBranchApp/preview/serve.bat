@echo off
REM اجرا روی ویندوز: دوبار کلیک کن. مرورگر روی http://localhost:8080 باز می‌شود.
cd /d "%~dp0"
set PORT=8080
echo Dashboard: http://localhost:%PORT%
start "" "http://localhost:%PORT%"
python -m http.server %PORT%
pause
