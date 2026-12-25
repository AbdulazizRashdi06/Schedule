# Uni Schedule

A phone-first class timetable for GUtech students and teachers, with a dashboard for the RSA office and owners. The product plan is in [docs/plan.md](docs/plan.md); how the teacher side works is in [docs/teachers.md](docs/teachers.md).

- `server/` — ASP.NET Core (.NET 10) API, EF Core + SQLite. Also serves the built frontend.
- `web/` — React + TypeScript + Vite + Tailwind.
- `sample-data/fall-2026.csv` — sample semester in the upload format.
- `deploy/` — Dockerfile, compose file, deploy script and Caddy block ([deploy/README.md](deploy/README.md)).

## Run locally

```bash
# API on http://localhost:5085 (Development: seeds Winter 2026 from sample-data, test-mode codes)
cd server/UniSchedule.Api
dotnet run --launch-profile http

# Frontend on http://localhost:5173 (proxies /api to the API)
cd web
npm install
npm run dev
```

- Students: sign in with any ID like `24-0161`; in Development the code is shown on screen.
- Teachers: `/teach`, with any address like `firstname.lastname@gutech.edu.om`. A teacher's code is never shown on screen, in any mode: read it from the API's log (`Sign-in code for …`).
- Dashboard: `/admin/login` with `dev-owner` / `dev-password` (Development only).
- To make an ID an owner locally, set `Owners__Ids=24-0161` before `dotnet run`.
- Delete `server/UniSchedule.Api/app-data/` to start over.

## Tests

```bash
cd server && dotnet test        # xUnit: time parsing, files, import diff, clashes, auth flow
cd web && npx tsc -b && npx eslint .
```

## Upload format

One row per section meeting time; the header row names the columns (any order, common variants accepted):

| Column | Example | Notes |
|---|---|---|
| Course Code | `CS201` | required |
| Course Name | `Data Structures` | |
| Major | `CS` or `CS;LOG` | required for Core; empty Elective = open to all majors; ignored for LS |
| Type | `Core` / `LS` / `Elective` | empty = Core |
| Year | `2` | the study year a core course is pre-ticked for (`Foundation` or `0` for the foundation year) |
| Credits | `3` | |
| Section | `1`, `01`, `Sec 1` | required |
| Instructor | `Dr. Laura Becker` | |
| Days | `Sun/Tue`, `MW`, `UTR` | required |
| Time | `08:00-09:30`, `1:30 PM - 3:00 PM` | required (or Start + End columns) |
| Room | `B105` | |

`.xlsx`, `.csv`, or rows pasted straight from Excel.

## Final exams

Owners and RSA staff can open **Admin → Finals** to review and publish exam PDFs. Select **Winter 2026 → Review Winter 2026** for the supplied bachelor schedule. Check the course matches, then activate **Finals Mode** to switch student Home from classes to personal exams. See the [Finals Mode guide](docs/finals-mode.md) for the PDF layout, the confirmed 2 PM correction and how to replace a single schedule.

## Sign-in

- A sign-in code only works in the browser that asked for it (HttpOnly `unischedule-login` cookie, 24 hours). Asking again in that browser cancels the old code.
- Per ID and browser: one code a minute, 4 per 15 minutes. Per ID across all browsers: 20 codes and 30 wrong codes per rolling 24 hours. A browser that has signed in as that ID before (`unischedule-device` cookie, 1 year, kept on sign-out) skips the daily caps and the per-IP wrong-code cap (`RateLimits__WrongCodesPerHour`).
- Dashboard: 5 wrong passwords from one IP (an IPv6 /64 counts as one) lock that username on that IP for 15 minutes. 20 wrong in 15 minutes from anywhere lock the account for 15 minutes, even against the right password. A browser that has signed in to that account before is exempt from both: it has its own 5-try lock, and during an account lock the right password still signs in there.
- Teachers sign in at `/teach` with a `@gutech.edu.om` staff address and an emailed code (the "Staff? Sign in here" link on the student screen). The code is never shown in the app, test mode or not. A teacher code allows 3 tries instead of 5. Wrong teacher codes are also counted per IP from browsers that address hasn't signed in on (`RateLimits__TeacherWrongCodesPerHour`), and site-wide for addresses that have no account yet (`RateLimits__TeacherWrongCodesNewPerHour`): past that, first-time teacher sign-ins pause until the count falls, and the dashboard home says until when. Teachers who already have an account aren't affected by that pause.
- A removed teacher's address is blocked until an owner or RSA unblocks it on the dashboard's Teachers page. The sign-in screen answers as for any address; the mailbox gets "This email can't sign in to Classy" instead of a code.
- Changing a class needs a code entered in that browser in the last 7 days (teachers, teaching assistants, and student owners using "view as"); dashboard password accounts are exempt.
- Sign-in request bodies over 4 KB are refused (413).
- POST/PUT/DELETE requests to `/api` that carry cookies are refused when they come from another origin (Classy Sync's extension origin and its Bearer token are allowed). Serve the web app from the API's own origin; the Vite dev proxy does.

### Unusual sign-in activity

Classy checks student, teacher and dashboard sign-ins separately over a rolling five minutes. A few typos, resends to the same person or a busy campus network alone never trigger a CAPTCHA.

- One unfamiliar browser must fail at least 15 checks across five or more accounts with at least 90% failures, or request codes for 40 different accounts without a successful sign-in.
- A network with at least 95% failures can also raise an alert after 60 failures across 15 accounts. The teacher threshold is 25 across eight because its existing hourly limit is lower. Even then, only a browser that failed at least four times across two accounts with no successes sees a check.
- The dashboard shows aggregate alerts in **Needs attention** for an hour. Owners with push enabled on a student account get a notification. Each sign-in area sends at most one such alert per hour. No student IDs, email addresses, IP addresses, passwords or codes appear in the alert content.
- With Resend enabled, Classy can also email one designated university mailbox. The same alert includes the time in Oman and a link to the dashboard. The notification worker delivers email separately from sign-in and push. It retries failed deliveries while the alert is active, using a stable Resend idempotency key to prevent duplicates.

The self-hosted ALTCHA checkbox loads only when requested. Its proof of work slows automation. The server checks the proof once for the same browser, network, action and account within two minutes. The normal sign-in code or password and all existing limits still apply. No external CAPTCHA keys or database migration are needed. The short activity histories and challenge keys live in memory on the single server and reset on restart.

## Configuration

| Setting (env var) | Default | |
|---|---|---|
| `Data__Path` | `app-data/schedule.db` (`/app/data/schedule.db` in Docker) | SQLite file; keys go in `keys/` next to it |
| `Owners__Ids` | | student IDs that are always owners |
| `Auth__TestMode` | `false` (`true` in Development) | show sign-in codes in the app, never for owners |
| `Email__Provider` | `log` | `log` or `resend` |
| `Email__ResendApiKey`, `Email__From` | | for Resend |
| `Email__SignInAlertStudentId` | unset locally, [deployment default](deploy/README.md) in Compose | University ID for sign-in alerts. The server environment can override it. No change to account roles or push subscriptions. |
| `RateLimits__RequestCode`, `RateLimits__Verify`, `RateLimits__PublicTimetable` | 1000, 2000, 600 | per IP per 5 minutes: a flood guard, since campus Wi-Fi shares one IP (each ID has its own tighter limits) |
| `RateLimits__WrongCodesPerHour` | 300 | wrong sign-in codes per IP per rolling hour, across all IDs |
| `RateLimits__TeacherRequestCode` | 60 | teacher sign-in code requests per IP per 5 minutes (each one sends mail to a staff mailbox) |
| `RateLimits__TeacherWrongCodesPerHour` | 30 | wrong teacher codes per IP per rolling hour, from browsers that address hasn't signed in on |
| `RateLimits__TeacherWrongCodesNewPerHour` | 40 | wrong teacher codes per rolling hour, site-wide, for addresses with no account yet; reaching it pauses first-time teacher sign-ins |
| `Sync__ExtraCodes` | `CS1102-L` | extra EduWave course codes for Classy Sync, comma-separated |
| `Planner__Enabled`, `Planner__AiUrl`, `Planner__AiModel` | `false`, `http://codex:8090/v1/chat/completions`, `gpt-6-luna` | semester planner; the owners' dashboard setting wins over `Planner__Enabled` |
| `Analytics__Enabled` | `true` | usage analytics |
| `Push__Subject` | `mailto:schedule@tryzarqa.com` | contact sent with push notifications |

In production any of these can go in the server's `deploy/.env` under the same name; one left out keeps the value in `appsettings.json` or the default here. See [deploy/README.md](deploy/README.md).
