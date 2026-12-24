# Tapori development log

## 24 December 2026

- Verified GitHub `master` and the local starting commit both pointed to `1d74023`.
- Preserved the original recurrence pattern when moving later appointments. Conflict cards hide notes for appointments outside the viewer's schedule.
- Passed 22 Release tests including three integration tests against RavenDB 7.2.4. They cover simultaneous submissions, stale edits after deleting a series root, and employee and manager access to conflicts with English and Spanish warnings. Browser workflows remain to be checked.
- To include the integration tests, set `$env:TAPORI_TEST_RAVEN_URL = "http://localhost:8080"` in PowerShell before running `dotnet test code/Tapori.sln -c Release`. Each test creates and removes its own uniquely named in-memory database on the local server. Without the variable these tests are skipped.

## 23 December 2026

The active requirements are in the local AGENTS.md. Keep the file and all administrator and mail credentials outside version control. Teams are archived.

### Development environment

- Open `code/Tapori.sln` in Visual Studio Community. The application targets .NET 10.
- Use RavenDB 7.2.4 or newer. On this workstation the matching `tapori.ec` database runs on `http://localhost:8080/`. The ignored local settings select it because port 8000 hosts a separate RavenDB 2.5 service.
- Supply `Bootstrap:Password`, `Email:Username` and `Email:Password` using Visual Studio's Manage User Secrets or the ignored `code/Tapori/appsettings.Local.json`. Configure `Email:BaseUrl` for the deployment.
- Build with `dotnet build code/Tapori.sln` and run the test suite with `dotnet test code/Tapori.sln`.

### Checkpoint

- [x] Reviewed the approved requirements and initialized the local Git repository.
- [x] Built the .NET 10 solution and passed 19 scheduling and account tests. Both monthly recurrence examples pass.
- [x] Added the RavenDB session, scheduling rules, account verification, lockout and email services.
- [x] Added the MVC views, management area, English and Spanish messages, responsive styles and session warning.
- [x] Published a Release build locally and started it with a separate in-memory RavenDB database. The login page returned five local SVG references and the sprite returned HTTP 200. All 24 icon names referenced in Razor are in the sprite.
- [x] Test persistence and concurrent writes against an isolated RavenDB 7.2 database.
- [ ] Exercise the English and Spanish workflows, including employee and manager permissions.
- [x] Verify the GitHub branch and published commit.

Keep the local configuration, database and .local folder out of Git.

### Interface assets

The app serves Tabler 1.7.3 and a subset of Tabler Icons from `code/Tapori/wwwroot/lib/tabler`. The MIT license is included. The webfont is also available on jsDelivr. The local SVGs keep requests relative to the application root.

The built-in ImageGen tool generated the sign-in image at `code/Tapori/wwwroot/img/cotopaxi.webp` with this prompt.

> Portrait editorial photograph for Tapori’s sign-in page. Ecuadorian Andes at daybreak, soft rose light on Cotopaxi above layered dark teal foothills, a small valley village, red wildflowers in the foreground. Calm natural colors, atmospheric depth, subtle film grain. No people, text, graphics or watermark.
