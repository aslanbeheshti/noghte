#!/bin/bash
# دوبار کلیک کن: داشبورد را روی یک آدرس عمومی HTTPS بالا می‌آورد.
# برای توقف: Ctrl+C (سرور محلی هم خودکار بسته می‌شود)
cd "$(dirname "$0")" || exit 1
PORT=8080

if ! command -v cloudflared >/dev/null 2>&1; then
  echo "cloudflared نصب نیست."
  if command -v brew >/dev/null 2>&1; then
    read -r -p "با Homebrew نصبش کنم؟ (y/n) " ans
    if [ "$ans" = "y" ]; then
      brew install cloudflared || exit 1
    else
      exit 1
    fi
  else
    echo "Homebrew هم پیدا نشد."
    echo "cloudflared را از این آدرس نصب کن و دوباره اجرا کن:"
    echo "https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/downloads/"
    exit 1
  fi
fi

python3 -m http.server "$PORT" >/dev/null 2>&1 &
SRV=$!
trap 'kill "$SRV" 2>/dev/null' EXIT
sleep 1

echo "داشبورد محلی روی http://localhost:$PORT بالاست."
echo "آدرس عمومی چند خط پایین‌تر می‌آید (trycloudflare.com). همان را باز کن."
echo "برای توقف: Ctrl+C"
echo
cloudflared tunnel --url "http://localhost:$PORT"
