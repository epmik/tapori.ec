using System.Globalization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Raven.Client.Documents;
using Tapori.Domain;
using Tapori.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: false)
    .AddEnvironmentVariables().AddCommandLine(args);

var clinic = builder.Configuration.GetSection("Clinic").Get<ClinicOptions>() ?? new ClinicOptions();
if (clinic.DefaultLanguage is not ("en" or "es") || clinic.InactivityMinutes <= 0 ||
    clinic.RescheduleDays < 0 || clinic.DefaultDurationMinutes is <= 0 or > 1440)
    throw new InvalidOperationException("Invalid Clinic settings.");

builder.Services.AddSingleton(clinic);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ClinicClock>();
builder.Services.AddSingleton<Words>();
builder.Services.AddSingleton<IDocumentStore>(services =>
{
    var config = services.GetRequiredService<IConfiguration>().GetSection("RavenDb");
    return new DocumentStore { Urls = [config["Server"]!], Database = config["Database"] }.Initialize();
});
builder.Services.AddScoped<IClinicSession, ClinicSession>();
builder.Services.AddScoped<IPasswordHasher<Account>, PasswordHasher<Account>>();
builder.Services.AddScoped<IdentityServices>();
builder.Services.AddScoped<ClinicMail>();
builder.Services.AddScoped<AppointmentService>();
builder.Services.AddScoped<Confirmation>();
builder.Services.AddScoped<ProblemFilter>();

builder.Services.AddControllersWithViews(options =>
{
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute());
    options.Filters.AddService<ProblemFilter>();
    options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
});
builder.Services.Configure<RouteOptions>(routes => routes.LowercaseUrls = true);
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "tapori.session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.LoginPath = "/account/login";
    options.AccessDeniedPath = "/account/denied";
    options.ExpireTimeSpan = TimeSpan.FromMinutes(clinic.InactivityMinutes);
    options.SlidingExpiration = false;
    options.Events.OnValidatePrincipal = async context =>
    {
        await IdentityServices.CheckCookie(context);
        if (context.Principal?.Identity?.IsAuthenticated == true)
        {
            context.Properties.IssuedUtc = DateTimeOffset.UtcNow;
            context.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddMinutes(clinic.InactivityMinutes);
            context.ShouldRenew = true;
        }
    };
});
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
});

var app = builder.Build();
app.UseExceptionHandler("/account/failure");
if (!app.Environment.IsDevelopment())
    app.UseHsts();
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    var account = context.Items[IdentityServices.Current] as Account;
    var language = account?.Language ?? context.Request.Cookies["tapori.language"];
    if (language is not ("en" or "es"))
        language = clinic.DefaultLanguage;
    var culture = CultureInfo.GetCultureInfo(language == "es" ? "es-EC" : "en-US");
    CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
    context.Response.Headers.CacheControl = "no-store";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";

    if (account is not null && context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is null)
    {
        var route = context.Request.RouteValues;
        bool accountPage = string.Equals(route["controller"]?.ToString(), "Account", StringComparison.OrdinalIgnoreCase);
        var action = route["action"]?.ToString()?.ToLowerInvariant();
        if (!accountPage || action is not ("denied" or "logout" or "extend" or "language" or "change"))
        {
            if (!account.HasAccess())
            {
                context.Response.Redirect(context.Request.PathBase + "/account/denied");
                return;
            }
            if (account.MustChangePasswordOnNextLogin)
            {
                context.Response.Redirect(context.Request.PathBase + "/account/change");
                return;
            }
        }
    }
    await next();
});
app.UseAuthorization();
app.MapControllerRoute("management", "{area:exists}/{controller=Users}/{action=Index}/{id:guid?}");
app.MapControllerRoute("default", "{controller=Appointments}/{action=Index}/{id:guid?}");

if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    var identity = scope.ServiceProvider.GetRequiredService<IdentityServices>();
    try
    {
        await identity.EnsureAdministrator();
    }
    catch (RuleViolation ex) when (ex.Message == "changed")
    {
        // Another instance may have finished the first-run transaction.
        using var retryScope = app.Services.CreateScope();
        await retryScope.ServiceProvider.GetRequiredService<IdentityServices>().EnsureAdministrator();
    }
}

app.Run();

public partial class Program { }
