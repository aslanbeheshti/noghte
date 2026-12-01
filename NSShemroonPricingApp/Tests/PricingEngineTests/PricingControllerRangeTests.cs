using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSShemroonPricingApp.Application.Common;
using NSShemroonPricingApp.Application.Interfaces;
using NSShemroonPricingApp.Application.Pricing;
using NSShemroonPricingApp.Controllers;
using NSShemroonPricingApp.Domain.Entities;
using NSShemroonPricingApp.Infrastructure.Auth;

namespace PricingEngineTests;

/// <summary>endpointهای «قیمت‌گذاری بازه‌ای» در PricingController (بدون سرور، با runner جعلی).</summary>
public class PricingControllerRangeTests
{
    private static readonly DateOnly From = TehranTime.Today().AddDays(-5);
    private static readonly DateOnly To = From.AddDays(2);

    [Fact]
    public async Task StartRange_ReturnsCamelCaseJob_WithIsoDates()
    {
        var (controller, _) = Build();

        var res = await controller.StartRange(Req(From, To, true), new FakeRangeRunner(), CancellationToken.None);

        var json = Json(Assert.IsType<OkObjectResult>(res));
        foreach (var name in new[] { "id", "from", "to", "recompute", "startedBy", "startedAt", "finishedAt", "state", "alreadyRunning",
                     "total", "done", "current", "dayDone", "dayTotal", "dayMessage", "cancelledBy", "days" })
            Assert.True(json.TryGetProperty(name, out _), "missing " + name);
        Assert.Equal(From.ToString("yyyy-MM-dd"), json.GetProperty("from").GetString());
        Assert.Equal(To.ToString("yyyy-MM-dd"), json.GetProperty("to").GetString());
        Assert.True(json.GetProperty("recompute").GetBoolean());
        Assert.False(json.GetProperty("alreadyRunning").GetBoolean());
        Assert.Equal("fin", json.GetProperty("startedBy").GetString());
        var day = json.GetProperty("days")[0];
        foreach (var name in new[] { "date", "status", "message", "items", "hasWarnings" })
            Assert.True(day.TryGetProperty(name, out _), "missing day." + name);
        Assert.Equal(From.ToString("yyyy-MM-dd"), day.GetProperty("date").GetString());
        Assert.Equal(3, json.GetProperty("days").GetArrayLength());
    }

    [Fact]
    public async Task StartRange_SecondStart_ReturnsRunningJobWithAlreadyRunning()
    {
        var (controller, _) = Build();
        var runner = new FakeRangeRunner();

        var first = Json(Assert.IsType<OkObjectResult>(await controller.StartRange(Req(From, To, false), runner, CancellationToken.None)));
        var second = Json(Assert.IsType<OkObjectResult>(await controller.StartRange(Req(From.AddDays(1), To, true), runner, CancellationToken.None)));

        Assert.True(second.GetProperty("alreadyRunning").GetBoolean());
        Assert.Equal(first.GetProperty("id").GetGuid(), second.GetProperty("id").GetGuid());
    }

    [Theory]
    [InlineData("1405/07/01", "2026-10-01")]
    [InlineData("2026-10-01", "")]
    [InlineData("2026-13-01", "2026-10-01")]
    public async Task StartRange_MalformedDate_400(string from, string to)
    {
        var (controller, _) = Build();
        var res = await controller.StartRange(new StartRangeRequest { From = from, To = to }, new FakeRangeRunner(), CancellationToken.None);
        var bad = Assert.IsType<BadRequestObjectResult>(res);
        Assert.Contains("از تاریخ", Message(bad));
    }

    [Fact]
    public async Task StartRange_ValidationError_400WithRunnerMessage()
    {
        var (controller, _) = Build();
        var res = await controller.StartRange(Req(To, From, false), new FakeRangeRunner(), CancellationToken.None);
        var bad = Assert.IsType<BadRequestObjectResult>(res);
        Assert.Equal("«از تاریخ» بعد از «تا تاریخ» است.", Message(bad));
    }

    [Fact]
    public void LatestRange_NoJob_204()
    {
        var (controller, _) = Build();
        Assert.IsType<NoContentResult>(controller.LatestRange(new FakeRangeRunner()));
    }

    [Fact]
    public async Task LatestRange_AfterStart_ReturnsJob()
    {
        var (controller, _) = Build();
        var runner = new FakeRangeRunner();
        await controller.StartRange(Req(From, To, false), runner, CancellationToken.None);
        var json = Json(Assert.IsType<OkObjectResult>(controller.LatestRange(runner)));
        Assert.Equal(runner.Latest!.Id, json.GetProperty("id").GetGuid());
    }

    [Fact]
    public void GetAndCancel_UnknownId_404()
    {
        var (controller, _) = Build();
        var runner = new FakeRangeRunner();
        Assert.IsType<NotFoundObjectResult>(controller.GetRange(Guid.NewGuid(), runner));
        Assert.IsType<NotFoundObjectResult>(controller.CancelRange(Guid.NewGuid(), runner));
    }

    [Fact]
    public async Task CancelRange_PassesCurrentUser()
    {
        var (controller, _) = Build("admin");
        var runner = new FakeRangeRunner();
        await controller.StartRange(Req(From, To, false), runner, CancellationToken.None);

        var json = Json(Assert.IsType<OkObjectResult>(controller.CancelRange(runner.Latest!.Id, runner)));
        Assert.Equal("admin", json.GetProperty("cancelledBy").GetString());
    }

    private static StartRangeRequest Req(DateOnly from, DateOnly to, bool recompute)
        => new() { From = from.ToString("yyyy-MM-dd"), To = to.ToString("yyyy-MM-dd"), Recompute = recompute };

    private static (PricingController, DefaultHttpContext) Build(string user = "fin")
    {
        var http = new DefaultHttpContext();
        http.Items[CurrentUserAccessor.ItemKey] = new CurrentUserInfo { UserId = 2, Username = user, Role = Roles.Finance };
        var controller = new PricingController(null!, null!, null!) { ControllerContext = new ControllerContext { HttpContext = http } };
        return (controller, http);
    }

    private static JsonElement Json(ObjectResult r) => JsonSerializer.SerializeToElement(r.Value);

    private static string Message(ObjectResult r) => Json(r).GetProperty("message").GetString()!;

    /// <summary>runner جعلی: اعتبارسنجی واقعی، بدون اجرای روزها.</summary>
    private sealed class FakeRangeRunner : IPricingRangeRunner
    {
        private readonly Dictionary<Guid, PricingRangeJob> _jobs = new();
        public PricingRangeJob? Latest { get; private set; }
        public PricingRangeJob? Get(Guid id) => _jobs.TryGetValue(id, out var j) ? j : null;

        public Task<(PricingRangeJob? Job, string? Error, bool AlreadyRunning)> StartAsync(DateOnly from, DateOnly to, bool recompute, string by, CancellationToken ct = default)
        {
            var err = PricingRangeRunner.ValidateRange(from, to, TehranTime.Today());
            if (err != null) return Task.FromResult<(PricingRangeJob?, string?, bool)>((null, err, false));
            if (Latest is { State: RangeJobStates.Running } running) return Task.FromResult<(PricingRangeJob?, string?, bool)>((running, null, true));
            var job = new PricingRangeJob { From = from, To = to, Recompute = recompute, StartedBy = by, Total = to.DayNumber - from.DayNumber + 1 };
            for (var d = from; d <= to; d = d.AddDays(1)) job.Days.Add(new PricingRangeDay { Date = d });
            _jobs[job.Id] = job;
            Latest = job;
            return Task.FromResult<(PricingRangeJob?, string?, bool)>((job, null, false));
        }

        public PricingRangeJob? Cancel(Guid id, string by)
        {
            var job = Get(id);
            if (job == null) return null;
            job.CancelledBy = by;
            job.State = RangeJobStates.Cancelled;
            return job;
        }
    }
}
