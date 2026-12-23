using Microsoft.AspNetCore.Mvc;
using Tapori.Domain;
using Tapori.Services;

namespace Tapori.Controllers;

public abstract class ClinicController : Controller
{
    protected Account Actor => HttpContext.Items[IdentityServices.Current] as Account
        ?? throw new RuleViolation("denied");

    protected void CheckInput()
    {
        if (!ModelState.IsValid)
            throw new RuleViolation("invalid");
    }

    protected IActionResult Saved(string action, string? controller = null, object? values = null)
    {
        TempData["Notice"] = "Saved";
        return RedirectToAction(action, controller, values);
    }
}
