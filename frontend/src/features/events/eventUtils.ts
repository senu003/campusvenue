import type {
  EventAdmissionMode,
  EventBannerDto,
  EventCategory,
  RegistrationStatus,
  TicketStatus,
} from './types';

export const EVENT_ADMISSION_MODES: EventAdmissionMode[] = [
  'GeneralAdmission',
  'AssignedSeating',
  'Open',
];

export const ADMISSION_MODE_LABELS: Record<EventAdmissionMode, string> = {
  GeneralAdmission: 'General Admission',
  AssignedSeating: 'Assigned Seating',
  Open: 'Open Admission',
};

export const ADMISSION_MODE_BADGE_STYLES: Record<EventAdmissionMode, string> = {
  GeneralAdmission: 'bg-emerald-50 text-emerald-800 border-emerald-200',
  AssignedSeating: 'bg-amber-50 text-amber-800 border-amber-200',
  Open: 'bg-slate-100 text-slate-700 border-slate-200',
};

export const REGISTRATION_STATUS_LABELS: Record<RegistrationStatus, string> = {
  Confirmed: 'Confirmed',
  AwaitingSeatSelection: 'Awaiting Seat Selection',
  Cancelled: 'Cancelled',
};

export const REGISTRATION_STATUS_STYLES: Record<RegistrationStatus, string> = {
  Confirmed: 'bg-emerald-100 text-emerald-800 border-emerald-200',
  AwaitingSeatSelection: 'bg-amber-100 text-amber-800 border-amber-200',
  Cancelled: 'bg-rose-100 text-rose-800 border-rose-200',
};

export const TICKET_STATUS_LABELS: Record<TicketStatus, string> = {
  Valid: 'Valid Pass',
  Revoked: 'Revoked',
};

export const TICKET_STATUS_STYLES: Record<TicketStatus, string> = {
  Valid: 'bg-emerald-100 text-emerald-800 border-emerald-200',
  Revoked: 'bg-rose-100 text-rose-800 border-rose-200',
};

export const EVENT_CATEGORIES: EventCategory[] = [
  'Academic',
  'Conference',
  'Workshop',
  'Seminar',
  'Cultural',
  'StudentClub',
  'Sports',
  'General',
];

export const CATEGORY_LABELS: Record<EventCategory, string> = {
  Academic: 'Academic',
  Conference: 'Conference',
  Workshop: 'Workshop',
  Seminar: 'Seminar',
  Cultural: 'Cultural',
  StudentClub: 'Student Club',
  Sports: 'Sports',
  General: 'General',
};

export const CATEGORY_BADGE_STYLES: Record<EventCategory, string> = {
  Academic: 'bg-sky-100 text-sky-800 border-sky-200',
  Conference: 'bg-indigo-100 text-indigo-800 border-indigo-200',
  Workshop: 'bg-violet-100 text-violet-800 border-violet-200',
  Seminar: 'bg-cyan-100 text-cyan-800 border-cyan-200',
  Cultural: 'bg-rose-100 text-rose-800 border-rose-200',
  StudentClub: 'bg-amber-100 text-amber-800 border-amber-200',
  Sports: 'bg-emerald-100 text-emerald-800 border-emerald-200',
  General: 'bg-slate-100 text-slate-700 border-slate-200',
};

export function getEventBannerUrl(banner: Pick<EventBannerDto, 'contentUrl' | 'updatedAtUtc'>): string {
  const version = banner.updatedAtUtc?.trim();
  if (!version) {
    return banner.contentUrl;
  }
  const sep = banner.contentUrl.includes('?') ? '&' : '?';
  return `${banner.contentUrl}${sep}v=${encodeURIComponent(version)}`;
}

export function formatUtcRange(startIso: string, endIso: string): string {
  const start = new Date(startIso);
  const end = new Date(endIso);
  if (Number.isNaN(start.getTime()) || Number.isNaN(end.getTime())) {
    return 'Invalid schedule';
  }

  const sameUtcDay =
    start.getUTCFullYear() === end.getUTCFullYear() &&
    start.getUTCMonth() === end.getUTCMonth() &&
    start.getUTCDate() === end.getUTCDate();

  const dateFmt = new Intl.DateTimeFormat('en-US', {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
    timeZone: 'UTC',
  });
  const timeFmt = new Intl.DateTimeFormat('en-US', {
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
    timeZone: 'UTC',
  });

  if (sameUtcDay) {
    return `${dateFmt.format(start)} · ${timeFmt.format(start)}–${timeFmt.format(end)} UTC`;
  }

  return `${dateFmt.format(start)} ${timeFmt.format(start)} – ${dateFmt.format(end)} ${timeFmt.format(end)} UTC`;
}

export function toUtcDateKey(date: Date): string {
  const y = date.getUTCFullYear();
  const m = String(date.getUTCMonth() + 1).padStart(2, '0');
  const d = String(date.getUTCDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

export function isoToUtcDateTimeLocalInput(iso: string): string {
  const dt = new Date(iso);
  if (Number.isNaN(dt.getTime())) return '';
  return dt.toISOString().slice(0, 16);
}

export function utcDateTimeLocalInputToIso(value: string): string | null {
  const trimmed = value.trim();
  if (!trimmed) return null;
  const isoCandidate = trimmed.endsWith('Z') ? trimmed : `${trimmed}:00Z`;
  const parsed = new Date(isoCandidate);
  if (Number.isNaN(parsed.getTime())) return null;
  return parsed.toISOString();
}

export function formatFileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

export function formatUtcTimestamp(iso: string | null | undefined): string {
  if (!iso) return 'Not configured';
  const dt = new Date(iso);
  if (Number.isNaN(dt.getTime())) return 'Invalid timestamp';
  const dateFmt = new Intl.DateTimeFormat('en-US', {
    year: 'numeric',
    month: 'short',
    day: 'numeric',
    timeZone: 'UTC',
  });
  const timeFmt = new Intl.DateTimeFormat('en-US', {
    hour: '2-digit',
    minute: '2-digit',
    hour12: false,
    timeZone: 'UTC',
  });
  return `${dateFmt.format(dt)} · ${timeFmt.format(dt)} UTC`;
}

export function computeDefaultAdmissionWindow(firstSessionStartIso: string | null | undefined): {
  opensLocal: string;
  closesLocal: string;
} {
  const nowMs = Date.now();
  const sessionStartMs = firstSessionStartIso ? new Date(firstSessionStartIso).getTime() : NaN;
  const effectiveSessionMs = Number.isNaN(sessionStartMs) ? nowMs + 7 * 24 * 60 * 60 * 1000 : sessionStartMs;

  // Close 1 hour before first session starts (or 5 minutes before if session is very soon)
  const oneHourMs = 60 * 60 * 1000;
  const closeMs = effectiveSessionMs - oneHourMs > nowMs + 5 * 60 * 1000
    ? effectiveSessionMs - oneHourMs
    : effectiveSessionMs - 5 * 60 * 1000;

  const openMs = Math.min(nowMs, closeMs - oneHourMs);

  return {
    opensLocal: new Date(openMs).toISOString().slice(0, 16),
    closesLocal: new Date(closeMs).toISOString().slice(0, 16),
  };
}
