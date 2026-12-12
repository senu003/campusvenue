export type EventStatus = 'Draft' | 'Published';

export type EventCategory =
  | 'Academic'
  | 'Conference'
  | 'Workshop'
  | 'Seminar'
  | 'Cultural'
  | 'StudentClub'
  | 'Sports'
  | 'General';

export interface EventBannerDto {
  originalFileName: string;
  contentType: string;
  sizeBytes: number;
  width: number;
  height: number;
  altText: string | null;
  contentUrl: string;
  updatedAtUtc: string;
}

export interface LinkedReservationDto {
  confirmedReservationId: string;
  reservationReference: string;
  venueId: string;
  venueName: string;
  venueCode: string;
  venueIsActive: boolean;
  venueCapacity: number;
  buildingName: string | null;
  buildingCode: string | null;
  eventStartUtc: string;
  eventEndUtc: string;
  attachedAtUtc: string;
  sessionCount: number;
}

export interface EventSessionDto {
  id: string;
  eventId: string;
  confirmedReservationId: string;
  reservationReference: string;
  venueId: string;
  venueName: string;
  venueCode: string;
  buildingName: string | null;
  buildingCode: string | null;
  venueCapacity: number;
  title: string;
  description: string | null;
  startUtc: string;
  endUtc: string;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface ManagedEventDto {
  id: string;
  title: string;
  description: string | null;
  category: EventCategory;
  organizingUnit: string | null;
  status: EventStatus;
  coordinatorId: string;
  coordinatorEmail: string;
  hasBanner: boolean;
  banner: EventBannerDto | null;
  publishedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  firstSessionStartUtc: string | null;
  lastSessionEndUtc: string | null;
  linkedReservations: LinkedReservationDto[];
  sessions: EventSessionDto[];
}

export interface EligibleReservationDto {
  confirmedReservationId: string;
  reservationReference: string;
  venueId: string;
  venueName: string;
  venueCode: string;
  venueIsActive: boolean;
  venueCapacity: number;
  buildingName: string | null;
  buildingCode: string | null;
  coordinatorId: string;
  coordinatorEmail: string;
  suggestedEventTitle: string;
  expectedAttendance: number;
  eventStartUtc: string;
  eventEndUtc: string;
  confirmedAtUtc: string;
  linkedEventId: string | null;
  linkedEventTitle: string | null;
  linkedEventStatus: EventStatus | null;
}

export interface CreateEventSessionInput {
  title: string;
  description?: string | null;
  startUtc: string;
  endUtc: string;
  confirmedReservationId?: string | null;
}

export interface CreateEventPayload {
  confirmedReservationId: string;
  title: string;
  description?: string | null;
  category?: EventCategory;
  organizingUnit?: string | null;
  sessions?: CreateEventSessionInput[];
}

export interface UpdateEventPayload {
  title: string;
  description?: string | null;
  category?: EventCategory;
  organizingUnit?: string | null;
}

export interface AddEventSessionPayload {
  title: string;
  description?: string | null;
  startUtc: string;
  endUtc: string;
  confirmedReservationId?: string | null;
}

export interface UpdateEventSessionPayload {
  title: string;
  description?: string | null;
  startUtc: string;
  endUtc: string;
  confirmedReservationId?: string | null;
}

export interface UpdateEventBannerMetadataPayload {
  altText: string | null;
}

export interface PublicEventSessionDto {
  id: string;
  eventId: string;
  title: string;
  description: string | null;
  startUtc: string;
  endUtc: string;
  venueId: string;
  venueName: string;
  venueCode: string;
  buildingName: string | null;
  buildingCode: string | null;
  venueCapacity: number;
}

export interface PublicEventSummaryDto {
  id: string;
  title: string;
  description: string | null;
  category: EventCategory;
  organizingUnit: string | null;
  status: EventStatus;
  hasBanner: boolean;
  banner: EventBannerDto | null;
  publishedAtUtc: string | null;
  firstSessionStartUtc: string;
  lastSessionEndUtc: string;
  sessionCount: number;
  venueNames: string[];
  sessions: PublicEventSessionDto[];
}

export interface PublicEventDetailDto {
  id: string;
  title: string;
  description: string | null;
  category: EventCategory;
  organizingUnit: string | null;
  status: EventStatus;
  hasBanner: boolean;
  banner: EventBannerDto | null;
  publishedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  firstSessionStartUtc: string | null;
  lastSessionEndUtc: string | null;
  sessions: PublicEventSessionDto[];
}

export interface PagedPublicEventsResponse {
  items: PublicEventSummaryDto[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface PublicCalendarSessionDto {
  sessionId: string;
  eventId: string;
  eventTitle: string;
  eventCategory: EventCategory;
  organizingUnit: string | null;
  hasBanner: boolean;
  banner: EventBannerDto | null;
  sessionTitle: string;
  sessionDescription: string | null;
  startUtc: string;
  endUtc: string;
  venueId: string;
  venueName: string;
  venueCode: string;
  buildingName: string | null;
  buildingCode: string | null;
  venueCapacity: number;
}

export interface PublicCalendarResponse {
  fromUtc: string;
  toUtc: string;
  sessions: PublicCalendarSessionDto[];
}

export interface PublicEventFilterVenueDto {
  venueId: string;
  venueName: string;
  venueCode: string;
  buildingName: string | null;
  buildingCode: string | null;
}

export interface PublicEventFiltersResponse {
  categories: EventCategory[];
  venues: PublicEventFilterVenueDto[];
}

export interface ListPublicEventsQuery {
  search?: string;
  category?: string;
  venueId?: string;
  buildingId?: string;
  fromUtc?: string;
  toUtc?: string;
  upcomingOnly?: boolean;
  page?: number;
  pageSize?: number;
}

export interface PublicCalendarQuery {
  fromUtc: string;
  toUtc: string;
  category?: string;
  venueId?: string;
  search?: string;
}
