using Tapori.Domain;

namespace Tapori.Models;

public sealed class DirectoryData(Client[] clients, Employee[] employees)
{
    private readonly Dictionary<Guid, Client> clientsById = clients.ToDictionary(c => c.Uid);
    private readonly Dictionary<Guid, Employee> employeesById = employees.ToDictionary(e => e.Uid);
    public Client[] Clients { get; } = clients.OrderBy(c => c.FullName()).ToArray();
    public Employee[] Employees { get; } = employees.OrderBy(e => e.FullName()).ToArray();
    public string Name(Guid id) => clientsById.GetValueOrDefault(id)?.FullName() ?? "—";
    public string Staff(Appointment item) => string.Join(", ",
        item.EmployeeIds.Select(id => employeesById.GetValueOrDefault(id)?.FullName() ?? "—"));
}

public sealed record SchedulePage(
    Appointment[] Items, DirectoryData Directory, bool History, string? Search,
    DateOnly? From, DateOnly? To, int Page, int Pages, DateOnly Month);

public sealed class BookingForm
{
    public BookingMode Mode { get; set; }
    public Guid? Source { get; set; }
    public Guid? Version { get; set; }
    public Guid ClientId { get; set; }
    public Guid[] EmployeeIds { get; set; } = [];
    public DateOnly Date { get; set; }
    public TimeOnly Time { get; set; }
    public int Duration { get; set; }
    public string? Text { get; set; }
    public int Repeats { get; set; }
    public int Interval { get; set; } = 1;
    public RepeatUnit Unit { get; set; }
    public bool IncludeLater { get; set; }
    public bool NoShow { get; set; }
    public string? Confirmation { get; set; }

    public Booking ToBooking() => new(Mode, Source, Version, ClientId, EmployeeIds, Date, Time,
        Duration, Text ?? "", Repeats, Interval, Unit, IncludeLater, NoShow);
}

public sealed record BookingPage(BookingForm Form, DirectoryData Directory, Appointment? Source,
    ScheduleChange? Preview = null, string? Error = null);

public sealed record RemovalPage(string Title, string Label, Guid Id, string Confirmation,
    Appointment[] Affected, DirectoryData Directory, string Operation, string? Date = null,
    bool Series = false, bool IsSeries = false, bool DisableAccount = false);
