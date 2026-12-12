import type {
  VenueDto,
  CreateVenuePayload,
  UpdateVenueRulesPayload,
  CheckAvailabilityRequest,
  CheckAvailabilityResponse,
  VenueCalendarCoverageDto,
  CreateCoverageRequest,
  VenueCalendarBlockDto,
  CreateBlockRequest,
  BookingRequestDto,
  CreateBookingRequestPayload,
  ReviewBookingRequestPayload,
  AssignVenueManagerPayload,
  AssignVenueManagerResponse,
  BuildingDto,
  CreateBuildingPayload,
  UpdateBuildingPayload,
  AssignVenueBuildingPayload,
  EquipmentTypeDto,
  CreateEquipmentTypePayload,
  UpdateEquipmentTypePayload,
  AccessibilityFeatureDto,
  CreateAccessibilityFeaturePayload,
  UpdateAccessibilityFeaturePayload,
  VenueCapabilitiesDto,
  ReplaceVenueCapabilitiesPayload,
  VenueEquipmentDto,
  VenueAccessibilityFeatureDto,
  VenueMediaDto,
  ReorderVenueMediaPayload,
  UpdateVenueMediaMetadataPayload,
  RecommendVenuesRequest,
  RecommendVenuesResponse,
} from './types';
import { fetchAntiforgeryToken, getCachedAntiforgeryToken } from '../auth/api';

export class VenueForbiddenError extends Error {
  statusCode: number;

  constructor(message = 'Access denied: You are not authorized to perform this venue action.') {
    super(message);
    this.name = 'VenueForbiddenError';
    this.statusCode = 403;
  }
}

export class VenueAuthError extends Error {
  statusCode: number;

  constructor(message = 'Authentication required. Please sign in.') {
    super(message);
    this.name = 'VenueAuthError';
    this.statusCode = 401;
  }
}

export class VenueConflictError extends Error {
  statusCode: number;

  constructor(message: string) {
    super(message);
    this.name = 'VenueConflictError';
    this.statusCode = 409;
  }
}

export async function fetchVenues(): Promise<VenueDto[]> {
  const response = await fetch('/api/venues', {
    method: 'GET',
    headers: {
      'Accept': 'application/json',
    },
    credentials: 'include',
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    throw new VenueForbiddenError();
  }

  if (!response.ok) {
    throw new Error(`Failed to load venues (HTTP ${response.status})`);
  }

  return response.json();
}

export async function checkVenueAvailability(
  venueId: string,
  request: CheckAvailabilityRequest
): Promise<CheckAvailabilityResponse> {
  const response = await fetch(`/api/venues/${venueId}/check-availability`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
    },
    credentials: 'include',
    body: JSON.stringify(request),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : `Availability check failed (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}

export async function updateVenueRules(
  venueId: string,
  payload: UpdateVenueRulesPayload
): Promise<VenueDto> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/venues/${venueId}/rules`, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: JSON.stringify(payload),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to update rules for this venue.';
    throw new VenueForbiddenError(detail);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : `Failed to update venue rules (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}

export async function fetchCalendarCoverages(venueId: string): Promise<VenueCalendarCoverageDto[]> {
  const response = await fetch(`/api/venues/${venueId}/calendar-coverages`, {
    method: 'GET',
    headers: {
      'Accept': 'application/json',
    },
    credentials: 'include',
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (!response.ok) {
    throw new Error(`Failed to load calendar coverages (HTTP ${response.status})`);
  }

  return response.json();
}

export async function addCalendarCoverage(
  venueId: string,
  request: CreateCoverageRequest
): Promise<VenueCalendarCoverageDto> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/venues/${venueId}/calendar-coverages`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: JSON.stringify(request),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to add calendar coverage for this venue.';
    throw new VenueForbiddenError(detail);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : `Failed to add calendar coverage (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}

export async function fetchCalendarBlocks(
  venueId: string,
  fromUtc?: string,
  toUtc?: string
): Promise<VenueCalendarBlockDto[]> {
  const queryParams = new URLSearchParams();
  if (fromUtc) queryParams.set('fromUtc', fromUtc);
  if (toUtc) queryParams.set('toUtc', toUtc);

  const query = queryParams.toString();
  const url = query ? `/api/venues/${venueId}/calendar-blocks?${query}` : `/api/venues/${venueId}/calendar-blocks`;

  const response = await fetch(url, {
    method: 'GET',
    headers: {
      'Accept': 'application/json',
    },
    credentials: 'include',
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (!response.ok) {
    throw new Error(`Failed to load calendar blocks (HTTP ${response.status})`);
  }

  return response.json();
}

export async function addCalendarBlock(
  venueId: string,
  request: CreateBlockRequest
): Promise<VenueCalendarBlockDto> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/venues/${venueId}/calendar-blocks`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: JSON.stringify(request),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to add calendar blocks for this venue.';
    throw new VenueForbiddenError(detail);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : `Failed to add calendar block (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}

export async function deleteCalendarBlock(venueId: string, blockId: string): Promise<void> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/venues/${venueId}/calendar-blocks/${blockId}`, {
    method: 'DELETE',
    headers: {
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to delete calendar blocks for this venue.';
    throw new VenueForbiddenError(detail);
  }

  if (!response.ok) {
    throw new Error(`Failed to delete calendar block (HTTP ${response.status})`);
  }
}

// ============================================================================
// Phase 1C.2: Booking Requests and Venue Review API Client
// ============================================================================

export async function submitBookingRequest(
  venueId: string,
  payload: CreateBookingRequestPayload
): Promise<BookingRequestDto> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/venues/${venueId}/booking-requests`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: JSON.stringify(payload),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to submit booking requests. Event Coordinator role required.';
    throw new VenueForbiddenError(detail);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : `Failed to submit booking request (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}

export async function fetchMyBookingRequests(): Promise<BookingRequestDto[]> {
  const response = await fetch('/api/booking-requests/my', {
    method: 'GET',
    headers: {
      'Accept': 'application/json',
    },
    credentials: 'include',
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (!response.ok) {
    throw new Error(`Failed to load booking requests (HTTP ${response.status})`);
  }

  return response.json();
}

export async function fetchReviewQueue(): Promise<BookingRequestDto[]> {
  const response = await fetch('/api/booking-requests/review-queue', {
    method: 'GET',
    headers: {
      'Accept': 'application/json',
    },
    credentials: 'include',
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    throw new VenueForbiddenError('You are not authorized to view the review queue.');
  }

  if (!response.ok) {
    throw new Error(`Failed to load review queue (HTTP ${response.status})`);
  }

  return response.json();
}

export async function fetchVenueBookingRequests(venueId: string): Promise<BookingRequestDto[]> {
  const response = await fetch(`/api/venues/${venueId}/booking-requests`, {
    method: 'GET',
    headers: {
      'Accept': 'application/json',
    },
    credentials: 'include',
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    throw new VenueForbiddenError('You are not authorized to view requests for this venue.');
  }

  if (!response.ok) {
    throw new Error(`Failed to load venue booking requests (HTTP ${response.status})`);
  }

  return response.json();
}

export async function reviewBookingRequest(
  requestId: string,
  payload: ReviewBookingRequestPayload
): Promise<BookingRequestDto> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/booking-requests/${requestId}/review`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: JSON.stringify(payload),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to review this booking request.';
    throw new VenueForbiddenError(detail);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : `Failed to review booking request (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}

export async function respondToConditions(
  requestId: string,
  accept: boolean
): Promise<BookingRequestDto> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/booking-requests/${requestId}/respond-conditions`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: JSON.stringify({ accept }),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to respond to conditions for this request.';
    throw new VenueForbiddenError(detail);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : `Failed to respond to conditions (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}

export async function assignVenueManager(
  venueId: string,
  payload: AssignVenueManagerPayload
): Promise<AssignVenueManagerResponse> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/venues/${venueId}/managers`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: JSON.stringify(payload),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to assign venue managers. University Administrator privileges and a completed MFA session are required.';
    throw new VenueForbiddenError(detail);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : `Failed to assign venue manager (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}

export async function confirmBookingRequest(requestId: string): Promise<BookingRequestDto> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/booking-requests/${requestId}/confirm`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to confirm this booking request.';
    throw new VenueForbiddenError(detail);
  }

  if (response.status === 409) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'The venue is no longer available for the requested time. The request remains awaiting confirmation.';
    throw new Error(detail);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : `Failed to confirm booking request (HTTP ${response.status})`;
    throw new Error(detail);
  }

  return response.json();
}

export async function fetchBuildings(): Promise<BuildingDto[]> {
  const response = await fetch('/api/buildings', {
    method: 'GET',
    headers: {
      'Accept': 'application/json',
    },
    credentials: 'include',
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    throw new VenueForbiddenError();
  }

  if (!response.ok) {
    throw new Error(`Failed to load buildings (HTTP ${response.status})`);
  }

  return response.json();
}

export async function createBuilding(payload: CreateBuildingPayload): Promise<BuildingDto> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch('/api/buildings', {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: JSON.stringify(payload),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to create buildings. UniversityAdmin role with completed MFA is required.';
    throw new VenueForbiddenError(detail);
  }

  if (response.status === 409) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : `A building with code '${payload.code.trim().toUpperCase()}' already exists.`;
    throw new Error(message);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : `Failed to create building (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}

export async function updateBuilding(
  buildingId: string,
  payload: UpdateBuildingPayload
): Promise<BuildingDto> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/buildings/${buildingId}`, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: JSON.stringify(payload),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to update buildings. UniversityAdmin role with completed MFA is required.';
    throw new VenueForbiddenError(detail);
  }

  if (response.status === 409) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : `A building with code '${payload.code.trim().toUpperCase()}' already exists.`;
    throw new Error(message);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : `Failed to update building (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}

export async function assignVenueBuilding(
  venueId: string,
  payload: AssignVenueBuildingPayload
): Promise<VenueDto> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }

  const response = await fetch(`/api/venues/${venueId}/building`, {
    method: 'PUT',
    headers: {
      'Content-Type': 'application/json',
      'Accept': 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: JSON.stringify(payload),
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const errorData = await response.json().catch(() => null);
    const detail = (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : 'You are not authorized to assign venue buildings. UniversityAdmin role with completed MFA is required.';
    throw new VenueForbiddenError(detail);
  }

  if (!response.ok) {
    const errorData = await response.json().catch(() => null);
    const message = (errorData && typeof errorData === 'object' && 'message' in errorData && typeof errorData.message === 'string')
      ? errorData.message
      : (errorData && typeof errorData === 'object' && 'detail' in errorData && typeof errorData.detail === 'string')
      ? errorData.detail
      : `Failed to assign venue building (HTTP ${response.status})`;
    throw new Error(message);
  }

  return response.json();
}


// ============================================================================
// Phase 2.2.1: Structured Venue Capabilities (Equipment & Accessibility)
// ============================================================================

async function getAntiforgeryHeader(): Promise<string> {
  let token = getCachedAntiforgeryToken();
  if (!token) {
    token = await fetchAntiforgeryToken();
  }
  return token;
}

async function parseErrorResponse(response: Response, fallbackMessage: string): Promise<string> {
  const errorData = await response.json().catch(() => null);
  if (errorData && typeof errorData === 'object') {
    if ('message' in errorData && typeof errorData.message === 'string' && errorData.message.trim()) {
      return errorData.message;
    }
    if ('detail' in errorData && typeof errorData.detail === 'string' && errorData.detail.trim()) {
      return errorData.detail;
    }
    if ('errors' in errorData && errorData.errors && typeof errorData.errors === 'object') {
      const firstErrors = Object.values(errorData.errors as Record<string, unknown>)
        .flat()
        .filter((item): item is string => typeof item === 'string' && item.trim().length > 0);
      if (firstErrors.length > 0) {
        return firstErrors[0];
      }
    }
    if ('title' in errorData && typeof errorData.title === 'string' && errorData.title.trim()) {
      return errorData.title;
    }
  }
  return fallbackMessage;
}

async function requestJson<T>(
  url: string,
  options: {
    method?: 'GET' | 'POST' | 'PUT' | 'DELETE';
    body?: unknown;
    forbiddenMessage?: string;
    conflictMessage?: string;
    fallbackError: string;
  }
): Promise<T> {
  const method = options.method ?? 'GET';
  const headers: Record<string, string> = {
    Accept: 'application/json',
  };

  if (method !== 'GET') {
    headers['X-XSRF-TOKEN'] = await getAntiforgeryHeader();
  }

  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }

  const response = await fetch(url, {
    method,
    headers,
    credentials: 'include',
    body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const detail = await parseErrorResponse(
      response,
      options.forbiddenMessage ?? 'You are not authorized to perform this capability action.'
    );
    throw new VenueForbiddenError(detail);
  }

  if (response.status === 409 && options.conflictMessage) {
    const message = await parseErrorResponse(response, options.conflictMessage);
    throw new VenueConflictError(message);
  }

  if (!response.ok) {
    const message = await parseErrorResponse(response, `${options.fallbackError} (HTTP ${response.status})`);
    throw new Error(message);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return response.json();
}

export function createVenue(payload: CreateVenuePayload): Promise<VenueDto> {
  return requestJson<VenueDto>('/api/venues', {
    method: 'POST',
    body: payload,
    forbiddenMessage:
      'You are not authorized to create venues. UniversityAdmin role with completed MFA is required.',
    conflictMessage: `A venue with code '${payload.code.trim().toUpperCase()}' already exists.`,
    fallbackError: 'Failed to create venue',
  });
}

export function fetchEquipmentTypes(includeInactive = false): Promise<EquipmentTypeDto[]> {
  const query = includeInactive ? '?includeInactive=true' : '';
  return requestJson<EquipmentTypeDto[]>(`/api/equipment-types${query}`, {
    fallbackError: 'Failed to load equipment catalog',
  });
}

export function createEquipmentType(payload: CreateEquipmentTypePayload): Promise<EquipmentTypeDto> {
  return requestJson<EquipmentTypeDto>('/api/equipment-types', {
    method: 'POST',
    body: payload,
    forbiddenMessage: 'UniversityAdmin role with completed MFA is required to manage the equipment catalog.',
    fallbackError: 'Failed to create equipment type',
  });
}

export function updateEquipmentType(
  id: string,
  payload: UpdateEquipmentTypePayload
): Promise<EquipmentTypeDto> {
  return requestJson<EquipmentTypeDto>(`/api/equipment-types/${id}`, {
    method: 'PUT',
    body: payload,
    forbiddenMessage: 'UniversityAdmin role with completed MFA is required to manage the equipment catalog.',
    fallbackError: 'Failed to update equipment type',
  });
}

export function deleteEquipmentType(id: string): Promise<void> {
  return requestJson<void>(`/api/equipment-types/${id}`, {
    method: 'DELETE',
    forbiddenMessage: 'UniversityAdmin role with completed MFA is required to manage the equipment catalog.',
    fallbackError: 'Failed to delete equipment type',
  });
}

export function fetchAccessibilityFeatures(includeInactive = false): Promise<AccessibilityFeatureDto[]> {
  const query = includeInactive ? '?includeInactive=true' : '';
  return requestJson<AccessibilityFeatureDto[]>(`/api/accessibility-features${query}`, {
    fallbackError: 'Failed to load accessibility catalog',
  });
}

export function createAccessibilityFeature(
  payload: CreateAccessibilityFeaturePayload
): Promise<AccessibilityFeatureDto> {
  return requestJson<AccessibilityFeatureDto>('/api/accessibility-features', {
    method: 'POST',
    body: payload,
    forbiddenMessage: 'UniversityAdmin role with completed MFA is required to manage the accessibility catalog.',
    fallbackError: 'Failed to create accessibility feature',
  });
}

export function updateAccessibilityFeature(
  id: string,
  payload: UpdateAccessibilityFeaturePayload
): Promise<AccessibilityFeatureDto> {
  return requestJson<AccessibilityFeatureDto>(`/api/accessibility-features/${id}`, {
    method: 'PUT',
    body: payload,
    forbiddenMessage: 'UniversityAdmin role with completed MFA is required to manage the accessibility catalog.',
    fallbackError: 'Failed to update accessibility feature',
  });
}

export function deleteAccessibilityFeature(id: string): Promise<void> {
  return requestJson<void>(`/api/accessibility-features/${id}`, {
    method: 'DELETE',
    forbiddenMessage: 'UniversityAdmin role with completed MFA is required to manage the accessibility catalog.',
    fallbackError: 'Failed to delete accessibility feature',
  });
}

export function fetchVenueCapabilities(venueId: string): Promise<VenueCapabilitiesDto> {
  return requestJson<VenueCapabilitiesDto>(`/api/venues/${venueId}/capabilities`, {
    fallbackError: 'Failed to load venue capabilities',
  });
}

export function replaceVenueCapabilities(
  venueId: string,
  payload: ReplaceVenueCapabilitiesPayload
): Promise<VenueDto> {
  return requestJson<VenueDto>(`/api/venues/${venueId}/capabilities`, {
    method: 'PUT',
    body: payload,
    forbiddenMessage: 'You are not authorized to update capabilities for this venue.',
    fallbackError: 'Failed to update venue capabilities',
  });
}

export function assignVenueEquipment(
  venueId: string,
  payload: { equipmentTypeId: string; quantity: number; notes?: string | null }
): Promise<VenueEquipmentDto> {
  return requestJson<VenueEquipmentDto>(`/api/venues/${venueId}/equipment`, {
    method: 'POST',
    body: payload,
    forbiddenMessage: 'You are not authorized to assign equipment for this venue.',
    fallbackError: 'Failed to assign venue equipment',
  });
}

export function removeVenueEquipment(venueId: string, equipmentTypeId: string): Promise<void> {
  return requestJson<void>(`/api/venues/${venueId}/equipment/${equipmentTypeId}`, {
    method: 'DELETE',
    forbiddenMessage: 'You are not authorized to remove equipment from this venue.',
    fallbackError: 'Failed to remove venue equipment',
  });
}

export function assignVenueAccessibilityFeature(
  venueId: string,
  payload: { accessibilityFeatureId: string; notes?: string | null }
): Promise<VenueAccessibilityFeatureDto> {
  return requestJson<VenueAccessibilityFeatureDto>(`/api/venues/${venueId}/accessibility-features`, {
    method: 'POST',
    body: payload,
    forbiddenMessage: 'You are not authorized to assign accessibility features for this venue.',
    fallbackError: 'Failed to assign accessibility feature',
  });
}

export function removeVenueAccessibilityFeature(
  venueId: string,
  accessibilityFeatureId: string
): Promise<void> {
  return requestJson<void>(`/api/venues/${venueId}/accessibility-features/${accessibilityFeatureId}`, {
    method: 'DELETE',
    forbiddenMessage: 'You are not authorized to remove accessibility features from this venue.',
    fallbackError: 'Failed to remove accessibility feature',
  });
}

// ============================================================================
// Phase 2.2.2: Venue Media & Photo Gallery Management
// ============================================================================

function parseRawJsonError(rawText: string, fallbackMessage: string): string {
  try {
    const parsed: unknown = JSON.parse(rawText);
    if (parsed && typeof parsed === 'object') {
      if ('detail' in parsed && typeof (parsed as { detail?: unknown }).detail === 'string') {
        return (parsed as { detail: string }).detail;
      }
      if ('message' in parsed && typeof (parsed as { message?: unknown }).message === 'string') {
        return (parsed as { message: string }).message;
      }
      if ('title' in parsed && typeof (parsed as { title?: unknown }).title === 'string') {
        return (parsed as { title: string }).title;
      }
    }
  } catch {
    // Ignore non-JSON error payloads
  }
  return fallbackMessage;
}

export function fetchVenueMedia(venueId: string): Promise<VenueMediaDto[]> {
  return requestJson<VenueMediaDto[]>(`/api/venues/${venueId}/media`, {
    forbiddenMessage: 'You are not authorized to view media for this venue.',
    fallbackError: 'Failed to load venue photographs',
  });
}

export async function uploadVenueMedia(
  venueId: string,
  files: File[],
  onProgress?: (percent: number) => void,
  metadata?: Partial<UpdateVenueMediaMetadataPayload>
): Promise<VenueMediaDto[]> {
  const token = await getAntiforgeryHeader();
  const formData = new FormData();
  for (const file of files) {
    formData.append('files', file);
  }
  if (metadata?.category) {
    formData.append('category', metadata.category);
  }
  if (metadata?.publicationStatus) {
    formData.append('publicationStatus', metadata.publicationStatus);
  }
  if (metadata?.caption) {
    formData.append('caption', metadata.caption);
  }
  if (metadata?.altText) {
    formData.append('altText', metadata.altText);
  }

  return new Promise<VenueMediaDto[]>((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    xhr.open('POST', `/api/venues/${venueId}/media`, true);
    xhr.withCredentials = true;
    xhr.setRequestHeader('Accept', 'application/json');
    xhr.setRequestHeader('X-XSRF-TOKEN', token);

    if (xhr.upload && onProgress) {
      xhr.upload.onprogress = (event) => {
        if (event.lengthComputable && event.total > 0) {
          const percent = Math.min(100, Math.round((event.loaded / event.total) * 100));
          onProgress(percent);
        }
      };
    }

    xhr.onload = () => {
      if (xhr.status === 401) {
        reject(new VenueAuthError());
        return;
      }
      if (xhr.status === 403) {
        reject(
          new VenueForbiddenError(
            parseRawJsonError(xhr.responseText, 'You are not authorized to upload photographs for this venue.')
          )
        );
        return;
      }
      if (xhr.status < 200 || xhr.status >= 300) {
        reject(
          new Error(
            parseRawJsonError(xhr.responseText, `Failed to upload photographs (HTTP ${xhr.status})`)
          )
        );
        return;
      }

      try {
        const parsed = JSON.parse(xhr.responseText) as VenueMediaDto[];
        onProgress?.(100);
        resolve(parsed);
      } catch {
        reject(new Error('Invalid server response after uploading photographs.'));
      }
    };

    xhr.onerror = () => {
      reject(new Error('Network error occurred while uploading photographs.'));
    };

    xhr.send(formData);
  });
}

export function setVenueCoverMedia(venueId: string, mediaId: string): Promise<VenueMediaDto[]> {
  return requestJson<VenueMediaDto[]>(`/api/venues/${venueId}/media/${mediaId}/cover`, {
    method: 'PUT',
    forbiddenMessage: 'You are not authorized to set the cover photograph for this venue.',
    fallbackError: 'Failed to update cover photograph',
  });
}

export function updateVenueMediaMetadata(
  venueId: string,
  mediaId: string,
  payload: UpdateVenueMediaMetadataPayload
): Promise<VenueMediaDto> {
  return requestJson<VenueMediaDto>(`/api/venues/${venueId}/media/${mediaId}/metadata`, {
    method: 'PUT',
    body: payload,
    forbiddenMessage: 'You are not authorized to update photograph metadata for this venue.',
    fallbackError: 'Failed to update photograph metadata',
  });
}

export function reorderVenueMedia(
  venueId: string,
  payload: ReorderVenueMediaPayload
): Promise<VenueMediaDto[]> {
  return requestJson<VenueMediaDto[]>(`/api/venues/${venueId}/media/reorder`, {
    method: 'PUT',
    body: payload,
    forbiddenMessage: 'You are not authorized to reorder photographs for this venue.',
    fallbackError: 'Failed to reorder photographs',
  });
}

export async function replaceVenueMedia(
  venueId: string,
  mediaId: string,
  file: File
): Promise<VenueMediaDto> {
  const token = await getAntiforgeryHeader();
  const formData = new FormData();
  formData.append('file', file);

  const response = await fetch(`/api/venues/${venueId}/media/${mediaId}`, {
    method: 'PUT',
    headers: {
      Accept: 'application/json',
      'X-XSRF-TOKEN': token,
    },
    credentials: 'include',
    body: formData,
  });

  if (response.status === 401) {
    throw new VenueAuthError();
  }

  if (response.status === 403) {
    const detail = await parseErrorResponse(
      response,
      'You are not authorized to replace photographs for this venue.'
    );
    throw new VenueForbiddenError(detail);
  }

  if (!response.ok) {
    const message = await parseErrorResponse(response, `Failed to replace photograph (HTTP ${response.status})`);
    throw new Error(message);
  }

  return response.json();
}

export function deleteVenueMedia(venueId: string, mediaId: string): Promise<void> {
  return requestJson<void>(`/api/venues/${venueId}/media/${mediaId}`, {
    method: 'DELETE',
    forbiddenMessage: 'You are not authorized to delete photographs for this venue.',
    fallbackError: 'Failed to delete photograph',
  });
}

// ============================================================================
// Phase 5: Explainable Venue Recommendations
// ============================================================================

export function recommendVenues(request: RecommendVenuesRequest): Promise<RecommendVenuesResponse> {
  return requestJson<RecommendVenuesResponse>('/api/venues/recommendations', {
    method: 'POST',
    body: request,
    forbiddenMessage: 'You are not authorized to run venue recommendations.',
    fallbackError: 'Failed to evaluate venue recommendations',
  });
}
