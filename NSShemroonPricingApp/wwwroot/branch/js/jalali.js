/*
 * jalali.js
 * تبدیل تاریخ میلادی <-> شمسی (جلالی) + یک تقویم کشویی ساده و کلیک‌پذیر.
 * بدون وابستگی به هیچ کتابخانه‌ی خارجی.
 * فقط برای نمایش/ورودی استفاده می‌شود؛ در دیتابیس همیشه تاریخ میلادی (Gregorian) ذخیره می‌ماند.
 */
(function (global) {
    'use strict';

    function div(a, b) { return ~~(a / b); }
    function mod(a, b) { return a - ~~(a / b) * b; }

    var breaks = [-61, 9, 38, 199, 426, 686, 756, 818, 1111, 1181, 1210, 1635, 2060, 2097, 2192, 2262, 2324, 2394, 2456, 3178];

    function jalCal(jy) {
        var bl = breaks.length, gy = jy + 621, leapJ = -14, jp = breaks[0], jm, jump, leap, n, i;

        if (jy < jp || jy >= breaks[bl - 1]) {
            throw new Error('سال جلالی نامعتبر: ' + jy);
        }

        for (i = 1; i < bl; i += 1) {
            jm = breaks[i];
            jump = jm - jp;
            if (jy < jm) break;
            leapJ = leapJ + div(jump, 33) * 8 + div(mod(jump, 33), 4);
            jp = jm;
        }
        n = jy - jp;

        leapJ = leapJ + div(n, 33) * 8 + div(mod(n, 33) + 3, 4);
        if (mod(jump, 33) === 4 && jump - n === 4) {
            leapJ += 1;
        }

        var leapG = div(gy, 4) - div((div(gy, 100) + 1) * 3, 4) - 150;
        var march = 20 + leapJ - leapG;

        if (jump - n < 6) {
            n = n - jump + div(jump + 4, 33) * 33;
        }
        leap = mod(mod(n + 1, 33) - 1, 4);
        if (leap === -1) {
            leap = 4;
        }

        return { leap: leap, gy: gy, march: march };
    }

    function g2d(gy, gm, gd) {
        var d = div((gy + div(gm - 8, 6) + 100100) * 1461, 4) +
            div(153 * mod(gm + 9, 12) + 2, 5) +
            gd - 34840408;
        d = d - div(div(gy + 100100 + div(gm - 8, 6), 100) * 3, 4) + 752;
        return d;
    }

    function d2g(jdn) {
        var j, i, gd, gm, gy;
        j = 4 * jdn + 139361631;
        j = j + div(div(4 * jdn + 183187720, 146097) * 3, 4) * 4 - 3908;
        i = div(mod(j, 1461), 4) * 5 + 308;
        gd = div(mod(i, 153), 5) + 1;
        gm = mod(div(i, 153), 12) + 1;
        gy = div(j, 1461) - 100100 + div(8 - gm, 6);
        return { gy: gy, gm: gm, gd: gd };
    }

    function j2d(jy, jm, jd) {
        var r = jalCal(jy);
        return g2d(r.gy, 3, r.march) + (jm - 1) * 31 - div(jm, 7) * (jm - 7) + jd - 1;
    }

    function d2j(jdn) {
        var gy = d2g(jdn).gy, jy = gy - 621, r = jalCal(jy), jdn1f = g2d(gy, 3, r.march), jd, jm, k;

        k = jdn - jdn1f;
        if (k >= 0) {
            if (k <= 185) {
                jm = 1 + div(k, 31);
                jd = mod(k, 31) + 1;
                return { jy: jy, jm: jm, jd: jd };
            } else {
                k -= 186;
            }
        } else {
            jy -= 1;
            k += 179;
            if (r.leap === 1) {
                k += 1;
            }
        }
        jm = 7 + div(k, 30);
        jd = mod(k, 30) + 1;
        return { jy: jy, jm: jm, jd: jd };
    }

    function toJalaali(gy, gm, gd) {
        return d2j(g2d(gy, gm, gd));
    }

    function toGregorian(jy, jm, jd) {
        return d2g(j2d(jy, jm, jd));
    }

    function isLeapJalaaliYear(jy) {
        return jalCal(jy).leap === 0;
    }

    function jalaaliMonthLength(jy, jm) {
        if (jm <= 6) return 31;
        if (jm <= 11) return 30;
        return isLeapJalaaliYear(jy) ? 30 : 29;
    }

    function pad2(n) {
        n = Math.abs(n);
        return n < 10 ? '0' + n : '' + n;
    }

    /** "YYYY-MM-DD" میلادی -> "YYYY/MM/DD" شمسی */
    function isoToJalaliDisplay(isoStr) {
        if (!isoStr) return '';
        var parts = isoStr.split('-');
        if (parts.length !== 3) return '';
        var gy = parseInt(parts[0], 10), gm = parseInt(parts[1], 10), gd = parseInt(parts[2], 10);
        var j = toJalaali(gy, gm, gd);
        return j.jy + '/' + pad2(j.jm) + '/' + pad2(j.jd);
    }

    /** "YYYY/MM/DD" شمسی -> "YYYY-MM-DD" میلادی؛ اگر فرمت نامعتبر بود null برمی‌گرداند */
    function jalaliDisplayToIso(jalaliStr) {
        if (!jalaliStr) return null;
        var parts = jalaliStr.trim().split('/');
        if (parts.length !== 3) return null;
        var jy = parseInt(parts[0], 10), jm = parseInt(parts[1], 10), jd = parseInt(parts[2], 10);
        if (isNaN(jy) || isNaN(jm) || isNaN(jd)) return null;
        if (jm < 1 || jm > 12 || jd < 1 || jd > 31) return null;
        try {
            var g = toGregorian(jy, jm, jd);
            return g.gy + '-' + pad2(g.gm) + '-' + pad2(g.gd);
        } catch (e) {
            return null;
        }
    }

    var PERSIAN_MONTHS = ['فروردین', 'اردیبهشت', 'خرداد', 'تیر', 'مرداد', 'شهریور', 'مهر', 'آبان', 'آذر', 'دی', 'بهمن', 'اسفند'];
    var PERSIAN_WEEKDAYS = ['ش', 'ی', 'د', 'س', 'چ', 'پ', 'ج'];

    function todayJalali() {
        var t = new Date();
        return toJalaali(t.getFullYear(), t.getMonth() + 1, t.getDate());
    }

    function buildCalendarPopup(jalaliInput, hiddenInput) {
        var popup = document.createElement('div');
        popup.className = 'jalali-calendar-popup';
        popup.style.cssText = 'position:absolute;z-index:1000;background:var(--white);border:0;font-family:var(--f);' +
            'border-radius:var(--r-md);box-shadow:var(--shadow-lg);padding:12px;display:none;' +
            'direction:rtl;font-family:inherit;min-width:230px;';
        document.body.appendChild(popup);

        var viewYear, viewMonth;

        function currentSelected() {
            var iso = hiddenInput.value;
            if (iso) {
                var parts = iso.split('-');
                if (parts.length === 3) {
                    return toJalaali(parseInt(parts[0], 10), parseInt(parts[1], 10), parseInt(parts[2], 10));
                }
            }
            return todayJalali();
        }

        function selectDay(jy, jm, jd) {
            var g = toGregorian(jy, jm, jd);
            hiddenInput.value = g.gy + '-' + pad2(g.gm) + '-' + pad2(g.gd);
            jalaliInput.value = jy + '/' + pad2(jm) + '/' + pad2(jd);
            hiddenInput.dispatchEvent(new Event('change'));
            popup.style.display = 'none';
        }

        function render() {
            popup.innerHTML = '';

            var header = document.createElement('div');
            header.style.cssText = 'display:flex;justify-content:space-between;align-items:center;margin-bottom:10px;';

            var prevBtn = document.createElement('button');
            prevBtn.type = 'button';
            prevBtn.textContent = '<';
            prevBtn.style.cssText = 'border:none;background:var(--surface-2);color:var(--ink);border-radius:50%;cursor:pointer;font-size:15px;padding:4px 10px;';
            prevBtn.onclick = function (e) {
                e.stopPropagation();
                viewMonth--;
                if (viewMonth < 1) { viewMonth = 12; viewYear--; }
                render();
            };

            var nextBtn = document.createElement('button');
            nextBtn.type = 'button';
            nextBtn.textContent = '>';
            nextBtn.style.cssText = 'border:none;background:var(--surface-2);color:var(--ink);border-radius:50%;cursor:pointer;font-size:15px;padding:4px 10px;';
            nextBtn.onclick = function (e) {
                e.stopPropagation();
                viewMonth++;
                if (viewMonth > 12) { viewMonth = 1; viewYear++; }
                render();
            };

            var label = document.createElement('div');
            label.textContent = PERSIAN_MONTHS[viewMonth - 1] + ' ' + viewYear;
            label.style.cssText = 'font-weight:bold;font-size:14px;';

            header.appendChild(nextBtn);
            header.appendChild(label);
            header.appendChild(prevBtn);
            popup.appendChild(header);

            var todayBtn = document.createElement('button');
            todayBtn.type = 'button';
            todayBtn.textContent = 'امروز';
            todayBtn.style.cssText = 'width:100%;margin-bottom:8px;border:none;background:var(--primary-tint);color:var(--primary-ink);font-family:inherit;font-weight:700;' +
                'border-radius:6px;padding:5px 0;cursor:pointer;font-family:inherit;font-size:12px;';
            todayBtn.onclick = function (e) {
                e.stopPropagation();
                var t = todayJalali();
                selectDay(t.jy, t.jm, t.jd);
            };
            popup.appendChild(todayBtn);

            var grid = document.createElement('div');
            grid.style.cssText = 'display:grid;grid-template-columns:repeat(7,1fr);gap:3px;text-align:center;';

            PERSIAN_WEEKDAYS.forEach(function (wd) {
                var wdEl = document.createElement('div');
                wdEl.textContent = wd;
                wdEl.style.cssText = 'font-size:11px;color:var(--ink-3);padding:4px 0;';
                grid.appendChild(wdEl);
            });

            var firstDayGregorian = toGregorian(viewYear, viewMonth, 1);
            var firstDayJsDate = new Date(firstDayGregorian.gy, firstDayGregorian.gm - 1, firstDayGregorian.gd);
            var startOffset = (firstDayJsDate.getDay() + 1) % 7;

            for (var i = 0; i < startOffset; i++) {
                grid.appendChild(document.createElement('div'));
            }

            var daysInMonth = jalaaliMonthLength(viewYear, viewMonth);
            var sel = currentSelected();
            var today = todayJalali();

            for (var d = 1; d <= daysInMonth; d++) {
                var dayBtn = document.createElement('button');
                dayBtn.type = 'button';
                dayBtn.textContent = d;

                var isSelected = (sel.jy === viewYear && sel.jm === viewMonth && sel.jd === d);
                var isToday = (today.jy === viewYear && today.jm === viewMonth && today.jd === d);

                var bg = 'transparent', color = 'var(--ink)', border = 'none';
                if (isSelected) { bg = 'var(--primary)'; color = 'var(--white)'; }
                else if (isToday) { border = '1.5px solid var(--primary)'; }

                dayBtn.style.cssText = 'border:' + border + ';border-radius:6px;padding:6px 0;cursor:pointer;' +
                    'background:' + bg + ';color:' + color + ';font-family:inherit;font-size:13px;';

                (function (day) {
                    dayBtn.onclick = function (e) {
                        e.stopPropagation();
                        selectDay(viewYear, viewMonth, day);
                    };
                })(d);

                grid.appendChild(dayBtn);
            }

            popup.appendChild(grid);
        }

        jalaliInput.addEventListener('focus', function () {
            var sel = currentSelected();
            viewYear = sel.jy;
            viewMonth = sel.jm;
            render();

            var rect = jalaliInput.getBoundingClientRect();
            popup.style.top = (rect.bottom + window.scrollY + 4) + 'px';
            popup.style.right = (window.innerWidth - rect.right) + 'px';
            popup.style.display = 'block';
        });

        document.addEventListener('click', function (e) {
            if (popup.style.display === 'block' && !popup.contains(e.target) && e.target !== jalaliInput) {
                popup.style.display = 'none';
            }
        });

        window.addEventListener('resize', function () {
            popup.style.display = 'none';
        });
    }

    /**
     * یک input[type=date] موجود را پنهان می‌کند و به‌جایش یک ورودی متنی (فقط‌خواندنی)
     * با فرمت شمسی نمایش می‌دهد که با کلیک، یک تقویم کشویی شمسی باز می‌شود.
     * مقدار واقعی (میلادی) همچنان در همان input اصلی نگه داشته می‌شود، پس هیچ کد دیگری
     * در صفحه (که .value همان فیلد را می‌خواند) نیازی به تغییر ندارد.
     */
    function initJalaliDateInput(hiddenInputId) {
        var hiddenInput = document.getElementById(hiddenInputId);
        if (!hiddenInput) return;

        hiddenInput.style.display = 'none';

        var jalaliInput = document.createElement('input');
        jalaliInput.type = 'text';
        jalaliInput.id = hiddenInputId + '_jalali';
        jalaliInput.className = hiddenInput.className;
        jalaliInput.style.cssText = hiddenInput.style.cssText + 'cursor:pointer;background:var(--white);';
        jalaliInput.style.display = '';
        jalaliInput.readOnly = true;
        jalaliInput.placeholder = 'انتخاب تاریخ';
        jalaliInput.setAttribute('dir', 'ltr');

        hiddenInput.parentNode.insertBefore(jalaliInput, hiddenInput.nextSibling);

        function syncFromHidden() {
            jalaliInput.value = isoToJalaliDisplay(hiddenInput.value);
        }

        syncFromHidden();
        hiddenInput.addEventListener('change', syncFromHidden);

        buildCalendarPopup(jalaliInput, hiddenInput);
    }

    global.JalaliDate = {
        toJalaali: toJalaali,
        toGregorian: toGregorian,
        isoToJalaliDisplay: isoToJalaliDisplay,
        jalaliDisplayToIso: jalaliDisplayToIso,
        initJalaliDateInput: initJalaliDateInput
    };
})(window);