using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;

namespace Reminder.Infrastructure;

/// <summary>Where user data lives. Different from the installer folder (%LOCALAPPDATA%\ReminderApp) so update/uninstall never touches it.</summary>
public sealed class AppPaths
{
    public AppPaths(string? overrideRoot = null)
    {
        Root = !string.IsNullOrWhiteSpace(overrideRoot)
            ? overrideRoot
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Reminder");
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(LogsDirectory);
    }

    public string Root { get; }
    public string LogsDirectory => Path.Combine(Root, "logs");
    public string DatabasePath => Path.Combine(Root, "reminder.db");
}

public sealed class KeyValueEntity
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class ReminderDbContext : DbContext
{
    public ReminderDbContext(DbContextOptions<ReminderDbContext> options) : base(options) { }

    public DbSet<ReminderItem> Reminders => Set<ReminderItem>();
    public DbSet<KeyValueEntity> KeyValues => Set<KeyValueEntity>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<ReminderItem>(e =>
        {
            e.ToTable("Reminders");
            e.HasKey(x => x.Id);
            e.Property(x => x.Message).HasMaxLength(ReminderItem.MaxMessageLength).IsRequired();
            e.Property(x => x.SoundId).HasMaxLength(32).IsRequired();
        });
        b.Entity<KeyValueEntity>(e => { e.ToTable("KeyValues"); e.HasKey(x => x.Key); });
    }
}

public static class Database
{
    public static DbContextOptions<ReminderDbContext> Options(string path) =>
        new DbContextOptionsBuilder<ReminderDbContext>().UseSqlite($"Data Source={path}").Options;

    /// <summary>
    /// Creates the schema on first run. A database that cannot be opened is moved to a .bak file and the failure is
    /// reported, never silently replaced by an empty one.
    /// </summary>
    public static void Initialize(string path, ILogger? log = null)
    {
        try
        {
            using var db = new ReminderDbContext(Options(path));
            db.Database.EnsureCreated();
            _ = db.Reminders.Count();
        }
        catch (Exception ex)
        {
            log?.LogError(ex, "Database could not be opened; keeping a backup and starting fresh");
            SqliteBackup(path);
            using var db = new ReminderDbContext(Options(path));
            db.Database.EnsureCreated();
            DatabaseRecovered = true;
        }
    }

    public static bool DatabaseRecovered { get; private set; }

    private static void SqliteBackup(string path)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (!File.Exists(path)) return;
        var bak = path + ".bak";
        File.Copy(path, bak, overwrite: true);
        File.Delete(path);
    }
}

public sealed class EfReminderRepository : IReminderRepository
{
    private readonly Func<ReminderDbContext> _factory;
    public EfReminderRepository(Func<ReminderDbContext> factory) { _factory = factory; }

    public async Task<IReadOnlyList<ReminderItem>> ListAsync(CancellationToken ct = default)
    {
        await using var db = _factory();
        var all = await db.Reminders.AsNoTracking().ToListAsync(ct).ConfigureAwait(false);
        // SQLite cannot order TimeOnly server-side reliably across providers; the list is small.
        return all.OrderBy(r => r.Time).ThenBy(r => r.Message).ToList();
    }

    public async Task AddAsync(ReminderItem item, CancellationToken ct = default)
    {
        await using var db = _factory();
        db.Reminders.Add(item);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task UpdateAsync(ReminderItem item, CancellationToken ct = default)
    {
        await using var db = _factory();
        db.Reminders.Update(item);
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = _factory();
        await db.Reminders.Where(r => r.Id == id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }
}

public sealed class EfKeyValueStore : IKeyValueStore
{
    private readonly Func<ReminderDbContext> _factory;
    private readonly object _gate = new();
    public EfKeyValueStore(Func<ReminderDbContext> factory) { _factory = factory; }

    public string? Get(string key)
    {
        lock (_gate)
        {
            using var db = _factory();
            return db.KeyValues.AsNoTracking().Where(k => k.Key == key).Select(k => k.Value).FirstOrDefault();
        }
    }

    public void Set(string key, string value)
    {
        lock (_gate)
        {
            using var db = _factory();
            var row = db.KeyValues.Find(key);
            if (row is null) db.KeyValues.Add(new KeyValueEntity { Key = key, Value = value });
            else row.Value = value;
            db.SaveChanges();
        }
    }
}

/// <summary>AppSettings stored as one JSON value; missing properties keep their defaults so old data stays valid.</summary>
public sealed class ApplicationSettingsService : IApplicationSettingsService
{
    private const string Key = "app.settings";
    private readonly IKeyValueStore _store;
    private readonly object _gate = new();
    private AppSettings _current;

    public ApplicationSettingsService(IKeyValueStore store)
    {
        _store = store;
        try
        {
            var json = store.Get(Key);
            _current = json is null ? new AppSettings() : JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch (JsonException) { _current = new AppSettings(); }
    }

    public AppSettings Current { get { lock (_gate) return _current.Clone(); } }
    public event EventHandler? Changed;

    public Task UpdateAsync(Action<AppSettings> change, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var copy = _current.Clone();
            change(copy);
            _current = copy;
            _store.Set(Key, JsonSerializer.Serialize(copy));
        }
        Changed?.Invoke(this, EventArgs.Empty);
        return Task.CompletedTask;
    }
}
