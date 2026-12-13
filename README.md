<h1 align="center">Voting App Demo</h1>
<h3 align="center">"There is no one who loves pain itself, who seeks after it and wants to have it, simply because it is pain..."</h3>

- 📫 How to reach me **hchebre@gmail.com**

<h3 align="left">Connect with me:</h3>
<p align="left">
<a href="https://fb.com/helderchebre" target="blank"><img align="center" src="https://raw.githubusercontent.com/rahuldkjain/github-profile-readme-generator/master/src/images/icons/Social/facebook.svg" alt="helderchebre" height="30" width="40" /></a>
</p>


<p><img align="center" src="https://github-readme-stats.vercel.app/api/top-langs?username=gokugohan&show_icons=true&locale=en&layout=compact" alt="gokugohan" /></p>

<p><img align="center" src="https://github-readme-streak-stats.herokuapp.com/?user=gokugohan&" alt="gokugohan" /></p>

<img align="center" style="width:100%" src="https://user-images.githubusercontent.com/4695463/216550578-c733704f-d3a1-4bc7-a825-8d1ba8a4c92f.png"/>

## Architecture

| Project | Responsibility | Depends on |
|---|---|---|
| `VotingApp.Domain` | Entities, election rules (presidential majority/runoff, D'Hondt with threshold, result-sheet checks, gender quota) | nothing |
| `VotingApp.Application` | Use cases as services (candidates, polling stations, vote entry, results workflow, public results), permissions, `IAppDbContext` port | Domain |
| `VotingApp.Infrastructure` | EF Core / SQL Server context with audit logging, migrations, Identity user and seeding | Application |
| `VotingApp` (web) | MVC controllers and views, Identity UI, authorization, observability, hosting | Infrastructure |
| `VotingApp.Tests` | Rules and workflow tests (EF in-memory) | Infrastructure |

Package versions are managed centrally in `Directory.Packages.props`.

## Results workflow

1. **Set up** (*Elections → New election*): presidential or parliamentary, contestants, then move the round to **Counting**.
   Parliamentary elections need each party's closed list first (*Edit list* on the election page; paste one person per line as `Name, F` or `Name, M`). Lists must have at least one woman in every three effective positions; drafts can be saved, but the election cannot open until every list passes. Lists are fixed once voting starts and are public from then on.
2. **Enter**: a clerk types a polling station's paper sheet (ballot reconciliation, blank/invalid, votes per contestant). Arithmetic errors are flagged and block approval.
3. **Verify**: a *different* person re-types the sheet blind. Matching entries mark it Verified; differences are named for a supervisor.
4. **Approve**: municipal supervisor, on a review page that shows the entered figures beside the photo or scan of the signed paper sheet. A sheet cannot be approved without its scan (`ResultSheets:RequireScanForApproval`, default `true`); the scan can be attached on the review page without typing the figures again. Only approved/locked sheets count in the public results (`/Results/Round/{roundId}`, JSON at `/Results/Summary/{roundId}`).
5. **Lock**: national tabulation. Presidential runoffs are created from approved first-round results.
   A locked sheet is never reopened. If a recount, the CNE or a court changes a station's result, a user with *Correct locked result sheets* records a **formal correction** (*Result sheets → Formal correction*): new figures (which must add up), an annulment (the station stops counting) or a reinstatement. Each one needs its legal basis (recount, CNE decision, court ruling, transcription error), the reference of the decision and a reason; the figures before and after are kept and cannot be deleted. Only national-scope users can correct, and only until the round is certified. Public pages and the results record mark such stations as *Corrected* or *Annulled*.
6. **Elected members** (parliamentary): each party's projected seats are filled from the top of its effective list and shown on the public results; a party that wins more seats than it has candidates is flagged.
7. **Replacements** (parliamentary): once results are provisional or certified, an election manager records on the party's *Seats* page that a member stepped down (joined the government, resigned, died, did not take up the seat, lost the mandate), with a date and note. The seat passes to the next available person: first the effective candidates who were not elected, then the substitutes, in list order. Public results show who replaced whom. A member who returns (for example, leaving the government) can be reinstated. The order of succession should be checked against the electoral law in force.

**Offline entry.** Where the connection is unreliable, clerks open *Result sheets → Offline entry* once while online. The page (kept on the device by a service worker) holds the ballot and their stations; sheets typed without a connection are queued on the device and sent automatically when the connection returns (or with *Sync now*). Every submission carries an id generated on the device, so a sheet resent after a dropped connection is applied only once. The server applies the same rules as online entry (municipality scope, second entry by another person, sheet stage, election status) and reports each sheet as saved, verified, entries differ, or rejected with the reason. Photos of signed sheets are not queued offline; attach them afterwards from the normal form.

**Parties over time.** Parties and coalitions have one lasting record (*Manage → Parties and coalitions*). When a party is put on a parliamentary ballot, pick its record (or type a new name and a record is created; names are matched ignoring case). A contestant can be re-linked later if a name was spelled differently. Results pages then show each contestant's change against the same round of the previous election of the same type (presidential candidates are matched through their candidate profile), and each party has a public history page.

**Coalitions.** A coalition is a contestant of type *Coalition* with its member parties, recorded per election because coalitions change between elections. Election managers choose the members on the election page (members are registry parties, not other coalitions). Coalitions are marked in results, the party list and party pages; a coalition's page lists its members in each election with the source, and a party's page lists the coalitions it stood in. The historical datasets include the 2017 (BUP) and 2018 (AMP, FDD, MDN, MSD) coalitions with their sources; for elections imported before, *Import* under *Elections → Historical results* adds the members without touching the results.

**Full names.** The ballots show acronyms (AMP, FDD…). The full name of each party and coalition in the historical datasets, with an English name where the source gives one, ships in `VotingApp.Application/Elections/Historical/Parties/tl-parties.json` with its source. The import gives these names to registry records still named by their acronym; a name a manager has changed is kept. Results show the full name under the acronym.

**Live dashboard.** `/Live` is a public display screen for the round being counted (or any published round), with its own layout (`_LiveLayout`): a slim bar with the way back and the language, and the test and pilot notices always visible. It shows stations reporting, votes counted, what the figures mean so far, a map of the leader by municipality, contestant bars, stations reporting over time, the latest polling stations received and progress by municipality. Presidential rounds show the 50% line, the likely runoff pair and the gap between the top two; a runoff shows the two candidates head to head. Parliamentary rounds show projected seats, whether anyone has a majority, and the threshold line on the bars. The map, seat chart and runoff bar share one colour per contestant. While counting, it checks for new results every `LiveDashboard:RefreshSeconds` seconds (default 10, 5 to 120) with a countdown, a pause button and full screen. Each check fetches a few bytes; the page is redrawn only when approved results changed. On wide screens it is denser, so a 1080p screen holds the main picture; on phones it stacks.

**Polling stations per election.** When an election opens, it keeps its own copy of the polling station list (name, village, post, municipality). Stations added, moved, renamed or closed afterwards never change an election that is running or decided; they apply to elections that open later. A station cannot be deleted while an uncertified election uses it.

### Public results (open data)

| Page / endpoint | Content |
|---|---|
| `/Results/Round/{roundId}` | National provisional results, outcome (majority/runoff or seat projection), reporting %, table by municipality |
| `/Results/Municipality?roundId=…&id=TLS001` | Every polling station in a municipality with its published figures and a link to its result sheet |
| `/Results/Station?roundId=…&id={station}` | One polling station's published result sheet: every figure in the order of the paper sheet, beside the scan of the signed sheet, so candidate agents can check the copy they received. Nothing is shown until the sheet is approved |
| `/Results/Summary/{roundId}` | National summary (JSON) |
| `/Results/Municipalities/{roundId}` | Per-municipality results (JSON) |
| `/Results/Csv/{roundId}` | One row per counted station sheet (CSV, UTF-8); `status` is `Approved`, `Locked`, `Corrected` (changed by a formal correction) or `Annulled` (listed without figures) |
| `/Results/Official/{roundId}` (`?municipality=TLS001`) | Printable results record, national or municipal, to sign and publish (see below) |

**Results record.** *Results record* (on the results, municipality and election pages) opens a printable A4 document for a round: participation, results with threshold and seats (or the presidential outcome), elected members, a breakdown by municipality (national record) or by polling station (municipal record), and signature blocks for the tabulation body. It says PROVISIONAL until the round is certified, and states how many stations are not yet counted. It carries the SHA-256 of the CSV exactly as downloaded, so anyone can check that a signed paper and the published data match (`certutil -hashfile file.csv SHA256` or `sha256sum file.csv`). Print it from the browser or save it as PDF.

The home page shows the same approved figures for the most recent round in counting or later, with a selector for other rounds. Results pages refresh themselves: they poll a few-byte signature (`/Results/Signature/{roundId}`) every 20 seconds and re-load only when results changed.

The original quick vote entry (one total per candidate per station) has been removed in favour of result sheets. Its data remains in the `Votes` table and was copied into the "Imported results" election by the `AddElectionModel` migration.

Only approved and locked sheets are published; stations still being checked show their status only. Sheet scans (JPEG/PNG/PDF, checked by file signature, max 8 MB) are stored under `wwwroot/uploads/sheets` (not in git; back this folder up with the database).

**Audit log** (`/AuditLog`, permission *View the audit log*): every change saved through the application, newest first, 50 a page. Filter by days (Dili time), user (or *System*), action, kind of record and record ID; each entry shows only the fields that changed, before and after, and sign-ins are named as such. *Download CSV* exports what the filter matches (up to 100,000 entries, one line per changed field). Passwords and security stamps are never recorded.

Admins configure roles under *Elections → Users and roles* (suggested: Clerk = enter, Verifier = verify, Municipal supervisor = verify + approve, National tabulation = approve + lock + correct) and limit staff to municipalities on each user's page. *Users and roles* lists the accounts 50 a page, searchable by e-mail or name and filtered by role, municipality and status; a user's page sets their roles and municipalities, disables or re-enables the account (it is signed out at once) and sets a temporary password. A new account opens on its page so roles and municipalities are set straight away.

### Administrative areas

The 13 municipalities, 65 administrative posts and 442 sucos of Timor-Leste ship with the application (`VotingApp.Application/Geography/Data/tl-areas.json`, built from an `area` table export by `ops/areas/build_areas.py`). Staff with *Manage administrative areas* load them from the Areas page: missing areas are added and names of existing codes corrected; nothing is deleted, and running it again changes nothing. Codes are hierarchical (municipality `TLS001`, post `TLS001001`, suco `TLS001001001`) and match the results map and the published results.

### Historical results (2017–2023)

The published results of the 2017 presidential, 2017 parliamentary, 2018 early parliamentary, 2022 presidential (both rounds) and 2023 parliamentary elections ship with the app. An election manager imports them under *Elections → Historical results*. They become read-only elections marked "Historical record". Each round has its source and a note, and results are shown per municipality and country abroad where the CNE published them (national totals only for 2017 presidential). Polling station figures were not published and are never invented. Their CSV has one row per published unit. See [ops/historical/README.md](ops/historical/README.md) for the sources and how to rebuild and check the datasets.

## User interface

A neutral public-service design, in the manner of government digital services: a utility bar (language, theme, staff sign-in), a masthead with the service name and a place for the official mark, one primary navigation, flat high-contrast components and a footer with service information. Outside production a banner says the site is a test environment. Until the electoral body approves the service, a phase banner (`Branding:Phase`, default "Pilot") says its results are not official; set it to empty once approved. *About this service* (`/Home/About`) explains how results are counted, where past results come from, and the accessibility statement; `Branding:ContactEmail` adds an address for reporting problems.

Server-rendered Razor pages with one hand-written stylesheet (`wwwroot/css/app.css`) and a small script (`wwwroot/js/site.js`); no CSS framework, chart library or web fonts, so pages stay light on slow and expensive mobile connections.

- **Accessible**: WCAG AA contrast, visible focus, keyboard navigation, 44 px touch targets, skip link, reduced-motion support, tables as the alternative to every chart.
- **Light and dark** themes (follows the device, with a toggle).
- **Charts without a library**: contestant results are sorted HTML bars (one series, one colour, 50% majority marker for presidential rounds); the municipality map is SVG drawn on the server from `wwwroot/data/tl-all.topo.json`; parliament seats are a dot grid.
- **Neutral colours**: navy and blue interface; contestant colours come from a colourblind-validated palette assigned in ballot order (never by rank, never party colours), at most 3 on the map and 8 for seats, with the rest shown as "Other" and named in the legend.
- **No official insignia until approved**: the header has a place for the official emblem and the institution's name (`Branding` in `appsettings.json`: `EmblemPath`, `EmblemAlt`, `InstitutionName`). Both stay empty until the electoral body formally approves the system; the header then shows only the system name. In development, `Branding:ShowPlaceholder` fills the place with a placeholder image (`wwwroot/images/brand/placeholder-emblem.png`) so the layout can be reviewed. Production never shows it.

## Languages

Public pages are available in English, Portuguese and Tetun (switcher in the header; remembered in a cookie, otherwise the browser's language is used). Translations live in `VotingApp/Resources/i18n/pt.json` and `tet.json`, keyed by the English text; anything untranslated falls back to English. A test fails if a view text is missing from either file or a translation drops a `{0}` placeholder or markup.

Staff pages are translated too: result sheets, sheet entry and verification, offline entry, the account pages and the administration pages (elections, party lists and seats, polling stations, areas, candidates, parties, users, roles, audit log). Password-rule and other sign-in errors come from `TranslatedIdentityErrors`. Form labels (`[Display]`) and validation messages use the same files through ASP.NET's data-annotation localization. Messages from services are translated as whole sentences: a key with placeholders such as `Votes cast ({0}) exceed registered voters ({1}).` matches the finished English message and carries the values over, so services keep writing plain English. The tests also count texts used in C# (labels, messages, interpolated strings as templates), so unused translations are caught.

Dates and numbers follow the language too: English uses British conventions (1,234.5; 1 May 2027), Portuguese those of Portugal (1 234,5; 1 de maio de 2027). .NET has no Tetun culture, so Tetun uses the Portuguese conventions with Tetun month and day names (`AppCultures`). Posted forms are always read with the invariant culture, because browsers send numbers as "4.5" whatever the page language.

**The Tetun translation is a draft** and should be reviewed by a native speaker against the terminology used by CNE and STAE.

## Running locally

Requires the .NET 8 SDK and SQL Server (Express or LocalDB).

Connection strings and the first admin account are **not** stored in the repo. Use user-secrets in development:

```bash
dotnet user-secrets --project VotingApp set "ConnectionStrings:DefaultConnection" "Server=.\SQLEXPRESS;Database=VotingApp;Trusted_Connection=True;TrustServerCertificate=True;MultipleActiveResultSets=true"
dotnet user-secrets --project VotingApp set "Seed:AdminEmail" "admin@example.org"      # optional: creates the first admin
dotnet user-secrets --project VotingApp set "Seed:AdminPassword" "<strong password>"
dotnet tool restore
dotnet ef database update --project VotingApp.Infrastructure --startup-project VotingApp
dotnet run --project VotingApp
dotnet test
```

New migrations: `dotnet ef migrations add <Name> --project VotingApp.Infrastructure --startup-project VotingApp --output-dir Persistence/Migrations`.

## Running with Docker

```bash
cp .env.example .env        # set SA_PASSWORD (and optionally ADMIN_EMAIL / ADMIN_PASSWORD)
docker compose up --build   # http://localhost:8080
```

The compose stack applies migrations on start-up (`Database__MigrateOnStartup=true`); in production prefer applying the idempotent SQL script produced by CI.

## Operations

| Concern | How |
|---|---|
| Configuration | Environment variables, e.g. `ConnectionStrings__DefaultConnection`, `Seed__AdminEmail`, `RateLimiting__LoginPerMinute` |
| Logs | Serilog, JSON to stdout in production; every line carries `CorrelationId` (send `X-Correlation-Id` to propagate yours) |
| Health | `/health/live` (process up), `/health/ready` (database reachable); the image's `HEALTHCHECK` uses `/health/live` |
| Several instances | Set `DataProtection__KeysPath` to shared storage so cookies/antiforgery tokens work across instances; protect keys at rest (certificate or key vault) in production |
| Rate limits | Login: 10/min per IP; other POSTs: 120/min per user (configurable) |
| Reverse proxy | `ForwardedHeaders__KnownProxies__0` / `ForwardedHeaders__KnownNetworks__0`: only these proxies may set the client address and scheme (see the runbook) |
| Security headers | A Content-Security-Policy that runs scripts only from this site or with a per-request nonce (`nonce="@Context.CspNonce()"`; no inline `onclick=`, `SecurityTests` checks the views), HSTS, `X-Frame-Options: DENY`, `nosniff`. Sign-in and antiforgery cookies are HTTPS-only outside development. Images, including `Branding:EmblemPath`, must be served from the site itself |
| Staff sign-in | Two-step sign-in (an authenticator app, 6-digit codes; 10 single-use recovery codes) is required for administrators and for anyone who may approve, lock or correct sheets: until it is set up they can only reach the set-up page. An administrator can reset it for a lost phone (*Users* → the account). Sessions end after `Security__IdleTimeoutMinutes` (30) without activity, with a warning `Security__IdleWarningMinutes` (2) before; polling and offline sync (`X-Background` header) do not keep a session alive. A disabled account or a password reset signs the person out within a minute. `Security__RequireTwoFactor=false` turns the requirement off, for a training server only |
| Database resilience | SQL transient-fault retries enabled |
| Backups | `ops/backup.sh` (database with checksums, sheet photos, keys) and `ops/restore.sh` (with a `--drill` mode that restores into a scratch database) |

Before an election, follow [the election runbook](ops/RUNBOOK.md): passwords, a database login for the app, backups and restore drills, accounts, results night and certification.

## CI

A results-night load test (public visitors plus clerks entering sheets, with pass/fail thresholds) lives in [`loadtest/`](loadtest/README.md).

`.github/workflows/ci.yml` builds and tests, fails on vulnerable NuGet packages, checks that migrations match the model, publishes an idempotent migration SQL script as an artifact, builds the container image on every PR and pushes it to `ghcr.io` on `master` and tags. Dependabot keeps NuGet, Actions and the base image current.

## Versions and releases

The application has one version number, `VersionPrefix` in `Directory.Build.props` (MAJOR.MINOR.PATCH, [semver](https://semver.org)). The build adds the git commit. The running version is shown in the page footer and returned by `GET /version` (`{"version":"0.9.0","commit":"…"}`), so anyone can see which release is live.

[`CHANGELOG.md`](CHANGELOG.md) lists what each release changed. The *Unreleased* section collects changes as they are made.

To release:

1. Set `VersionPrefix`.
2. Turn *Unreleased* into `## [X.Y.Z] - date`.
3. Commit, tag the commit `vX.Y.Z`, and push the tag.

CI refuses a tag that does not match `VersionPrefix` or has no changelog section. Otherwise it publishes the image as `ghcr.io/…/votingapp:X.Y.Z`, next to the commit tag. A test also checks that the build and the changelog carry the version.

Versions 0.x are pilot releases. 1.0.0 is meant to be the first release the electoral authorities approve.
