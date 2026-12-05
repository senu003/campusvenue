# Phase 2.2.2 Completion & Verification Report

## Status: Local Storage & Independent Improvements Verified (Cloudflare R2 SDK Adapter Deferred Pending NuGet Restore)
**Milestone**: Phase 2.2.2 — Venue Media Management<br />
**Project**: CampusVenue (University Venue Reservation & Event Management Platform)<br />
**Branch**: `feat/phase-2-2-2-venue-media`<br />
**Date**: 2026-12-05

---

## 1. Architecture & Storage Decisions

1. **Provider-Agnostic Storage Abstraction (`IMediaStorage`)**:
   - `IMediaStorage`, `MediaFileStreamResult`, `MediaStorageOptions`, `CloudflareR2Options`, and `MediaStorageOptionsValidator` reside under `backend/CampusVenue.Api/Infrastructure/Storage/`.
   - `LocalFileMediaStorage` provides local filesystem persistence for development and automated testing, enforcing canonical path-traversal checks (`ResolveSafePath`), strict key segment validation, cancellation token propagation, and atomic temp-file writes (`File.Move`).
   - `MediaStorageOptionsValidator` validates configuration at startup via `.ValidateOnStart()`, verifying numeric limits, `Local` root paths, and all `CloudflareR2` settings (`https://` `Endpoint`, `BucketName`, `Region`, `AccessKeyId`, `SecretAccessKey`) when `Provider = "CloudflareR2"`.
   - **Temporary Cloudflare R2 Deferral**: `AWSSDK.S3` could not be installed/restored because `api.nuget.org` DNS resolution failed in this offline environment and `AWSSDK.S3` is absent from the local NuGet cache. Per engineering standards, no unverified SDK reference or custom AWS SigV4 implementation was introduced; `Program.cs` preserves provider selection through DI and fails fast if `CloudflareR2` is selected before `AWSSDK.S3` is wired.

2. **Streaming Validation & Security (`ImageValidationHelper` + `PrefixedBoundedStream`)**:
   - Client-supplied filenames and `Content-Type` headers are never trusted.
   - `ImageValidationHelper` inspects only the bounded image header prefix (up to 64 KB initially, expanding up to 512 KB only when JPEG EXIF/ICC segments precede SOF) to validate **JPEG** (`image/jpeg`), **PNG** (`image/png`), and **WebP** (`image/webp`) magic-byte signatures and image dimensions, rejecting spoofed extensions/SVGs (`415 Unsupported Media Type`), empty/corrupted files (`400`), oversized files (`413 Payload Too Large`), and invalid dimensions (`422 Unprocessable Entity`).
   - `PrefixedBoundedStream` streams the header prefix followed by the underlying request stream directly into `IMediaStorage.SaveAsync` with mid-stream size enforcement (`MediaPayloadTooLargeException`), avoiding loading entire large files into managed heap memory.
   - Storage keys use 192-bit `RandomNumberGenerator` hex identifiers (`venues/{venueId:N}/{randomHex}{canonicalExt}`) and are never exposed in public/gallery API responses.

3. **Storage Reliability & Durable Deletion Retry Outbox**:
   - PostgreSQL transactions do not make external object storage operations atomic; instead, CampusVenue pairs row-level venue locks (`SELECT id FROM venues WHERE id = @venueId FOR UPDATE`) with explicit compensating rollback and a durable PostgreSQL deletion outbox (`PendingMediaDeletion`):
     - Failed multi-file uploads or DB persistence failures trigger immediate compensating storage rollback (`MediaDeletionService.TryCleanupRollbackAsync`), persisting outbox rows if rollback deletion itself fails.
     - Replacements (`PUT /{mediaId}`) and deletions (`DELETE /{mediaId}`) enqueue `PendingMediaDeletion` inside the PostgreSQL transaction before committing, execute immediate deletion post-commit, and retain the outbox record with exponential backoff (`AttemptCount`, `LastError`, `NextRetryAtUtc`) if storage deletion fails.
     - `PendingMediaDeletionWorker` (`BackgroundService` using `PeriodicTimer`) retries due deletions automatically every minute without Redis/Kafka, and MFA-verified `UniversityAdmin` operators can inspect and trigger retries via `GET /api/media/pending-deletions` and `POST /api/media/pending-deletions/retry`.

4. **Thumbnail Processing Assessment (Deferred)**:
   - Evaluated server-side asynchronous thumbnail generation. Properly implementing non-blocking thumbnail derivatives requires a maintained cross-platform image-processing library (e.g., `SixLabors.ImageSharp` or `SkiaSharp`), durable thumbnail job status tracking, derivative storage keys, and Alpine native/runtime validation.
   - Because external NuGet packages cannot be restored in this environment and the current gallery serves at most 20 validated photos per venue (max 5 MB each) with `Cache-Control: private, max-age=3600` and HTTP range streaming, asynchronous thumbnail generation is **deferred** to a dedicated follow-up milestone so zero unverified dependencies or premature complexity are added.

---

## 2. Database Schema & Migrations

**Forward-Only Migrations**:
1. `20261203135526_AddVenueMedia.cs` — Creates `venue_media` with UUID PK `pk_venue_media`, FKs (`CASCADE` on `venues`, `RESTRICT` on `users`), size/dimension/sort-order check constraints, `ux_venue_media_storage_key`, `ux_venue_media_venue_sort_order`, and partial unique cover index `ux_venue_media_venue_cover` (`WHERE is_cover = true`).
2. `20261205164302_AddVenueMediaMetadataAndDeletionQueue.cs`:
   - Adds `caption` (`varchar(500)`), `alt_text` (`varchar(300)`), `category` (`varchar(50)`, check constraint `ck_venue_media_category`), `publication_status` (`varchar(30)`, check constraint `ck_venue_media_publication_status`), and index `ix_venue_media_venue_publication_status` to `venue_media`.
   - Creates `pending_media_deletions` (`pk_pending_media_deletions`, `ck_pending_media_deletions_attempt_nonnegative`, `ux_pending_media_deletions_storage_key`, `ix_pending_media_deletions_next_retry_at_utc`).

---

## 3. API Endpoints & Authorization

| Endpoint | Authorization | Purpose | Status Codes |
| --- | --- | --- | --- |
| `GET /api/venues/{venueId}/media` | Authenticated (`Draft` & inactive venues restricted to `CanManageVenueAsync`) | List ordered gallery metadata | `200`, `401`, `403`, `404` |
| `GET /api/venues/{venueId}/media/{mediaId}/content` | Authenticated (`Draft` & inactive venues restricted to `CanManageVenueAsync`) | Stream verified image binary with `nosniff` | `200`, `401`, `403`, `404` |
| `POST /api/venues/{venueId}/media` | `UniversityAdminWithMfa` or assigned `FacilityAdmin` + CSRF | Streamed multi-image upload with optional category/status/caption/altText | `201`, `400`, `401`, `403`, `404`, `413`, `415`, `422`, `500` |
| `PUT /api/venues/{venueId}/media/{mediaId}/metadata` | `UniversityAdminWithMfa` or assigned `FacilityAdmin` + CSRF | Edit `caption`, `altText`, `category`, `publicationStatus` | `200`, `400`, `401`, `403`, `404` |
| `PUT /api/venues/{venueId}/media/{mediaId}/cover` | `UniversityAdminWithMfa` or assigned `FacilityAdmin` + CSRF | Set unique `Published` cover image | `200`, `400`, `401`, `403`, `404` |
| `PUT /api/venues/{venueId}/media/reorder` | `UniversityAdminWithMfa` or assigned `FacilityAdmin` + CSRF | Two-phase atomic gallery reorder | `200`, `400`, `401`, `403`, `404` |
| `PUT /api/venues/{venueId}/media/{mediaId}` | `UniversityAdminWithMfa` or assigned `FacilityAdmin` + CSRF | Streamed image replacement with deletion outbox | `200`, `400`, `401`, `403`, `404`, `413`, `415`, `422`, `500` |
| `DELETE /api/venues/{venueId}/media/{mediaId}` | `UniversityAdminWithMfa` or assigned `FacilityAdmin` + CSRF | Delete photo, compact order, promote next published cover, queue deletion | `204`, `400`, `401`, `403`, `404` |
| `GET /api/media/pending-deletions` | `UniversityAdminWithMfa` | Inspect failed storage deletions pending retry | `200`, `401`, `403` |
| `POST /api/media/pending-deletions/retry` | `UniversityAdminWithMfa` + CSRF | Trigger immediate retry of pending deletions | `200`, `400`, `401`, `403` |

`GET /api/venues` and `GET /api/venues/{id}` include ordered `media` items and automatically filter out `Draft` photos for callers without `CanManageVenueAsync`.

---

## 4. Docker Persistence & Configuration

- `infra/docker/Dockerfile.api` provisions `/app/storage/venue-media` owned by `$APP_UID`.
- `docker-compose.yml` mounts named volume `campusvenue_media:/app/storage/venue-media` on `backend` for local development persistence across container recreations while passing optional `VenueMediaStorage__R2__*` variables cleanly when cloud storage is enabled.
- `appsettings.json`, `appsettings.Development.json`, `.env.example`, and `CampusVenue.Api.csproj` (`UserSecretsId`) use the canonical `VenueMediaStorage` section with safe placeholder configuration only—zero real secrets.

---

## 5. Executed Verification Results

### Passing Checks
- **Backend Release Build**: `dotnet build backend/CampusVenue.sln -c Release --no-restore` &rarr; **Succeeded** (`0` errors; `3` pre-existing CS8602 warnings in legacy identity test files; `0` warnings in `CampusVenue.Api`, `MediaStorageContractTests.cs`, and `VenueMediaIntegrationTests.cs`).
- **Backend PostgreSQL Integration & Storage Contract Tests** (`CAMPUSVENUE_TEST_CONNECTION_STRING` against PostgreSQL on `localhost:5433`):
  - `dotnet test backend/CampusVenue.sln -c Release --no-build --verbosity normal` &rarr; **170 passed, 0 failed, 0 skipped** (`21.8492s`), including:
    - 3 tests in `MediaStorageContractTests.cs` (`LocalFileMediaStorage` save/read/idempotent-delete contract, cancellation/aborted-stream temp cleanup, and `MediaStorageOptionsValidator` rules for `Local` and `CloudflareR2`).
    - 9 tests in `VenueMediaIntegrationTests.cs` (upload, signature/dimension/size validation, MFA & assigned manager auth, `Draft` visibility isolation, caption/altText/category/status persistence & editing, cover uniqueness & `Draft` cover rules, reordering, replacement, deletion, storage & DB failure rollback with zero orphans, path-traversal blocking, and failed deletion outbox + retry).
    - All existing auth, directory, building, capabilities, availability, and booking confirmation tests unaffected.
- **Frontend Checks** (run in `frontend/`):
  - `npm run typecheck` (`tsc --noEmit`) &rarr; **Exit 0**
  - `npm run lint` (`eslint .`) &rarr; **Exit 0** (`0` errors, `0` warnings)
  - `npm run test` (`vitest run`) &rarr; **6 test files passed, 72 passed, 0 failed** (`36.20s`), including 5 tests in `VenueMedia.test.tsx`
  - `npm run build` (`tsc && vite build`) &rarr; **Exit 0** (`22.88s`)
- **Docker Compose Configuration**: `docker compose config --quiet` &rarr; **Exit 0**.

### Blocked Checks (Pending NuGet Connectivity)
- `AWSSDK.S3` package installation/restore (`api.nuget.org` DNS resolution failed offline) &rarr; `CloudflareR2MediaStorage` implementation and live R2 bucket upload/retrieval verification remain pending.

---

## 6. Remaining Cloudflare R2 Integration Plan

1. Restore DNS/network connectivity to `api.nuget.org`.
2. Add the maintained `AWSSDK.S3` dependency to `backend/CampusVenue.Api/CampusVenue.Api.csproj`.
3. Run `dotnet restore backend/CampusVenue.sln`.
4. Implement `CloudflareR2MediaStorage : IMediaStorage` using `AmazonS3Client` (`ServiceURL = Endpoint`, `ForcePathStyle = true`, `AuthenticationRegion = Region` (`auto`), `DisablePayloadSigning = true` on `PutObjectRequest`, and `DelegatingStream` disposing `GetObjectResponse` on `OpenReadAsync`), and wire it in `Program.cs` when `VenueMediaStorage:Provider == "CloudflareR2"`.
5. Configure R2 secrets via `dotnet user-secrets` (`VenueMediaStorage:Provider`, `VenueMediaStorage:R2:*`) or `.env` and test live upload, authorized private retrieval, replacement, and deletion against `campusvenue-media`.
6. Verify R2 failure rollback and `PendingMediaDeletion` retry cleanup.
7. Re-run the complete backend and frontend test suites.

---

## 7. Manual Testing Guide (Windows PowerShell)

```powershell
# 1. Apply migrations & start API (Local storage provider)
$env:DOTNET_ROOT = "C:\Users\User\.dotnet"
$env:PATH = "$env:DOTNET_ROOT;$env:PATH"
$env:ConnectionStrings__DefaultConnection = "Host=localhost;Port=5433;Database=campusvenue_dev;Username=campusvenue_user;Password=campusvenue_dev_secret_change_me;Include Error Detail=true"
dotnet ef database update --project backend/CampusVenue.Api
dotnet run --project backend/CampusVenue.Api

# 2. Start Frontend in another terminal
cd frontend
npm run dev
```

1. Sign in at `http://localhost:3000` as MFA-verified `UniversityAdmin` (or an assigned `FacilityAdmin`), open **Venues & Availability** &rarr; **Calendar & Rules** &rarr; **Photo Gallery**.
2. Select a default Category & Status (`Published` or `Draft`), upload multiple JPEG/PNG/WebP images, verify previews/progress bar, and verify invalid files (`.svg`/corrupt) are rejected.
3. Click **Details** on a photo card to edit Caption, Alt Text, Category, and Publication Status (`Draft`/`Published`), confirming `Draft` photos cannot be set as cover and do not appear in **Catalog & Availability** for standard users.
4. Test cover selection, reordering, image replacement, and delete confirmation.
5. **Docker Persistence Check** (when Docker Desktop is running): `docker compose up -d --build`, upload a venue photo, run `docker compose up -d --force-recreate backend`, and confirm the uploaded image still loads from `/api/venues/{venueId}/media/{mediaId}/content` via `campusvenue_media`.
