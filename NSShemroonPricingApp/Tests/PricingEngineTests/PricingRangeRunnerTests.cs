using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>جدول I/O پلن «قیمت‌گذاری بازه‌ای»: روز به روز با همان ComputeAsync و SnapshotService.SaveAsync.</summary>
public class PricingRangeRunnerTests
{
    private static readonly DateOnly From = TehranTime.Today().AddDays(-10);
    private static readonly DateOnly To = From.AddDays(6); // ۷ روز

    [Fact]
    public async Task Happy_SevenDays_AllSavedOldestFirst()
    {
        using var ctx = new Ctx();
        var job = await ctx.RunAsync(From, To, false);

        Assert.Equal(RangeJobStates.Done, job.State);
        var v = job.View();
        Assert.Equal(7, v.Total);
        Assert.Equal(7, v.Done);
        Assert.All(v.Days, d => Assert.Equal(RangeDayStatuses.Saved, d.Status));
        Assert.Equal(Enumerable.Range(0, 7).Select(i => From.AddDays(i)), ctx.Runs.Order);
        var snaps = ctx.Snapshots();
        Assert.Equal(7, snaps.Count);
        Assert.All(snaps, s => { Assert.Equal(SnapshotSources.Manual, s.Source); Assert.Equal("fin", s.CreatedBy); });
    }

    [Fact]
    public async Task SkipExisting_RecomputeOff_LeavesExistingUntouched()
    {
        using var ctx = new Ctx();
        await ctx.SeedAsync(From.AddDays(1));
        await ctx.SeedAsync(From.AddDays(4));

        var job = await ctx.RunAsync(From, To, false);

        var v = job.View();
        Assert.Equal(5, v.Days.Count(d => d.Status == RangeDayStatuses.Saved));
        var skipped = v.Days.Where(d => d.Status == RangeDayStatuses.Skipped).ToList();
        Assert.Equal(new[] { From.AddDays(1), From.AddDays(4) }, skipped.Select(d => d.Date));
        Assert.All(skipped, d => Assert.Equal("قبلاً ذخیره شده", d.Message));
        Assert.Equal(5, ctx.Runs.Order.Count);
        var seeded = ctx.Snapshots().Where(s => s.PriceDate == From.AddDays(1) || s.PriceDate == From.AddDays(4)).ToList();
        Assert.Equal(2, seeded.Count);
        Assert.All(seeded, s => { Assert.Equal("seed", s.CreatedBy); Assert.Equal(999, Assert.Single(s.Items).PfaId); });
    }

    [Fact]
    public async Task Recompute_ReplacesExisting()
    {
        using var ctx = new Ctx();
        await ctx.SeedAsync(From.AddDays(1));
        await ctx.SeedAsync(From.AddDays(4));

        var job = await ctx.RunAsync(From, To, true);

        Assert.All(job.View().Days, d => Assert.Equal(RangeDayStatuses.Saved, d.Status));
        Assert.Equal(7, ctx.Runs.Order.Count);
        var snaps = ctx.Snapshots();
        Assert.Equal(7, snaps.Count);
        Assert.All(snaps, s => { Assert.Equal("fin", s.CreatedBy); Assert.Equal(300, Assert.Single(s.Items).PfaId); });
    }

    [Fact]
    public async Task SavedMeanwhile_RecomputeOff_DayIsSkippedAtRecheck()
    {
        using var ctx = new Ctx();
        var target = From.AddDays(2);
        ctx.Runs.During = async d => { if (d == target) await ctx.SeedAsync(d); };

        var job = await ctx.RunAsync(From, To, false);

        var day = job.View().Days.Single(d => d.Date == target);
        Assert.Equal(RangeDayStatuses.Skipped, day.Status);
        Assert.Equal("در حین محاسبه ذخیره شد", day.Message);
        Assert.Equal("seed", ctx.Snapshots().Single(s => s.PriceDate == target).CreatedBy);
        Assert.Equal(6, job.View().Days.Count(d => d.Status == RangeDayStatuses.Saved));
    }

    [Fact]
    public async Task DayFails_ReasonRecorded_JobContinues()
    {
        using var ctx = new Ctx();
        var bad = From.AddDays(2);
        ctx.Runs.During = d => d == bad ? throw new ErpException("سرور قطع است", 503, "") : Task.CompletedTask;

        var job = await ctx.RunAsync(From, To, false);

        var v = job.View();
        Assert.Equal(RangeJobStates.Done, v.State);
        var day = v.Days.Single(d => d.Date == bad);
        Assert.Equal(RangeDayStatuses.Failed, day.Status);
        Assert.StartsWith("ERP با خطای سرور پاسخ داد", day.Message);
        Assert.Equal(6, v.Days.Count(d => d.Status == RangeDayStatuses.Saved));
        Assert.Contains(From.AddDays(6), ctx.Runs.Order);
        Assert.DoesNotContain(ctx.Snapshots(), s => s.PriceDate == bad);
    }

    [Fact]
    public async Task Cancel_DuringDay4_Day4NotSaved_RestCancelled()
    {
        using var ctx = new Ctx();
        var day4 = From.AddDays(3);
        var entered = new TaskCompletionSource();
        ctx.Runs.Block = day4;
        ctx.Runs.Entered = entered;

        var (job, err, already) = await ctx.Runner.StartAsync(From, To, false, "fin");
        Assert.Null(err); Assert.False(already);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        ctx.Runner.Cancel(job!.Id, "admin");
        await job.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        var v = job.View();
        Assert.Equal(RangeJobStates.Cancelled, v.State);
        Assert.Null(v.Current);
        Assert.Equal(3, v.Days.Count(d => d.Status == RangeDayStatuses.Saved));
        Assert.All(v.Days.Skip(3), d => Assert.Equal(RangeDayStatuses.Cancelled, d.Status));
        Assert.Equal("محاسبه لغو شد.", v.Days[3].Message);
        Assert.All(v.Days.Skip(4), d => Assert.Equal("لغو شد", d.Message));
        Assert.Equal(3, ctx.Snapshots().Count);
        Assert.DoesNotContain(From.AddDays(4), ctx.Runs.Order);
    }

    [Fact]
    public async Task Busy_SecondStart_ReturnsRunningJob()
    {
        using var ctx = new Ctx();
        var entered = new TaskCompletionSource();
        ctx.Runs.Block = From;
        ctx.Runs.Entered = entered;

        var (first, _, _) = await ctx.Runner.StartAsync(From, To, false, "fin");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var (second, err, already) = await ctx.Runner.StartAsync(From.AddDays(1), To, true, "admin");

        Assert.Null(err);
        Assert.True(already);
        Assert.Same(first, second);
        Assert.Same(first, ctx.Runner.Latest);

        ctx.Runner.Cancel(first!.Id, "fin");
        await first.Completion.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Latest_AfterFinish_IsKeptForReload()
    {
        using var ctx = new Ctx();
        var job = await ctx.RunAsync(From, From, false);
        Assert.Same(job, ctx.Runner.Latest);
        Assert.Same(job, ctx.Runner.Get(job.Id));
        Assert.Equal(RangeJobStates.Done, ctx.Runner.Latest!.State);
    }

    [Theory]
    [InlineData(5, 4, "«از تاریخ» بعد از «تا تاریخ» است.")]   // from > to
    [InlineData(-40, -9, "بازه حداکثر 31 روز می‌تواند باشد.")] // ۳۲ روز
    [InlineData(0, 1, "قیمت روزهای آینده قابل محاسبه نیست؛ «تا تاریخ» نمی‌تواند بعد از امروز باشد.")]
    public async Task Invalid_RangeRejected(int fromOffset, int toOffset, string message)
    {
        using var ctx = new Ctx();
        var today = TehranTime.Today();
        var (job, err, _) = await ctx.Runner.StartAsync(today.AddDays(fromOffset), today.AddDays(toOffset), false, "fin");
        Assert.Null(job);
        Assert.Equal(message, err);
        Assert.Null(ctx.Runner.Latest);
    }

    [Fact]
    public async Task ZeroRows_DayFailed_NothingSaved()
    {
        using var ctx = new Ctx();
        var empty = From.AddDays(1);
        ctx.Runs.Shape = (d, r) => { if (d == empty) r.Rows.Clear(); };

        var job = await ctx.RunAsync(From, From.AddDays(2), false);

        var day = job.View().Days.Single(d => d.Date == empty);
        Assert.Equal(RangeDayStatuses.Failed, day.Status);
        Assert.Equal(PricingRangeRunner.NoRowsMessage, day.Message);
        Assert.DoesNotContain(ctx.Snapshots(), s => s.PriceDate == empty);
        Assert.Equal(2, ctx.Snapshots().Count);
    }

    [Fact]
    public async Task RunWarnings_SavedWithWarningFlagAndMessage()
    {
        using var ctx = new Ctx();
        ctx.Runs.Shape = (d, r) => r.RunWarnings.Add("فهرست فاکتورها خوانده نشد");

        var job = await ctx.RunAsync(From, From, false);

        var day = Assert.Single(job.View().Days);
        Assert.Equal(RangeDayStatuses.Saved, day.Status);
        Assert.True(day.HasWarnings);
        Assert.Contains("هشدار: فهرست فاکتورها خوانده نشد", day.Message);
        Assert.Single(ctx.Snapshots());
    }

    [Fact]
    public async Task TimeoutOce_NotUserCancel_DayFailedJobContinues()
    {
        using var ctx = new Ctx();
        var slow = From.AddDays(1);
        ctx.Runs.During = d => d == slow ? throw new TaskCanceledException("timeout") : Task.CompletedTask;

        var job = await ctx.RunAsync(From, From.AddDays(2), false);

        var v = job.View();
        Assert.Equal(RangeJobStates.Done, v.State);
        var day = v.Days.Single(d => d.Date == slow);
        Assert.Equal(RangeDayStatuses.Failed, day.Status);
        Assert.Equal(PricingRangeRunner.TimeoutMessage, day.Message);
        Assert.Equal(2, v.Days.Count(d => d.Status == RangeDayStatuses.Saved));
    }

    [Fact]
    public async Task ErpNotConfigured_RejectedBeforeJobIsCreated()
    {
        using var ctx = new Ctx(erpConfigured: false);
        var (job, err, already) = await ctx.Runner.StartAsync(From, To, false, "fin");
        Assert.Null(job);
        Assert.False(already);
        Assert.Equal(PricingRangeRunner.ErpNotConfiguredMessage, err);
        Assert.Null(ctx.Runner.Latest);
        Assert.Empty(ctx.Runs.Order);
    }

    [Fact]
    public async Task Cancel_IsAttributed_AndProgressDoesNotOverwriteStopping()
    {
        using var ctx = new Ctx();
        var entered = new TaskCompletionSource();
        ctx.Runs.Block = From;
        ctx.Runs.Entered = entered;

        var (job, _, _) = await ctx.Runner.StartAsync(From, To, false, "fin");
        ctx.Runs.Probe = () => job!.View().DayMessage;
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Same(job, ctx.Runner.Cancel(job!.Id, "admin"));
        await job.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("در حال توقف…", ctx.Runs.ProbeSeen);
        var v = job.View();
        Assert.Equal("admin", v.CancelledBy);
        Assert.Equal(RangeJobStates.Cancelled, v.State);
        // کار تمام‌شده: لغو دوباره نسبت را عوض نمی‌کند
        ctx.Runner.Cancel(job.Id, "other");
        Assert.Equal("admin", job.View().CancelledBy);
        Assert.Null(ctx.Runner.Cancel(Guid.NewGuid(), "admin"));
    }

    [Fact]
    public void Validate_ThirtyOneDaysEndingToday_IsAccepted()
    {
        var today = TehranTime.Today();
        Assert.Null(PricingRangeRunner.ValidateRange(today.AddDays(-30), today, today));
    }

    private sealed class Ctx : IDisposable
    {
        private readonly SqliteConnection _conn = new("DataSource=:memory:");
        private readonly ServiceProvider _sp;
        public FakeRuns Runs { get; } = new();
        public PricingRangeRunner Runner { get; }

        public Ctx(bool erpConfigured = true)
        {
            _conn.Open();
            var services = new ServiceCollection();
            services.AddDbContext<AppDbContext>(o => o.UseSqlite(_conn));
            services.AddScoped<ISnapshotService, SnapshotService>();
            services.AddSingleton<ISettingsService>(new FakeSettings(erpConfigured));
            _sp = services.BuildServiceProvider();
            using (var scope = _sp.CreateScope()) scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
            Runner = new PricingRangeRunner(_sp.GetRequiredService<IServiceScopeFactory>(), Runs, NullLogger<PricingRangeRunner>.Instance);
        }

        public async Task<PricingRangeJob> RunAsync(DateOnly from, DateOnly to, bool recompute)
        {
            var (job, err, already) = await Runner.StartAsync(from, to, recompute, "fin");
            Assert.Null(err);
            Assert.False(already);
            await job!.Completion.WaitAsync(TimeSpan.FromSeconds(20));
            return job;
        }

        public async Task SeedAsync(DateOnly date)
        {
            using var scope = _sp.CreateScope();
            await scope.ServiceProvider.GetRequiredService<ISnapshotService>().SaveAsync(
                new PricingRunResult { Date = date, Rows = { new PricedRow { PfaId = 999, ProductId = 99, Code = "S", Title = "قبلی", Kind = ProductKinds.Final, LastPrice = 1, Detail = new CostNode() } } },
                new SnapshotMeta { Source = SnapshotSources.Manual, CreatedBy = "seed" });
        }

        public List<PriceSnapshot> Snapshots()
        {
            using var scope = _sp.CreateScope();
            return scope.ServiceProvider.GetRequiredService<AppDbContext>().PriceSnapshots.Include(s => s.Items).AsNoTracking().ToList();
        }

        public void Dispose()
        {
            _sp.Dispose();
            _conn.Dispose();
        }
    }

    private sealed class FakeRuns : IPricingRunService
    {
        public readonly List<DateOnly> Order = new();
        /// <summary>در میانه‌ی محاسبه‌ی هر روز (ذخیره‌ی هم‌زمان یا خطا).</summary>
        public Func<DateOnly, Task>? During;
        /// <summary>محاسبه‌ی این روز تا لغو token منتظر می‌ماند.</summary>
        public DateOnly? Block;
        public TaskCompletionSource? Entered;

        public PricingRun Start(DateOnly date, string startedBy) => throw new NotSupportedException();
        public PricingRun? Get(Guid id) => null;

        public async Task<(PricingRunResult Result, SnapshotMeta Meta)> ComputeAsync(DateOnly date, string source, string createdBy,
            IProgress<PricingProgress>? progress, CancellationToken ct)
        {
            lock (Order) Order.Add(date);
            progress?.Report(new PricingProgress { Message = "محاسبه", Done = 1, Total = 2 });
            if (During != null) await During(date);
            if (Block == date)
            {
                Entered?.TrySetResult();
                try { await Task.Delay(Timeout.Infinite, ct); }
                catch (OperationCanceledException)
                {
                    // پیشرفتِ دیررس بعد از «توقف»
                    progress?.Report(new PricingProgress { Message = "دیررس", Done = 2, Total = 2 });
                    ProbeSeen = Probe?.Invoke();
                    throw;
                }
            }
            var result = new PricingRunResult
            {
                Date = date,
                Rows = { new PricedRow { PfaId = 300, ProductId = 30, Code = "F-301", Title = "چلو مرغ", Kind = ProductKinds.Final, LastPrice = 1000, AvgPrice = 900, Detail = new CostNode() } }
            };
            Shape?.Invoke(date, result);
            return (result, new SnapshotMeta { Source = source, CreatedBy = createdBy });
        }

        /// <summary>تغییر نتیجه‌ی یک روز (ردیف صفر، هشدار سراسری).</summary>
        public Action<DateOnly, PricingRunResult>? Shape;
        public Func<string>? Probe;
        public string? ProbeSeen;
    }

    private sealed class FakeSettings : ISettingsService
    {
        private readonly PricingSettings _settings;
        public FakeSettings(bool configured) => _settings = configured
            ? new PricingSettings { ErpBaseUrl = "https://erp.test", ErpUsername = "erp", ErpPasswordEncrypted = "x" }
            : new PricingSettings();

        public Task<PricingSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(_settings);
        public Task<SettingsDto> GetForUiAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> SaveAsync(SettingsUpdateRequest request, string updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public ErpConnection? GetConnection(PricingSettings settings) => null;
        public string EncryptPassword(string plain) => plain;
        public List<CostComponentDto> CostComponents(PricingSettings settings) => new();
    }
}
