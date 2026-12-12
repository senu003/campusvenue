import { fetchAntiforgeryToken, getCachedAntiforgeryToken } from '../auth/api';
import type {
  AddEventSessionPayload,
  CreateEventPayload,
  EligibleReservationDto,
  EventBannerDto,
  EventStatus,
  ListPublicEventsQuery,
  ManagedEventDto,
  PagedPublicEventsResponse,
  PublicCalendarQuery,
  PublicCalendarResponse,
  PublicEventDetailDto,
  PublicEventFiltersResponse,
  UpdateEventBannerMetadataPayload,
  UpdateEventPayload,
  UpdateEventSessionPayload,
} from './types';

export class EventAuthError extends Error {
  statusCode: number;

  constructor(message = 'Authentication required. Please sign in.') {
    super(message);
    this.name = 'EventAuthError';
    this.statusCode = 401;
  }
}

export class EventForbiddenError extends Error {
  statusCode: number;

  constructor(message = 'Access denied: You are not authorized to perform this event action.') {
    super(message);
    this.name = 'EventForbiddenError';
    this.statusCode = 403;
  }
}

export class EventConflictError extends Error {
  statusCode: number;

  constructor(message: string) {
    super(message);
    this.name = 'EventConflictError';
    this.statusCode = 409;
  }
}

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
    if ('detail' in errorData && typeof errorData.detail === 'string' && errorData.detail.trim()) {
      return errorData.detail;
    }
    if ('message' in errorData && typeof errorData.message === 'string' && errorData.message.trim()) {
      return errorData.message;
    }
    if ('title' in errorData && typeof errorData.title === 'string' && errorData.title.trim()) {
      return errorData.title;
    }
  }
  return fallbackMessage;
}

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

async function requestEventJson<T>(
  url: string,
  options: {
    method?: 'GET' | 'POST' | 'PUT' | 'DELETE';
    body?: unknown;
    forbiddenMessage?: string;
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
    throw new EventAuthError();
  }

  if (response.status === 403) {
    const detail = await parseErrorResponse(
      response,
      options.forbiddenMessage ?? 'You are not authorized to perform this event action.'
    );
    throw new EventForbiddenError(detail);
  }

  if (response.status === 409) {
    const message = await parseErrorResponse(response, `${options.fallbackError} (Conflict)`);
    throw new EventConflictError(message);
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

// ============================================================================
// Public Event Listing & Campus Calendar API
// ============================================================================

export function fetchPublicEvents(query: ListPublicEventsQuery = {}): Promise<PagedPublicEventsResponse> {
  const params = new URLSearchParams();
  if (query.search?.trim()) params.set('search', query.search.trim());
  if (query.category?.trim()) params.set('category', query.category.trim());
  if (query.venueId?.trim()) params.set('venueId', query.venueId.trim());
  if (query.buildingId?.trim()) params.set('buildingId', query.buildingId.trim());
  if (query.fromUtc) params.set('fromUtc', query.fromUtc);
  if (query.toUtc) params.set('toUtc', query.toUtc);
  if (query.upcomingOnly) params.set('upcomingOnly', 'true');
  if (query.page && query.page > 0) params.set('page', String(query.page));
  if (query.pageSize && query.pageSize > 0) params.set('pageSize', String(query.pageSize));

  const qs = params.toString();
  return requestEventJson<PagedPublicEventsResponse>(qs ? `/api/events?${qs}` : '/api/events', {
    fallbackError: 'Failed to load public campus events',
  });
}

export function fetchPublicEventCalendar(query: PublicCalendarQuery): Promise<PublicCalendarResponse> {
  const params = new URLSearchParams({
    fromUtc: query.fromUtc,
    toUtc: query.toUtc,
  });
  if (query.category?.trim()) params.set('category', query.category.trim());
  if (query.venueId?.trim()) params.set('venueId', query.venueId.trim());
  if (query.search?.trim()) params.set('search', query.search.trim());

  return requestEventJson<PublicCalendarResponse>(`/api/events/calendar?${params.toString()}`, {
    fallbackError: 'Failed to load campus event calendar',
  });
}

export function fetchPublicEventFilters(): Promise<PublicEventFiltersResponse> {
  return requestEventJson<PublicEventFiltersResponse>('/api/events/filters', {
    fallbackError: 'Failed to load event filters',
  });
}

export function fetchPublicEventDetail(eventId: string): Promise<PublicEventDetailDto> {
  return requestEventJson<PublicEventDetailDto>(`/api/events/${eventId}`, {
    forbiddenMessage: 'You are not authorized to view this unpublished draft event.',
    fallbackError: 'Failed to load event details',
  });
}

// ============================================================================
// Coordinator Event & Multi-Session Management API
// ============================================================================

export function fetchEligibleReservations(includeAll = false): Promise<EligibleReservationDto[]> {
  const qs = includeAll ? '?includeAll=true' : '';
  return requestEventJson<EligibleReservationDto[]>(`/api/events/eligible-reservations${qs}`, {
    forbiddenMessage: 'Only Event Coordinators or MFA-verified University Administrators can access confirmed reservations for event creation.',
    fallbackError: 'Failed to load confirmed reservations',
  });
}

export function fetchMyEvents(options?: {
  includeAll?: boolean;
  status?: EventStatus;
}): Promise<ManagedEventDto[]> {
  const params = new URLSearchParams();
  if (options?.includeAll) params.set('includeAll', 'true');
  if (options?.status) params.set('status', options.status);
  const qs = params.toString();

  return requestEventJson<ManagedEventDto[]>(qs ? `/api/events/my?${qs}` : '/api/events/my', {
    forbiddenMessage: 'Only Event Coordinators or MFA-verified University Administrators can manage events.',
    fallbackError: 'Failed to load your events',
  });
}

export function createEvent(payload: CreateEventPayload): Promise<ManagedEventDto> {
  return requestEventJson<ManagedEventDto>('/api/events', {
    method: 'POST',
    body: payload,
    forbiddenMessage: 'You are not authorized to create an event from this reservation.',
    fallbackError: 'Failed to create event',
  });
}

export function updateEvent(eventId: string, payload: UpdateEventPayload): Promise<ManagedEventDto> {
  return requestEventJson<ManagedEventDto>(`/api/events/${eventId}`, {
    method: 'PUT',
    body: payload,
    forbiddenMessage: 'You are not authorized to update this event.',
    fallbackError: 'Failed to update event details',
  });
}

export function publishEvent(eventId: string): Promise<ManagedEventDto> {
  return requestEventJson<ManagedEventDto>(`/api/events/${eventId}/publish`, {
    method: 'POST',
    forbiddenMessage: 'You are not authorized to publish this event.',
    fallbackError: 'Failed to publish event',
  });
}

export function unpublishEvent(eventId: string): Promise<ManagedEventDto> {
  return requestEventJson<ManagedEventDto>(`/api/events/${eventId}/unpublish`, {
    method: 'POST',
    forbiddenMessage: 'You are not authorized to unpublish this event.',
    fallbackError: 'Failed to unpublish event',
  });
}

export function deleteDraftEvent(eventId: string): Promise<void> {
  return requestEventJson<void>(`/api/events/${eventId}`, {
    method: 'DELETE',
    forbiddenMessage: 'You are not authorized to delete this event.',
    fallbackError: 'Failed to delete draft event',
  });
}

export function addEventSession(eventId: string, payload: AddEventSessionPayload): Promise<ManagedEventDto> {
  return requestEventJson<ManagedEventDto>(`/api/events/${eventId}/sessions`, {
    method: 'POST',
    body: payload,
    forbiddenMessage: 'You are not authorized to add sessions to this event.',
    fallbackError: 'Failed to add event session',
  });
}

export function updateEventSession(
  eventId: string,
  sessionId: string,
  payload: UpdateEventSessionPayload
): Promise<ManagedEventDto> {
  return requestEventJson<ManagedEventDto>(`/api/events/${eventId}/sessions/${sessionId}`, {
    method: 'PUT',
    body: payload,
    forbiddenMessage: 'You are not authorized to update sessions for this event.',
    fallbackError: 'Failed to update event session',
  });
}

export function deleteEventSession(eventId: string, sessionId: string): Promise<void> {
  return requestEventJson<void>(`/api/events/${eventId}/sessions/${sessionId}`, {
    method: 'DELETE',
    forbiddenMessage: 'You are not authorized to remove sessions from this event.',
    fallbackError: 'Failed to delete event session',
  });
}

export function detachEventReservation(eventId: string, confirmedReservationId: string): Promise<void> {
  return requestEventJson<void>(`/api/events/${eventId}/reservations/${confirmedReservationId}`, {
    method: 'DELETE',
    forbiddenMessage: 'You are not authorized to modify linked reservations for this event.',
    fallbackError: 'Failed to detach reservation',
  });
}

// ============================================================================
// Event Banner Storage API
// ============================================================================

export async function uploadEventBanner(
  eventId: string,
  file: File,
  altText?: string | null,
  onProgress?: (percent: number) => void
): Promise<EventBannerDto> {
  const token = await getAntiforgeryHeader();
  const formData = new FormData();
  formData.append('file', file);
  if (altText?.trim()) {
    formData.append('altText', altText.trim());
  }

  return new Promise<EventBannerDto>((resolve, reject) => {
    const xhr = new XMLHttpRequest();
    xhr.open('POST', `/api/events/${eventId}/banner`, true);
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
        reject(new EventAuthError());
        return;
      }
      if (xhr.status === 403) {
        reject(
          new EventForbiddenError(
            parseRawJsonError(xhr.responseText, 'You are not authorized to upload a banner for this event.')
          )
        );
        return;
      }
      if (xhr.status < 200 || xhr.status >= 300) {
        reject(
          new Error(
            parseRawJsonError(xhr.responseText, `Failed to upload event banner (HTTP ${xhr.status})`)
          )
        );
        return;
      }

      try {
        const parsed = JSON.parse(xhr.responseText) as EventBannerDto;
        onProgress?.(100);
        resolve(parsed);
      } catch {
        reject(new Error('Invalid server response after uploading event banner.'));
      }
    };

    xhr.onerror = () => {
      reject(new Error('Network error occurred while uploading event banner.'));
    };

    xhr.send(formData);
  });
}

export function updateEventBannerMetadata(
  eventId: string,
  payload: UpdateEventBannerMetadataPayload
): Promise<EventBannerDto> {
  return requestEventJson<EventBannerDto>(`/api/events/${eventId}/banner/metadata`, {
    method: 'PUT',
    body: payload,
    forbiddenMessage: 'You are not authorized to update banner metadata for this event.',
    fallbackError: 'Failed to update banner metadata',
  });
}

export function deleteEventBanner(eventId: string): Promise<void> {
  return requestEventJson<void>(`/api/events/${eventId}/banner`, {
    method: 'DELETE',
    forbiddenMessage: 'You are not authorized to delete the banner for this event.',
    fallbackError: 'Failed to delete event banner',
  });
}
