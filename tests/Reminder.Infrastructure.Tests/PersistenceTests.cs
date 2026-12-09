using Reminder.Core.Models;
using Reminder.Infrastructure;

namespace Reminder.Infrastructure.Tests;

public sealed class PersistenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "reminder-tests-" + Guid.NewGuid().ToString("N"));
    private readonly AppPaths _paths;

    public PersistenceTests() { _paths = new AppPaths(_dir); Database.Initialize(_paths.DatabasePath); }

    private ReminderDbContext Db() => new(Database.Options(_paths.DatabasePath));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public async Task Reminder_round_trip_keeps_every_field()
    {
        var repo = new EfReminderRepository(Db);
        var r = new ReminderItem
        {
            Message = "Drink water", Time = new TimeOnly(15, 30), Repeat = RepeatMode.Custom, Days = Weekdays.Work,
            Enabled = false, SoundId = Sounds.Bell, SnoozeMinutes = 10, OnceDate = new DateOnly(2026, 12, 15),
        };
        await repo.AddAsync(r);
        var back = Assert.Single(await new EfReminderRepository(Db).ListAsync());
        Assert.Equal(r.Id, back.Id);
        Assert.Equal("Drink water", back.Message);
        Assert.Equal(new TimeOnly(15, 30), back.Time);
        Assert.Equal(RepeatMode.Custom, back.Repeat);
        Assert.Equal(Weekdays.Work, back.Days);
        Assert.False(back.Enabled);
        Assert.Equal(Sounds.Bell, back.SoundId);
        Assert.Equal(10, back.SnoozeMinutes);
        Assert.Equal(new DateOnly(2026, 12, 15), back.OnceDate);
    }

    [Fact]
    public async Task Update_delete_and_ordering()
    {
        var repo = new EfReminderRepository(Db);
        var late = new ReminderItem { Message = "late", Time = new TimeOnly(17, 0) };
        var early = new ReminderItem { Message = "early", Time = new TimeOnly(9, 0) };
        await repo.AddAsync(late); await repo.AddAsync(early);
        Assert.Equal(["early", "late"], (await repo.ListAsync()).Select(r => r.Message));

        early.Message = "edited";
        await repo.UpdateAsync(early);
        Assert.Equal("edited", (await repo.ListAsync()).First().Message);

        await repo.DeleteAsync(late.Id);
        Assert.Single(await repo.ListAsync());
    }

    [Fact]
    public void Settings_have_defaults_and_persist()
    {
        var kv = new EfKeyValueStore(Db);
        var s = new ApplicationSettingsService(kv);
        Assert.True(s.Current.HideToTrayOnClose);
        Assert.True(s.Current.AutoCheckUpdates);
        s.UpdateAsync(x => { x.HideToTrayOnClose = false; x.SkippedVersion = "1.3.0"; }).Wait();

        var again = new ApplicationSettingsService(new EfKeyValueStore(Db));
        Assert.False(again.Current.HideToTrayOnClose);
        Assert.Equal("1.3.0", again.Current.SkippedVersion);
    }

    [Fact]
    public void Key_value_store_overwrites()
    {
        var kv = new EfKeyValueStore(Db);
        Assert.Null(kv.Get("a"));
        kv.Set("a", "1"); kv.Set("a", "2");
        Assert.Equal("2", kv.Get("a"));
    }

    [Fact]
    public void Corrupt_database_is_backed_up_not_silently_replaced()
    {
        var path = Path.Combine(_dir, "corrupt.db");
        File.WriteAllText(path, "this is not a sqlite file at all, just text padding padding padding padding");
        Database.Initialize(path);
        Assert.True(File.Exists(path + ".bak"));
        Assert.True(Database.DatabaseRecovered);
    }
}
