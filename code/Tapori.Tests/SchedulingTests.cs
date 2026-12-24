using Tapori.Domain;
using Xunit;

namespace Tapori.Tests;

public sealed class SchedulingTests
{
    private readonly DateTime now = new(2027, 1, 21, 12, 0, 0);
    private readonly Employee employee = new();
    private readonly Employee secondEmployee = new();
    private readonly Client client = new() { History = [new(new DateTime(2026, 1, 1))] };
    private readonly Client secondClient = new() { History = [new(new DateTime(2026, 1, 1))] };

    private Account Staff() => new() { EmployeeId = employee.Uid };

    private Booking NewBooking() => new(BookingMode.Create, null, null, client.Uid,
        [employee.Uid], new DateOnly(2027, 1, 22), new TimeOnly(10, 0), 60, "Care");

    private ScheduleChange Plan(Booking booking, Account? account = null, params Appointment[] records) =>
        Scheduling.Plan(booking, account ?? Staff(), now, 14, [client, secondClient],
            [employee, secondEmployee], records);

    [Theory]
    [InlineData(22, 19, 19, 23)]
    [InlineData(29, 26, 26, 30)]
    public void MonthlyRepeatKeepsOriginalAnchor(int january, int february, int march, int april)
    {
        var request = NewBooking() with
        {
            Date = new DateOnly(2027, 1, january),
            Repeats = 3,
            Unit = RepeatUnit.Month
        };
        var series = Plan(request).Items;
        Assert.Equal(new[] { january, february, march, april }, series.Select(a => a.Date.Day));
        Assert.All(series, a =>
        {
            Assert.Equal(series[0].Uid, a.SeriesId);
            Assert.Equal(DayOfWeek.Friday, a.Date.DayOfWeek);
            Assert.Equal(request.Time, a.Time);
        });
    }

    [Fact]
    public void EditsPreserveGapsAfterRootAndIntermediateDeletion()
    {
        var series = Plan(NewBooking() with { Repeats = 4 }).Items;
        var change = NewBooking() with
        {
            Mode = BookingMode.Edit,
            Source = series[1].Uid,
            Version = series[1].Version,
            Date = series[1].Date.AddDays(1),
            IncludeLater = true
        };
        var updated = Plan(change, Staff(), series[1], series[3], series[4]).Items;
        Assert.Equal(3, updated.Count);
        Assert.Equal(change.Date.AddDays(14), updated[1].Date);
        Assert.All(updated, a => Assert.Equal(series[0].Uid, a.SeriesId));
        Assert.All(updated, a => Assert.Equal(series[0].Pattern, a.Pattern));
    }

    [Fact]
    public void OtherEmployeeBookingForSameClientBlocksWholeSeries()
    {
        var other = Plan(NewBooking() with { Date = NewBooking().Date.AddDays(14) },
            new Account { EmployeeId = secondEmployee.Uid }).Items.Single();
        var result = Plan(NewBooking() with { Repeats = 2, Interval = 2 }, Staff(), other);
        Assert.False(result.CanSave);
        Assert.Equal(3, result.Items.Count);
        Assert.Same(other, result.Conflicts.Single());
        Assert.False(other.VisibleTo(Staff()));
        Assert.False(other.EditableBy(Staff()));
    }

    [Fact]
    public void PartialOverlapIsBlockedWhileAdjacentSlotsAreFree()
    {
        var other = Plan(NewBooking()).Items.Single();
        var next = NewBooking() with { ClientId = secondClient.Uid, Time = new TimeOnly(10, 59) };
        Assert.False(Plan(next, Staff(), other).CanSave);
        Assert.True(Plan(next with { Time = new TimeOnly(11, 0) }, Staff(), other).CanSave);
    }

    [Fact]
    public void SharedAppointmentCannotBeEditedOrCopiedByEmployee()
    {
        var shared = Plan(NewBooking() with { EmployeeIds = [employee.Uid, secondEmployee.Uid] },
            new Account { Roles = [Roles.Manager] }).Items.Single();
        foreach (var mode in new[] { BookingMode.Copy, BookingMode.Edit })
        {
            var attempt = NewBooking() with
            {
                Mode = mode, Source = shared.Uid, Version = shared.Version, Date = shared.Date.AddDays(1)
            };
            Assert.Equal("denied", Assert.Throws<RuleViolation>(() => Plan(attempt, Staff(), shared)).Message);
        }
    }

    [Fact]
    public void EmployeeCannotChangeClientEmployeesOrDescriptionDuringReschedule()
    {
        var appointment = Plan(NewBooking()).Items.Single();
        var request = NewBooking() with
        {
            Mode = BookingMode.Edit, Source = appointment.Uid, Version = appointment.Version,
            Time = new TimeOnly(15, 0), Text = "Different", ClientId = secondClient.Uid,
            EmployeeIds = [secondEmployee.Uid]
        };
        var updated = Plan(request, Staff(), appointment);
        Assert.True(updated.Rescheduled);
        Assert.Equal("Care", updated.Items[0].Text);
        Assert.Equal(client.Uid, updated.Items[0].ClientId);
        Assert.Equal(employee.Uid, updated.Items[0].EmployeeIds.Single());
    }

    [Fact]
    public void CopyGetsNewIdentityAndAutomaticStatus()
    {
        var source = Plan(NewBooking() with { Repeats = 1 }).Items.First();
        source.Status = Attendance.NoShow;
        var copy = Plan(NewBooking() with
        {
            Mode = BookingMode.Copy, Source = source.Uid, Version = source.Version,
            Date = source.Date.AddDays(1), ClientId = secondClient.Uid
        }, Staff(), source).Items.Single();
        Assert.NotEqual(source.Uid, copy.Uid);
        Assert.Null(copy.SeriesId);
        Assert.Null(copy.Status);
        Assert.Equal(source.ClientId, copy.ClientId);
    }

    [Fact]
    public void BackdatingAndLateReschedulingAreRestrictedToManagement()
    {
        var past = NewBooking() with { Date = DateOnly.FromDateTime(now.AddDays(-15)) };
        Assert.Equal("backdated", Assert.Throws<RuleViolation>(() => Plan(past)).Message);
        foreach (string role in new[] { Roles.Manager, Roles.Administrator })
        {
            var manager = new Account { Roles = [role] };
            var visit = Plan(past, manager).Items.Single();
            var edit = NewBooking() with { Mode = BookingMode.Edit, Source = visit.Uid, Version = visit.Version };
            Assert.Equal("tooOld", Assert.Throws<RuleViolation>(() => Plan(edit, Staff(), visit)).Message);
            Assert.True(Plan(edit, manager, visit).CanSave);
        }
    }

    [Fact]
    public void NoShowRequiresPassedStartAndCompletionUsesEnd()
    {
        var visit = Plan(NewBooking()).Items.Single();
        Assert.Equal("scheduled", visit.State(visit.Start().AddMinutes(59)));
        Assert.Equal("completed", visit.State(visit.End()));
        var edit = NewBooking() with
        {
            Mode = BookingMode.Edit, Source = visit.Uid, Version = visit.Version, NoShow = true
        };
        Assert.Equal("earlyNoShow", Assert.Throws<RuleViolation>(() => Plan(edit, Staff(), visit)).Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(90)]
    public void DurationMustBePositiveAndStayWithinDay(int minutes)
    {
        var value = NewBooking() with { Time = new TimeOnly(23, 0), Duration = minutes };
        Assert.Equal("invalidDuration", Assert.Throws<RuleViolation>(() => Plan(value)).Message);
    }

    [Fact]
    public void ScheduledDeactivationAndWithdrawalRespectHistory()
    {
        client.Deactivate(now, now.AddDays(1).Date);
        Assert.True(client.ActiveAt(now));
        Assert.Equal("inactiveClient", Assert.Throws<RuleViolation>(() => Plan(NewBooking())).Message);
        client.Withdraw(now);
        Assert.True(Plan(NewBooking()).CanSave);
        Assert.Single(client.History);
        client.Deactivate(now, now);
        client.Activate(now.AddDays(5));
        Assert.False(client.ActiveAt(now.AddDays(1)));
        Assert.Equal(2, client.History.Count);
    }
}
