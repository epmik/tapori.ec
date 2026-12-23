namespace Tapori.Domain;

public sealed class ClinicOptions
{
    public string DefaultLanguage { get; init; } = "en";
    public string TimeZone { get; init; } = "America/Guayaquil";
    public int DefaultDurationMinutes { get; init; } = 60;
    public int RescheduleDays { get; init; } = 14;
    public int InactivityMinutes { get; init; } = 5;
}

public sealed class ClinicClock(TimeProvider time, ClinicOptions options)
{
    private readonly TimeZoneInfo zone = TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone);

    public DateTimeOffset UtcNow => time.GetUtcNow();
    public DateTime Now => TimeZoneInfo.ConvertTime(UtcNow, zone).DateTime;
    public DateOnly Today => DateOnly.FromDateTime(Now);
}
