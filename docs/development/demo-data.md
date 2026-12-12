# CampusVenue Realistic Development Demo Dataset & Browser Testing Guide

This guide explains how to seed, inspect, manually verify in a browser, and safely clean a realistic development dataset in **`campusvenue_dev`**.

> [!IMPORTANT]
> - **Zero Committed Passwords**: Generated local passwords are written **only** to the git-ignored file `.local/demo-accounts.md` when you run `.\scripts\seed-demo-data.ps1`.
> - **Target Database Safety**: Tooling runs **only** against `Development` + `campusvenue_dev`, refuses `campusvenue_test` or production databases, never drops or recreates databases, and never runs automatically during normal application startup.

---

## 1. Quick Start Commands (Windows PowerShell)

Ensure PostgreSQL, Backend API, and Frontend SPA are running (see [Local Setup](local-setup.md)):

```powershell
# 1. Start PostgreSQL (or full stack via Docker Compose)
docker compose up -d postgres

# 2. Preview what the demo seeder will create (no database writes)
.\scripts\seed-demo-data.ps1 -DryRun

# 3. Seed realistic demo data idempotently & generate .local/demo-accounts.md
.\scripts\seed-demo-data.ps1
```

### Cleanup Commands

```powershell
# Preview manifest-scoped cleanup (no records deleted)
.\scripts\clean-demo-data.ps1 -DryRun

# Interactive cleanup (requires typing 'CLEAN DEMO DATA' to confirm)
.\scripts\clean-demo-data.ps1

# Rotate demo account passwords and rewrite .local/demo-accounts.md
.\scripts\seed-demo-data.ps1 -ResetPasswords
```

---

## 2. Demo Accounts & Roles Overview

All accounts are provisioned using ASP.NET Core Identity `UserManager<ApplicationUser>` (with `OperatorRoleProvisioner` for `UniversityAdmin`). Open `.local/demo-accounts.md` on your workstation to copy the generated development passwords.

| Email | Assigned Role(s) | MFA State | Scope & Testing Role |
| --- | --- | --- | --- |
| `uniadmin@demo.campus.internal` | `UniversityAdmin` | **Disabled initially** (enroll via UI) | Platform governance, user directory, building/venue/catalog creation after UI MFA enrollment |
| `facility.central@demo.campus.internal` | `FacilityAdmin` | Disabled | Assigned manager for `SEN-AUD-01`, `ENG-LT-A`, `ENG-LAB-202` |
| `facility.arts@demo.campus.internal` | `FacilityAdmin` | Disabled | Assigned manager for `HUM-SEM-204`, `INNOV-MPH-01`, `ST-PAV-02`, `HUM-ARCH-99` |
| `coordinator.tech@demo.campus.internal` | `EventCoordinator` | Disabled | Technical coordinator owning Published & Draft events plus 2 unlinked confirmed reservations |
| `coordinator.culture@demo.campus.internal` | `EventCoordinator` | Disabled | Cultural coordinator owning Published & Draft events plus 1 unlinked confirmed reservation |
| `requester.student@demo.campus.internal` | `EventCoordinator` | Disabled | Student society booking requester owning `PendingReview`, `ApprovedWithConditions`, `AwaitingConfirmation`, `Rejected`, and 1 unlinked confirmed reservation |
| `participant@demo.campus.internal` | `Participant` | Disabled | Normal university user / attendee (can browse public events and venue catalog; blocked from coordinator/admin mutations) |
| `staff.candidate@demo.campus.internal` | `Participant` | Disabled | Safe target account for testing **Users** role assignment (`Participant` &harr; `FacilityAdmin` / `EventCoordinator`) |

> [!NOTE]
> In CampusVenue, `Participant` is the implicit base access level (stored without elevated rows in `user_roles`), while `BookingRequestEndpoints` permits booking request submissions by `EventCoordinator` or `UniversityAdmin`. `requester.student@demo.campus.internal` holds `EventCoordinator` to exercise full booking request flows, whereas `participant@demo.campus.internal` holds base `Participant` access to verify attendee/non-coordinator restrictions.

---

## 3. Login & UniversityAdmin MFA Enrollment Instructions

### Logging In

1. Start the full application stack:
   - Docker Compose: `docker compose up -d` (Frontend: `http://localhost:3000`, API: `http://localhost:5000`)
   - Or local processes: `dotnet run --project backend/CampusVenue.Api --launch-profile http` and `npm --prefix frontend run dev`
2. Open `http://localhost:3000`.
3. Click **Sign In** in the top navigation bar.
4. Paste the email and password from `.local/demo-accounts.md` and submit.
5. Always click **Sign Out** in the top-right header before switching accounts.

### UniversityAdmin MFA Enrollment (Normal UI Flow)

`uniadmin@demo.campus.internal` intentionally starts with `TwoFactorEnabled = false` so MFA enrollment is completed through the real application workflow without bypassing `UniversityAdminWithMfa`:

1. Sign in as `uniadmin@demo.campus.internal`.
2. Verify that the **Users** tab is **not** visible yet and `GET /api/users` returns `403` because the session lacks `amr=mfa`.
3. Open **My Account** &rarr; **Two-Factor Authentication** and click **Enable Two-Factor**.
4. Scan the local SVG QR code (or copy the **Manual Setup Key**) into an authenticator app (Google Authenticator, Microsoft Authenticator, 1Password, Bitwarden, etc.).
5. Enter the current account password and the current 6-digit TOTP code, then click **Verify & Enable MFA**.
6. Store the 10 single-use recovery codes shown in the modal and click **I Have Saved These Codes**.
7. Click **Sign Out** in the top header.
8. Click **Sign In**, enter `uniadmin@demo.campus.internal` and its password, then complete the **Two-Factor Challenge** using a 6-digit authenticator code (or a recovery code).
9. Confirm the **Users** tab now appears and administrative actions are authorized.

---

## 4. Seeded Dataset Summary

- **Buildings (4)**:
  - `SEN-HALL` — Senate & Central Administration Hall
  - `ENG-TECH` — Engineering & Technology Complex
  - `HUM-BLK` — Faculty of Humanities & Social Sciences
  - `ST-INNOV` — Student Activities & Innovation Center
- **Venues (7: 6 active, 1 inactive)**:
  - `SEN-AUD-01` (`Senate Main Auditorium`, Central, 450 cap, `08:00–21:00`, 72h notice, +45m/+30m buffers, approval required, 3 photos including 1 Draft)
  - `ENG-LT-A` (`Engineering Lecture Theater A`, Departmental, 180 cap, `08:00–19:00`, 24h notice, +20m/+15m buffers, 1 photo)
  - `ENG-LAB-202` (`AI & Robotics Collaboration Lab`, Departmental, 60 cap, `08:30–20:00`, 24h notice, +30m/+20m buffers)
  - `HUM-SEM-204` (`Humanities Seminar Room 204`, Departmental, 45 cap, `08:00–18:00`, 12h notice, +15m/+15m buffers)
  - `INNOV-MPH-01` (`Student Innovation Multipurpose Hall`, Central, 240 cap, `08:00–22:00`, 48h notice, +30m/+30m buffers, approval required, 1 photo)
  - `ST-PAV-02` (`Annex Courtyard Seminar Pavilion`, Departmental, 100 cap, `07:00–17:00`, expired coverage &rarr; `Availability unverified`)
  - `HUM-ARCH-99` (`Old Library Reading Room (Renovation)`, Departmental, 35 cap, `IsActive = false`)
- **Capabilities**:
  - **6 Equipment Types**: `PROJ-4K`, `MIC-WL`, `CAM-REC`, `AUD-PA`, `POD-SMART`, `PART-ACOUSTIC`
  - **5 Accessibility Features**: `ACC-STEPFREE`, `ACC-ELEVATOR`, `ACC-HEARING-LOOP`, `ACC-WHEELCHAIR-BAYS`, `ACC-RESTROOM`
- **Calendar Coverages & Blocks** (aligned to university local time UTC+05:30 relative to seed date `D`):
  - Active coverages (`D-14` to `D+90`) on 5 venues; expired coverage (`D-45` to `D-1`) on `ST-PAV-02`.
  - Scheduled blocks: `SEN-AUD-01` Exam block (`D+5` `09:00–12:00 SLT`), `ENG-LT-A` Class block (`D+5` `10:00–12:00 SLT`), `ENG-LAB-202` Maintenance (`D+8` `14:00–17:00 SLT`), `HUM-SEM-204` Class (`D+10` `09:00–11:30 SLT`), `INNOV-MPH-01` ExternalBooking (`D+12` `18:00–21:00 SLT`).
- **Booking Requests & Confirmed Reservations (17 requests &rarr; 10 confirmed reservations)**:
  - **10 `Confirmed`**: 6 backing Phase 6 events + **4 unlinked** (`coordinator.tech` &times;2, `coordinator.culture` &times;1, `requester.student` &times;1)
  - **1 `AwaitingConfirmation`**: `requester.student` on `ENG-LAB-202` (`D+16`)
  - **1 `ApprovedWithConditions`**: `requester.student` on `INNOV-MPH-01` (`D+19`)
  - **3 `PendingReview`**: `coordinator.culture` (`SEN-AUD-01`), `requester.student` (`ENG-LT-A`), `coordinator.tech` (`INNOV-MPH-01`)
  - **2 `Rejected`**: `coordinator.tech` (`SEN-AUD-01`), `requester.student` (`HUM-SEM-204`)
- **Phase 6 Events (5 events: 3 Published, 2 Draft)**:
  - **Published**:
    1. *Annual Engineering & AI Symposium 2026* (`Conference`, `coordinator.tech`, 2 venues / 2 confirmed reservations, 3 sessions, PNG banner)
    2. *Campus Cultural Arts & Music Evening* (`Cultural`, `coordinator.culture`, `INNOV-MPH-01`, 2 sessions, PNG banner)
    3. *Academic Research Writing Bootcamp* (`Workshop`, `coordinator.tech`, `HUM-SEM-204`, 1 session)
  - **Draft** (hidden from public catalog & calendar):
    1. *Spring Hackathon Kickoff & Orientation* (`StudentClub`, `coordinator.tech`, `INNOV-MPH-01`, 2 sessions, PNG banner)
    2. *Leadership & Debate Society Invitational* (`Academic`, `coordinator.culture`, `ENG-LT-A`, 1 session)

---

## 5. Browser Testing Checklist (15 Scenarios)

Use this checklist in the browser at `http://localhost:3000`:

1. **Login with each account type**
   - Sign in and verify **My Account** displays the signed-in email and session details for `uniadmin`, `facility.central`, `facility.arts`, `coordinator.tech`, `coordinator.culture`, `requester.student`, `participant`, and `staff.candidate`.
2. **UniversityAdmin MFA**
   - Sign in as `uniadmin@demo.campus.internal` (initially no MFA). Verify **Users** tab is hidden before MFA. Enroll TOTP in **My Account** &rarr; **Enable Two-Factor**, save recovery codes, sign out, sign back in via the 2FA challenge, and verify **Users** tab unlocks.
3. **User management**
   - As MFA-verified `uniadmin`, open **Users**, search for `staff.candidate@demo.campus.internal`, click **Manage roles**, grant `EventCoordinator` (or `FacilityAdmin`), confirm badge updates, and restore to `Participant`. Confirm `uniadmin` shows *Operator Managed* and cannot be edited in UI.
4. **Building and venue management**
   - In **Venues & Availability**, test **Filter by Building** (`SEN-HALL`, `ENG-TECH`, `HUM-BLK`, `ST-INNOV`). As MFA `uniadmin`, open **Calendar & Rules** &rarr; **Buildings & Venue Assignment** to test creating/editing a building, creating a new venue (**Create Venue**), assigning a building, updating rules, and assigning a `FacilityAdmin` manager.
5. **Venue capability management**
   - Open **Venues & Availability** &rarr; select `SEN-AUD-01` &rarr; view Equipment & Accessibility badges. Switch to **Calendar & Rules** &rarr; **Capabilities** as `facility.central` (or MFA `uniadmin`) to edit equipment quantities/notes and accessibility assignments; verify `uniadmin` can also manage catalog items.
6. **Venue media upload, replacement and deletion**
   - Open `SEN-AUD-01` &rarr; **Calendar & Rules** &rarr; **Photo Gallery** as `facility.central`. Inspect the 2 Published photos + 1 Draft photo (verify Draft photo is hidden when signed in as `coordinator.tech` or `participant`). Upload a new JPEG/PNG/WebP photo, edit caption/alt text/category, switch cover image, reorder photos, replace an existing photo, and delete your newly uploaded test photo.
7. **Venue availability**
   - In **Catalog & Availability** (all times in local SLT UTC+05:30):
     - Check `ST-PAV-02` for `D+10` `09:00–11:00` &rarr; expect **Availability unverified**.
     - Check `SEN-AUD-01` for `D+5` `09:30–11:30` &rarr; expect **Unavailable** (Exam block conflict).
     - Check `ENG-LT-A` for `D+5` `12:10–14:00` with `+20m` setup buffer &rarr; expect **Setup buffer conflict** with `CS3040 Distributed Systems Lecture` (`10:00–12:00`).
     - Check `SEN-AUD-01` for `D+6` `10:00–12:00` &rarr; expect **Unavailable** (Confirmed reservation overlap).
     - Check `ENG-LT-A` for `D+14` `10:00–12:00` &rarr; expect **Available**.
8. **Booking request submission and management**
   - Sign in as `requester.student`, check an available slot on `ENG-LT-A` (`D+21` `10:00–12:00`), click **Request Booking**, acknowledge general rules, and submit.
   - Sign in as `facility.central` &rarr; **Review Queue** &rarr; review the `PendingReview` requests (`Approve`, `ApproveWithConditions`, or `Reject` with notes). Verify **Dev Mailbox** records notifications.
   - Sign in as `requester.student` &rarr; **My Requests**: accept conditions on `Student Societies Joint Cultural Fair` (`ApprovedWithConditions`), and click **Confirm Booking** on `Open-Source Linux InstallFest Workshop` (`AwaitingConfirmation`) to generate a `RES-...` reference.
9. **Venue recommendations**
   - Open **Venues & Availability** &rarr; **Find Best Venue**. Search for `120` attendees on `D+14` `10:00–12:00` requiring `4K Laser Projector` (`PROJ-4K` qty 1) and `Step-Free Wheelchair Access` (`ACC-STEPFREE`). Verify eligible venues (`SEN-AUD-01`, `ENG-LT-A`, `INNOV-MPH-01`) show 100-point breakdowns while `HUM-SEM-204` (`MissingEquipment` & `InsufficientCapacity`), `ENG-LAB-202` (`InsufficientCapacity`), and `ST-PAV-02` (`AvailabilityUnverified` & `MissingEquipment`) appear under rejected rationales.
10. **Event creation and editing**
    - Sign in as `coordinator.tech` &rarr; open **Events & Calendar** &rarr; **Manage My Events** (or click **Create / Manage Event** from an unlinked confirmed reservation in **My Requests**). Create a Draft event from `Cloud-Native Architecture Guest Lecture`, edit its title/description/category, and verify changes persist.
11. **Multi-session management**
    - Expand **Annual Engineering & AI Symposium 2026** &rarr; **Sessions** as `coordinator.tech` to view 3 sessions across 2 venues (`SEN-AUD-01` and `ENG-LAB-202`).
    - On your Draft event, test adding a valid split session, verify overlapping a session or extending outside `[EventStartUtc, EventEndUtc]` returns `409`/`400`, attach the secondary unlinked reservation (`Embedded Systems & Edge AI Clinic`), and edit/remove a session.
12. **Event banner management**
    - Expand **Annual Engineering & AI Symposium 2026** &rarr; **Banner** to verify the seeded banner renders, edit alt text, replace or upload a new PNG/JPEG/WebP banner on a Draft event, confirm `.svg` upload is rejected (`415`), and test deleting a banner.
13. **Publishing and unpublishing**
    - Confirm `Spring Hackathon Kickoff & Orientation` (Draft) does **not** appear in **Public Catalog & Calendar** (even in a signed-out incognito tab).
    - Click **Publish** on a Draft event with at least 1 session; verify it immediately appears in **Event Listing** and **Campus Calendar**. Click **Unpublish** to revert it back to Draft and verify it disappears from public views. Test **Delete** on a Draft event to confirm its reservation becomes eligible again.
14. **Public event listing and calendar**
    - While signed out (or signed in as `participant@demo.campus.internal`), open **Events & Calendar** &rarr; **Public Catalog & Calendar**. Verify **Manage My Events** tab is hidden. Filter by search term, category (`Conference`, `Cultural`, `Workshop`), venue, and `Upcoming Only`; toggle to **Campus Calendar** and inspect sessions across the UTC month grid; click any event card/session to inspect the banner and chronological multi-session timetable without exposing coordinator emails or `RES-...` references.
15. **Authorization restrictions between different account types**
    - `participant`: cannot see **Review Queue**, **Calendar & Rules**, **Manage My Events**, or **Users**; API calls to booking/event/admin mutations return `403`.
    - `facility.central` vs `facility.arts`: `facility.central` cannot see `HUM-SEM-204` / `INNOV-MPH-01` in **Review Queue** or modify their rules/blocks/media (`403`).
    - `coordinator.tech` vs `coordinator.culture`: `coordinator.tech` sees only their own events/reservations in **Manage My Events** and cannot edit/publish/view Draft events owned by `coordinator.culture`.
    - `uniadmin` before MFA: cannot access **Users** or admin endpoints until MFA is enrolled and verified via 2FA sign-in.

---

## 6. Workflows Not Yet Implemented (Cannot Be Demonstrated Yet)

Per the CampusVenue roadmap (Phases 7–13 remain *Planned*):
- **Participant Registration & Admission Modes (Phase 7)**: Assigned Seating vs. General Admission vs. Open registration, participant ticket issuance, and QR codes are not implemented yet.
- **Interactive 2D Seating Layout Editor & Seat Holds (Phases 8–9)**: Vector hall maps and 10-minute transactional seat holds are not implemented yet.
- **Real-Time SignalR & External SMTP Notifications (Phase 10)**: Emails are captured in the local **Dev Mailbox** (`/dev/mailbox`); SignalR live pushes and SMTP delivery are not implemented yet.
- **QR Attendance Check-In & Utilization Reports (Phase 11)** and **Recurring Semester Calendar Rules (legacy Phase 3)** are not implemented yet.
