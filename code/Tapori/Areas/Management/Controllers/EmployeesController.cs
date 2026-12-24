using Microsoft.AspNetCore.Mvc;
using Tapori.Domain;
using Tapori.Models;
using Tapori.Services;

namespace Tapori.Areas.Management.Controllers;

public sealed class EmployeesController(IClinicSession db, ClinicClock clock, Confirmation proof) : ManagementController
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, bool history = false)
    {
        var staff = (await db.All<Employee>())
            .Where(e => e.Active != history)
            .Where(e => string.IsNullOrWhiteSpace(search) ||
                e.FullName().Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase) ||
                e.Email.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.LastName).ThenBy(e => e.FirstName).ToArray();
        return View(new EmployeeList(staff, await db.All<Account>(), search, history));
    }

    private async Task<Account[]> AvailableAccounts(Guid? employeeId) =>
        (await db.All<Account>()).Where(a => !a.IsAdministrator() &&
            (a.EmployeeId is null || a.EmployeeId == employeeId)).OrderBy(a => a.Email).ToArray();

    [HttpGet]
    public async Task<IActionResult> Create() =>
        PersonEditor(new(new PersonForm(), false, await AvailableAccounts(null)));

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id)
    {
        var employee = await db.Require<Employee>(id);
        var form = PersonForm.From(employee);
        var accounts = await AvailableAccounts(id);
        form.AccountId = accounts.SingleOrDefault(a => a.EmployeeId == id)?.Uid;
        return PersonEditor(new(form, false, accounts, CanDeactivate: employee.Active));
    }

    [HttpPost]
    public async Task<IActionResult> Save(PersonForm form)
    {
        CheckInput();
        var accounts = await AvailableAccounts(form.Id);
        var selected = accounts.SingleOrDefault(a => a.Uid == form.AccountId);
        if (form.AccountId.HasValue && selected is null)
            throw new RuleViolation("changed");
        var error = form.Validate(client: false);
        if (error is not null)
            return PersonEditor(new(form, false, accounts, error, CanDeactivate:
                form.Id is Guid employeeId && (await db.Require<Employee>(employeeId)).Active));

        Employee person;
        if (form.Id is Guid id)
        {
            person = await db.Require<Employee>(id);
            CheckVersion(person, form.Version);
            var prior = accounts.SingleOrDefault(a => a.EmployeeId == id);
            if (!person.Active && prior != selected)
                throw new RuleViolation("inactiveEmployee");
            if (prior is not null && prior != selected)
                Link(prior, null);
        }
        else
        {
            person = new Employee();
            await db.Add(person);
        }

        form.Apply(person);
        if (selected is not null && selected.EmployeeId != person.Uid)
            Link(selected, person.Uid);
        await db.Save();
        return Saved(nameof(Index), values: new { history = !person.Active });
    }

    private static void Link(Account account, Guid? id)
    {
        account.EmployeeId = id;
        account.SecurityStamp = Guid.NewGuid();
        account.Touch();
    }

    [HttpGet]
    public Task<IActionResult> Deactivate(Guid id) => Review(id, null);

    [HttpPost, ActionName("Deactivate")]
    public Task<IActionResult> DeactivateConfirmed(Guid id, string? token) => Review(id, token ?? "");

    private async Task<IActionResult> Review(Guid id, string? token)
    {
        var employee = await db.Require<Employee>(id);
        if (!employee.Active)
            throw new RuleViolation("changed");
        var account = (await db.All<Account>()).SingleOrDefault(a => a.EmployeeId == id);
        if (account?.IsAdministrator() == true)
            return Forbid();
        var now = clock.Now;
        var affected = (await db.All<Appointment>()).Where(a => a.EmployeeIds.Contains(id) && a.Start() > now)
            .OrderBy(a => a.Start()).ToArray();
        IEnumerable<Entity> records = affected.Cast<Entity>().Append(employee);
        if (account is not null)
            records = records.Append(account);
        if (token is null)
        {
            var signed = proof.Issue(Actor, "deactivateEmployee", id, records);
            return Removal(new("Deactivate employee", employee.FullName(), id, signed, affected,
                await DirectoryFor(db), "Deactivate", DisableAccount: account is not null));
        }
        if (!proof.Matches(token, Actor, "deactivateEmployee", id, records))
            throw new RuleViolation("changed");

        foreach (var visit in affected)
        {
            if (visit.EmployeeIds.Length == 1)
                db.Remove(visit);
            else
            {
                visit.EmployeeIds = visit.EmployeeIds.Where(e => e != id).ToArray();
                visit.Touch();
            }
        }
        employee.Active = false;
        employee.Touch();
        if (account is not null)
        {
            account.SetActive(false);
            account.Touch();
        }
        await db.Save();
        return Saved(nameof(Index));
    }
}
