@echo off
REM دوبار کلیک کن: داشبورد را روی یک آدرس عمومی HTTPS بالا می‌آورد.
REM برای توقف: پنجره را ببند.
cd /d "%~dp0"
set PORT=8080

where cloudflared >nul 2>&1
if errorlevel 1 (
  echo cloudflared نصب نیست.
  echo از این آدرس نصب کن و دوباره اجرا کن:
  echo https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/downloads/
  pause
  exit /b 1
)

start "" /b python -m http.server %PORT%
timeout /t 2 >nul
echo.
echo داشبورد محلی روی http://localhost:%PORT% بالاست.
echo آدرس عمومی چند خط پایین‌تر می آید ^(trycloudflare.com^).
echo.
cloudflared tunnel --url http://localhost:%PORT%
pause
