using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tapori.Domain;
using Tapori.Models;
using Tapori.Services;

namespace Tapori.Areas.Management.Controllers;

public sealed class ClientsController(IClinicSession db, ClinicClock clock, Confirmation proof) : ManagementController
{
    [HttpGet]
    public IActionResult Create() => PersonEditor(new(new PersonForm(), true, []));

    [HttpGet]
    public async Task<IActionResult> Edit(Guid id) =>
        PersonEditor(new(PersonForm.From(await db.Require<Client>(id)), true, []));

    [HttpPost]
    public async Task<IActionResult> Save(PersonForm form)
    {
        CheckInput();
        var error = form.Validate(client: true);
        if (error is not null)
            return PersonEditor(new(form, true, [], error));

        string key = form.Key!.Trim();
        var duplicate = (await db.All<Client>()).FirstOrDefault(c =>
            c.Uid != form.Id && string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));
        if (duplicate is not null)
            return PersonEditor(new(form, true, [], "duplicateClient", duplicate.ActiveAt(clock.Now) ? null : duplicate));

        Client client;
        if (form.Id is Guid id)
        {
            client = await db.Require<Client>(id);
            CheckVersion(client, form.Version);
        }
        else
        {
            client = new Client();
            client.Activate(clock.Now);
            await db.Add(client);
        }
        client.Key = key;
        form.Apply(client);
        await db.Save();
        return Saved("Details", "Clients", new { area = "", id = client.Uid });
    }

    [HttpPost]
    public async Task<IActionResult> Reactivate(Guid id, Guid version)
    {
        var client = await db.Require<Client>(id, version);
        client.Activate(clock.Now);
        client.Touch();
        await db.Save();
        return Saved("Details", "Clients", new { area = "", id });
    }

    [HttpPost]
    public async Task<IActionResult> Withdraw(Guid id, Guid version)
    {
        var client = await db.Require<Client>(id, version);
        client.Withdraw(clock.Now);
        client.Touch();
        await db.Save();
        return Saved("Details", "Clients", new { area = "", id });
    }

    [HttpGet]
    public Task<IActionResult> Deactivate(Guid id, DateOnly? date) => Review(id, date, false);

    [HttpGet, Authorize(Roles = Roles.Administrator)]
    public Task<IActionResult> Delete(Guid id) => Review(id, null, true);

    [HttpPost, ActionName("Deactivate")]
    public Task<IActionResult> DeactivateConfirmed(Guid id, DateOnly? date, string? token) =>
        Review(id, date, false, token ?? "");

    [HttpPost, ActionName("Delete"), Authorize(Roles = Roles.Administrator)]
    public Task<IActionResult> DeleteConfirmed(Guid id, string? token) => Review(id, null, true, token ?? "");

    private async Task<IActionResult> Review(Guid id, DateOnly? date, bool permanent, string? token = null)
    {
        CheckInput();
        var client = await db.Require<Client>(id);
        var now = clock.Now;
        var today = DateOnly.FromDateTime(now);
        if (!permanent && (!client.ActiveAt(now) || client.PendingEnd(now).HasValue || date < today))
            throw new RuleViolation("invalidEnd");
        var cutoff = date is DateOnly day && day > today ? day.ToDateTime(TimeOnly.MinValue) : now;
        var affected = (await db.All<Appointment>()).Where(a => a.ClientId == id && (permanent || a.Start() >= cutoff))
            .OrderBy(a => a.Start()).ToArray();
        string operation = permanent ? "Delete" : "Deactivate";
        var records = affected.Cast<Entity>().Append(client);
        var input = new { id, date };
        if (token is null)
        {
            var signed = proof.Issue(Actor, operation, input, records);
            return Removal(new(permanent ? "Delete client" : "Deactivate client", client.FullName(), id,
                signed, affected, await DirectoryFor(db), operation, date?.ToString("yyyy-MM-dd")));
        }

        if (!proof.Matches(token, Actor, operation, input, records))
            throw new RuleViolation("changed");
        if (permanent)
            db.Remove(client);
        else
        {
            client.Deactivate(now, cutoff);
            client.Touch();
        }
        foreach (var visit in affected)
            db.Remove(visit);
        await db.Save();
        return Saved("Index", "Clients", new { area = "" });
    }
}
