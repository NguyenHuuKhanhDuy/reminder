using NSubstitute;
using Reminder.App.ViewModels;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;
using Reminder.Core.Services;

namespace Reminder.App.Tests;

public class EditorViewModelTests
{
    private sealed class FakeClock : IClock { public DateTime Now { get; set; } = new(2026, 12, 9, 14, 10, 0); }

    private sealed class MemoryRepo : IReminderRepository
    {
        public List<ReminderItem> Items { get; } = new();
        public Task<IReadOnlyList<ReminderItem>> ListAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ReminderItem>>(Items.ToList());
        public Task AddAsync(ReminderItem item, CancellationToken ct = default) { Items.Add(item); return Task.CompletedTask; }
        public Task UpdateAsync(ReminderItem item, CancellationToken ct = default) { Items[Items.FindIndex(i => i.Id == item.Id)] = item; return Task.CompletedTask; }
        public Task DeleteAsync(Guid id, CancellationToken ct = default) { Items.RemoveAll(i => i.Id == id); return Task.CompletedTask; }
    }

    private static (EditorViewModel vm, MemoryRepo repo, FakeClock clock) Make(ReminderItem? existing = null, bool force = false)
    {
        var repo = new MemoryRepo(); var clock = new FakeClock();
        var svc = new ReminderService(repo, clock);
        return (new EditorViewModel(svc, Substitute.For<ISoundPlayer>(), clock, new AppSettings(), existing, force), repo, clock);
    }

    [Fact]
    public void New_reminder_defaults_to_the_next_quarter_hour()
    {
        var (vm, _, _) = Make();
        Assert.Equal("14", vm.Hour);
        Assert.Equal("15", vm.Minute);
        Assert.Equal("New reminder", vm.Title);
    }

    [Fact]
    public void Quick_buttons_set_the_time_relative_to_now()
    {
        var (vm, _, _) = Make();
        vm.AddMinutesCommand.Execute(30);
        Assert.Equal("14", vm.Hour); Assert.Equal("40", vm.Minute);
        vm.AddMinutesCommand.Execute(60);
        Assert.Equal("15", vm.Hour); Assert.Equal("10", vm.Minute);
    }

    [Fact]
    public void Day_presets()
    {
        var (vm, _, _) = Make();
        vm.PickDaysCommand.Execute("work");
        Assert.Equal([true, true, true, true, true, false, false], vm.Days.Select(d => d.On));
        vm.PickDaysCommand.Execute("weekend");
        Assert.Equal([false, false, false, false, false, true, true], vm.Days.Select(d => d.On));
        vm.PickDaysCommand.Execute("all");
        Assert.All(vm.Days, d => Assert.True(d.On));
    }

    [Fact]
    public void Mode_switch_shows_the_matching_section_and_daily_text()
    {
        var (vm, _, _) = Make();
        vm.Hour = "15"; vm.Minute = "30";
        vm.SelectModeCommand.Execute("Daily");
        Assert.True(vm.IsDaily); Assert.False(vm.IsCustom);
        Assert.Equal("Reminds you every day at 15:30, weekends included.", vm.DailyText);
        vm.SelectModeCommand.Execute("Once");
        Assert.True(vm.IsOnce);
        Assert.NotNull(vm.OnceDate);
    }

    [Fact]
    public async Task Empty_message_is_rejected_and_nothing_is_saved()
    {
        var (vm, repo, _) = Make();
        vm.Message = "  ";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Enter a message.", vm.MessageError);
        Assert.Empty(repo.Items);
    }

    [Fact]
    public async Task Invalid_time_is_rejected()
    {
        var (vm, repo, _) = Make();
        vm.Message = "x"; vm.Hour = "24";
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(vm.Error);
        Assert.Empty(repo.Items);
    }

    [Fact]
    public async Task Custom_with_no_days_is_rejected()
    {
        var (vm, repo, _) = Make();
        vm.Message = "x"; vm.SelectModeCommand.Execute("Custom");
        foreach (var d in vm.Days) d.On = false;
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Pick at least one day.", vm.DaysError);
        Assert.Empty(repo.Items);
    }

    [Fact]
    public async Task Valid_reminder_is_saved_and_closes()
    {
        var (vm, repo, _) = Make();
        bool? saved = null;
        vm.CloseRequested += s => saved = s;
        vm.Message = "Drink water"; vm.Hour = "15"; vm.Minute = "30";
        vm.SelectModeCommand.Execute("Custom");
        vm.PickDaysCommand.Execute("work");
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.True(saved);
        var r = Assert.Single(repo.Items);
        Assert.Equal(new TimeOnly(15, 30), r.Time);
        Assert.Equal(Weekdays.Work, r.Days);
        Assert.Equal(RepeatMode.Custom, r.Repeat);
    }

    [Fact]
    public async Task Once_in_the_past_is_rejected()
    {
        var (vm, repo, clock) = Make();
        vm.Message = "x"; vm.Hour = "09"; vm.Minute = "00";
        vm.SelectModeCommand.Execute("Once");
        vm.OnceDate = clock.Now.Date;
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.Equal("Dec 9 at 09:00 has already passed. Pick a later time.", vm.DateError);
        Assert.Empty(repo.Items);
    }

    [Fact]
    public async Task Editing_an_expired_once_reminder_re_enables_it()
    {
        var old = new ReminderItem { Message = "Renew domain", Time = new TimeOnly(14, 0), Repeat = RepeatMode.Once, OnceDate = new DateOnly(2026, 12, 1), Enabled = false };
        var (vm, repo, clock) = Make(old, force: true);
        repo.Items.Add(old);
        vm.OnceDate = clock.Now.Date.AddDays(3);
        await vm.SaveCommand.ExecuteAsync(null);
        Assert.True(repo.Items.Single().Enabled);
        Assert.Equal(new DateOnly(2026, 12, 12), repo.Items.Single().OnceDate);
    }

    [Fact]
    public void Release_notes_parse_tags()
    {
        var notes = UpdateViewModel.ParseNotes("## 1.3.0\n- NEW: Missed reminders after sleep\n- FIX: Popup focus\n- Plain line").ToList();
        Assert.Equal(["NEW", "FIX", ""], notes.Select(n => n.Tag));
        Assert.Equal("Missed reminders after sleep", notes[0].Text);
    }
}
