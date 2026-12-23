using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tapori.Controllers;
using Tapori.Domain;
using Tapori.Models;
using Tapori.Services;

namespace Tapori.Areas.Management.Controllers;

[Area("Management"), Authorize(Roles = Roles.Management)]
public abstract class ManagementController : ClinicController
{
    protected static async Task<DirectoryData> DirectoryFor(IClinicSession db) =>
        new(await db.All<Client>(), await db.All<Employee>());

    protected static void CheckVersion(Entity item, Guid? version)
    {
        if (item.Version != version)
            throw new RuleViolation("changed");
    }

    protected IActionResult Removal(RemovalPage page) => View("~/Views/Shared/Removal.cshtml", page);
    protected IActionResult PersonEditor(PersonPage page) => View("~/Views/Shared/PersonForm.cshtml", page);
}
