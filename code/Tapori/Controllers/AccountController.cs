using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Tapori.Domain;
using Tapori.Services;

namespace Tapori.Controllers;

public sealed record AccessPage(string Mode, string? Message = null, string? Email = null, string? Token = null);

public sealed class AccountController(IdentityServices identity, IClinicSession db) : ClinicController
{
    [HttpGet, AllowAnonymous]
    public IActionResult Login() => User.Identity?.IsAuthenticated == true
        ? RedirectToAction("Index", "Appointments")
        : View("Access", new AccessPage("login"));

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> Login(string? email, string? password)
    {
        var account = await identity.Login(email ?? "", password ?? "");
        if (account is null)
            return View("Access", new AccessPage("login", "invalidLogin", email));

        await IdentityServices.IssueCookie(HttpContext, account);
        if (!account.HasAccess())
            return RedirectToAction(nameof(Denied));
        if (account.MustChangePasswordOnNextLogin)
            return RedirectToAction(nameof(Change));
        return RedirectToAction("Index", "Appointments");
    }

    [HttpPost]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync();
        return RedirectToAction(nameof(Login));
    }

    [HttpGet, AllowAnonymous]
    public IActionResult Help(bool verify = false) =>
        View("Access", new AccessPage(verify ? "verify" : "recover"));

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> Help(string? email, bool verify = false)
    {
        await identity.SendLink(email ?? "", verify, verify ? "account/verify" : "account/reset");
        return View("Access", new AccessPage("sent"));
    }

    [HttpGet, AllowAnonymous]
    public Task<IActionResult> Verify(string? token) => LinkPage(true, token);

    [HttpGet, AllowAnonymous]
    public Task<IActionResult> Reset(string? token) => LinkPage(false, token);

    private async Task<IActionResult> LinkPage(bool verify, string? token)
    {
        var user = await identity.ResolveLink(token, verify);
        return View("Access", new AccessPage(verify ? "activate" : "reset", Email: user.Email, Token: token));
    }

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> SetPassword(string? token, bool verify, string? password, string? confirmation)
    {
        var account = await identity.ResolveLink(token, verify);
        try
        {
            await identity.SetPassword(account, password ?? "", confirmation ?? "");
        }
        catch (RuleViolation ex)
        {
            return View("Access", new AccessPage(verify ? "activate" : "reset", ex.Message, account.Email, token));
        }
        await HttpContext.SignOutAsync();
        TempData["Notice"] = "Password saved";
        return RedirectToAction(nameof(Login));
    }

    [HttpGet]
    public IActionResult Change() => View("Access", new AccessPage("change"));

    [HttpPost]
    public async Task<IActionResult> Change(string? current, string? password, string? confirmation)
    {
        try
        {
            await identity.SetPassword(Actor, password ?? "", confirmation ?? "", current ?? "");
        }
        catch (RuleViolation ex)
        {
            return View("Access", new AccessPage("change", ex.Message));
        }
        await IdentityServices.IssueCookie(HttpContext, Actor);
        return Saved("Index", "Appointments");
    }

    [HttpPost, AllowAnonymous]
    public async Task<IActionResult> Language(string language, string? returnUrl)
    {
        if (language is not ("en" or "es"))
            return BadRequest();

        if (HttpContext.Items[IdentityServices.Current] is Account user)
        {
            user.Language = language;
            await db.Save(structural: false);
        }
        Response.Cookies.Append("tapori.language", language, new CookieOptions
        {
            IsEssential = true, HttpOnly = true, SameSite = SameSiteMode.Lax,
            Secure = Request.IsHttps, MaxAge = TimeSpan.FromDays(365)
        });
        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Login));
    }

    [HttpPost]
    public IActionResult Extend() => NoContent();

    [HttpGet]
    public IActionResult Denied()
    {
        Response.StatusCode = 403;
        return View("~/Views/Shared/Problem.cshtml", Actor.HasAccess() ? "denied" : "unlinked");
    }

    [AllowAnonymous, IgnoreAntiforgeryToken]
    public IActionResult Failure()
    {
        Response.StatusCode = 500;
        return View("~/Views/Shared/Problem.cshtml", "unavailable");
    }
}
