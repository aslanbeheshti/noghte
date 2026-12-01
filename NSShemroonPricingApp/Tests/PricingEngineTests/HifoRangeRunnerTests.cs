using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Hifo;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Application.Services;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Persistence;

namespace PricingEngineTests;

/// <summary>جدول I/O پلن «HIFO بازه‌ای»: هر روز جدا با همان ComputeInScopeAsync(computeHifo) + Fill و HifoStore.SaveAsync.</summary>
public class HifoRangeRunnerTests
{
    private static readonly DateOnly From = TehranTime.Today().AddDays(-10);
    private static readonly DateOnly To = From.AddDays(2); // ۳ روز

    [Fact]
    public async Task Happy_ThreeDays_AllSavedOldestFirst_WithSavedRunIds()
    {
        using var ctx = new Ctx();
        var job = await ctx.RunAsync(From, To, false);

        var v = job.View();
        Assert.Equal(RangeJobStates.Done, v.State);
        Assert.Equal(3, v.Total);
        Assert.Equal(3, v.Done);
        Assert.All(v.Days, d => Assert.Equal(RangeDayStatuses.Saved, d.Status));
        Assert.Equal(new[] { From, From.AddDays(1), To }, ctx.Order);
        var runs = ctx.Runs();
        Assert.Equal(new[] { From, From.AddDays(1), To }, runs.Select(r => r.RunDate).OrderBy(d => d));
        Assert.All(runs, r => { Assert.Equal("fin", r.SavedBy); Assert.Equal(2, r.Items.Count); });
        // هر روز به اجرای ذخیره‌شده‌ی خودش اشاره می‌کند
        foreach (var d in v.Days) Assert.Equal(runs.Single(r => r.RunDate == d.Date).Id, d.SavedRunId);
        Assert.Contains("1 ماده اولیه و 1 محصول ذخیره شد", v.Days[0].Message);
        Assert.Equal(2, v.Days[0].Items);
        Assert.Equal(0, ctx.Slots.Held);
    }

    [Fact]
    public async Task SavedRun_IsSameAsManualFill()
    {
        using var ctx = new Ctx();
        await ctx.RunAsync(From, From, false);
        var item = ctx.Runs().Single().Items.Single(i => i.PfaId == 10);
        Assert.Equal(123.46m, item.HifoPrice); // گرد شده مثل HifoRowView.From
        Assert.Equal(HifoSources.Last, item.HifoSource);
        Assert.False(string.IsNullOrEmpty(item.DetailJson));
    }

    [Fact]
    public async Task SkipExisting_RecomputeOff_LeavesExistingUntouched()
    {
        using var ctx = new Ctx();
        var seededId = await ctx.SeedAsync(From.AddDays(1));

        var job = await ctx.RunAsync(From, To, false);

        var v = job.View();
        var day = v.Days.Single(d => d.Date == From.AddDays(1));
        Assert.Equal(RangeDayStatuses.Skipped, day.Status);
        Assert.Equal("قبلاً ذخیره شده", day.Message);
        Assert.Equal(seededId, day.SavedRunId);
        Assert.Equal(2, v.Days.Count(d => d.Status == RangeDayStatuses.Saved));
        Assert.DoesNotContain(From.AddDays(1), ctx.Order);
        var seeded = ctx.Runs().Single(r => r.RunDate == From.AddDays(1));
        Assert.Equal("seed", seeded.SavedBy);
    }

    [Fact]
    public async Task Recompute_ReplacesExisting()
    {
        using var ctx = new Ctx();
        await ctx.SeedAsync(From.AddDays(1));

        var job = await ctx.RunAsync(From, To, true);

        Assert.All(job.View().Days, d => Assert.Equal(RangeDayStatuses.Saved, d.Status));
        var runs = ctx.Runs();
        Assert.Equal(3, runs.Count);
        Assert.All(runs, r => Assert.Equal("fin", r.SavedBy));
    }

    [Fact]
    public async Task SavedMeanwhile_RecomputeOff_DayIsSkipped()
    {
        using var ctx = new Ctx();
        var target = From.AddDays(1);
        ctx.During = async d => { if (d == target) await ctx.SeedAsync(d); };

        var job = await ctx.RunAsync(From, To, false);

        var day = job.View().Days.Single(d => d.Date == target);
        Assert.Equal(RangeDayStatuses.Skipped, day.Status);
        Assert.Equal("در حین محاسبه ذخیره شد", day.Message);
        Assert.Equal("seed", ctx.Runs().Single(r => r.RunDate == target).SavedBy);
        Assert.Equal(0, ctx.Slots.Held);
    }

    [Theory]
    [InlineData(5, 4, "«از تاریخ» بعد از «تا تاریخ» است.")]
    [InlineData(-40, -9, "بازه حداکثر 31 روز می‌تواند باشد.")]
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
    public async Task ErpNotConfigured_Rejected()
    {
        using var ctx = new Ctx(erpConfigured: false);
        var (job, err, already) = await ctx.Runner.StartAsync(From, To, false, "fin");
        Assert.Null(job);
        Assert.False(already);
        Assert.Equal(PricingRangeRunner.ErpNotConfiguredMessage, err);
        Assert.Empty(ctx.Order);
    }

    [Fact]
    public async Task Busy_SecondStart_ReturnsRunningJob()
    {
        using var ctx = new Ctx();
        var entered = new TaskCompletionSource();
        ctx.Block = From; ctx.Entered = entered;

        var (first, _, _) = await ctx.Runner.StartAsync(From, To, false, "fin");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var (second, err, already) = await ctx.Runner.StartAsync(From.AddDays(1), To, true, "admin");

        Assert.Null(err);
        Assert.True(already);
        Assert.Same(first, second);
        ctx.Runner.Cancel(first!.Id, "fin");
        ctx.Release.TrySetResult();
        await first.Completion.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Cancel_MidRange_CurrentDayFinishesAndSaves_RestCancelled()
    {
        using var ctx = new Ctx();
        var day2 = From.AddDays(1);
        var entered = new TaskCompletionSource();
        ctx.Block = day2; ctx.Entered = entered;

        var (job, _, _) = await ctx.Runner.StartAsync(From, To, false, "fin");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        ctx.Runner.Cancel(job!.Id, "admin");
        ctx.Release.TrySetResult();
        await job.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        var v = job.View();
        Assert.Equal(RangeJobStates.Cancelled, v.State);
        Assert.Equal("admin", v.CancelledBy);
        Assert.Equal(RangeDayStatuses.Saved, v.Days[0].Status);
        Assert.Equal(RangeDayStatuses.Saved, v.Days[1].Status); // روز جاری تمام و ذخیره شد
        Assert.Equal(RangeDayStatuses.Cancelled, v.Days[2].Status);
        Assert.Equal("لغو شد", v.Days[2].Message);
        Assert.Equal(2, ctx.Runs().Count);
        Assert.DoesNotContain(To, ctx.Order);
        Assert.Equal(0, ctx.Slots.Held);
    }

    [Fact]
    public async Task Cancel_DuringLastDay_DaySaved_JobStateCancelled()
    {
        using var ctx = new Ctx();
        var entered = new TaskCompletionSource();
        ctx.Block = To; ctx.Entered = entered;

        var (job, _, _) = await ctx.Runner.StartAsync(From, To, false, "fin");
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        ctx.Runner.Cancel(job!.Id, "admin");
        ctx.Release.TrySetResult();
        await job.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        var v = job.View();
        Assert.All(v.Days, d => Assert.Equal(RangeDayStatuses.Saved, d.Status));
        Assert.Equal(RangeJobStates.Cancelled, v.State); // توقف کاربر ثبت شد، حتی بدون روز «لغو شد»
        Assert.Equal("admin", v.CancelledBy);
    }

    [Fact]
    public async Task DayFails_ReasonRecorded_JobContinues()
    {
        using var ctx = new Ctx();
        var bad = From.AddDays(1);
        ctx.During = d => d == bad ? throw new ErpException("سرور قطع است", 503, "") : Task.CompletedTask;

        var job = await ctx.RunAsync(From, To, false);

        var v = job.View();
        Assert.Equal(RangeJobStates.Done, v.State);
        var day = v.Days.Single(d => d.Date == bad);
        Assert.Equal(RangeDayStatuses.Failed, day.Status);
        Assert.StartsWith("ERP با خطای سرور پاسخ داد", day.Message);
        Assert.Null(day.SavedRunId);
        Assert.Equal(2, v.Days.Count(d => d.Status == RangeDayStatuses.Saved));
        Assert.DoesNotContain(ctx.Runs(), r => r.RunDate == bad);
        Assert.Equal(0, ctx.Slots.Held);
    }

    [Fact]
    public async Task ZeroRows_DayFailed_NothingSaved()
    {
        using var ctx = new Ctx();
        var empty = From.AddDays(1);
        ctx.Shape = (d, r) => { if (d == empty) r.Rows.Clear(); };

        var job = await ctx.RunAsync(From, To, false);

        var day = job.View().Days.Single(d => d.Date == empty);
        Assert.Equal(RangeDayStatuses.Failed, day.Status);
        Assert.Equal(HifoRangeRunner.NoRowsMessage, day.Message);
        Assert.Equal(2, ctx.Runs().Count);
    }

    [Fact]
    public async Task RunCapFull_WaitsForSlot_ThenProceeds()
    {
        using var ctx = new Ctx();
        ctx.Slots.Free = false;

        var (job, _, _) = await ctx.Runner.StartAsync(From, From, false, "fin");
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (job!.View().DayMessage != HifoRangeRunner.WaitingSlotMessage && DateTime.UtcNow < deadline) await Task.Delay(10);
        Assert.Equal(HifoRangeRunner.WaitingSlotMessage, job.View().DayMessage);
        Assert.Empty(ctx.Order); // سقف پر: محاسبه شروع نشده

        ctx.Slots.Free = true;
        await job.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(RangeDayStatuses.Saved, job.View().Days.Single().Status);
        Assert.Equal(1, ctx.Slots.MaxHeld);
        Assert.Equal(0, ctx.Slots.Held);
    }

    [Fact]
    public async Task RunCapFull_CancelWhileWaiting_DayCancelled()
    {
        using var ctx = new Ctx();
        ctx.Slots.Free = false;

        var (job, _, _) = await ctx.Runner.StartAsync(From, To, false, "fin");
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (job!.View().DayMessage != HifoRangeRunner.WaitingSlotMessage && DateTime.UtcNow < deadline) await Task.Delay(10);
        ctx.Runner.Cancel(job.Id, "fin");
        await job.Completion.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(RangeJobStates.Cancelled, job.View().State);
        Assert.All(job.View().Days, d => Assert.Equal(RangeDayStatuses.Cancelled, d.Status));
        Assert.Empty(ctx.Order);
        Assert.Equal(0, ctx.Slots.Held);
    }

    [Fact]
    public async Task PublicCtor_DefaultCompute_RunsEngineWithHifoLane_AndSaves()
    {
        // همان داده‌ی Start_RunsEngineWithHifoLane در HifoTests: اسفناج (PFA 10) ← غذا (PFA 300)
        var erp = HifoTests.SpinachDish().Invoice(1, "2026-09-25", 10, 100m, qty: 2);
        var (sp, connection) = HifoTests.RunServices(erp, s => s.AddScoped<IHifoStore, HifoStore>());
        using var _ = connection;
        var slots = new HifoRunService(sp.GetRequiredService<IServiceScopeFactory>(), NullLogger<HifoRunService>.Instance);
        var runner = new HifoRangeRunner(sp.GetRequiredService<IServiceScopeFactory>(), slots, NullLogger<HifoRangeRunner>.Instance);
        var day = new DateOnly(2026, 10, 4);

        var (job, err, _) = await runner.StartAsync(day, day, false, "fin");
        Assert.Null(err);
        await job!.Completion.WaitAsync(TimeSpan.FromSeconds(20));

        var d = Assert.Single(job.View().Days);
        Assert.Equal(RangeDayStatuses.Saved, d.Status);
        using var scope = sp.CreateScope();
        var run = scope.ServiceProvider.GetRequiredService<AppDbContext>().HifoRuns.Include(r => r.Items).Single();
        Assert.Equal(d.SavedRunId, run.Id);
        Assert.Equal(day, run.RunDate);
        var raw = run.Items.Single(i => i.PfaId == 10);
        Assert.Equal(100m, raw.HifoPrice);
        Assert.Equal(HifoSources.Last, raw.HifoSource);
        var dish = run.Items.Single(i => i.PfaId == 300);
        Assert.Equal(100m, dish.HifoPrice);
        Assert.Equal(HifoSources.Bom, dish.HifoSource);
    }

    [Fact]
    public void HifoRunService_RangeSlotsCountAgainstSingleRunCap()
    {
        var services = new ServiceCollection().BuildServiceProvider();
        var runs = new HifoRunService(services.GetRequiredService<IServiceScopeFactory>(), NullLogger<HifoRunService>.Instance);

        Assert.True(runs.TryAcquireSlot());
        Assert.True(runs.TryAcquireSlot());
        Assert.False(runs.TryAcquireSlot());
        Assert.Throws<PricingException>(() => runs.Start(From, "fin")); // تک‌روزه هم از سقف رد نمی‌شود
        runs.ReleaseSlot();
        Assert.True(runs.TryAcquireSlot());
        runs.ReleaseSlot();
        runs.ReleaseSlot();
    }

    private sealed class Ctx : IDisposable
    {
        private readonly SqliteConnection _conn = new("DataSource=:memory:");
        private readonly ServiceProvider _sp;
        public FakeSlots Slots { get; } = new();
        public HifoRangeRunner Runner { get; }
        public readonly List<DateOnly> Order = new();
        public Func<DateOnly, Task>? During;
        public Action<DateOnly, PricingRunResult>? Shape;
        public DateOnly? Block;
        /// <summary>آزادسازی روزِ مسدود (توقف کاربر محاسبه‌ی روز جاری را قطع نمی‌کند)</summary>
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? Entered;

        public Ctx(bool erpConfigured = true)
        {
            _conn.Open();
            var services = new ServiceCollection();
            services.AddDbContext<AppDbContext>(o => o.UseSqlite(_conn));
            services.AddScoped<IHifoStore, HifoStore>();
            services.AddSingleton<ISettingsService>(new FakeSettings(erpConfigured));
            _sp = services.BuildServiceProvider();
            using (var scope = _sp.CreateScope()) scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
            Runner = new HifoRangeRunner(_sp.GetRequiredService<IServiceScopeFactory>(), Slots, NullLogger<HifoRangeRunner>.Instance, null, ComputeAsync)
            {
                SlotWait = TimeSpan.FromMilliseconds(20)
            };
        }

        private async Task<(PricingRunResult Result, SnapshotMeta Meta)> ComputeAsync(IServiceProvider services, DateOnly date, string createdBy,
            IProgress<PricingProgress>? progress, CancellationToken ct)
        {
            lock (Order) Order.Add(date);
            progress?.Report(new PricingProgress { Message = "محاسبه", Done = 1, Total = 2 });
            if (During != null) await During(date);
            if (Block == date)
            {
                Entered?.TrySetResult();
                await Release.Task.WaitAsync(ct);
            }
            var result = new PricingRunResult
            {
                Date = date,
                Rows =
                {
                    new PricedRow { PfaId = 10, ProductId = 1, Code = "R-1", Title = "اسفناج", Kind = ProductKinds.Raw, LastPrice = 123.456m, HifoPrice = 123.456m, HifoSource = HifoSources.Last, Detail = new CostNode() },
                    new PricedRow { PfaId = 20, ProductId = 2, Code = "F-1", Title = "بورانی", Kind = ProductKinds.Final, HifoPrice = 200m, HifoSource = HifoSources.Bom, Detail = new CostNode() }
                }
            };
            Shape?.Invoke(date, result);
            return (result, new SnapshotMeta { Source = SnapshotSources.Manual, CreatedBy = createdBy, FacilityTitle = "انبار مرکزی" });
        }

        public async Task<PricingRangeJob> RunAsync(DateOnly from, DateOnly to, bool recompute)
        {
            var (job, err, already) = await Runner.StartAsync(from, to, recompute, "fin");
            Assert.Null(err);
            Assert.False(already);
            await job!.Completion.WaitAsync(TimeSpan.FromSeconds(20));
            return job;
        }

        public async Task<int> SeedAsync(DateOnly date)
        {
            using var scope = _sp.CreateScope();
            var state = new HifoRunState { Date = date, StartedBy = "seed" };
            HifoRunService.Fill(state, new PricingRunResult
            {
                Date = date,
                Rows = { new PricedRow { PfaId = 999, ProductId = 99, Code = "S", Title = "قبلی", Kind = ProductKinds.Raw, HifoPrice = 1, HifoSource = HifoSources.Last, Detail = new CostNode() } }
            }, new SnapshotMeta());
            var saved = await scope.ServiceProvider.GetRequiredService<IHifoStore>().SaveAsync(state, "seed", replace: false);
            return saved!.Id;
        }

        public List<HifoRun> Runs()
        {
            using var scope = _sp.CreateScope();
            return scope.ServiceProvider.GetRequiredService<AppDbContext>().HifoRuns.Include(r => r.Items).AsNoTracking().ToList();
        }

        public void Dispose()
        {
            _sp.Dispose();
            _conn.Dispose();
        }
    }

    private sealed class FakeSlots : IHifoRunSlots
    {
        private int _held;
        public volatile bool Free = true;
        public int Held => Volatile.Read(ref _held);
        public int MaxHeld;

        public bool TryAcquireSlot()
        {
            if (!Free) return false;
            var h = Interlocked.Increment(ref _held);
            if (h > MaxHeld) MaxHeld = h;
            return true;
        }

        public void ReleaseSlot() => Interlocked.Decrement(ref _held);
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
