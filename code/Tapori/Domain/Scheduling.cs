namespace Tapori.Domain;

public enum BookingMode { Create, Copy, Edit }

public sealed record Booking(
    BookingMode Mode,
    Guid? Source,
    Guid? Version,
    Guid ClientId,
    Guid[] EmployeeIds,
    DateOnly Date,
    TimeOnly Time,
    int Duration,
    string Text,
    int Repeats = 0,
    int Interval = 1,
    RepeatUnit Unit = RepeatUnit.Week,
    bool IncludeLater = false,
    bool NoShow = false);

public sealed record ScheduleChange(
    List<Appointment> Items,
    List<Appointment> Conflicts,
    bool Rescheduled)
{
    public bool CanSave => Conflicts.Count == 0;
    public bool NeedsConfirmation => Rescheduled || Items.Count > 1;
}

public static class Scheduling
{
    public static ScheduleChange Plan(Booking request, Account actor, DateTime now, int rescheduleDays,
        IReadOnlyList<Client> clients, IReadOnlyList<Employee> employees, IReadOnlyList<Appointment> existing)
    {
        if (!actor.Active || !actor.HasAccess() || !Enum.IsDefined(request.Mode))
            throw new RuleViolation("denied");
        Appointment? original = null;
        if (request.Mode != BookingMode.Create)
        {
            original = existing.SingleOrDefault(a => a.Uid == request.Source);
            if (original is null || original.Version != request.Version)
                throw new RuleViolation("changed");
            if (!original.EditableBy(actor))
                throw new RuleViolation("denied");
        }

        bool editing = request.Mode == BookingMode.Edit;
        if (request.Mode == BookingMode.Copy && request.Date == original!.Date)
            throw new RuleViolation("changeCopyDate");

        if (!actor.Manages() && !editing && request.Date.ToDateTime(request.Time) < now)
            throw new RuleViolation("backdated");

        var changes = editing
            ? Edit(request, original!, existing, actor, now, rescheduleDays)
            : Create(request, original, actor);

        var replaced = changes.Select(a => a.Uid).ToHashSet();
        var otherByDate = existing.Where(a => !replaced.Contains(a.Uid)).ToLookup(a => a.Date);
        var conflicts = new Dictionary<Guid, Appointment>();
        var proposed = new Dictionary<DateOnly, List<Appointment>>();

        foreach (var item in changes)
        {
            Validate(item, now, clients, employees);
            if (!proposed.TryGetValue(item.Date, out var sameDay))
                proposed[item.Date] = sameDay = [];

            foreach (var other in otherByDate[item.Date].Concat(sameDay))
            {
                if (item.Overlaps(other))
                    conflicts[other.Uid] = other;
            }
            sameDay.Add(item);
        }

        bool moved = editing && (original!.Start() != changes[0].Start() || original.Duration != request.Duration);
        return new ScheduleChange(changes, conflicts.Values.OrderBy(a => a.Start()).ToList(), moved);
    }

    private static List<Appointment> Create(Booking request, Appointment? source, Account actor)
    {
        var item = new Appointment
        {
            ClientId = source?.ClientId ?? request.ClientId,
            EmployeeIds = source?.EmployeeIds ?? Assignments(request, actor),
            Date = request.Date,
            Time = request.Time,
            Duration = source?.Duration ?? request.Duration,
            Text = request.Text.Trim()
        };
        if (request.Mode == BookingMode.Copy || request.Repeats == 0)
            return [item];

        var pattern = new Recurrence(item.Date, request.Unit, request.Interval, request.Repeats);
        // Reject ranges outside the calendar before expanding any occurrences.
        pattern.At(request.Repeats);
        item.SeriesId = item.Uid;
        item.Pattern = pattern;
        var results = new List<Appointment> { item };
        for (int i = 1; i <= pattern.Additional; i++)
        {
            Appointment occurrence = item.Snapshot();
            occurrence.Uid = Guid.NewGuid();
            occurrence.Version = Guid.NewGuid();
            occurrence.Occurrence = i;
            occurrence.Date = pattern.At(i);
            results.Add(occurrence);
        }
        return results;
    }

    private static List<Appointment> Edit(Booking request, Appointment original,
        IReadOnlyList<Appointment> existing, Account actor, DateTime now, int rescheduleDays)
    {
        var affected = new List<Appointment> { original };
        bool dateChanged = request.Date != original.Date;
        bool timeChanged = request.Time != original.Time;
        bool durationChanged = request.Duration != original.Duration;
        if (request.IncludeLater && original.SeriesId.HasValue && (dateChanged || timeChanged || durationChanged))
        {
            affected.AddRange(existing.Where(a =>
                a.SeriesId == original.SeriesId && a.Occurrence > original.Occurrence)
                .OrderBy(a => a.Occurrence));
        }

        var changes = new List<Appointment>();
        foreach (var previous in affected)
        {
            if (!previous.EditableBy(actor))
                throw new RuleViolation("denied");
            var item = previous.Snapshot();
            if (previous.Uid == original.Uid)
            {
                if (actor.Manages())
                {
                    item.ClientId = request.ClientId;
                    item.EmployeeIds = Assignments(request, actor);
                    item.Text = request.Text.Trim();
                }
                item.Status = request.NoShow ? Attendance.NoShow : null;
                item.Date = request.Date;
            }

            // Preserve occurrence numbers so a deleted date stays a gap in the series.
            if (dateChanged && request.IncludeLater && previous.Pattern is { } pattern)
            {
                // Use the selected date for this calculation only. Every surviving
                // occurrence retains the series' original start and repeat rules.
                var revised = pattern with { Anchor = request.Date };
                item.Date = revised.At(previous.Occurrence - original.Occurrence);
            }
            if (timeChanged)
                item.Time = request.Time;
            if (durationChanged)
                item.Duration = request.Duration;
            if (!actor.Manages() && (previous.Start() != item.Start() || durationChanged)
                && previous.Start().Date < now.Date.AddDays(-rescheduleDays))
                throw new RuleViolation("tooOld");
            changes.Add(item);
        }
        return changes;
    }

    private static Guid[] Assignments(Booking request, Account actor)
    {
        if (actor.Manages())
            return request.EmployeeIds.Distinct().ToArray();
        return [actor.EmployeeId ?? throw new RuleViolation("denied")];
    }

    private static void Validate(Appointment item, DateTime now, IReadOnlyList<Client> clients,
        IReadOnlyList<Employee> employees)
    {
        if (item.Date == default || item.Duration is <= 0 or > 1440 ||
            item.Time.ToTimeSpan().TotalMinutes + item.Duration > 1440)
            throw new RuleViolation("invalidDuration");
        if (item.Status == Attendance.NoShow && item.Start() >= now)
            throw new RuleViolation("earlyNoShow");
        if (!clients.Any(c => c.Uid == item.ClientId && c.ActiveAt(item.Start())))
            throw new RuleViolation("inactiveClient");
        if (item.EmployeeIds.Length == 0 ||
            item.EmployeeIds.Any(id => !employees.Any(e => e.Uid == id && e.Active)))
            throw new RuleViolation("inactiveEmployee");
    }
}
