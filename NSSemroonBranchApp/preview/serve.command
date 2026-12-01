#!/bin/bash
# اجرا روی مک: دوبار کلیک کن. مرورگر را روی http://localhost:8080 باز می‌کند.
cd "$(dirname "$0")" || exit 1
PORT=8080
echo "داشبورد فودکست روی http://localhost:$PORT در حال اجراست."
echo "برای توقف: Ctrl+C"
sleep 1
( sleep 1; command -v open >/dev/null && open "http://localhost:$PORT" ) &
python3 -m http.server "$PORT"
