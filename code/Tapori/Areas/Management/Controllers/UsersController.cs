using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using Tapori.Domain;
using Tapori.Models;
using Tapori.Services;

namespace Tapori.Areas.Management.Controllers;

public sealed class UsersController(IClinicSession db, IdentityServices identity, ClinicOptions options) : ManagementController
{
    [HttpGet]
    public async Task<IActionResult> Index(bool inactive = false)
    {
        var users = (await db.All<Account>()).Where(a => a.Active != inactive).OrderBy(a => a.Email).ToArray();
        return View(new AccountList(users, await db.All<Employee>(), inactive));
    }

    [HttpGet]
    public IActionResult Create() => View("Form", new UserPage(new UserForm { Language = options.DefaultLanguage }));

    private async Task<Account> Editable(Guid id)
    {
        var account = await db.Require<Account>(id);
        if (account.IsAdministrator() && !Actor.IsAdministrator())
            throw new RuleViolation("denied");
        return account;
    }

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id)
    {
        var user = await Editable(id);
        var form = new UserForm
        {
            Id = id, Version = user.Version, Email = user.Email, Manager = user.Roles.Contains(Roles.Manager),
            MustChange = user.MustChangePasswordOnNextLogin, Language = user.Language
        };
        return View("Form", new UserPage(form, user.IsAdministrator(),
            Active: user.Active, Verified: user.EmailConfirmedOn.HasValue,
            CanToggle: !user.IsAdministrator() && user.Uid != Actor.Uid));
    }

    [HttpPost]
    public async Task<IActionResult> Save(UserForm form)
    {
        CheckInput();
        if (form.Language is not ("en" or "es"))
            throw new RuleViolation("invalid");

        string email = form.Email?.Trim() ?? "";
        Account account;
        if (form.Id is Guid id)
        {
            account = await Editable(id);
            CheckVersion(account, form.Version);
            if (account.Email != email)
                throw new RuleViolation("immutableEmail");
            account.MustChangePasswordOnNextLogin = form.MustChange || account.EmailConfirmedOn is null;
            account.SecurityStamp = Guid.NewGuid();
            account.Touch();
        }
        else
        {
            if (!new EmailAddressAttribute().IsValid(email) || string.IsNullOrWhiteSpace(email))
                return View("Form", new UserPage(form, Error: "invalidEmail"));
            if (!string.Equals(email, form.ConfirmEmail?.Trim(), StringComparison.OrdinalIgnoreCase))
                return View("Form", new UserPage(form, Error: "emailMismatch"));
            if ((await db.All<Account>()).Any(a => a.Email.Equals(email, StringComparison.OrdinalIgnoreCase)))
                return View("Form", new UserPage(form, Error: "duplicateUser"));
            account = new Account { Email = email, MustChangePasswordOnNextLogin = true };
            await db.Add(account);
        }

        if (!account.IsAdministrator())
            account.Roles = form.Manager ? [Roles.User, Roles.Manager] : [Roles.User];
        account.Language = form.Language;
        await db.Save();
        if (account.Uid == Actor.Uid)
            await IdentityServices.IssueCookie(HttpContext, account);
        return Saved(nameof(Index), values: new { inactive = !account.Active });
    }

    [HttpPost]
    public async Task<IActionResult> Toggle(Guid id, Guid version)
    {
        var account = await Editable(id);
        CheckVersion(account, version);
        if (account.IsAdministrator() || account.Uid == Actor.Uid)
            return Forbid();
        if (!account.Active && account.EmployeeId is Guid employeeId &&
            !(await db.Require<Employee>(employeeId)).Active)
            throw new RuleViolation("inactiveEmployee");
        account.SetActive(!account.Active);
        account.Touch();
        await db.Save();
        return Saved(nameof(Index), values: new { inactive = !account.Active });
    }

    [HttpPost]
    public async Task<IActionResult> SendVerification(Guid id)
    {
        var account = await Editable(id);
        await identity.SendLink(account.Email, true, "account/verify");
        TempData["Notice"] = "Verification email sent";
        return RedirectToAction(nameof(Index));
    }
}
