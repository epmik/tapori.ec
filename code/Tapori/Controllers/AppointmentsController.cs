using Microsoft.AspNetCore.Mvc;
using Tapori.Domain;
using Tapori.Models;
using Tapori.Services;

namespace Tapori.Controllers;

public sealed class AppointmentsController(IClinicSession db, AppointmentService schedule, ClinicClock clock,
    ClinicOptions options, Confirmation confirmation, ClinicMail mail) : ClinicController
{
    private async Task<DirectoryData> Directory() => new(await db.All<Client>(), await db.All<Employee>());

    private async Task<SchedulePage> List(string? search, DateOnly? from, DateOnly? to, bool history,
        int page, DateOnly? month)
    {
        var directory = await Directory();
        DateTime now = clock.Now;
        IEnumerable<Appointment> visits = (await db.All<Appointment>()).Where(a => a.VisibleTo(Actor));
        if (!string.IsNullOrWhiteSpace(search))
            visits = visits.Where(a => directory.Name(a.ClientId).Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase));
        if (from.HasValue)
            visits = visits.Where(a => a.Date >= from.Value);
        if (to.HasValue)
            visits = visits.Where(a => a.Date <= to.Value);

        if (month.HasValue)
        {
            visits = visits.Where(a => a.Date.Year == month.Value.Year && a.Date.Month == month.Value.Month);
            return new(visits.OrderBy(a => a.Start()).ToArray(), directory, false, search, from, to, 1, 1, month.Value);
        }

        visits = history
            ? visits.Where(a => a.End() <= now).OrderByDescending(a => a.Start())
            : visits.Where(a => a.End() > now).OrderBy(a => a.Start());
        var rows = visits.ToArray();
        const int size = 15;
        int pages = Math.Max(1, (rows.Length + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        return new(rows.Skip((page - 1) * size).Take(size).ToArray(), directory, history,
            search, from, to, page, pages, clock.Today);
    }

    [HttpGet]
    public async Task<IActionResult> Index(string? search, DateOnly? from, DateOnly? to, bool history = false, int page = 1) =>
        View(await List(search, from, to, history, page, null));

    [HttpGet]
    public async Task<IActionResult> Calendar(string? month, string? search, DateOnly? from, DateOnly? to)
    {
        var start = new DateOnly(clock.Today.Year, clock.Today.Month, 1);
        if (!string.IsNullOrWhiteSpace(month) && DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd",
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var selected)
            && selected.Year is > 1 and < 9999)
            start = selected;
        return View(await List(search, from, to, false, 1, start));
    }

    [HttpGet]
    public async Task<IActionResult> Create(DateOnly? date, Guid? client)
    {
        var next = clock.Now.AddHours(1);
        var form = new BookingForm
        {
            ClientId = client ?? Guid.Empty,
            Date = date ?? DateOnly.FromDateTime(next),
            Time = new TimeOnly(next.Hour, 0),
            Duration = options.DefaultDurationMinutes,
            EmployeeIds = Actor.EmployeeId is Guid employee ? [employee] : []
        };
        return View("Form", new BookingPage(form, await Directory(), null));
    }

    [HttpGet]
    public Task<IActionResult> Edit(Guid id) => Open(id, BookingMode.Edit);

    [HttpGet]
    public Task<IActionResult> Copy(Guid id) => Open(id, BookingMode.Copy);

    private async Task<IActionResult> Open(Guid id, BookingMode mode)
    {
        var source = await db.Require<Appointment>(id);
        if (!source.EditableBy(Actor))
            return Forbid();
        var form = new BookingForm
        {
            Mode = mode, Source = source.Uid, Version = source.Version,
            ClientId = source.ClientId, EmployeeIds = source.EmployeeIds, Date = source.Date,
            Time = source.Time, Duration = source.Duration, Text = source.Text,
            NoShow = mode == BookingMode.Edit && source.Status == Attendance.NoShow
        };
        return View("Form", new BookingPage(form, await Directory(), source));
    }

    [HttpPost]
    public async Task<IActionResult> Save(BookingForm form)
    {
        CheckInput();
        var directory = await Directory();
        Appointment? source = null;
        if (form.Mode != BookingMode.Create)
        {
            source = await db.Require<Appointment>(form.Source ?? Guid.Empty, form.Version);
            if (!source.EditableBy(Actor))
                return Forbid();
        }

        var booking = form.ToBooking();
        ScheduleChange plan;
        try
        {
            plan = await schedule.Plan(booking, Actor);
        }
        catch (RuleViolation ex)
        {
            form.Confirmation = null;
            return View("Form", new BookingPage(form, directory, source, Error: ex.Message));
        }

        if (!plan.CanSave)
        {
            form.Confirmation = null;
            return View("Form", new BookingPage(form, directory, source, plan, "conflict"));
        }
        if (plan.NeedsConfirmation)
        {
            IEnumerable<Entity> affected = form.Mode == BookingMode.Edit ? plan.Items : [];
            if (!confirmation.Matches(form.Confirmation, Actor, "book", booking, affected))
            {
                form.Confirmation = confirmation.Issue(Actor, "book", booking, affected);
                return View("Form", new BookingPage(form, directory, source, plan));
            }
        }
        await schedule.Save(booking, Actor, plan);
        return Saved(nameof(Index), values: new { history = plan.Items.First().End() <= clock.Now });
    }

    [HttpPost]
    public async Task<IActionResult> RequestCancellation(Guid id, Guid version)
    {
        var item = await db.Require<Appointment>(id, version);
        if (!item.BelongsTo(Actor) || item.EmployeeIds.Length != 1)
            return Forbid();
        await mail.RequestCancellation(Actor, item, await db.All<Account>());
        return RedirectToAction(nameof(Index), new { history = item.End() <= clock.Now });
    }
}
