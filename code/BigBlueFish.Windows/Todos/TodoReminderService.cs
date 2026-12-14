using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BigBlueFish.Todos;

internal sealed record TodoAlert(string Id, string Due, string Stage, DateTimeOffset At);
internal sealed class TodoReminderService(TodoStore store)
{
    internal static DateTime LocalDeadline(string? due, TimeZoneInfo zone)
    {
        if (DateTime.TryParseExact(due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.Date + TimeSpan.FromTicks(TimeSpan.TicksPerDay - 1);
        return DateTimeOffset.TryParse(due, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? TimeZoneInfo.ConvertTime(time, zone).DateTime : DateTime.MaxValue;
    }

    internal IReadOnlyList<TodoAlert> Poll(bool blocked, bool atDue, TimeOnly dayTime, bool discardMissed = false)
    {
        var alerts = new List<TodoAlert>();
        if (blocked && !discardMissed || store.Protected) return alerts;
        var now = store.Now;
        var zone = store.TimeZone;
        var changes = new List<Action>();
        foreach (var item in store.Items)
        {
            if (!item.ReminderEnabled || item.Completed || item.Kind != TodoStore.DefaultKind || item.Due is not { } due) continue;
            DateTimeOffset instant;
            var dayOnly = due.Length == 10;
            if (dayOnly)
            {
                if (!DateOnly.TryParseExact(due, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) continue;
                var wall = day.ToDateTime(dayTime);
                while (zone.IsInvalidTime(wall)) wall = wall.AddMinutes(1);
                instant = new DateTimeOffset(wall, zone.GetUtcOffset(wall));
            }
            else if (!DateTimeOffset.TryParse(due, CultureInfo.InvariantCulture, DateTimeStyles.None, out instant)) continue;

            var expired = now >= instant;
            var snoozed = item.SnoozeUntil <= now;
            var onTime = expired && !item.DueSent && atDue;
            var advance = !expired && !dayOnly && item.AdvanceMinutes > 0 && !item.AdvanceSent
                && (instant - now).TotalMinutes <= item.AdvanceMinutes;
            if (!onTime && !advance && !snoozed) continue;
            alerts.Add(new(item.Id, due, onTime ? "due" : snoozed ? "snooze" : "advance", instant));
            changes.Add(() =>
            {
                item.AdvanceSent = true;
                if (onTime) item.DueSent = true;
                item.SnoozeUntil = null;
            });
        }
        if (changes.Count != 0) store.SaveAlerts(() => changes.ForEach(change => change()));
        return discardMissed ? [] : alerts;
    }

    internal void Snooze(IEnumerable<string> ids, int minutes)
    {
        if (minutes is not (5 or 10 or 30)) throw new ArgumentException("稍后提醒可选 5、10、30 分钟。");
        var until = store.Now.AddMinutes(minutes);
        var selected = ids.ToHashSet();
        store.SaveAlerts(() =>
        {
            foreach (var item in store.Items.Where(t => selected.Contains(t.Id) && !t.Completed && t.ReminderEnabled))
                item.SnoozeUntil = until;
        });
    }
}
