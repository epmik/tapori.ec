namespace Tapori.Domain;

public abstract class Entity
{
    public Guid Uid { get; set; } = Guid.NewGuid();
    public Guid Version { get; set; } = Guid.NewGuid();
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UtcNow;
    public void Touch() => Version = Guid.NewGuid();
}

public abstract class Person : Entity
{
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Gender { get; set; } = "";
    public string Email { get; set; } = "";

    public string FullName() => $"{FirstName} {LastName}".Trim();
}

public sealed record ActivePeriod(DateTime Start, DateTime? End = null)
{
    public bool Includes(DateTime time) => time >= Start && (!End.HasValue || time < End);
}

public sealed class Client : Person
{
    public string Key { get; set; } = "";
    public List<ActivePeriod> History { get; set; } = [];

    public bool ActiveAt(DateTime time) => History.Any(period => period.Includes(time));

    public DateTime? PendingEnd(DateTime now) =>
        History.LastOrDefault(period => period.Includes(now))?.End;

    public void Activate(DateTime now)
    {
        if (ActiveAt(now))
            throw new RuleViolation("alreadyActive");
        History.Add(new ActivePeriod(History.Count == 0 ? now.Date : now));
    }

    public void Deactivate(DateTime now, DateTime cutoff)
    {
        if (!ActiveAt(now) || PendingEnd(now).HasValue || cutoff < now)
            throw new RuleViolation("invalidEnd");
        History[^1] = History[^1] with { End = cutoff };
    }

    public void Withdraw(DateTime now)
    {
        if (!PendingEnd(now).HasValue)
            throw new RuleViolation("noPendingEnd");
        History[^1] = History[^1] with { End = null };
    }
}

public sealed class Employee : Person
{
    public bool Active { get; set; } = true;
}

public static class Roles
{
    public const string Administrator = "Administrator";
    public const string Manager = "Manager";
    public const string User = "User";
    public const string Management = Administrator + "," + Manager;
}

public sealed class Account : Entity
{
    public string Email { get; set; } = "";
    public bool Active { get; set; } = true;
    public List<string> Roles { get; set; } = [Domain.Roles.User];
    public Guid? EmployeeId { get; set; }
    public string Language { get; set; } = "en";
    public string PasswordHash { get; set; } = "";
    public DateTimeOffset? EmailConfirmedOn { get; set; }
    public bool MustChangePasswordOnNextLogin { get; set; } = true;
    public int LoginCount { get; set; }
    public DateTimeOffset? LastLoginDateTime { get; set; }
    public Guid SecurityStamp { get; set; } = Guid.NewGuid();
    public List<DateTimeOffset> InvalidLogins { get; set; } = [];
    public int ConsecutiveFailures { get; set; }
    public DateTimeOffset? LockedUntil { get; set; }
    public DateTimeOffset? LastAlert { get; set; }

    public bool IsAdministrator() => Roles.Contains(Domain.Roles.Administrator);
    public bool Manages() => IsAdministrator() || Roles.Contains(Domain.Roles.Manager);
    public bool HasAccess() => Manages() || EmployeeId.HasValue;

    public void SetActive(bool active)
    {
        Active = active;
        SecurityStamp = Guid.NewGuid();
        if (active)
        {
            InvalidLogins.Clear();
            ClearLockout();
            LastAlert = null;
        }
    }

    public bool RecordFailure(DateTimeOffset now)
    {
        InvalidLogins.RemoveAll(time => time <= now.AddDays(-1));
        InvalidLogins.Add(now);
        if (++ConsecutiveFailures >= 3)
        {
            LockedUntil = now.AddMinutes(5);
            ConsecutiveFailures = 0;
        }

        if (InvalidLogins.Count < 20)
            return false;
        if (!IsAdministrator())
            SetActive(false);
        if (LastAlert > now.AddDays(-1))
            return false;
        LastAlert = now;
        return true;
    }

    public void ClearLockout()
    {
        LockedUntil = null;
        ConsecutiveFailures = 0;
    }
}

public sealed class RuleViolation(string code) : Exception(code);
