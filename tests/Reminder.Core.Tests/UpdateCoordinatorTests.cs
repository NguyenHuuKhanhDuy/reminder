using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Reminder.Core.Common;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;
using Reminder.Core.Services;

namespace Reminder.Core.Tests;

public class UpdateCoordinatorTests
{
    private sealed class Settings : IApplicationSettingsService
    {
        public AppSettings Current { get; } = new();
        public event EventHandler? Changed;
        public Task UpdateAsync(Action<AppSettings> change, CancellationToken ct = default) { change(Current); Changed?.Invoke(this, EventArgs.Empty); return Task.CompletedTask; }
    }

    private static (UpdateCoordinator c, IAppUpdateService svc, Settings s, Func<DateTime> now) Make(bool supported = true)
    {
        var svc = Substitute.For<IAppUpdateService>();
        svc.IsSupported.Returns(supported);
        svc.UnsupportedReason.Returns("Updates are only available in the installed version.");
        svc.CurrentVersion.Returns("1.2.0");
        var s = new Settings();
        var t = new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc);
        Func<DateTime> now = () => t;
        return (new UpdateCoordinator(svc, s, NullLogger<UpdateCoordinator>.Instance, now), svc, s, now);
    }

    private static UpdateInfo Info(string v = "1.3.0") => new(v, "notes", 4_200_000, null, new object());

    [Fact]
    public async Task Finds_an_update()
    {
        var (c, svc, _, _) = Make();
        svc.CheckAsync(default).ReturnsForAnyArgs(Result<UpdateInfo?>.Ok(Info()));
        await c.CheckAsync(manual: false);
        Assert.Equal(UpdateState.Available, c.State);
        Assert.True(c.HasUpdate);
        Assert.True(c.BannerVisible);
    }

    [Fact]
    public async Task Automatic_check_off_makes_no_request()
    {
        var (c, svc, s, _) = Make();
        s.Current.AutoCheckUpdates = false;
        await c.CheckAsync(manual: false);
        await svc.DidNotReceiveWithAnyArgs().CheckAsync(default);
    }

    [Fact]
    public async Task Automatic_checks_respect_the_hourly_cooldown_but_manual_does_not()
    {
        var (c, svc, _, _) = Make();
        svc.CheckAsync(default).ReturnsForAnyArgs(Result<UpdateInfo?>.Ok(null));
        await c.CheckAsync(manual: false);
        await c.CheckAsync(manual: false);
        await svc.ReceivedWithAnyArgs(1).CheckAsync(default);
        await c.CheckAsync(manual: true);
        await svc.ReceivedWithAnyArgs(2).CheckAsync(default);
        Assert.Equal(UpdateState.UpToDate, c.State);
    }

    [Fact]
    public async Task Unsupported_build_explains_on_manual_check_only()
    {
        var (c, _, _, _) = Make(supported: false);
        await c.CheckAsync(manual: false);
        Assert.Null(c.Message);
        await c.CheckAsync(manual: true);
        Assert.Contains("installed version", c.Message);
    }

    [Fact]
    public async Task Skip_hides_that_version_but_not_a_newer_one()
    {
        var (c, svc, _, _) = Make();
        svc.CheckAsync(default).ReturnsForAnyArgs(Result<UpdateInfo?>.Ok(Info("1.3.0")));
        await c.CheckAsync(manual: true);
        await c.SkipAsync();
        Assert.False(c.HasUpdate);
        svc.CheckAsync(default).ReturnsForAnyArgs(Result<UpdateInfo?>.Ok(Info("1.4.0")));
        await c.CheckAsync(manual: true);
        Assert.True(c.HasUpdate);
    }

    [Fact]
    public async Task Later_hides_banner_but_keeps_tray_item_and_toast_shows_once()
    {
        var (c, svc, _, _) = Make();
        svc.CheckAsync(default).ReturnsForAnyArgs(Result<UpdateInfo?>.Ok(Info()));
        await c.CheckAsync(manual: true);
        Assert.True(await c.TakeToastAsync());
        Assert.False(await c.TakeToastAsync());
        c.Dismiss();
        Assert.False(c.BannerVisible);
        Assert.True(c.HasUpdate);
    }

    [Fact]
    public async Task Download_then_restart_is_blocked_while_a_popup_is_open()
    {
        var (c, svc, _, _) = Make();
        svc.CheckAsync(default).ReturnsForAnyArgs(Result<UpdateInfo?>.Ok(Info()));
        svc.DownloadAsync(default!, default!, default).ReturnsForAnyArgs(Result.Ok());
        await c.CheckAsync(manual: true);
        await c.DownloadAsync();
        Assert.Equal(UpdateState.Ready, c.State);

        c.IsPopupOpen = () => true;
        Assert.False(c.RestartNow());
        svc.DidNotReceiveWithAnyArgs().ApplyAndRestart(default!);

        c.IsPopupOpen = () => false;
        Assert.True(c.RestartNow());
        svc.ReceivedWithAnyArgs(1).ApplyAndRestart(default!);
    }

    [Fact]
    public async Task Restart_later_installs_on_exit()
    {
        var (c, svc, _, _) = Make();
        svc.CheckAsync(default).ReturnsForAnyArgs(Result<UpdateInfo?>.Ok(Info()));
        svc.DownloadAsync(default!, default!, default).ReturnsForAnyArgs(Result.Ok());
        await c.CheckAsync(manual: true);
        await c.DownloadAsync();
        c.InstallOnNextLaunch();
        svc.ReceivedWithAnyArgs(1).ApplyOnNextExit(default!);
        Assert.True(c.InstallScheduled);
    }

    [Fact]
    public async Task Failed_download_reports_and_keeps_current_version()
    {
        var (c, svc, _, _) = Make();
        svc.CheckAsync(default).ReturnsForAnyArgs(Result<UpdateInfo?>.Ok(Info()));
        svc.DownloadAsync(default!, default!, default).ReturnsForAnyArgs(Result.Fail(ErrorCode.Failed, "boom"));
        await c.CheckAsync(manual: true);
        await c.DownloadAsync();
        Assert.Equal(UpdateState.Failed, c.State);
        Assert.Equal("boom", c.Message);
    }
}
