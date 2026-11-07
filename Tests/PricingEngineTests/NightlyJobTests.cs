using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.BackgroundJobs;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>ردیف «Nightly job» جدول پلن: اگر امروز snapshot ندارد، محاسبه و با Source=Nightly ذخیره شود.</summary>
public class NightlyJobTests
{
    [Fact]
    public async Task Nightly_NoSnapshotToday_ComputesAndSavesWithNightlySource()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var (sp, runs) = Build(connection);
        var today = TehranTime.Today();

        await NewJob(sp, runs).TickAsync(CancellationToken.None);

        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var snap = Assert.Single(db.PriceSnapshots.ToList());
        Assert.Equal(today, snap.PriceDate);
        Assert.Equal(SnapshotSources.Nightly, snap.Source);
        Assert.Equal(1, runs.Calls);
    }

    [Fact]
    public async Task Nightly_SnapshotAlreadyExists_DoesNotComputeOrOverwrite()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var (sp, runs) = Build(connection);
        var today = TehranTime.Today();

        using (var scope = sp.CreateScope())
        {
            var snapshots = scope.ServiceProvider.GetRequiredService<ISnapshotService>();
            await snapshots.SaveAsync(new PricingRunResult { Date = today }, new SnapshotMeta { Source = SnapshotSources.Manual, CreatedBy = "fin" });
        }

        await NewJob(sp, runs).TickAsync(CancellationToken.None);

        using var check = sp.CreateScope();
        var snap = Assert.Single(check.ServiceProvider.GetRequiredService<AppDbContext>().PriceSnapshots.ToList());
        Assert.Equal(SnapshotSources.Manual, snap.Source);
        Assert.Equal(0, runs.Calls);
    }

    [Fact]
    public async Task Nightly_ManualSaveDuringCompute_IsNotOverwritten()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        var (sp, runs) = Build(connection);
        var today = TehranTime.Today();
        runs.DuringCompute = async () =>
        {
            using var scope = sp.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ISnapshotService>().SaveAsync(
                new PricingRunResult { Date = today, Rows = { new PricedRow { PfaId = 310, ProductId = 31, Code = "M", Title = "دستی", Kind = ProductKinds.Final, LastPrice = 7, Detail = new CostNode() } } },
                new SnapshotMeta { Source = SnapshotSources.Manual, CreatedBy = "fin" });
        };

        await NewJob(sp, runs).TickAsync(CancellationToken.None);

        using var check = sp.CreateScope();
        var db = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var snap = Assert.Single(db.PriceSnapshots.Include(s => s.Items).ToList());
        Assert.Equal(SnapshotSources.Manual, snap.Source);
        Assert.Equal("fin", snap.CreatedBy);
        Assert.Equal(310, Assert.Single(snap.Items).PfaId);
        Assert.Equal(1, runs.Calls);
    }

    private static NightlyPricingService NewJob(IServiceProvider sp, FakeRuns runs)
        => new(sp.GetRequiredService<IServiceScopeFactory>(), runs, NullLogger<NightlyPricingService>.Instance);

    private static (ServiceProvider, FakeRuns) Build(SqliteConnection connection)
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseSqlite(connection));
        services.AddScoped<ISnapshotService, SnapshotService>();
        services.AddSingleton<ISettingsService>(new FakeSettings());
        var sp = services.BuildServiceProvider();
        using (var scope = sp.CreateScope()) scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
        return (sp, new FakeRuns());
    }

    private sealed class FakeRuns : IPricingRunService
    {
        public int Calls;
        /// <summary>در میانه‌ی محاسبه اجرا می‌شود (مثلاً ذخیره‌ی دستی هم‌زمان).</summary>
        public Func<Task>? DuringCompute;
        public PricingRun Start(DateOnly date, string startedBy) => throw new NotSupportedException();
        public PricingRun? Get(Guid id) => null;

        public async Task<(PricingRunResult Result, SnapshotMeta Meta)> ComputeAsync(DateOnly date, string source, string createdBy,
            IProgress<PricingProgress>? progress, CancellationToken ct)
        {
            Calls++;
            if (DuringCompute != null) await DuringCompute();
            var result = new PricingRunResult
            {
                Date = date,
                Rows = { new PricedRow { PfaId = 300, ProductId = 30, Code = "F-301", Title = "چلو مرغ", Kind = ProductKinds.Final, LastPrice = 1000, AvgPrice = 900, Detail = new CostNode() } }
            };
            return (result, new SnapshotMeta { Source = source, CreatedBy = createdBy });
        }
    }

    private sealed class FakeSettings : ISettingsService
    {
        private static readonly PricingSettings Settings = new()
        {
            ErpUsername = "erp",
            ErpPasswordEncrypted = "x",
            NightlyEnabled = true,
            NightlyTime = "00:00"
        };

        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(Settings);
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => null;
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }
}
