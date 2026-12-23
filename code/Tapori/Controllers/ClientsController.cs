using Microsoft.AspNetCore.Mvc;
using Tapori.Domain;
using Tapori.Models;
using Tapori.Services;

namespace Tapori.Controllers;

public sealed class ClientsController(IClinicSession db, ClinicClock clock) : ClinicController
{
    [HttpGet]
    public async Task<IActionResult> Index(string? search, bool history = false, int page = 1)
    {
        var now = clock.Now;
        var list = (await db.All<Client>())
            .Where(client => client.ActiveAt(now) != history)
            .Where(client => string.IsNullOrWhiteSpace(search) ||
                client.FullName().Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase) ||
                client.Email.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(client => client.LastName).ThenBy(client => client.FirstName).ToArray();
        const int size = 20;
        int pages = Math.Max(1, (list.Length + size - 1) / size);
        page = Math.Clamp(page, 1, pages);
        return View(new ClientList(list.Skip((page - 1) * size).Take(size).ToArray(), search, history, page, pages));
    }

    [HttpGet]
    public async Task<IActionResult> Details(Guid id)
    {
        var client = await db.Require<Client>(id);
        var visits = (await db.All<Appointment>()).Where(a => a.ClientId == id && a.VisibleTo(Actor))
            .OrderByDescending(a => a.Start()).ToArray();
        return View(new ClientPage(client, visits, new DirectoryData([client], await db.All<Employee>())));
    }
}
