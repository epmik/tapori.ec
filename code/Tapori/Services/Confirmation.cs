using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Tapori.Domain;

namespace Tapori.Services;

// Bind the confirmation to the user, operation, form values and version of
// each affected record. A changed scope requires a new preview.
public sealed class Confirmation(IDataProtectionProvider provider)
{
    private readonly ITimeLimitedDataProtector protector =
        provider.CreateProtector("Tapori.Confirmation.v1").ToTimeLimitedDataProtector();

    public string Issue(Account actor, string operation, object values, IEnumerable<Entity> affected)
    {
        return protector.Protect(Payload(actor, operation, values, affected), TimeSpan.FromMinutes(15));
    }

    public bool Matches(string? token, Account actor, string operation, object values, IEnumerable<Entity> affected)
    {
        if (string.IsNullOrEmpty(token))
            return false;
        try
        {
            return protector.Unprotect(token) == Payload(actor, operation, values, affected);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static string Payload(Account actor, string operation, object values, IEnumerable<Entity> affected)
    {
        var records = affected.OrderBy(record => record.Uid).Select(record => new { record.Uid, record.Version });
        return JsonSerializer.Serialize(new { actor.Uid, actor.SecurityStamp, operation, values, records });
    }
}
