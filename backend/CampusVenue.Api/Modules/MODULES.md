# CampusVenue Backend Module Boundaries & Conventions

This directory defines the boundary structure for all business modules in the **CampusVenue Modular Monolith**.

In accordance with Phase 0 directives, no empty dummy classes or superficial placeholder services are created. Instead, this specification establishes the code organization, dependency contracts, and vertical slice layout that each phase will populate.

---

## 1. Module Boundaries Overview

| Module Name | Domain Scope | Scheduled Phase | Key Invariants & Responsibilities |
| ----------- | ------------ | :-------------: | --------------------------------- |
| `Identity` | Authentication, tokens, password hashing, role permissions | Phase 1 *(Implemented)* | Verifies user authenticity, issues secure cookies/JWTs, manages RBAC claims. |
| `Organizations` | University hierarchy, departments, student societies | Phase 1 *(Core roles in Identity)* | Enforces organizational tenancy and coordinator assignment scopes. |
| `Facilities` | Physical assets: buildings, floors, rooms, equipment, space types | Phases 1C, 2 & 5 *(Implemented)* | Maintains authoritative space catalog, capacities, audio-visual tags, availability, and venue recommendations. |
| `Reservations` | Timetable constraints, reservation requests, approvals | Phases 1C.2–1C.3 *(Implemented)* | Prevents schedule overlap (including setup/cleanup buffers), state machine transitions, and GiST exclusion constraints. |
| `Events` | Event records, multi-session schedules, admission config, public publishing | Phases 6 & 7 *(Implemented)* | Coordinates sessions against approved reservations, controls event lifecycle and admission window/capacity policies. |
| `Registrations` | Participant admissions, quotas, digital tickets, QR codes | Phase 7 *(Implemented)* | Enforces `GeneralAdmission` / `AssignedSeating` (`AwaitingSeatSelection`) / `Open` admission modes, PostgreSQL row-locked quota concurrency, digital QR ticket issuance/revocation, and coordinator attendee rosters. |
| `Seating` | 2D vector layouts, versioning, high-concurrency seat holds | Phases 8 & 9 *(Planned)* | Manages 10-minute seat holds using serializable/row-level locks to guarantee zero double-bookings. |
| `Notifications` | Asynchronous email alerts, SignalR real-time broadcasts | Phase 10 *(Planned)* | Dispatches out-of-band emails and broadcasts WebSocket state updates. |

---

## 2. Vertical Slice Internal Structure (To Be Populated per Phase)

When a phase begins, the module adopts the vertical slice convention:

```
Modules/<ModuleName>/
├── Models/             # Domain entities, value objects, domain invariants
├── Features/           # Vertical slices for use cases
│   ├── Create<Feature>/
│   │   ├── Create<Feature>Endpoint.cs  # HTTP mapping & OpenAPI docs
│   │   ├── Create<Feature>Command.cs   # Request DTO & validation
│   │   └── Create<Feature>Handler.cs   # Business logic & DbContext operation
│   └── Get<Feature>/
│       ├── Get<Feature>Endpoint.cs
│       └── Get<Feature>Query.cs
└── Configurations/     # EF Core IEntityTypeConfiguration<T>
```

---

## 3. Inter-Module Interaction Rules

1. **No Cross-Module Database Table Access**: A slice in `Reservations`, `Events`, or `Registrations` must not directly query or mutate tables owned by another module outside explicit module boundaries.
2. **Explicit Contracts**: Inter-module communication proceeds through defined internal service interfaces:
   - `IConfirmedReservationLookupService` (`Modules/Reservations/Services/`): exposes read-only confirmed reservation metadata to `Events`.
   - `IEventLookupService` (`Modules/Events/Services/`): exposes event admission/session read projections and `LockAndGetForRegistrationAsync` (`SELECT id FROM events ... FOR UPDATE`) to `Registrations`.
   - `IEventRegistrationQueryService` (`Modules/Registrations/Services/`): exposes active/confirmed/awaiting-seat/cancelled counts and `SyncQuotaInCurrentTransactionAsync` to `Events` without coupling `Events` directly to `event_registrations` / `event_registration_quotas`.
3. **Database Transactions**: Cross-slice operations requiring atomic guarantees (e.g., locking `events(id)` alongside updating `event_registration_quotas`, creating `event_registrations` + `event_tickets`, or synchronizing `Events` admission capacity/mode updates) coordinate within explicit `CampusVenueDbContext` execution-strategy transactions.

---

## 4. Phase 7 Vertical Slice Layout (`Registrations` & `Events`)

- **`Modules/Registrations/`**:
  - `Domain/`: `EventRegistrationQuota`, `EventRegistration`, `EventTicket`, `RegistrationStatus`, `TicketStatus`, `RegistrationWindowStatus`
  - `Configurations/`: EF Core snake_case mappings, FKs, check constraints, and partial unique index (`ux_event_registrations_event_participant_active`)
  - `Services/`: `IEventRegistrationQueryService`, `EventRegistrationQueryService`, `RegistrationsAuthorizationService`, `TicketQrCodeService`, `RegistrationMappingHelpers`
  - `Features/`: `Availability/`, `Register/`, `Cancel/`, `MyRegistrations/`, `Tickets/`, `CoordinatorManagement/`
- **`Modules/Events/` Extensions**:
  - `Services/`: `IEventLookupService`, `EventLookupService`, `EventValidationHelper.ValidateAdmissionConfiguration`
  - `Features/Management/`, `Features/Sessions/`, `Features/PublicCatalog/`: admission mode configuration, safety guards against active registrations, and public remaining capacity projections.
