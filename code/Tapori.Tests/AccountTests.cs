using Tapori.Domain;
using Xunit;

namespace Tapori.Tests;

public sealed class AccountTests
{
    [Theory]
    [InlineData(Roles.User, false)]
    [InlineData(Roles.Manager, false)]
    [InlineData(Roles.Administrator, true)]
    public void TwentyFailuresDisableNonAdministratorsAndTriggerOneAlert(string role, bool remainsActive)
    {
        var user = new Account { Roles = [role] };
        DateTimeOffset start = DateTimeOffset.UtcNow;
        for (int i = 0; i < 20; i++)
        {
            bool alert = user.RecordFailure(start.AddMinutes(6 * i));
            Assert.Equal(i == 19, alert);
        }
        Assert.Equal(remainsActive, user.Active);
    }

    [Fact]
    public void LockoutLastsFiveMinutesAndOldFailuresExpire()
    {
        var user = new Account();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        user.RecordFailure(now);
        user.RecordFailure(now);
        user.RecordFailure(now);
        Assert.Equal(now.AddMinutes(5), user.LockedUntil);
        user.RecordFailure(now.AddDays(1));
        Assert.Single(user.InvalidLogins);
    }

    [Fact]
    public void OnlyManagementCanAccessTheClinicWithoutAnEmployeeLink()
    {
        Assert.False(new Account().HasAccess());
        Assert.True(new Account { EmployeeId = Guid.NewGuid() }.HasAccess());
        Assert.True(new Account { Roles = [Roles.Manager] }.HasAccess());
        Assert.True(new Account { Roles = [Roles.Administrator] }.HasAccess());
    }
}
