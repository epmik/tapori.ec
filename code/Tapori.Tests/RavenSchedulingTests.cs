using System.Globalization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Raven.Client.Documents;
using Raven.Client.ServerWide;
using Raven.Client.ServerWide.Operations;
using Tapori.Controllers;
using Tapori.Domain;
using Tapori.Models;
using Tapori.Services;
using Xunit;

namespace Tapori.Tests;

public sealed class RavenFactAttribute : FactAttribute
{
    public RavenFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TAPORI_TEST_RAVEN_URL")))
            Skip = "Set TAPORI_TEST_RAVEN_URL to a local RavenDB server to run integration tests.";
    }
}

public sealed class RavenSchedulingTests
{
    private static async Task WithDatabase(Func<IDocumentStore, Task> test)
    {
        var url = new Uri(Environment.GetEnvironmentVariable("TAPORI_TEST_RAVEN_URL")!);
        Assert.True(url.IsLoopback);
        var name = $"tapori-test-{Guid.NewGuid():N}";
        using var store = new DocumentStore { Urls = [url.AbsoluteUri], Database = name }.Initialize();
        await store.Maintenance.Server.SendAsync(new CreateDatabaseOperation(
            new DatabaseRecord(name) { Settings = { ["RunInMemory"] = "true" } }));
        try
        {
            await test(store);
        }
        finally
        {
            await store.Maintenance.Server.SendAsync(new DeleteDatabasesOperation(name, hardDelete: true));
        }
    }

    private readonly ClinicOptions options = new();
    private readonly Account manager = new() { Roles = [Roles.Manager] };

    private sealed class TestTime : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
    }

    private ClinicClock Clock => new(new TestTime(), options);
    private AppointmentService Service(ClinicSession db) => new(db, Clock, options);

    private static async Task<Booking> Seed(IDocumentStore store)
    {
        using var db = new ClinicSession(store);
        var client = new Client { Key = "test" };
        client.Activate(new DateTime(2026, 1, 1));
        var employee = new Employee();
        await db.Add(client);
        await db.Add(employee);
        await db.Save();
        return new Booking(BookingMode.Create, null, null, client.Uid, [employee.Uid],
            new DateOnly(2027, 1, 29), new TimeOnly(10, 30), 60, "Consulta", 3, 1, RepeatUnit.Month);
    }

    [RavenFact]
    public Task ConcurrentBookingsCommitOnlyOneCompleteSeries() => WithDatabase(async store =>
    {
        var booking = await Seed(store);
        using var first = new ClinicSession(store);
        using var second = new ClinicSession(store);
        var a = Service(first);
        var b = Service(second);
        // Both requests must see the vacant slot before either can write.
        var left = await a.Plan(booking, manager);
        var right = await b.Plan(booking, manager);
        Assert.True(left.CanSave && right.CanSave);
        var results = await Task.WhenAll(
            Record.ExceptionAsync(() => a.Save(booking, manager, left)),
            Record.ExceptionAsync(() => b.Save(booking, manager, right)));
        Assert.Single(results, error => error is null);
        Assert.Equal("changed", Assert.IsType<RuleViolation>(Assert.Single(results, error => error != null)).Message);

        using var check = new ClinicSession(store);
        var saved = (await check.All<Appointment>()).OrderBy(x => x.Occurrence).ToArray();
        Assert.Equal(4, saved.Length);
        Assert.All(saved, x =>
        {
            Assert.Equal(saved[0].Uid, x.SeriesId);
            Assert.Equal(x.Date, x.Pattern!.At(x.Occurrence));
            Assert.Equal(booking.Time, x.Time);
        });
        Assert.Equal(4, (await Service(check).Plan(booking, manager)).Conflicts.Count);
    });

    [RavenFact]
    public Task ConflictOutsideEmployeeCalendarIsReportedInBothLanguages() => WithDatabase(async store =>
    {
        var booking = await Seed(store);
        var employee = new Employee();
        using (var seed = new ClinicSession(store))
        {
            await seed.Add(employee);
            var service = Service(seed);
            await service.Save(booking, manager, await service.Plan(booking, manager));
        }

        using var db = new ClinicSession(store);
        var controller = new AppointmentsController(db, Service(db), Clock,
            options, new Confirmation(new EphemeralDataProtectionProvider()),
            new ClinicMail(new ConfigurationBuilder().Build(), NullLogger<ClinicMail>.Instance))
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        var actor = new Account { EmployeeId = employee.Uid };
        controller.HttpContext.Items[IdentityServices.Current] = actor;
        async Task<Appointment[]> Calendar()
        {
            var result = Assert.IsType<ViewResult>(await controller.Calendar("2027-01", null, null, null));
            return Assert.IsType<SchedulePage>(result.Model).Items;
        }
        Assert.Empty(await Calendar());
        async Task<Appointment> CheckWarning(string culture, string expected)
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var result = await controller.Save(new BookingForm
            {
                ClientId = booking.ClientId, Date = booking.Date, Time = booking.Time, Duration = booking.Duration
            });
            var page = Assert.IsType<BookingPage>(Assert.IsType<ViewResult>(result).Model);
            Assert.Equal("conflict", page.Error);
            Assert.StartsWith(expected, new Words()[page.Error!]);
            return Assert.Single(page.Preview!.Conflicts);
        }
        var conflict = await CheckWarning("en-US", "These appointments overlap.");
        Assert.Equal(conflict.Uid, (await CheckWarning("es-EC", "Estas citas se superponen.")).Uid);
        Assert.False(conflict.EditableBy(actor));
        Assert.IsType<ForbidResult>(await controller.Edit(conflict.Uid));
        controller.HttpContext.Items[IdentityServices.Current] = manager;
        Assert.Equal(conflict.Uid, Assert.Single(await Calendar()).Uid);
        Assert.IsType<ViewResult>(await controller.Edit(conflict.Uid));
    });

    [RavenFact]
    public Task StaleEditCannotOverwriteScheduleAfterRootDeletion() => WithDatabase(async store =>
    {
        var booking = await Seed(store);
        using (var db = new ClinicSession(store))
        {
            var service = Service(db);
            await service.Save(booking, manager, await service.Plan(booking, manager));
        }
        using var editor = new ClinicSession(store);
        var series = (await editor.All<Appointment>()).OrderBy(x => x.Occurrence).ToArray();
        editor.Remove(series[0]);
        await editor.Save();
        var edit = booking with
        {
            Mode = BookingMode.Edit, Source = series[1].Uid, Version = series[1].Version,
            Time = new TimeOnly(13, 0), IncludeLater = true
        };
        using var stale = new ClinicSession(store);
        var old = Service(stale);
        var preview = await old.Plan(edit, manager);
        using (var fresh = new ClinicSession(store))
        {
            var current = Service(fresh);
            var revised = edit with { Date = new DateOnly(2027, 2, 22), Time = new TimeOnly(14, 0) };
            await current.Save(revised, manager, await current.Plan(revised, manager));
        }
        var error = await Assert.ThrowsAsync<RuleViolation>(() => old.Save(edit, manager, preview));
        Assert.Equal("changed", error.Message);
        using var check = new ClinicSession(store);
        var remaining = await check.All<Appointment>();
        Assert.Equal(3, remaining.Length);
        Assert.All(remaining, x =>
        {
            Assert.Equal(series[0].Uid, x.SeriesId);
            Assert.Equal(booking.Date, x.Pattern!.Anchor);
            Assert.Equal(new DateOnly(2027, x.Occurrence + 1, x.Occurrence == 3 ? 19 : 22), x.Date);
            Assert.Equal(series[x.Occurrence].Uid, x.Uid);
            Assert.NotEqual(series[x.Occurrence].Version, x.Version);
            Assert.Equal(new TimeOnly(14, 0), x.Time);
        });
    });
}
