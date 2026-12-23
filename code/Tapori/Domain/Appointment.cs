namespace Tapori.Domain;

public enum RepeatUnit { Week, Month }
public enum Attendance { NoShow }

public sealed record Recurrence(DateOnly Anchor, RepeatUnit Unit, int Interval, int Additional)
{
    public DateOnly At(int occurrence)
    {
        if (occurrence < 0 || Interval < 1 || Additional < 0 || occurrence > Additional)
            throw new RuleViolation("invalidRepeat");

        try
        {
            int offset = checked(occurrence * Interval);
            if (Unit == RepeatUnit.Week)
                return Anchor.AddDays(checked(offset * 7));
            if (Unit != RepeatUnit.Month)
                throw new RuleViolation("invalidRepeat");

            // Anchor each month to the original day, even after a shorter month.
            DateOnly target = Anchor.AddMonths(offset);
            int daysInMonth = DateTime.DaysInMonth(target.Year, target.Month);
            int first = 1 + ((int)Anchor.DayOfWeek - (int)new DateOnly(target.Year, target.Month, 1).DayOfWeek + 7) % 7;
            int closest = first;
            for (int day = first + 7; day <= daysInMonth; day += 7)
            {
                if (Math.Abs(day - Anchor.Day) < Math.Abs(closest - Anchor.Day))
                    closest = day;
            }
            return new DateOnly(target.Year, target.Month, closest);
        }
        catch (Exception ex) when (ex is OverflowException or ArgumentOutOfRangeException)
        {
            throw new RuleViolation("invalidRepeat");
        }
    }
}

public sealed class Appointment : Entity
{
    public Guid ClientId { get; set; }
    public Guid[] EmployeeIds { get; set; } = [];
    public DateOnly Date { get; set; }
    public TimeOnly Time { get; set; }
    public int Duration { get; set; }
    public string Text { get; set; } = "";
    public Attendance? Status { get; set; }
    public Guid? SeriesId { get; set; }
    public Recurrence? Pattern { get; set; }
    public int Occurrence { get; set; }

    public DateTime Start() => Date.ToDateTime(Time);
    public DateTime End() => Start().AddMinutes(Duration);
    public string State(DateTime now) => Status == Attendance.NoShow
        ? "noShow" : End() <= now ? "completed" : "scheduled";

    public bool BelongsTo(Account actor) =>
        actor.EmployeeId is Guid employee && EmployeeIds.Contains(employee);

    public bool VisibleTo(Account actor) => actor.Manages() || BelongsTo(actor);

    public bool EditableBy(Account actor) =>
        actor.Manages() || (EmployeeIds.Length == 1 && BelongsTo(actor));

    public bool Overlaps(Appointment other)
    {
        if (Date != other.Date || Start() >= other.End() || End() <= other.Start())
            return false;
        return ClientId == other.ClientId || EmployeeIds.Intersect(other.EmployeeIds).Any();
    }

    public Appointment Snapshot() => (Appointment)MemberwiseClone();
}
