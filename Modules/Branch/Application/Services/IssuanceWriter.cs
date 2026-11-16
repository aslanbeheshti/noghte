using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;

namespace NSSemroonBranchApp.Application.Services
{
    /// <summary>
    /// مسیر مشترک نوشتن «حواله‌ی انتقال پیش‌نویس» در ERP (POST issuances، purpose=7، از انبار مرکزی به شعبه).
    /// از MrpService بیرون کشیده شد تا سفارش‌گذاری شعبه هم دقیقاً همان بدنه و همان پارس پاسخ را استفاده کند.
    /// گاردهای انبار مرکزی (IssuanceGuards) و نگاشت تایم‌اوت به ErpWriteOutcomeUnknownException با فراخواننده است.
    /// رد صریح ERP (succeeded=false) → ErpRequestFailedException با پیام خود ERP.
    /// </summary>
    internal static class IssuanceWriter
    {
        /// <summary>purpose حواله‌ی انتقال در ERP</summary>
        public const int TransferPurpose = 7;

        /// <summary>
        /// متن ثابت تگ «سفارش‌گذاری بار خشک» که در «توضیحات» (description) حواله‌ی انتقال ERP نوشته می‌شود
        /// (افزوده‌ی ۲۰۲۶-۱۱-۱۶؛ MRP، سفارش‌گذاری و نیازمندی خودکار). تنها محل تعریف این متن.
        /// </summary>
        public const string DryGoodsDescription = "سفارش گذاری بار خشک";

        /// <summary>تگ بار خشک → متن توضیحات؛ بدون تگ → null (بدون کلید description، بدنه‌ی قبلی).</summary>
        public static string? DescriptionFor(bool dryGoods) => dryGoods ? DryGoodsDescription : null;

        /// <summary>تاریخ حواله به شکلی که ERP می‌خواهد (همان قالب MRP).</summary>
        public static string DateString(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "T00:00:00";

        /// <summary>حواله‌ی انتقال پیش‌نویس از انبار مرکزی (رفتار و امضای قبلی بدون تغییر).</summary>
        public static Task<string?> CreateDraftIssuanceAsync(
            IErpClient erpClient,
            int destinationFacilityId,
            string dateString,
            IEnumerable<(int ItemId, int UnitId, decimal Qty)> items,
            string? description = null)
            => CreateDraftIssuanceAsync(erpClient, FacilityIds.CentralWarehouse, destinationFacilityId, dateString, items, description);

        /// <summary>
        /// حواله‌ی انتقال پیش‌نویس با انبار مبدأ صریح (افزوده‌ی ۲۰۲۶-۱۱-۰۷ برای «سفارش غذای پرسنلی»: مبدأ = انبار غذای پرسنلی).
        /// همان بدنه و همان پارس پاسخ؛ فقط facilityId از ورودی می‌آید.
        /// </summary>
        public static async Task<string?> CreateDraftIssuanceAsync(
            IErpClient erpClient,
            int sourceFacilityId,
            int destinationFacilityId,
            string dateString,
            IEnumerable<(int ItemId, int UnitId, decimal Qty)> items,
            string? description = null)
        {
            var response = await PostDraftIssuanceRawAsync(erpClient, sourceFacilityId, destinationFacilityId, dateString, items, description);

            var errorMsg = ExtractErpErrorMessage(response);
            if (errorMsg != null)
            {
                throw new ErpRequestFailedException(errorMsg);
            }

            return ExtractReferenceNo(response);
        }

        /// <summary>
        /// همان POST issuances با همان بدنه، ولی پاسخ خام برمی‌گردد تا فراخواننده‌ی سخت‌گیر (سفارش غذای پرسنلی)
        /// پاسخ بدون شماره یا succeeded=false بدون پیام را «نامعلوم» حساب کند (StrictReferenceNo).
        /// </summary>
        public static async Task<string> PostDraftIssuanceRawAsync(
            IErpClient erpClient,
            int sourceFacilityId,
            int destinationFacilityId,
            string dateString,
            IEnumerable<(int ItemId, int UnitId, decimal Qty)> items,
            string? description = null)
        {
            var itemsList = new List<object>();

            foreach (var item in items)
            {
                var itemObj = new
                {
                    productFeatureApplicabilityId = item.ItemId,
                    unitId = item.UnitId,
                    qty = item.Qty
                };
                itemsList.Add(itemObj);
            }

            // بدون description: دقیقاً همان بدنه‌ی قبلی (بدون کلید description) — تست‌های بدنه‌ی دقیق به این وابسته‌اند.
            if (description == null)
            {
                var body = new
                {
                    facilityId = sourceFacilityId,
                    destinationFacilityId = destinationFacilityId,
                    purpose = TransferPurpose,
                    date = dateString,
                    items = itemsList
                };

                return await erpClient.PostAsync("issuances", body);
            }

            var bodyWithDescription = new
            {
                facilityId = sourceFacilityId,
                destinationFacilityId = destinationFacilityId,
                purpose = TransferPurpose,
                date = dateString,
                items = itemsList,
                description = description
            };

            return await erpClient.PostAsync("issuances", bodyWithDescription);
        }

        /// <summary>
        /// شماره‌ی سند فقط وقتی قطعی است: result رشته‌ی غیرخالی (با succeeded غیر false)، یا خود پاسخ یک رشته‌ی JSON غیرخالی.
        /// هر چیز دیگر (succeeded=false، result خالی/غیررشته، پاسخ ناخوانا) = null یعنی نتیجه نامعلوم.
        /// </summary>
        public static string? StrictReferenceNo(string json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.ValueKind == System.Text.Json.JsonValueKind.String)
                    return string.IsNullOrWhiteSpace(root.GetString()) ? null : root.GetString()!.Trim();
                if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
                if (root.TryGetProperty("succeeded", out var s) && s.ValueKind == System.Text.Json.JsonValueKind.False) return null;
                if (root.TryGetProperty("result", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.String && !string.IsNullOrWhiteSpace(r.GetString()))
                    return r.GetString()!.Trim();
                return null;
            }
            catch
            {
                return null;
            }
        }

        public static string? ExtractErpErrorMessage(string json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    root.TryGetProperty("succeeded", out var succeededProp) &&
                    succeededProp.ValueKind == System.Text.Json.JsonValueKind.False &&
                    root.TryGetProperty("error", out var errorEl) &&
                    errorEl.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    errorEl.TryGetProperty("message", out var msgProp))
                {
                    return msgProp.GetString();
                }
            }
            catch
            {
            }

            return null;
        }

        public static string ExtractReferenceNo(string json)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.ValueKind == System.Text.Json.JsonValueKind.Object &&
                    root.TryGetProperty("result", out var resultEl) &&
                    resultEl.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    return resultEl.GetString() ?? json;
                }

                return json.Trim('"');
            }
            catch
            {
                return json.Trim('"');
            }
        }
    }
}
