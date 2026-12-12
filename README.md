# CampusVenue — University Venue Reservation & Event Management Platform

> A production-oriented, modular enterprise web platform designed to streamline university venue discovery, timetable conflict detection, coordinator approval workflows, and concurrent-safe interactive seat reservation.

[![CI](https://github.com/senu003/campusvenue/actions/workflows/ci.yml/badge.svg?branch=main)](#17-current-ci-status)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-10.0%20LTS-512BD4?logo=dotnet)](https://dotnet.microsoft.com/)
[![React](https://img.shields.io/badge/React-18%20%2F%2019-61DAFB?logo=react)](https://react.dev/)
[![PostgreSQL](https://img.shields.io/badge/PostgreSQL-16-4169E1?logo=postgresql)](https://www.postgresql.org/)

---

## 1. Project Overview & Value Proposition

University campuses house hundreds of diverse physical venues—historic auditoriums, tiered lecture theaters, specialized computer laboratories, seminar spaces, and multipurpose outdoor grounds. Historically, these venues are booked across fragmented departmental spreadsheets, informal emails, or rigid legacy calendaring systems. This causes frequent double-bookings, uncoordinated maintenance shutdowns, zero visibility into setup/teardown buffer times, and logistical chaos during high-demand campus symposiums and student events.

**CampusVenue** provides a unified, auditable, high-reliability platform that integrates space inventory, timetable conflict mathematics, coordinator approval state machines, 2D vector seating layouts, and concurrent-safe seat allocation under ACID transactional guarantees.

---

## 2. The Problem CampusVenue Solves

| Traditional Campus Bottleneck | CampusVenue Solution |
| ----------------------------- | -------------------- |
| **Siloed Departmental Spreadsheets** | Centralized, multi-tenant institutional venue catalog with role-based access control. |
| **Double-Bookings & Buffer Ignorance** | Temporal interval conflict engine factoring in mandatory setup and teardown buffer windows. |
| **Unexplainable Room Rejections** | Rule-based recommendation engine scoring spaces on capacity fit, AV equipment, and accessibility. |
| **Chaotic Event Ticketing & Race Conditions** | Concurrent-safe transactional seat holds (10-minute hold window) preventing double-booking. |
| **Outdated Information** | Real-time WebSocket synchronization (SignalR) and asynchronous event notifications. |

---

## 3. Target Users

- **University Administrator**: Manages organizational hierarchy, faculties, departments, institutional policies, and audits system-wide resource utilization.
- **Facility Administrator**: Maintains building and room definitions, audio-visual equipment inventories, availability calendars, and reviews booking requests for assigned buildings.
- **Event Coordinator** (Faculty, Staff, Society Leads): Requests venues, designs 2D seating layouts, publishes multi-session events, and monitors attendee registrations.
- **Participant / Student**: Browses public campus events, registers for general admission, reserves specific seats on interactive 2D maps, and checks in with digital tickets.

---

## 4. Core Product Capabilities

1. **Multi-Organization & Role Governance**: Structured organizational tenancy for faculties, academic departments, and student societies.
2. **Comprehensive Space Catalog**: Rich space definitions (auditoriums, seminar rooms, flexible spaces) with capacity limits, AV assets, and accessibility tags.
3. **Availability & Conflict Detection Engine**: Evaluates timetable blockouts, maintenance windows, and buffer times (`[Start - Setup]` to `[End + Cleanup]`).
4. **Auditable Approval Workflow**: Multi-stage state machine for reservation requests with automated conflict checks upon review.
5. **Explainable Hall Recommendation Engine**: Scores and ranks candidate venues with clear human-readable explanations.
6. **Event Lifecycle & Multi-Session Publishing**: Draft, publish, and manage multi-session academic and cultural events.
7. **Three Participant Admission Modes**: Assigned Seating, General Admission (capped), and Open (no registration required).
8. **Interactive 2D Seating Layout Editor**: Dynamic canvas/vector layout designer supporting sections, tiers, rows, and immutable layout versioning.
9. **Concurrent-Safe Seat Allocation**: High-concurrency seat locking with 10-minute hold countdowns backed by PostgreSQL row-level locks.
10. **Real-Time Push & Background Notifications**: Instant seat state synchronization via SignalR and transactional notifications.
11. **Attendance Check-In & Audit Trail**: Cryptographic QR code ticket validation and append-only audit trail for administrative actions.

---

## 5. Implemented vs. Planned Features

```
Phase 0 — Enterprise Foundation:        [====================] 100% (Completed & Verified)
Phase 1 (1A–1C) — Auth, RBAC, Pilot:    [====================] 100% (Completed & Verified)
Phase 2 (2.1–2.2) — Buildings/Media:    [====================] 100% (Completed & Verified)
Phases 3–4 — Availability & Approvals:  [==================--] Core Delivered via Phase 1C (Recurring rules & SignalR deferred)
Phase 5 — Venue Recommendations:        [====================] 100% (Completed & Verified)
Phase 6 — Events & Public Calendar:     [====================] 100% (Completed & Verified)
Phase 7 — Registration & Admission:     [====================] 100% (Completed & Verified)
Phases 8–13 — 2D Seating, SignalR, Ops: [                    ]   0% (Planned)
```

| Capability | Status | Target Milestone | Description |
| ---------- | :----: | :--------------: | ----------- |
| **Monorepo Architecture & Rules** | :white_check_mark: **Implemented & Verified** | Phase 0 | Clean repo structure, strict 16 Antigravity rules, Docker Compose, CI pipeline. |
| **Health Check & Status Dashboard** | :white_check_mark: **Implemented & Verified** | Phase 0 | `/health` backend endpoint verifying PostgreSQL connectivity + React status UI. |
| **EF Core DbContext & Npgsql Setup** | :white_check_mark: **Implemented & Verified** | Phase 0 | PostgreSQL container configuration and EF Core DbContext registered without fake tables. |
| **.NET 10 LTS & C# 14 Foundation** | :white_check_mark: **Implemented & Verified** | Phase 0 | Target framework `net10.0`, SDK `10.0.404`, and ASP.NET Core 10 runtime verified. |
| **Identity Core & Session Auth** | :white_check_mark: **Implemented & Verified** | Phase 1A.1 | ASP.NET Core Identity, same-origin HttpOnly cookies, antiforgery token refresh, rate limiting, lockout. |
| **Self-Service Sign-Up & Email Verification** | :white_check_mark: **Implemented & Verified** | Phase 1A.2 | Self-service registration, password requirements, local in-memory mailbox (`/dev/mailbox`), and email confirmation. |
| **Password Recovery & Reset** | :white_check_mark: **Implemented & Verified** | Phase 1A.3 | Secure self-service password reset requests, expiring reset tokens, uniform anti-enumeration responses, and security stamp session invalidation. |
| **Signed-In Password Change** | :white_check_mark: **Implemented & Verified** | Phase 1A.4 | Authenticated password change in My Account, current password verification, session revocation, and security stamp invalidation. |
| **Sign Out Everywhere** | :white_check_mark: **Implemented & Verified** | Phase 1A.5 | Revoke all active sessions via SecurityStamp rotation, immediate local termination, and delayed remote rejection. |
| **Authenticator MFA & Recovery Codes** | :white_check_mark: **Implemented & Verified** | Phase 1A.6 | TOTP authenticator enrollment, local SVG QR code generation, 10 single-use recovery codes, short-lived 2FA challenge flow, secure regenerate/disable. |
| **Administrator User Directory & Role Model** | :white_check_mark: **Implemented & Verified** | Phase 1B.1 | Institutional roles (`UniversityAdmin`, `FacilityAdmin`, `EventCoordinator`, `Participant`), operator-only elevation, paginated directory API, and mandatory MFA session enforcement. |
| **Audited Staff Role Assignment** | :white_check_mark: **Implemented & Verified** | Phase 1B.2 | Audited staff role assignment (`FacilityAdmin`, `EventCoordinator`), transactional audit logging, concurrency conflict detection, and old session invalidation. |
| **Venue Catalog & Verified Availability** | :white_check_mark: **Implemented & Verified** | Phase 1C.1 | Admin-managed catalog (central & departmental), verified calendar coverages, scoped blockouts, temporal availability engine with buffer collision isolation. |
| **Space Requests & Approvals Workflow** | :white_check_mark: **Implemented & Verified** | Phase 1C.2 | Booking request submission with rechecked availability, general rules management, manager review queue (Approve, Conditions, Reject), outbox email notifications, segregation of duties. |
| **Booking Confirmation & Overlap Constraints** | :white_check_mark: **Implemented & Verified** | Phase 1C.3 | Final coordinator booking confirmation, full occupied availability recheck, PostgreSQL btree_gist exclusion constraint on occupied time ranges, atomic reservation + notification transaction, idempotent retries. |
| **Building Directory & Venue Assignment** | :white_check_mark: **Implemented & Verified** | Phase 2.1 | Building directory with normalized unique codes, nullable venue-building relationship, catalog building filter & badges, admin CRUD modals. |
| **Structured Venue Capabilities** | :white_check_mark: **Implemented & Verified** | Phase 2.2.1 | Normalized `EquipmentType` & `AccessibilityFeature` catalogs, positive-quantity `VenueEquipment` & `VenueAccessibilityFeature` assignments, centralized Facilities authorization, `VenueCapabilitiesPanel` & `VenueCapabilitiesEditor`. |
| **Venue Media Management** | :white_check_mark: **Implemented & Verified** | Phase 2.2.2 | `VenueMedia` gallery with captions, alt text, categories, draft/published visibility, cover uniqueness, streaming validation, durable deletion retry outbox, `LocalFileMediaStorage`, `CloudflareR2MediaStorage` (`AWSSDK.S3`), Docker named volume, and React gallery/uploader/manager UI. |
| **Availability Calendar & Buffer Math** | :white_check_mark: **Core Delivered via Phase 1C.1 & 1C.3** | Phase 3 | Timetable blockouts, maintenance windows, and `[Start - Setup, End + Cleanup)` buffer interval math delivered via Phase 1C.1 & 1C.3; recurring semester rules remain *Planned*. |
| **Coordinator Space Requests & Approvals** | :white_check_mark: **Delivered via Phase 1C.2 & 1C.3** | Phase 4 | Reservation state machine, manager review queue, outbox email (`DevMailbox`), and GiST conflict prevention delivered via Phase 1C.2 & 1C.3; live SignalR & SMTP relay planned in Phase 10. |
| **Explainable Venue Recommendations** | :white_check_mark: **Implemented & Verified** | Phase 5 | Deterministic rule-based filtering & 100-point scoring (`POST /api/venues/recommendations`), capacity/equipment/accessibility/availability matching, rejection rationales, and React `VenueRecommendationsPanel`. |
| **Event Creation & Publication** | :white_check_mark: **Implemented & Verified** | Phase 6 | Events module (`Event`, `EventReservation`, `EventSession`) backed by confirmed reservations, PostgreSQL GiST session exclusion constraints, Draft/Published lifecycle, banner storage via `IMediaStorage`, public catalog/calendar API, and React `EventsScreen`. |
| **Participant Registration & Tickets** | :white_check_mark: **Implemented & Verified** | Phase 7 | Dedicated `Registrations` module with `GeneralAdmission`, `AssignedSeating` (`AwaitingSeatSelection`), and `Open` modes, PostgreSQL `FOR UPDATE` + atomic quota concurrency protection, Data Protection QR tickets (`QRCoder`), coordinator attendee management, and `My Registrations & Tickets` UI. |
| **Interactive 2D Hall Layout Editor** | :hourglass: *Planned* | Phase 8 | SVG/Canvas layout designer, seat tiers, sections, immutable layout versions. |
| **Concurrent-Safe Seat Hold Engine** | :hourglass: *Planned* | Phase 9 | PostgreSQL serializable/row locks, 10-minute hold expiration worker. |
| **Real-Time SignalR & Notifications** | :hourglass: *Planned* | Phase 10 | WebSocket live seat state updates and background email alerts. |
| **Attendance Check-In & Audit Logs** | :hourglass: *Planned* | Phase 11 | QR check-in scanning, audit log viewer, venue utilization reporting. |
| **Cloud Hardening & Observability** | :hourglass: *Planned* | Phase 12 | OpenTelemetry traces/metrics, rate limiting, security headers. |
| **3D Hall Sightline Visualization** | :hourglass: *Planned* | Phase 13 | WebGL/Three.js virtual seat viewpoint perspective previews. |

---

## 6. Technical Stack & Architectural Justifications

### Backend
- **ASP.NET Core 10 LTS (C# 14 / .NET 10.0)**: High throughput, robust dependency injection, strong typing, and cross-platform reliability.
- **Modular Monolith**: Single deployable artifact with strict internal module boundaries, avoiding premature microservice complexity while preserving isolation.
- **Vertical Slice Architecture**: Feature logic, validation, data access, and endpoints co-located per use case.
- **Entity Framework Core 10 with Npgsql**: High-performance PostgreSQL provider with compiled queries and forward-only migrations.
- **RFC 7807 Problem Details**: Centralized, machine-readable error responses via `GlobalExceptionHandler`.
- **xUnit & FluentAssertions**: Comprehensive test coverage across unit and integration layers.

### Frontend
- **React 18 / 19 with TypeScript**: Declarative UI with strict compile-time type verification (`strict: true`, no `any`).
- **Vite**: Rapid Hot Module Replacement (HMR) and optimized Rollup production builds.
- **Tailwind CSS**: Utility-first styling for accessible, responsive layout without runtime CSS-in-JS overhead.
- **TanStack Query (React Query)**: Declarative server-state caching, automatic refetching, and background synchronization (starting Phase 1).
- **Vitest & React Testing Library**: Component unit and behavioral testing.

### Infrastructure & DevOps
- **PostgreSQL 16**: Relational storage supporting row-level locking, JSONB vector data, and temporal intervals.
- **Docker & Docker Compose**: Deterministic local development environment with automatic service healthchecks.
- **GitHub Actions**: Continuous integration running backend builds, tests, frontend linting, and Docker config validation on every commit.

---

## 7. High-Level System Architecture

```mermaid
flowchart TB
    subgraph Client ["Client Browser (Presentation Layer)"]
        SPA["React SPA (TypeScript + Vite + Tailwind)\n- System Status Dashboard\n- Interactive Seating Canvas\n- Admin & Coordinator Portals"]
    end

    subgraph BackendGateway ["ASP.NET Core 10 Application (Modular Monolith)"]
        API["CampusVenue.Api\nEntry Point & Middleware Pipeline"]

        subgraph Pipeline ["Cross-Cutting Middleware"]
            EX["GlobalExceptionHandler (RFC 7807)"]
            CORS["Strict CORS Whitelist"]
            HC["HealthCheckService (/health)"]
            SWAG["OpenAPI / Swagger Engine"]
        end

        subgraph Modules ["Feature-Oriented Business Modules"]
            MOD_ID["Identity & Roles\n(Phase 1A/1B)"]
            MOD_ORG["Organizations\n(Phase 1C)"]
            MOD_FAC["Facilities & Spaces\n(Phase 2)"]
            MOD_RES["Reservations & Buffers\n(Phases 3-4)"]
            MOD_EVT["Events & Sessions\n(Phase 6)"]
            MOD_REG["Registrations & Tickets\n(Phase 7)"]
            MOD_SEA["2D Seating & Concurrency\n(Phases 8-9)"]
            MOD_NOT["Notifications & SignalR\n(Phase 10)"]
        end
    end

    subgraph Data ["Data Storage & Services"]
        PG[("PostgreSQL 16\n- campusvenue_dev\n- Persistent Named Volume\n- Row-Level Locking")]
    end

    SPA -->|"HTTP REST & JSON"| API
    SPA -.->|"WebSockets (SignalR)"| API
    API --> Pipeline
    Pipeline --> Modules
    Modules -->|"EF Core 10 / Npgsql"| PG
```

---

## 8. Modular Backend Structure

The backend avoids arbitrary technical layers (Controllers/Services/Repositories) across the entire application. Instead, it partitions functionality into business modules, with internal vertical slices:

```
backend/CampusVenue.Api/
├── Common/                          # Shared envelopes (ApiResponse), models, records
├── Infrastructure/
│   ├── Data/                        # CampusVenueDbContext (EF Core configuration)
│   ├── Health/                      # Health check registration & JSON formatting
│   └── Middleware/                  # GlobalExceptionHandler (RFC 7807 Problem Details)
├── Modules/                         # Business modules (defined in Modules/MODULES.md)
│   ├── Identity/                    # (Phase 1A/1B) Authentication & RBAC
│   ├── Organizations/               # (Phase 1C) Faculties, departments, societies
│   ├── Facilities/                  # (Phases 1C, 2, 5) Buildings, rooms, capabilities, media, availability & recommendations
│   ├── Reservations/                # (Phase 1C.2–1C.3) Booking workflows, approvals & exclusion constraints
│   ├── Events/                      # (Phase 6) Event publishing & sessions
│   ├── Registrations/               # (Phase 7) Participant tickets & admission modes
│   ├── Seating/                     # (Phases 8-9) 2D vector layouts & seat holds
│   └── Notifications/               # (Phase 10) Out-of-band alerts & SignalR
└── Program.cs                       # Minimal API bootstrapping & pipeline config
```

---

## 9. Main Business Workflows (Future Phases)

```mermaid
sequenceDiagram
    autonumber
    actor Coordinator as Event Coordinator
    participant System as CampusVenue API
    participant DB as PostgreSQL
    actor Admin as Facility Admin
    actor Attendee as Student / Attendee

    Note over Coordinator,Admin: 1. Venue Reservation Workflow (Phases 3 & 4)
    Coordinator->>System: Submit Reservation Request (Space, Time, Setup/Cleanup Buffer)
    System->>DB: Check Timetable Blocks & Confirmed Overlaps
    alt Has Schedule Conflict
        System-->>Coordinator: 409 Conflict (Conflict details & suggestion)
    else Slot Available
        System->>DB: Insert Reservation (Status: UnderReview)
        System-->>Admin: Alert Pending Approval
    end
    Admin->>System: Review & Approve Reservation
    System->>DB: Update Status to Approved

    Note over Coordinator,Attendee: 2. Event Publishing & Ticket Allocation (Phases 6 & 9)
    Coordinator->>System: Publish Event & Attach 2D Seating Layout
    Attendee->>System: Request 10-Minute Hold on Seat B14
    System->>DB: Acquire Row-Lock on Seat B14 (Prevent Race Condition)
    System-->>Attendee: 200 OK (Hold Token, 10:00 Countdown)
    Attendee->>System: Confirm Registration with Hold Token
    System->>DB: Assign Allocation & Generate Ticket QR
    System-->>Attendee: Confirmation & Ticket Pass
```

---

## 10. Requirements and Prerequisites

Before running CampusVenue locally, ensure you have:

- **Operating System**: Windows 10/11, macOS, or Linux.
- **Docker**: Docker Desktop (Windows/macOS) or Docker Engine (Linux) v24+.
- **Node.js**: v20 LTS (minimum v18+) & `npm` v10+.
- **.NET SDK**: .NET 10.0 SDK installed on host, **or** Docker to execute builds within the official Microsoft .NET 10 SDK container (`mcr.microsoft.com/dotnet/sdk:10.0-alpine`).
- **Git**: v2.40+.

---

## 11. Local Installation Instructions

1. **Clone or Navigate to the repository**:
   ```bash
   cd E:\CampusVenue
   ```

2. **Configure environment settings**:
   ```powershell
   Copy-Item .env.example .env
   ```

3. **Install Frontend dependencies**:
   ```powershell
   cd frontend
   npm install
   cd ..
   ```

---

## 12. Environment Configuration

CampusVenue uses environment variables for configuration. The table below lists the essential variables defined in `.env.example`:

| Variable | Default Value | Description |
| -------- | ------------- | ----------- |
| `ASPNETCORE_ENVIRONMENT` | `Development` | ASP.NET Core hosting environment. |
| `POSTGRES_DB` | `campusvenue_dev` | Local database name. |
| `POSTGRES_USER` | `campusvenue_user` | Local database user. |
| `POSTGRES_PASSWORD` | `campusvenue_dev_secret_change_me` | Local development password. |
| `POSTGRES_PORT` | `5432` | Exposed PostgreSQL port on host. |
| `ConnectionStrings__DefaultConnection` | `Host=localhost;...` | PostgreSQL connection string for API. |
| `VITE_API_BASE_URL` | `http://localhost:5000` | Backend API base URL for frontend client. |
| `AllowedCorsOrigins` | `http://localhost:3000` | Whitelisted CORS origins for API requests. |
| `VenueMediaStorage__Provider` | `Local` | Storage provider (`Local` default for development/testing; `CloudflareR2` for private R2 object storage). |
| `VenueMediaStorage__R2__Endpoint` | `https://<account_id>.r2.cloudflarestorage.com` | Cloudflare R2 S3-compatible endpoint placeholder. |
| `VenueMediaStorage__R2__BucketName` | `campusvenue-media` | Target private R2 bucket name. |
| `VenueMediaStorage__R2__Region` | `auto` | Cloudflare R2 region (`auto`). |
| `VenueMediaStorage__R2__AccessKeyId` | *(placeholder)* | Restricted R2 API token access key ID (use `.env` or `dotnet user-secrets`). |
| `VenueMediaStorage__R2__SecretAccessKey` | *(placeholder)* | Restricted R2 API token secret access key (use `.env` or `dotnet user-secrets`). |

### Venue Media Storage & Cloudflare R2 Configuration Guide

1. **Create a Private R2 Bucket** (Cloudflare Dashboard &rarr; R2 Object Storage &rarr; **Create bucket**):
   - Name the bucket `campusvenue-media` with public access **disabled** (`R2.dev` subdomain disabled). CampusVenue serves media strictly through authorized `/api/venues/{venueId}/media/{mediaId}/content` endpoints.
2. **Generate Restricted R2 Credentials** (R2 &rarr; **Manage R2 API Tokens** &rarr; **Create API Token**):
   - Grant **Object Read & Write** permissions scoped strictly to the `campusvenue-media` bucket and record the S3 endpoint (`https://<account_id>.r2.cloudflarestorage.com`), Access Key ID, and Secret Access Key.
3. **Configure Local Development (`LocalFileMediaStorage`)**:
   - Default configuration in `appsettings.Development.json` uses `"Provider": "Local"` and `"RootPath": "storage/venue-media"` under the `VenueMediaStorage` section (or `/app/storage/venue-media` backed by the `campusvenue_media` named Docker volume in `docker-compose.yml`).
4. **Configure R2 Storage via .NET User Secrets / Environment Variables**:
   ```powershell
   dotnet user-secrets set "VenueMediaStorage:Provider" "CloudflareR2" --project backend/CampusVenue.Api
   dotnet user-secrets set "VenueMediaStorage:R2:Endpoint" "https://<account_id>.r2.cloudflarestorage.com" --project backend/CampusVenue.Api
   dotnet user-secrets set "VenueMediaStorage:R2:BucketName" "campusvenue-media" --project backend/CampusVenue.Api
   dotnet user-secrets set "VenueMediaStorage:R2:Region" "auto" --project backend/CampusVenue.Api
   dotnet user-secrets set "VenueMediaStorage:R2:AccessKeyId" "<access_key_id>" --project backend/CampusVenue.Api
   dotnet user-secrets set "VenueMediaStorage:R2:SecretAccessKey" "<secret_access_key>" --project backend/CampusVenue.Api
   ```
   > [!NOTE]
   > Keeping `VenueMediaStorage:Provider` set to `Local` remains the default in `appsettings*.json` and `.env.example`. When set to `CloudflareR2`, `MediaStorageOptionsValidator` validates all `VenueMediaStorage:R2:*` settings (`https://` `Endpoint`, `BucketName`, `Region`, `AccessKeyId`, `SecretAccessKey`) at startup via `.ValidateOnStart()`.
5. **Test an Upload & Authorized Retrieval**:
   - Sign in as an MFA-verified `UniversityAdmin` or assigned `FacilityAdmin`, open **Venues & Availability** &rarr; **Calendar & Rules** &rarr; **Photo Gallery**, upload a JPEG/PNG/WebP photo, verify metadata/caption editing, and confirm `GET /api/venues/{venueId}/media/{mediaId}/content` streams bytes with `200 OK` (`403 Forbidden` for `Draft` photos accessed by non-managers).

---

## 13. Running the Application & PostgreSQL

### Step 1: Start PostgreSQL via Docker Compose
```powershell
docker compose up -d postgres
```
Verify PostgreSQL is healthy:
```powershell
docker compose ps
```

### Step 2: Run Backend API
- **Option A (Host .NET 10 SDK)**:
  ```powershell
  cd backend/CampusVenue.Api
  dotnet run
  ```
- **Option B (Docker .NET 10 SDK Container)**:
  ```powershell
  docker compose up -d --build backend
  ```

API starts on `http://localhost:5000`. Test the health endpoint:
```powershell
Invoke-RestMethod http://localhost:5000/health
```

### Step 2b: Seed a Development Test User (Phase 1A.1)
In Development mode, provision a local test user using Identity's `UserManager` (passwords are supplied locally and never committed):
```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project backend/CampusVenue.Api -- `
  --seed-dev-user-email "coordinator@campus.internal" `
  --seed-dev-user-password "CampusVenue2026!"
```

### Step 2c: Operator-Only University Administrator Elevation (Phase 1B.1)
Grant the `UniversityAdmin` role to an existing confirmed test account via an explicit one-time operator CLI command. This command executes the role elevation and immediately exits (without running the web server). Regular API startup contains zero automatic elevation paths, ensuring a restart cannot restore privileges that were revoked:
```powershell
# Explicit one-time operator CLI command (elevates account and immediately exits with exit code 0):
dotnet run --project backend/CampusVenue.Api -- --grant-admin-email "admin@campus.internal"
```
> [!NOTE]
> The target account must already exist and have confirmed its email address. Nonexistent or unconfirmed accounts are rejected. The web server does not start when `--grant-admin-email` is specified. After running the operator command, start the server normally with `dotnet run --project backend/CampusVenue.Api`.

### Step 3: Run Frontend Single Page App
In a separate terminal:
```powershell
cd frontend
npm run dev
```
Open your browser at `http://localhost:3000`.

---

## 14. Database Migration Guidance

All schema modifications are tracked through EF Core code-first migrations.
During **Phase 0**, no speculative business tables are created. In Phase 1+, use these standard commands:

```powershell
# Create a new migration for a feature
dotnet ef migrations add <MigrationName> --project backend/CampusVenue.Api

# Apply pending migrations to the local database
dotnet ef database update --project backend/CampusVenue.Api

# Generate an idempotent SQL migration script for review
dotnet ef migrations script --idempotent --project backend/CampusVenue.Api -o migration.sql
```

---

## 15. Testing Commands

### Backend Automated Tests
Execute the xUnit suite against the isolated `campusvenue_test` PostgreSQL container (`campusvenue-test-postgres`, port `5434`, never `campusvenue_dev`):
```powershell
# Verify SDKs, Docker, PostgreSQL, and environment configuration:
.\scripts\doctor.ps1

# Prepare local environment (user PATH, .env, dev & isolated test DB):
.\scripts\setup.ps1

# Configure isolated test DB automatically and run backend tests:
.\scripts\test-backend.ps1
```

### Frontend Automated Tests & Linting
Execute the Vitest suite and TypeScript check:
```powershell
cd frontend
npm run typecheck # TypeScript strict type checking (tsc --noEmit)
npm run lint      # ESLint 9 code quality and React Hook validation
npm run test      # Vitest component test suite
npm run build     # Production bundle verification
```

---

## 16. Docker Development Commands

```powershell
# Build and run all services (PostgreSQL, Backend API, Frontend SPA)
docker compose up --build -d

# Run only PostgreSQL in background
docker compose up -d postgres

# Inspect live container logs
docker compose logs -f

# Stop all containers (preserving persistent database volume)
docker compose down

# Stop and wipe database volume (full reset)
docker compose down -v
```

---

## 17. Current CI Status

CampusVenue includes a multi-job Continuous Integration pipeline implemented in [`.github/workflows/ci.yml`](.github/workflows/ci.yml):

- **Backend CI Job**: Runs on Ubuntu with a dedicated PostgreSQL 16 test service container (`campusvenue_test`), sets up .NET 10.0 SDK (`10.0.x`, constrained by `global.json`), restores NuGet dependencies, compiles in `Release` configuration, and executes all unit, integration, and security tests against the isolated PostgreSQL test database.
- **Frontend CI Job**: Sets up Node.js 20, runs clean install (`npm ci`), executes TypeScript linting, runs Vitest component tests, and builds the production distribution bundle.
- **Infrastructure CI Job**: Runs `docker compose config` to guarantee Docker Compose syntax and service configurations remain valid.

---

## 18. Security & Configuration Considerations

1. **Zero Secret Commits**: Real passwords, tokens, and keys are strictly excluded via `.gitignore`. `.env.example` provides safe development placeholders only.
2. **Server-Side Authorization Invariants**: Client applications are never trusted for authorization decisions. Role and organization permissions are evaluated on every mutating endpoint.
3. **CORS Hardening**: CORS policies are restricted to explicitly configured origin URLs (`AllowedCorsOrigins`).
4. **Information Leakage Prevention**: In production mode, RFC 7807 Problem Details mask internal database syntax errors and stack traces. Structured logs never record raw passwords or personal sensitive data.

---

## 19. Development Roadmap Summary

CampusVenue adheres to a structured, 13-phase engineering roadmap:
- **Phase 0 (Completed & Verified)**: Enterprise Foundation, Rules, Architecture, CI, and Documentation.
- **Phase 1 (Completed & Verified)**: Identity, Roles, and Revised Booking Pilot (Slices 1A, 1B, 1C).
- **Phase 2 (Completed & Verified)**: Buildings, Structured Capabilities, and Venue Media (`LocalFileMediaStorage` & `CloudflareR2MediaStorage`).
- **Phase 3 (Core Delivered via Phase 1C.1 & 1C.3)**: Availability Calendar and Scheduling Buffer Constraints (recurring semester rules remain planned).
- **Phase 4 (Delivered via Phase 1C.2 & 1C.3)**: Coordinator Space Requests and Approval Workflow (live SignalR/SMTP relay planned in Phase 10).
- **Phase 5 (Completed & Verified)**: Explainable Venue Recommendations Engine (`POST /api/venues/recommendations` & `VenueRecommendationsPanel`).
- **Phase 6 (Completed & Verified)**: Event Creation, Multi-Session Scheduling, Banners, and Public Calendar (`Events` module & `EventsScreen`).
- **Phase 7 (Completed & Verified)**: Participant Registration, Admission Modes (`GeneralAdmission`, `AssignedSeating`, `Open`), Concurrency-Safe Capacity Protection, and Data Protection Digital QR Tickets (`Registrations` module & `EventsScreen`).
- **Phase 8**: Interactive 2D Hall Layout Editor.
- **Phase 9**: Concurrent-Safe Seat Reservation and Allocation Engine.
- **Phase 10**: Real-Time Updates via SignalR and Reliable Notifications.
- **Phase 11**: Attendance Check-In via QR Codes and Audit History.
- **Phase 12**: Cloud Deployment, Observability, and Security Hardening.
- **Phase 13**: Optional 3D Hall Sightline Visualization.

See [docs/product/roadmap.md](docs/product/roadmap.md) for detailed deliverables, API contracts, and acceptance criteria for every milestone.

---

## 20. Documentation Index

- **Product Specifications**:
  - [Product Requirements Specification](docs/product/requirements.md)
  - [Comprehensive 13-Phase Roadmap](docs/product/roadmap.md)
- **Architecture & Design**:
  - [System Architecture & C4 Diagrams](docs/architecture/system-architecture.md)
  - [Backend Module Boundaries](backend/CampusVenue.Api/Modules/MODULES.md)
- **Architecture Decision Records (ADRs)**:
  - [ADR 0001: Modular Monolith Architecture](docs/architecture/adr/0001-modular-monolith-over-microservices.md)
  - [ADR 0002: Vertical Slice Architecture](docs/architecture/adr/0002-vertical-slice-architecture.md)
  - [ADR 0003: PostgreSQL and EF Core](docs/architecture/adr/0003-postgresql-and-efcore.md)
  - [ADR 0004: RESTful APIs and SignalR](docs/architecture/adr/0004-rest-api-and-signalr.md)
  - [ADR 0005: React, TypeScript, and Vite Frontend](docs/architecture/adr/0005-react-typescript-vite-frontend.md)
  - [ADR 0006: CI/CD & Initial Container Strategy](docs/architecture/adr/0006-ci-cd-and-deployment-strategy.md)
- **Developer Guides**:
  - [Local Development Setup](docs/development/local-setup.md)
  - [Realistic Demo Dataset & Browser Testing Guide](docs/development/demo-data.md)
  - [Coding & Naming Conventions](docs/development/conventions.md)
  - [Testing & Quality Assurance Strategy](docs/testing/testing-strategy.md)
  - [Docker & Container Infrastructure Guide](docs/deployment/docker-compose-guide.md)
  - [Phase 0 Completion Report](docs/progress/phase-0-completion.md)
  - [Phase 1A.1 Completion Report (Auth Core)](docs/progress/phase-1a1-completion.md)
  - [Phase 1A.2 Completion Report (Registration & Email)](docs/progress/phase-1a2-completion.md)
  - [Phase 1A.3 Completion Report (Password Reset)](docs/progress/phase-1a3-completion.md)
  - [Phase 1A.4 Completion Report (Password Change)](docs/progress/phase-1a4-completion.md)
  - [Phase 1A.5 Completion Report (Sign Out Everywhere)](docs/progress/phase-1a5-completion.md)
  - [Phase 1A.6 Completion Report (Authenticator MFA)](docs/progress/phase-1a6-completion.md)
  - [Phase 1B.1 Completion Report (User Directory)](docs/progress/phase-1b1-completion.md)
  - [Phase 1B.2 Completion Report (Staff Roles)](docs/progress/phase-1b2-completion.md)
  - [Phase 1C Slice 1 Completion Report (Venue Catalog & Availability)](docs/progress/phase-1c-slice1-completion.md)
  - [Phase 1C Slice 2 Completion Report (Booking Requests & Venue Review)](docs/progress/phase-1c-slice2-completion.md)
  - [Phase 1C Slice 3 Completion Report (Booking Confirmation & Overlap Constraints)](docs/progress/phase-1c-slice3-completion.md)
  - [Phase 2.2.1 Completion Report (Structured Venue Capabilities)](docs/progress/phase-2-2-1-completion.md)
  - [Phase 2.2.2 Completion Report (Venue Media Management)](docs/progress/phase-2-2-2-completion.md)
  - [Phase 5 Completion Report (Explainable Venue Recommendations)](docs/progress/phase-5-completion.md)
  - [Phase 6 Completion Report (Event Creation & Publication)](docs/progress/phase-6-completion.md)
  - [Phase 7 Completion Report (Participant Registration & Admission Modes)](docs/progress/phase-7-completion.md)
- **Governance**:
  - [Antigravity Engineering Directives](AGENTS.md)
  - [Contributing Guidelines](CONTRIBUTING.md)
  - [Security Policy](SECURITY.md)

---

## 21. Project Status & Known Limitations

- **Current Status**: **Phase 7 Completed & Verified (Participant Registration & Admission Modes)**; **Phase 2.2.2 Cloudflare R2 Live Integration Verified**.
- **Implemented Capabilities**:
  - ASP.NET Core Identity authentication with same-origin HttpOnly cookies (`CampusVenue.Auth`), MFA enrollment with local vector QR codes, recovery codes, and `UniversityAdminWithMfa` policy.
  - Operator-only administrative elevation CLI and audited staff role management (`FacilityAdmin`, `EventCoordinator`) with concurrency conflict detection.
  - Unified venue catalog supporting central halls (*Civil Auditorium / J.G. Hall*) and department rooms (*Faculty of Business Room 101*) with operating hours, building directory assignment, and configurable buffers.
  - Structured venue capabilities (`EquipmentType`, `VenueEquipment`, `AccessibilityFeature`, `VenueAccessibilityFeature`) with normalized unique catalog codes, positive equipment quantities, active/inactive catalog lifecycle, safe deletion, atomic idempotent capability replacement, and reusable `VenueCapabilitiesPanel` / `VenueCapabilitiesEditor` UI components.
  - Venue media management (`VenueMedia`, `PendingMediaDeletion`, `IMediaStorage`, `LocalFileMediaStorage`, `CloudflareR2MediaStorage`, `MediaDeletionService`, `PendingMediaDeletionWorker`) with streaming image signature/dimension validation, captions, alt text, categories, `Draft`/`Published` visibility, cover uniqueness, Docker named volume `campusvenue_media`, and `VenueMediaGallery` / `VenueMediaUploader` / `VenueMediaManager` UI components.
  - Verified calendar coverages and facility-scoped blockouts (preventing unassigned facility staff from modifying other venues).
  - Temporal availability engine calculating full occupied intervals (`[Start - Setup, End + Cleanup]`), detecting direct and buffer-only collisions, and returning `Available`, `Unavailable`, or `Availability unverified`.
  - Deterministic explainable venue recommendations (`POST /api/venues/recommendations`) reusing `AvailabilityService` and `FacilitiesAuthorizationService`, scoring eligible venues on a transparent 100-point rubric (`Capacity Fit`, `Equipment Match`, `Accessibility Fit`, `Schedule & Buffer Fit`, `Readiness & Preferences`) with structured rejection reasons and React `VenueRecommendationsPanel` integration.
  - General venue rules management (`GeneralRules` text on `Venue`) protected by `FacilitiesAuthorizationService` (`UniversityAdminWithMfa` or assigned `FacilityAdmin`).
  - Booking request submission, manager review queue, condition negotiation, final coordinator booking confirmation, and PostgreSQL `btree_gist` exclusion constraints (`confirmed_reservations`).
  - Dedicated `Events` module (`Event`, `EventReservation`, `EventSession`) with coordinator ownership authorization, Draft/Published lifecycle, multi-session scheduling bounded inside `ConfirmedReservation` event windows with PostgreSQL `ex_event_sessions_reservation_range` exclusion constraints, event banner uploads/streaming via shared `IMediaStorage` / `ImageUploadValidator` / `IMediaDeletionService`, public event catalog & monthly campus calendar (`PublicEventsCalendar`), and coordinator management UI (`EventManagementPanel`).
  - Dedicated `Registrations` module (`EventRegistrationQuota`, `EventRegistration`, `EventTicket`) integrated via explicit `IEventLookupService` and `IEventRegistrationQueryService` interfaces supporting `GeneralAdmission` (capped, immediate Data Protection SVG QR digital tickets via `QRCoder`), `AssignedSeating` (`AwaitingSeatSelection` capacity reservation pending Phases 8–9 2D seat selection), and `Open` admission ("No registration required"), backed by PostgreSQL row-locked quota updates, partial unique active-registration index, participant cancellation + ticket revocation, coordinator attendee rosters, and React registration/ticket views (`MyRegistrationsPanel`, `TicketQrModal`, `EventAttendeesPanel`, `AdmissionConfigFields`).
  - Forward-only EF Core migrations through `20261212160735_AddRegistrationsAndAdmissionModes` with snake_case tables, check constraints, unique/partial-unique indexes, GiST exclusion constraints, and foreign keys.
  - Interactive React catalog view with building filter, venue media gallery/lightbox, structured capability panels, explainable venue finder, live availability drawer, submission modal, "My Requests" tracker, "Review Queue" dashboard, management subviews, and "Events & Calendar" + "My Registrations & Tickets" portal.
- **Known Limitations & Planned Scope**:
  - `AssignedSeating` events reserve capacity in `AwaitingSeatSelection` state without issuing admission-valid tickets or inventing seat numbers; interactive 2D layout design (Phase 8) and concurrent seat holds/allocation (Phase 9) remain planned.
  - QR attendance check-in/scanning (Phase 11), real-time SignalR broadcasts, and external SMTP email delivery (Phase 10) remain planned; emails are captured in the local Dev Mailbox (`/dev/mailbox`).
  - Pending booking requests do not block the availability calendar.
  - Recurring semester calendar block rules (from legacy Phase 3 wording) are not yet implemented; calendar blocks represent discrete UTC time windows.
  - Live Cloudflare R2 object storage integration has been verified by the developer with user-provided credentials; CI/automated tests continue using `ControlledS3Server` and `LocalFileMediaStorage` so no cloud credentials are needed in automation.
  - Asynchronous thumbnail generation is deferred to a dedicated follow-up improvement.
  - Geographic/proximity ranking is intentionally excluded because `Building` entities do not yet store campus coordinates or floor/zone metadata.

---

## 22. Future Improvements (Post-Phase 12)

- Multi-institution federation (allowing cross-university symposiums).
- Native calendar integration (iCal, Google Calendar, Outlook synchronization).
- Automated timetable sync with institutional Student Information Systems (SIS).
- Mobile event management app for field staff badge scanning.

---

## 23. Troubleshooting

### Port 5432 or 5000 is already in use
If another PostgreSQL instance is running on your host, edit `.env`:
```ini
POSTGRES_PORT=5433
ConnectionStrings__DefaultConnection=Host=localhost;Port=5433;Database=campusvenue_dev;...
```

### Docker health check fails on PostgreSQL
Check container logs:
```powershell
docker compose logs postgres
```
Verify disk permissions and restart the service with `docker compose restart postgres`.

### Frontend fails to proxy `/health`
Ensure the backend API is running on port 5000 before initiating the frontend dev server. If using Docker Compose, access the frontend at `http://localhost:3000` which automatically routes `/health` to `http://backend:5000/health`.
