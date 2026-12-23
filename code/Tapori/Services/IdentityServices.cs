using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Tapori.Domain;

namespace Tapori.Services;

public sealed class IdentityServices(
    IClinicSession db, IPasswordHasher<Account> hasher, ClinicClock clock,
    IDataProtectionProvider protection, IConfiguration settings, ClinicOptions options, ClinicMail mail)
{
    public const string Current = "Tapori.Account";

    public async Task EnsureAdministrator()
    {
        string address = settings["Bootstrap:Email"] ?? throw new InvalidOperationException("Set Bootstrap:Email.");
        var users = await db.All<Account>();
        if (users.Any(u => u.IsAdministrator()))
            return;
        if (Find(users, address) is not null)
            throw new InvalidOperationException("An account already uses the configured administrator address.");
        string password = settings["Bootstrap:Password"] ?? "";
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Set Bootstrap:Password for first use.");
        var admin = new Account
        {
            Email = address.Trim(),
            Roles = [Roles.Administrator],
            Language = options.DefaultLanguage,
            EmailConfirmedOn = clock.UtcNow,
            MustChangePasswordOnNextLogin = false
        };
        admin.PasswordHash = hasher.HashPassword(admin, password);
        await db.Add(admin);
        await db.Save();
    }

    private static Account? Find(IEnumerable<Account> users, string email) =>
        users.SingleOrDefault(u => u.Email.Equals(email.Trim(), StringComparison.OrdinalIgnoreCase));

    public async Task<Account?> Login(string email, string password)
    {
        var user = Find(await db.All<Account>(), email);
        var now = clock.UtcNow;
        if (user is null || !user.Active || !user.EmailConfirmedOn.HasValue || user.LockedUntil > now)
            return null;

        var result = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (result == PasswordVerificationResult.Failed)
        {
            bool alert = user.RecordFailure(now);
            if (!user.Active)
                user.Touch();
            await db.Save(structural: false);
            if (alert)
                await mail.SecurityAlert(user.Email);
            return null;
        }
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
            user.PasswordHash = hasher.HashPassword(user, password);
        user.ClearLockout();
        user.LastLoginDateTime = now;
        user.LoginCount++;
        await db.Save(structural: false);
        return user;
    }

    public static async Task IssueCookie(HttpContext context, Account user)
    {
        var identity = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Uid.ToString("N")));
        identity.AddClaim(new Claim(ClaimTypes.Name, user.Email));
        identity.AddClaim(new Claim("stamp", user.SecurityStamp.ToString("N")));
        foreach (var role in user.Roles)
            identity.AddClaim(new Claim(ClaimTypes.Role, role));
        context.Items[Current] = user;
        await context.SignInAsync(new ClaimsPrincipal(identity));
    }

    public static async Task CheckCookie(CookieValidatePrincipalContext context)
    {
        var principal = context.Principal;
        var db = context.HttpContext.RequestServices.GetRequiredService<IClinicSession>();
        if (Guid.TryParse(principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            var account = await db.Get<Account>(id);
            if (account is { Active: true, EmailConfirmedOn: not null } &&
                account.SecurityStamp.ToString("N") == principal!.FindFirstValue("stamp"))
            {
                context.HttpContext.Items[Current] = account;
                return;
            }
        }
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync();
    }

    private ITimeLimitedDataProtector Protector(bool verify) =>
        protection.CreateProtector("Tapori.AccountLink.v1", verify ? "verify" : "recover")
            .ToTimeLimitedDataProtector();

    public async Task SendLink(string email, bool verify, string linkPath)
    {
        var account = Find(await db.All<Account>(), email);
        if (account is null || !account.Active || account.EmailConfirmedOn.HasValue == verify)
            return;

        string token = Protector(verify).Protect(
            $"{account.Uid:N}/{account.SecurityStamp:N}", TimeSpan.FromHours(1));
        await mail.AccountLink(account, verify, linkPath, token);
    }

    public async Task<Account> ResolveLink(string? token, bool verify)
    {
        if (string.IsNullOrWhiteSpace(token))
            throw new RuleViolation("expired");
        try
        {
            string[] parts = Protector(verify).Unprotect(token).Split('/');
            if (parts.Length == 2 && Guid.TryParseExact(parts[0], "N", out var id))
            {
                var user = await db.Get<Account>(id);
                if (user is { Active: true } && user.SecurityStamp.ToString("N") == parts[1] &&
                    user.EmailConfirmedOn.HasValue != verify)
                    return user;
            }
        }
        catch (CryptographicException)
        {
            // Missing, expired and invalid links receive the same response.
        }
        throw new RuleViolation("expired");
    }

    public async Task SetPassword(Account user, string password, string confirmation, string? current = null)
    {
        if (current is not null &&
            hasher.VerifyHashedPassword(user, user.PasswordHash, current) == PasswordVerificationResult.Failed)
            throw new RuleViolation("invalidLogin");
        if (password.Length < 12 || !password.Any(char.IsUpper) || !password.Any(char.IsDigit) ||
            !password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c)))
            throw new RuleViolation("passwordRules");
        if (!string.Equals(password, confirmation, StringComparison.Ordinal))
            throw new RuleViolation("mismatch");
        if (user.PasswordHash.Length != 0 &&
            hasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed)
            throw new RuleViolation("samePassword");

        user.PasswordHash = hasher.HashPassword(user, password);
        user.MustChangePasswordOnNextLogin = false;
        user.EmailConfirmedOn ??= clock.UtcNow;
        user.SecurityStamp = Guid.NewGuid();
        user.ClearLockout();
        user.Touch();
        await db.Save(structural: false);
    }
}
