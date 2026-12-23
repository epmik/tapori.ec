using Tapori.Domain;

namespace Tapori.Services;

public sealed class AppointmentService(IClinicSession db, ClinicClock clock, ClinicOptions options)
{
    public async Task<ScheduleChange> Plan(Booking booking, Account actor)
    {
        var clients = await db.All<Client>();
        var employees = await db.All<Employee>();
        var appointments = await db.All<Appointment>();
        return Scheduling.Plan(booking, actor, clock.Now, options.RescheduleDays, clients, employees, appointments);
    }

    public async Task Save(Booking booking, Account actor, ScheduleChange preview)
    {
        // Compute the authoritative plan again on the final POST. The preview
        // is never the source of the entities to persist.
        var change = await Plan(booking, actor);
        if (!change.CanSave || !preview.CanSave)
            throw new RuleViolation("changed");

        foreach (var item in change.Items)
        {
            if (booking.Mode == BookingMode.Edit)
            {
                var tracked = await db.Require<Appointment>(item.Uid, item.Version);
                tracked.Date = item.Date;
                tracked.Time = item.Time;
                tracked.Duration = item.Duration;
                tracked.EmployeeIds = item.EmployeeIds;
                tracked.ClientId = item.ClientId;
                tracked.Text = item.Text;
                tracked.Status = item.Status;
                tracked.Pattern = item.Pattern;
                tracked.Touch();
            }
            else
                await db.Add(item);
        }

        await db.Save();
    }

    public async Task<Appointment[]> DeletionScope(Guid id, bool series)
    {
        var selected = await db.Require<Appointment>(id);
        if (!series)
            return [selected];
        if (selected.SeriesId is null)
            throw new RuleViolation("changed");

        var now = clock.Now;
        return (await db.All<Appointment>())
            .Where(item => item.SeriesId == selected.SeriesId && item.Start() > now)
            .OrderBy(item => item.Start()).ToArray();
    }
}
