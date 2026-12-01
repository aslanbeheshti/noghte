using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;
using NSSemroonBranchApp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace NSSemroonBranchApp.Application.Services
{
    public class DayClosureService : IDayClosureService
    {
        private readonly BranchDbContext _db;

        public DayClosureService(BranchDbContext db)
        {
            _db = db;
        }

        public async Task<bool> IsClosedAsync(int facilityId, DateOnly date)
        {
            var record = await _db.DayClosureRecords.FirstOrDefaultAsync(r => r.FacilityId == facilityId && r.LedgerDate == date);
            return record != null && record.IsClosed;
        }

        public async Task<DayClosureStatusDto> GetStatusAsync(int facilityId, DateOnly date)
        {
            var record = await _db.DayClosureRecords.FirstOrDefaultAsync(r => r.FacilityId == facilityId && r.LedgerDate == date);
            var readiness = await GetReadinessAsync(facilityId, date);

            return new DayClosureStatusDto
            {
                LedgerDate = date,
                IsClosed = record != null && record.IsClosed,
                IsReadyToClose = readiness,
                ClosedAt = record?.ClosedAt
            };
        }

        public async Task<List<DayClosureStatusDto>> GetStatusRangeAsync(int facilityId, DateOnly from, DateOnly to)
        {
            var result = new List<DayClosureStatusDto>();
            for (var d = from; d <= to; d = d.AddDays(1))
            {
                result.Add(await GetStatusAsync(facilityId, d));
            }
            return result;
        }

        public async Task<DayClosureResultDto> CloseDayAsync(int facilityId, DateOnly date, int adminUserId)
        {
            var ready = await GetReadinessAsync(facilityId, date);
            if (!ready)
            {
                return new DayClosureResultDto
                {
                    Success = false,
                    Message = "این روز هنوز آماده‌ی بستن نیست — باید ابتدا کاردکس محاسبه و با موجودی واقعی (snapshot شبانه) تطبیق داده شده باشد."
                };
            }

            var record = await _db.DayClosureRecords.FirstOrDefaultAsync(r => r.FacilityId == facilityId && r.LedgerDate == date);
            if (record == null)
            {
                record = new DayClosureRecord { FacilityId = facilityId, LedgerDate = date };
                _db.DayClosureRecords.Add(record);
            }

            record.IsClosed = true;
            record.ClosedAt = DateTime.UtcNow;
            record.ClosedByUserId = adminUserId;
            record.UpdatedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync();

            return new DayClosureResultDto { Success = true, Message = "این روز با موفقیت بسته شد." };
        }

        public async Task<DayClosureResultDto> ReopenDayAsync(int facilityId, DateOnly date, int adminUserId)
        {
            var record = await _db.DayClosureRecords.FirstOrDefaultAsync(r => r.FacilityId == facilityId && r.LedgerDate == date);
            if (record == null || !record.IsClosed)
            {
                return new DayClosureResultDto { Success = false, Message = "این روز اصلاً بسته نبود." };
            }

            record.IsClosed = false;
            record.ReopenedAt = DateTime.UtcNow;
            record.ReopenedByUserId = adminUserId;
            record.UpdatedAt = DateTime.UtcNow;

            await _db.SaveChangesAsync();

            return new DayClosureResultDto { Success = true, Message = "این روز دوباره باز شد." };
        }

        public async Task<PeriodClosureResultDto> ClosePeriodAsync(int facilityId, DateOnly from, DateOnly to, int adminUserId)
        {
            var result = new PeriodClosureResultDto();

            for (var d = from; d <= to; d = d.AddDays(1))
            {
                var ready = await GetReadinessAsync(facilityId, d);
                if (!ready)
                {
                    result.BlockedDates.Add(d.ToString("yyyy-MM-dd"));
                }
            }

            if (result.BlockedDates.Count > 0)
            {
                result.Success = false;
                result.Message = "این دوره بسته نشد چون " + result.BlockedDates.Count.ToString() + " روز هنوز آماده‌ی بستن نیستند (تطبیق نشده‌اند).";
                return result;
            }

            for (var d = from; d <= to; d = d.AddDays(1))
            {
                var closeResult = await CloseDayAsync(facilityId, d, adminUserId);
                if (closeResult.Success)
                {
                    result.ClosedDates.Add(d.ToString("yyyy-MM-dd"));
                }
            }

            result.Success = true;
            result.Message = result.ClosedDates.Count.ToString() + " روز از این دوره بسته شد.";
            return result;
        }

        private async Task<bool> GetReadinessAsync(int facilityId, DateOnly date)
        {
            var rows = await _db.DailyInventoryLedgerEntries
                .Where(l => l.FacilityId == facilityId && l.LedgerDate == date)
                .ToListAsync();

            if (rows.Count == 0) return false;

            return rows.All(r => r.ReconciledAt.HasValue);
        }
    }
}
