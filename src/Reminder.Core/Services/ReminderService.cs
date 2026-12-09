using Reminder.Core.Common;
using Reminder.Core.Interfaces;
using Reminder.Core.Models;
using Reminder.Core.Scheduling;

namespace Reminder.Core.Services;

/// <summary>CRUD over reminders with validation; raises <see cref="Changed"/> so the scheduler re-arms and the UI refreshes.</summary>
public sealed class ReminderService
{
    private readonly IReminderRepository _repo;
    private readonly IClock _clock;

    public ReminderService(IReminderRepository repo, IClock clock) { _repo = repo; _clock = clock; }

    public event EventHandler? Changed;

    public Task<IReadOnlyList<ReminderItem>> ListAsync(CancellationToken ct = default) => _repo.ListAsync(ct);

    public async Task<Result> SaveAsync(ReminderItem item, bool isNew, CancellationToken ct = default)
    {
        item.Message = item.Message.Trim();
        var check = ReminderSchedule.Validate(item);
        if (!check.IsSuccess) return check;
        var now = _clock.Now;
        item.UpdatedAt = now;
        if (isNew) { item.CreatedAt = now; await _repo.AddAsync(item, ct).ConfigureAwait(false); }
        else await _repo.UpdateAsync(item, ct).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
        return Result.Ok();
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        await _repo.DeleteAsync(id, ct).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SetEnabledAsync(ReminderItem item, bool enabled, CancellationToken ct = default)
    {
        item.Enabled = enabled;
        item.UpdatedAt = _clock.Now;
        await _repo.UpdateAsync(item, ct).ConfigureAwait(false);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
