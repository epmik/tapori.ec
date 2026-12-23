using Microsoft.AspNetCore.Mvc;
using Tapori.Domain;
using Tapori.Services;

namespace Tapori.Areas.Management.Controllers;

public sealed class AppointmentsController(IClinicSession db, AppointmentService schedule, Confirmation proof)
    : ManagementController
{
    [HttpGet]
    public async Task<IActionResult> Delete(Guid id, bool series = false)
    {
        var current = await db.Require<Appointment>(id);
        var affected = await schedule.DeletionScope(id, series);
        var token = proof.Issue(Actor, "deleteVisits", new { id, series }, affected);
        var directory = await DirectoryFor(db);
        return Removal(new("Delete appointment", directory.Name(current.ClientId), id, token,
            affected, directory, "Delete", Series: series, IsSeries: current.SeriesId.HasValue));
    }

    [HttpPost, ActionName("Delete")]
    public async Task<IActionResult> DeleteConfirmed(Guid id, bool series, string? token)
    {
        var affected = await schedule.DeletionScope(id, series);
        if (affected.Length == 0 || !proof.Matches(token, Actor, "deleteVisits", new { id, series }, affected))
            throw new RuleViolation("changed");

        foreach (var visit in affected)
            db.Remove(visit);
        await db.Save();
        return Saved("Index", "Appointments", new { area = "" });
    }
}
