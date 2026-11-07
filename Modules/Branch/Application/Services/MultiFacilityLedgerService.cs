using NSSemroonBranchApp.Application.Common;
using NSSemroonBranchApp.Application.Interfaces;
using NSSemroonBranchApp.Domain.Entities;

namespace NSSemroonBranchApp.Application.Services
{
    public class MultiFacilityLedgerService : IMultiFacilityLedgerService
    {
        private readonly IFacilityErpCredentialResolver _credentialResolver;
        private readonly IDailyLedgerService _dailyLedgerService;

        public MultiFacilityLedgerService(
            IFacilityErpCredentialResolver credentialResolver,
            IDailyLedgerService dailyLedgerService)
        {
            _credentialResolver = credentialResolver;
            _dailyLedgerService = dailyLedgerService;
        }

        public async Task<MultiFacilityLedgerResultDto> GetAllFacilitiesDayAsync(DateOnly date)
        {
            var result = new MultiFacilityLedgerResultDto { From = date, To = date };

            foreach (var facility in Facility.All)
            {
                var group = new FacilityLedgerGroupDto { FacilityId = facility.Id, FacilityName = facility.Name };

                try
                {
                    group.Rows = await _dailyLedgerService.GetDayAsync(facility.Id, date);
                }
                catch (Exception ex)
                {
                    group.ErrorMessage = "خطا در خواندن کاردکس این شعبه: " + ex.Message;
                }

                result.FacilityGroups.Add(group);
            }

            return result;
        }

        public async Task<MultiFacilityLedgerResultDto> GetAllFacilitiesPeriodAsync(DateOnly from, DateOnly to)
        {
            var result = new MultiFacilityLedgerResultDto { From = from, To = to };

            foreach (var facility in Facility.All)
            {
                var group = new FacilityLedgerGroupDto { FacilityId = facility.Id, FacilityName = facility.Name };

                try
                {
                    var period = await _dailyLedgerService.GetPeriodAsync(facility.Id, facility.Name, from, to);
                    group.Rows = period.Rows;
                }
                catch (Exception ex)
                {
                    group.ErrorMessage = "خطا در خواندن کاردکس این شعبه: " + ex.Message;
                }

                result.FacilityGroups.Add(group);
            }

            return result;
        }

        public async Task<MultiFacilityLedgerResultDto> RunAllFacilitiesAsync(DateOnly date)
        {
            var result = new MultiFacilityLedgerResultDto { From = date, To = date };

            foreach (var facility in Facility.All)
            {
                var group = new FacilityLedgerGroupDto { FacilityId = facility.Id, FacilityName = facility.Name };

                var syntheticUser = await _credentialResolver.ResolveAsync(facility.Id);
                if (syntheticUser == null)
                {
                    group.ErrorMessage = "این شعبه هیچ کاربر ERP فعالی ندارد.";
                    result.FacilityGroups.Add(group);
                    continue;
                }

                try
                {
                    await _dailyLedgerService.RunAsync(syntheticUser, date);
                    group.Rows = await _dailyLedgerService.GetDayAsync(facility.Id, date);
                }
                catch (Exception ex)
                {
                    group.ErrorMessage = "خطا در محاسبه‌ی این شعبه: " + ex.Message;
                }

                result.FacilityGroups.Add(group);
            }

            return result;
        }
    }
}
