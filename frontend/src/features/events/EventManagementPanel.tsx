import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  AlertTriangle,
  CalendarCheck,
  CheckCircle2,
  Clock,
  Edit2,
  EyeOff,
  Globe,
  Image as ImageIcon,
  Layers,
  Plus,
  RefreshCw,
  Trash2,
  Users,
} from 'lucide-react';
import {
  addEventSession,
  deleteDraftEvent,
  deleteEventSession,
  detachEventReservation,
  fetchEligibleReservations,
  fetchMyEvents,
  publishEvent,
  unpublishEvent,
  updateEvent,
  updateEventSession,
} from './api';
import { AdmissionConfigFields } from './AdmissionConfigFields';
import { CreateEventModal } from './CreateEventModal';
import { EventAttendeesPanel } from './EventAttendeesPanel';
import { EventBannerManager } from './EventBannerManager';
import type {
  EligibleReservationDto,
  EventAdmissionMode,
  EventCategory,
  EventSessionDto,
  ManagedEventDto,
} from './types';
import {
  ADMISSION_MODE_BADGE_STYLES,
  ADMISSION_MODE_LABELS,
  CATEGORY_BADGE_STYLES,
  CATEGORY_LABELS,
  EVENT_CATEGORIES,
  computeDefaultAdmissionWindow,
  formatUtcRange,
  isoToUtcDateTimeLocalInput,
  utcDateTimeLocalInputToIso,
} from './eventUtils';
import { useAuth } from '../auth/useAuth';

interface EventManagementPanelProps {
  preselectedReservationId?: string | null;
  onClearPreselectedReservation?: () => void;
  onEventsChanged?: () => void;
}

export const EventManagementPanel: React.FC<EventManagementPanelProps> = ({
  preselectedReservationId,
  onClearPreselectedReservation,
  onEventsChanged,
}) => {
  const { user } = useAuth();
  const isUniAdminMfa = Boolean(user?.roles?.includes('UniversityAdmin') && user?.mfaCompleted);
  const [includeAll, setIncludeAll] = useState<boolean>(false);

  const [reservations, setReservations] = useState<EligibleReservationDto[]>([]);
  const [events, setEvents] = useState<ManagedEventDto[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);
  const [statusFilter, setStatusFilter] = useState<'all' | 'Draft' | 'Published'>('all');

  const [actionSuccess, setActionSuccess] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  // Create modal state
  const [showCreateModal, setShowCreateModal] = useState<boolean>(false);
  const [createInitialReservationId, setCreateInitialReservationId] = useState<string | null>(null);

  // Expanded sub-panels per event
  const [expandedEventId, setExpandedEventId] = useState<string | null>(null);
  const [expandedSubView, setExpandedSubView] = useState<'sessions' | 'banner' | 'edit' | 'attendees'>('sessions');

  // Edit event metadata & admission configuration state
  const [editTitle, setEditTitle] = useState<string>('');
  const [editDescription, setEditDescription] = useState<string>('');
  const [editCategory, setEditCategory] = useState<EventCategory>('General');
  const [editOrganizingUnit, setEditOrganizingUnit] = useState<string>('');
  const [editAdmissionMode, setEditAdmissionMode] = useState<EventAdmissionMode>('Open');
  const [editRegOpensLocal, setEditRegOpensLocal] = useState<string>('');
  const [editRegClosesLocal, setEditRegClosesLocal] = useState<string>('');
  const [editMaxCapacity, setEditMaxCapacity] = useState<string>('');
  const [savingEdit, setSavingEdit] = useState<boolean>(false);

  // Add/Edit session form state
  const [editingSessionId, setEditingSessionId] = useState<string | null>(null);
  const [sessionReservationId, setSessionReservationId] = useState<string>('');
  const [sessionTitle, setSessionTitle] = useState<string>('');
  const [sessionDescription, setSessionDescription] = useState<string>('');
  const [sessionStartLocal, setSessionStartLocal] = useState<string>('');
  const [sessionEndLocal, setSessionEndLocal] = useState<string>('');
  const [savingSession, setSavingSession] = useState<boolean>(false);

  // Draft delete confirmation
  const [confirmDeleteEventId, setConfirmDeleteEventId] = useState<string | null>(null);

  const loadWorkspace = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [eligible, myEvents] = await Promise.all([
        fetchEligibleReservations(includeAll),
        fetchMyEvents({ includeAll }),
      ]);
      setReservations(eligible);
      setEvents(myEvents);
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Failed to load event management workspace.');
    } finally {
      setLoading(false);
    }
  }, [includeAll]);

  useEffect(() => {
    let ignore = false;

    async function fetchInitial() {
      try {
        const [eligible, myEvents] = await Promise.all([
          fetchEligibleReservations(includeAll),
          fetchMyEvents({ includeAll }),
        ]);
        if (ignore) return;
        setReservations(eligible);
        setEvents(myEvents);
        setError(null);

        if (preselectedReservationId) {
          const matched = eligible.find((r) => r.confirmedReservationId === preselectedReservationId);
          if (matched) {
            if (matched.linkedEventId) {
              setExpandedEventId(matched.linkedEventId);
              setExpandedSubView('sessions');
            } else {
              setCreateInitialReservationId(preselectedReservationId);
              setShowCreateModal(true);
            }
            onClearPreselectedReservation?.();
          }
        }
      } catch (err: unknown) {
        if (!ignore) {
          setError(err instanceof Error ? err.message : 'Failed to load event management workspace.');
        }
      } finally {
        if (!ignore) {
          setLoading(false);
        }
      }
    }

    void fetchInitial();
    return () => {
      ignore = true;
    };
  }, [includeAll, preselectedReservationId, onClearPreselectedReservation]);

  const unlinkedReservations = useMemo(
    () => reservations.filter((r) => !r.linkedEventId && r.venueIsActive),
    [reservations]
  );

  const filteredEvents = useMemo(() => {
    if (statusFilter === 'all') return events;
    return events.filter((e) => e.status === statusFilter);
  }, [events, statusFilter]);

  const reservationMap = useMemo(() => {
    const map = new Map<string, EligibleReservationDto>();
    for (const r of reservations) {
      map.set(r.confirmedReservationId, r);
    }
    return map;
  }, [reservations]);

  const openPanelForEvent = (ev: ManagedEventDto, view: 'sessions' | 'banner' | 'edit' | 'attendees') => {
    setActionError(null);
    if (expandedEventId === ev.id && expandedSubView === view) {
      setExpandedEventId(null);
      return;
    }

    setExpandedEventId(ev.id);
    setExpandedSubView(view);

    if (view === 'edit') {
      setEditTitle(ev.title);
      setEditDescription(ev.description ?? '');
      setEditCategory(ev.category);
      setEditOrganizingUnit(ev.organizingUnit ?? '');
      setEditAdmissionMode(ev.admissionMode);
      const defaults = computeDefaultAdmissionWindow(ev.firstSessionStartUtc);
      setEditRegOpensLocal(
        ev.registrationOpensAtUtc ? isoToUtcDateTimeLocalInput(ev.registrationOpensAtUtc) : defaults.opensLocal
      );
      setEditRegClosesLocal(
        ev.registrationClosesAtUtc ? isoToUtcDateTimeLocalInput(ev.registrationClosesAtUtc) : defaults.closesLocal
      );
      setEditMaxCapacity(
        ev.maxRegistrationCapacity !== null
          ? String(ev.maxRegistrationCapacity)
          : String(Math.max(1, ev.availableVenueCapacity || 50))
      );
    } else if (view === 'sessions') {
      setEditingSessionId(null);
      const defaultRes = ev.linkedReservations[0];
      setSessionReservationId(defaultRes?.confirmedReservationId ?? '');
      setSessionTitle('');
      setSessionDescription('');
      setSessionStartLocal(defaultRes ? isoToUtcDateTimeLocalInput(defaultRes.eventStartUtc) : '');
      setSessionEndLocal(defaultRes ? isoToUtcDateTimeLocalInput(defaultRes.eventEndUtc) : '');
    }
  };

  const handleStartEditSession = (session: EventSessionDto) => {
    setEditingSessionId(session.id);
    setSessionReservationId(session.confirmedReservationId);
    setSessionTitle(session.title);
    setSessionDescription(session.description ?? '');
    setSessionStartLocal(isoToUtcDateTimeLocalInput(session.startUtc));
    setSessionEndLocal(isoToUtcDateTimeLocalInput(session.endUtc));
  };

  const handleSessionReservationSelect = (resId: string) => {
    setSessionReservationId(resId);
    const meta = reservationMap.get(resId);
    if (meta && !editingSessionId) {
      setSessionStartLocal(isoToUtcDateTimeLocalInput(meta.eventStartUtc));
      setSessionEndLocal(isoToUtcDateTimeLocalInput(meta.eventEndUtc));
    }
  };

  const handleSaveSession = async (e: React.FormEvent, eventId: string) => {
    e.preventDefault();
    setActionError(null);
    setActionSuccess(null);

    const startIso = utcDateTimeLocalInputToIso(sessionStartLocal);
    const endIso = utcDateTimeLocalInputToIso(sessionEndLocal);
    if (!sessionTitle.trim()) {
      setActionError('Session title is required.');
      return;
    }
    if (!startIso || !endIso || new Date(endIso) <= new Date(startIso)) {
      setActionError('Session end time must be strictly after start time.');
      return;
    }

    setSavingSession(true);
    try {
      if (editingSessionId) {
        await updateEventSession(eventId, editingSessionId, {
          title: sessionTitle.trim(),
          description: sessionDescription.trim() || null,
          startUtc: startIso,
          endUtc: endIso,
          confirmedReservationId: sessionReservationId || null,
        });
        setActionSuccess('Session updated successfully.');
      } else {
        await addEventSession(eventId, {
          title: sessionTitle.trim(),
          description: sessionDescription.trim() || null,
          startUtc: startIso,
          endUtc: endIso,
          confirmedReservationId: sessionReservationId || null,
        });
        setActionSuccess('Session added successfully.');
      }
      setEditingSessionId(null);
      setSessionTitle('');
      setSessionDescription('');
      await loadWorkspace();
      onEventsChanged?.();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to save event session.');
    } finally {
      setSavingSession(false);
    }
  };

  const handleDeleteSession = async (eventId: string, sessionId: string) => {
    setActionError(null);
    setActionSuccess(null);
    try {
      await deleteEventSession(eventId, sessionId);
      setActionSuccess('Session removed.');
      await loadWorkspace();
      onEventsChanged?.();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to remove session.');
    }
  };

  const handleDetachReservation = async (eventId: string, confirmedReservationId: string) => {
    setActionError(null);
    setActionSuccess(null);
    try {
      await detachEventReservation(eventId, confirmedReservationId);
      setActionSuccess('Unused confirmed reservation detached from event.');
      await loadWorkspace();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to detach reservation.');
    }
  };

  const handleSaveEventMetadata = async (e: React.FormEvent, eventId: string) => {
    e.preventDefault();
    setActionError(null);
    setActionSuccess(null);

    let opensUtcIso: string | null = null;
    let closesUtcIso: string | null = null;
    let parsedMaxCap: number | null = null;

    if (editAdmissionMode !== 'Open') {
      opensUtcIso = utcDateTimeLocalInputToIso(editRegOpensLocal);
      closesUtcIso = utcDateTimeLocalInputToIso(editRegClosesLocal);
      if (!opensUtcIso || !closesUtcIso) {
        setActionError('Provide valid UTC registration opening and closing timestamps.');
        return;
      }
      const cap = Number.parseInt(editMaxCapacity, 10);
      if (!Number.isFinite(cap) || cap <= 0) {
        setActionError('Maximum registration capacity must be a positive integer.');
        return;
      }
      parsedMaxCap = cap;
    }

    setSavingEdit(true);
    try {
      await updateEvent(eventId, {
        title: editTitle.trim(),
        description: editDescription.trim() || null,
        category: editCategory,
        organizingUnit: editOrganizingUnit.trim() || null,
        admissionMode: editAdmissionMode,
        registrationOpensAtUtc: opensUtcIso,
        registrationClosesAtUtc: closesUtcIso,
        maxRegistrationCapacity: parsedMaxCap,
      });
      setActionSuccess('Event details and admission configuration updated.');
      await loadWorkspace();
      onEventsChanged?.();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to update event.');
    } finally {
      setSavingEdit(false);
    }
  };

  const handlePublish = async (ev: ManagedEventDto) => {
    setActionError(null);
    setActionSuccess(null);
    try {
      await publishEvent(ev.id);
      setActionSuccess(`Published '${ev.title}' to the public campus catalog and calendar.`);
      await loadWorkspace();
      onEventsChanged?.();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to publish event.');
    }
  };

  const handleUnpublish = async (ev: ManagedEventDto) => {
    setActionError(null);
    setActionSuccess(null);
    try {
      await unpublishEvent(ev.id);
      setActionSuccess(`Reverted '${ev.title}' back to Draft status.`);
      await loadWorkspace();
      onEventsChanged?.();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to unpublish event.');
    }
  };

  const handleDeleteDraft = async (ev: ManagedEventDto) => {
    setActionError(null);
    setActionSuccess(null);
    try {
      await deleteDraftEvent(ev.id);
      setConfirmDeleteEventId(null);
      if (expandedEventId === ev.id) {
        setExpandedEventId(null);
      }
      setActionSuccess(`Deleted draft event '${ev.title}' and released its confirmed reservations.`);
      await loadWorkspace();
      onEventsChanged?.();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to delete draft event.');
    }
  };

  if (loading) {
    return (
      <div
        data-testid="event-management-loading"
        className="bg-white border border-slate-200 rounded-xl p-10 text-center text-xs text-slate-500 flex items-center justify-center gap-2"
      >
        <RefreshCw className="w-4 h-4 animate-spin text-indigo-600" />
        <span>Loading your confirmed reservations and events...</span>
      </div>
    );
  }

  if (error) {
    return (
      <div
        data-testid="event-management-error"
        role="alert"
        className="p-4 rounded-xl border border-rose-200 bg-rose-50 text-xs text-rose-800 flex items-center justify-between gap-2"
      >
        <div className="flex items-center gap-2">
          <AlertTriangle className="w-4 h-4 text-rose-600 shrink-0" />
          <span>{error}</span>
        </div>
        <button
          type="button"
          onClick={loadWorkspace}
          className="px-3 py-1 rounded bg-white border border-rose-200 font-semibold cursor-pointer"
        >
          Retry
        </button>
      </div>
    );
  }

  return (
    <div className="space-y-6">
      {/* Toolbar */}
      <div className="bg-white border border-slate-200 rounded-xl p-4 shadow-xs flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 className="text-base font-bold text-slate-900">Event Management & Publication</h2>
          <p className="text-xs text-slate-500 mt-0.5">
            Create events from confirmed venue reservations, configure multi-session timetables, upload banners, and publish.
          </p>
        </div>

        <div className="flex flex-wrap items-center gap-2">
          {isUniAdminMfa && (
            <label className="inline-flex items-center gap-1.5 text-xs text-slate-700 bg-slate-50 border border-slate-200 px-2.5 py-1.5 rounded-lg cursor-pointer">
              <input
                type="checkbox"
                data-testid="toggle-include-all-events"
                checked={includeAll}
                onChange={(e) => setIncludeAll(e.target.checked)}
                className="rounded border-slate-300 text-indigo-600"
              />
              <span>All Coordinators (Admin)</span>
            </label>
          )}
          <button
            type="button"
            onClick={loadWorkspace}
            className="px-3 py-1.5 rounded-lg border border-slate-300 text-xs font-medium text-slate-700 hover:bg-slate-50 flex items-center gap-1.5 cursor-pointer"
          >
            <RefreshCw className="w-3.5 h-3.5" />
            <span>Refresh</span>
          </button>
          <button
            type="button"
            data-testid="open-create-event-btn"
            disabled={unlinkedReservations.length === 0}
            onClick={() => {
              setCreateInitialReservationId(unlinkedReservations[0]?.confirmedReservationId ?? null);
              setShowCreateModal(true);
            }}
            className="px-3.5 py-1.5 rounded-lg bg-indigo-600 hover:bg-indigo-700 text-white text-xs font-semibold flex items-center gap-1.5 disabled:opacity-50 cursor-pointer"
          >
            <Plus className="w-3.5 h-3.5" />
            <span>Create Event</span>
          </button>
        </div>
      </div>

      {actionSuccess && (
        <div
          data-testid="event-management-success"
          className="p-3 rounded-xl border border-emerald-200 bg-emerald-50 text-xs text-emerald-800 flex items-center gap-2"
        >
          <CheckCircle2 className="w-4 h-4 text-emerald-600 shrink-0" />
          <span>{actionSuccess}</span>
        </div>
      )}

      {actionError && (
        <div
          data-testid="event-management-action-error"
          role="alert"
          className="p-3 rounded-xl border border-rose-200 bg-rose-50 text-xs text-rose-800 flex items-center gap-2"
        >
          <AlertTriangle className="w-4 h-4 text-rose-600 shrink-0" />
          <span>{actionError}</span>
        </div>
      )}

      {/* Section 1: Confirmed Reservations */}
      <section aria-label="Confirmed Reservations" className="bg-white border border-slate-200 rounded-xl p-4 shadow-xs space-y-3">
        <div className="flex items-center justify-between">
          <h3 className="text-sm font-bold text-slate-900 flex items-center gap-1.5">
            <CalendarCheck className="w-4 h-4 text-emerald-600" />
            Confirmed Reservations ({reservations.length})
          </h3>
          <span className="text-[11px] text-slate-500">
            {unlinkedReservations.length} ready for event creation
          </span>
        </div>

        {reservations.length === 0 ? (
          <p data-testid="eligible-reservations-empty" className="text-xs text-slate-500 py-4 text-center">
            No confirmed venue reservations found yet. Confirm an approved booking request in Venues &amp; Availability first.
          </p>
        ) : (
          <div className="grid grid-cols-1 md:grid-cols-2 gap-3 text-xs">
            {reservations.map((res) => (
              <div
                key={res.confirmedReservationId}
                data-testid={`eligible-reservation-card-${res.confirmedReservationId}`}
                className="p-3.5 rounded-lg border border-slate-200 bg-slate-50/50 flex flex-col justify-between gap-2"
              >
                <div className="space-y-1">
                  <div className="flex items-center justify-between gap-2">
                    <span className="font-mono text-[11px] font-bold text-emerald-800 bg-emerald-100 px-2 py-0.5 rounded">
                      {res.reservationReference}
                    </span>
                    {res.linkedEventId ? (
                      <span className="text-[10px] font-semibold px-2 py-0.5 rounded-full bg-indigo-100 text-indigo-800">
                        Linked ({res.linkedEventStatus})
                      </span>
                    ) : (
                      <span className="text-[10px] font-semibold px-2 py-0.5 rounded-full bg-amber-100 text-amber-800">
                        Unassigned
                      </span>
                    )}
                  </div>
                  <p className="font-bold text-slate-900">{res.venueName} ({res.venueCode})</p>
                  <p className="text-[11px] text-slate-600">{formatUtcRange(res.eventStartUtc, res.eventEndUtc)}</p>
                  <p className="text-[11px] text-slate-500">Suggested title: {res.suggestedEventTitle}</p>
                </div>

                <div className="pt-1">
                  {res.linkedEventId ? (
                    <button
                      type="button"
                      onClick={() => {
                        setExpandedEventId(res.linkedEventId);
                        setExpandedSubView('sessions');
                      }}
                      className="text-[11px] font-semibold text-indigo-700 hover:underline cursor-pointer"
                    >
                      Linked to &ldquo;{res.linkedEventTitle}&rdquo; &rarr;
                    </button>
                  ) : (
                    <button
                      type="button"
                      data-testid={`create-event-btn-${res.confirmedReservationId}`}
                      onClick={() => {
                        setCreateInitialReservationId(res.confirmedReservationId);
                        setShowCreateModal(true);
                      }}
                      className="px-3 py-1 rounded bg-indigo-600 hover:bg-indigo-700 text-white text-[11px] font-semibold cursor-pointer"
                    >
                      Create Event from Reservation
                    </button>
                  )}
                </div>
              </div>
            ))}
          </div>
        )}
      </section>

      {/* Section 2: Managed Events List */}
      <section aria-label="Managed Events" className="space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h3 className="text-sm font-bold text-slate-900 flex items-center gap-1.5">
            <Layers className="w-4 h-4 text-indigo-600" />
            Managed Events ({filteredEvents.length})
          </h3>
          <div className="inline-flex bg-slate-100 p-0.5 rounded-lg border border-slate-200 text-xs">
            {(['all', 'Draft', 'Published'] as const).map((st) => (
              <button
                key={st}
                type="button"
                onClick={() => setStatusFilter(st)}
                className={`px-2.5 py-1 rounded-md font-semibold cursor-pointer ${
                  statusFilter === st ? 'bg-white text-indigo-700 shadow-xs' : 'text-slate-600'
                }`}
              >
                {st === 'all' ? 'All' : st}
              </button>
            ))}
          </div>
        </div>

        {filteredEvents.length === 0 ? (
          <div
            data-testid="managed-events-empty"
            className="bg-white border border-slate-200 rounded-xl p-10 text-center text-xs text-slate-500 space-y-1.5"
          >
            <Layers className="w-7 h-7 text-slate-300 mx-auto" />
            <p className="font-semibold text-slate-700">No events in this view yet.</p>
            <p>Select an unassigned confirmed reservation above to create a Draft event.</p>
          </div>
        ) : (
          <div className="space-y-4">
            {filteredEvents.map((ev) => {
              const isExpanded = expandedEventId === ev.id;
              const assignableReservations = reservations.filter(
                (r) =>
                  r.coordinatorId === ev.coordinatorId &&
                  (!r.linkedEventId || r.linkedEventId === ev.id) &&
                  r.venueIsActive
              );

              return (
                <article
                  key={ev.id}
                  data-testid={`managed-event-card-${ev.id}`}
                  className="bg-white border border-slate-200 rounded-xl p-5 shadow-xs space-y-4 text-xs"
                >
                  <div className="flex flex-col lg:flex-row lg:items-start justify-between gap-3 border-b border-slate-100 pb-3">
                    <div className="space-y-1.5">
                      <div className="flex flex-wrap items-center gap-2">
                        <h4 className="text-sm sm:text-base font-bold text-slate-900">{ev.title}</h4>
                        <span
                          data-testid={`event-status-badge-${ev.id}`}
                          className={`px-2 py-0.5 text-[10px] font-bold uppercase rounded-full ${
                            ev.status === 'Published'
                              ? 'bg-emerald-100 text-emerald-800'
                              : 'bg-amber-100 text-amber-800'
                          }`}
                        >
                          {ev.status}
                        </span>
                        <span
                          className={`px-2 py-0.5 text-[10px] font-semibold rounded-full border ${
                            CATEGORY_BADGE_STYLES[ev.category]
                          }`}
                        >
                          {CATEGORY_LABELS[ev.category]}
                        </span>
                        <span
                          data-testid={`managed-admission-badge-${ev.id}`}
                          className={`px-2 py-0.5 text-[10px] font-semibold rounded-full border ${
                            ADMISSION_MODE_BADGE_STYLES[ev.admissionMode]
                          }`}
                        >
                          {ADMISSION_MODE_LABELS[ev.admissionMode]}
                        </span>
                      </div>

                      <div className="flex flex-wrap items-center gap-3 text-[11px] text-slate-500">
                        {ev.organizingUnit && <span>Organizer: <strong>{ev.organizingUnit}</strong></span>}
                        <span>Coordinator: {ev.coordinatorEmail}</span>
                        <span>{ev.sessions.length} {ev.sessions.length === 1 ? 'session' : 'sessions'}</span>
                        <span>
                          {ev.admissionMode === 'Open'
                            ? 'Open admission (no registration cap)'
                            : `Registrations: ${ev.activeRegistrationCount}/${ev.maxRegistrationCapacity ?? 0} (${ev.remainingCapacity ?? 0} left)`}
                        </span>
                        <span>
                          Reservations:{' '}
                          {ev.linkedReservations.map((r) => r.reservationReference).join(', ')}
                        </span>
                      </div>
                    </div>

                    <div className="flex flex-wrap items-center gap-2">
                      {ev.status === 'Draft' ? (
                        <button
                          type="button"
                          data-testid={`publish-event-btn-${ev.id}`}
                          onClick={() => handlePublish(ev)}
                          className="px-3 py-1.5 rounded-lg bg-emerald-600 hover:bg-emerald-700 text-white font-semibold flex items-center gap-1 cursor-pointer"
                        >
                          <Globe className="w-3.5 h-3.5" />
                          <span>Publish</span>
                        </button>
                      ) : (
                        <button
                          type="button"
                          data-testid={`unpublish-event-btn-${ev.id}`}
                          onClick={() => handleUnpublish(ev)}
                          className="px-3 py-1.5 rounded-lg border border-amber-300 bg-amber-50 hover:bg-amber-100 text-amber-900 font-semibold flex items-center gap-1 cursor-pointer"
                        >
                          <EyeOff className="w-3.5 h-3.5" />
                          <span>Unpublish to Draft</span>
                        </button>
                      )}

                      <button
                        type="button"
                        data-testid={`manage-attendees-btn-${ev.id}`}
                        onClick={() => openPanelForEvent(ev, 'attendees')}
                        className="px-2.5 py-1.5 rounded-lg border border-slate-300 text-slate-700 hover:bg-slate-50 font-semibold flex items-center gap-1 cursor-pointer"
                      >
                        <Users className="w-3.5 h-3.5 text-indigo-600" />
                        <span>Attendees ({ev.activeRegistrationCount})</span>
                      </button>

                      <button
                        type="button"
                        data-testid={`manage-sessions-btn-${ev.id}`}
                        onClick={() => openPanelForEvent(ev, 'sessions')}
                        className="px-2.5 py-1.5 rounded-lg border border-slate-300 text-slate-700 hover:bg-slate-50 font-semibold flex items-center gap-1 cursor-pointer"
                      >
                        <Clock className="w-3.5 h-3.5 text-indigo-600" />
                        <span>Sessions ({ev.sessions.length})</span>
                      </button>

                      <button
                        type="button"
                        data-testid={`manage-banner-btn-${ev.id}`}
                        onClick={() => openPanelForEvent(ev, 'banner')}
                        className="px-2.5 py-1.5 rounded-lg border border-slate-300 text-slate-700 hover:bg-slate-50 font-semibold flex items-center gap-1 cursor-pointer"
                      >
                        <ImageIcon className="w-3.5 h-3.5 text-indigo-600" />
                        <span>{ev.hasBanner ? 'Banner' : 'Add Banner'}</span>
                      </button>

                      <button
                        type="button"
                        data-testid={`edit-event-btn-${ev.id}`}
                        onClick={() => openPanelForEvent(ev, 'edit')}
                        className="px-2.5 py-1.5 rounded-lg border border-slate-300 text-slate-700 hover:bg-slate-50 font-semibold flex items-center gap-1 cursor-pointer"
                      >
                        <Edit2 className="w-3.5 h-3.5" />
                        <span>Edit</span>
                      </button>

                      {ev.status === 'Draft' && (
                        confirmDeleteEventId === ev.id ? (
                          <div className="flex items-center gap-1.5">
                            <button
                              type="button"
                              data-testid={`confirm-delete-event-btn-${ev.id}`}
                              onClick={() => handleDeleteDraft(ev)}
                              className="px-2.5 py-1.5 rounded-lg bg-rose-600 text-white font-semibold cursor-pointer"
                            >
                              Confirm Delete
                            </button>
                            <button
                              type="button"
                              onClick={() => setConfirmDeleteEventId(null)}
                              className="px-2 py-1.5 rounded-lg border border-slate-300 text-slate-600 cursor-pointer"
                            >
                              Cancel
                            </button>
                          </div>
                        ) : (
                          <button
                            type="button"
                            data-testid={`delete-event-btn-${ev.id}`}
                            onClick={() => setConfirmDeleteEventId(ev.id)}
                            className="px-2.5 py-1.5 rounded-lg border border-rose-200 text-rose-700 hover:bg-rose-50 font-semibold flex items-center gap-1 cursor-pointer"
                          >
                            <Trash2 className="w-3.5 h-3.5" />
                            <span>Delete</span>
                          </button>
                        )
                      )}
                    </div>
                  </div>

                  {ev.description && (
                    <p className="text-slate-600">{ev.description}</p>
                  )}

                  {/* Expanded Sub-Views */}
                  {isExpanded && expandedSubView === 'edit' && (
                    <form
                      onSubmit={(e) => handleSaveEventMetadata(e, ev.id)}
                      className="p-4 rounded-xl border border-slate-200 bg-slate-50 space-y-3"
                    >
                      <h5 className="font-bold text-slate-900">Edit Event Metadata</h5>
                      <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                        <div className="sm:col-span-2">
                          <label className="block font-medium text-slate-700 mb-1">Title *</label>
                          <input
                            type="text"
                            value={editTitle}
                            onChange={(e) => setEditTitle(e.target.value)}
                            className="w-full rounded-lg border border-slate-300 px-2.5 py-1.5 text-xs bg-white"
                            required
                          />
                        </div>
                        <div>
                          <label className="block font-medium text-slate-700 mb-1">Category</label>
                          <select
                            value={editCategory}
                            onChange={(e) => setEditCategory(e.target.value as EventCategory)}
                            className="w-full rounded-lg border border-slate-300 px-2.5 py-1.5 text-xs bg-white"
                          >
                            {EVENT_CATEGORIES.map((cat) => (
                              <option key={cat} value={cat}>
                                {CATEGORY_LABELS[cat]}
                              </option>
                            ))}
                          </select>
                        </div>
                        <div>
                          <label className="block font-medium text-slate-700 mb-1">Organizing Unit</label>
                          <input
                            type="text"
                            value={editOrganizingUnit}
                            onChange={(e) => setEditOrganizingUnit(e.target.value)}
                            className="w-full rounded-lg border border-slate-300 px-2.5 py-1.5 text-xs bg-white"
                          />
                        </div>
                        <div className="sm:col-span-2">
                          <label className="block font-medium text-slate-700 mb-1">Description</label>
                          <textarea
                            rows={2}
                            value={editDescription}
                            onChange={(e) => setEditDescription(e.target.value)}
                            className="w-full rounded-lg border border-slate-300 px-2.5 py-1.5 text-xs bg-white"
                          />
                        </div>
                      </div>

                      <AdmissionConfigFields
                        testIdPrefix={`edit-event-${ev.id}`}
                        admissionMode={editAdmissionMode}
                        onAdmissionModeChange={(nextMode) => {
                          setEditAdmissionMode(nextMode);
                          if (nextMode !== 'Open' && !editRegOpensLocal) {
                            const defs = computeDefaultAdmissionWindow(ev.firstSessionStartUtc);
                            setEditRegOpensLocal(defs.opensLocal);
                            setEditRegClosesLocal(defs.closesLocal);
                            setEditMaxCapacity(String(Math.max(1, ev.availableVenueCapacity || 50)));
                          }
                        }}
                        opensLocal={editRegOpensLocal}
                        onOpensLocalChange={setEditRegOpensLocal}
                        closesLocal={editRegClosesLocal}
                        onClosesLocalChange={setEditRegClosesLocal}
                        maxCapacity={editMaxCapacity}
                        onMaxCapacityChange={setEditMaxCapacity}
                        availableVenueCapacity={ev.availableVenueCapacity}
                        firstSessionStartUtc={ev.firstSessionStartUtc}
                        activeRegistrationCount={ev.activeRegistrationCount}
                      />

                      <div className="flex justify-end gap-2">
                        <button
                          type="button"
                          onClick={() => setExpandedEventId(null)}
                          className="px-3 py-1.5 rounded-lg border border-slate-300 bg-white text-slate-700 cursor-pointer"
                        >
                          Close
                        </button>
                        <button
                          type="submit"
                          disabled={savingEdit}
                          className="px-3.5 py-1.5 rounded-lg bg-indigo-600 text-white font-semibold disabled:opacity-50 cursor-pointer"
                        >
                          {savingEdit ? 'Saving...' : 'Save Changes'}
                        </button>
                      </div>
                    </form>
                  )}

                  {isExpanded && expandedSubView === 'attendees' && (
                    <EventAttendeesPanel eventId={ev.id} />
                  )}

                  {isExpanded && expandedSubView === 'banner' && (
                    <EventBannerManager
                      eventId={ev.id}
                      eventTitle={ev.title}
                      banner={ev.banner}
                      onChanged={async () => {
                        await loadWorkspace();
                        onEventsChanged?.();
                      }}
                    />
                  )}

                  {isExpanded && expandedSubView === 'sessions' && (
                    <div
                      data-testid={`event-sessions-panel-${ev.id}`}
                      className="p-4 rounded-xl border border-slate-200 bg-slate-50/70 space-y-4"
                    >
                      {/* Linked Reservations Summary */}
                      <div className="space-y-1.5">
                        <h5 className="font-bold text-slate-900">Linked Confirmed Reservations</h5>
                        <div className="flex flex-wrap gap-2">
                          {ev.linkedReservations.map((lr) => (
                            <div
                              key={lr.confirmedReservationId}
                              className="inline-flex items-center gap-2 px-2.5 py-1 rounded-lg bg-white border border-slate-200 text-[11px]"
                            >
                              <span className="font-mono font-bold text-emerald-800">{lr.reservationReference}</span>
                              <span className="text-slate-600">{lr.venueCode} ({lr.sessionCount} sessions)</span>
                              {ev.linkedReservations.length > 1 && lr.sessionCount === 0 && (
                                <button
                                  type="button"
                                  onClick={() => handleDetachReservation(ev.id, lr.confirmedReservationId)}
                                  className="text-rose-600 hover:underline font-semibold cursor-pointer"
                                >
                                  Detach
                                </button>
                              )}
                            </div>
                          ))}
                        </div>
                      </div>

                      {/* Existing Sessions */}
                      <div className="space-y-2">
                        <h5 className="font-bold text-slate-900">Scheduled Sessions</h5>
                        {ev.sessions.length === 0 ? (
                          <p className="text-slate-500 italic">No sessions yet. Add at least one session before publishing.</p>
                        ) : (
                          <div className="space-y-2">
                            {ev.sessions.map((s) => (
                              <div
                                key={s.id}
                                data-testid={`managed-session-${s.id}`}
                                className="p-3 rounded-lg border border-slate-200 bg-white flex flex-col sm:flex-row sm:items-center justify-between gap-2"
                              >
                                <div className="space-y-0.5">
                                  <p className="font-bold text-slate-900">{s.title}</p>
                                  <p className="text-[11px] text-slate-600">
                                    {formatUtcRange(s.startUtc, s.endUtc)} &bull; {s.venueName} ({s.venueCode}) &bull;{' '}
                                    <span className="font-mono">{s.reservationReference}</span>
                                  </p>
                                  {s.description && <p className="text-[11px] text-slate-500">{s.description}</p>}
                                </div>
                                <div className="flex items-center gap-2 shrink-0">
                                  <button
                                    type="button"
                                    data-testid={`edit-session-btn-${s.id}`}
                                    onClick={() => handleStartEditSession(s)}
                                    className="px-2.5 py-1 rounded border border-slate-300 text-slate-700 hover:bg-slate-50 font-medium cursor-pointer"
                                  >
                                    Edit
                                  </button>
                                  <button
                                    type="button"
                                    data-testid={`delete-session-btn-${s.id}`}
                                    onClick={() => handleDeleteSession(ev.id, s.id)}
                                    className="px-2.5 py-1 rounded border border-rose-200 text-rose-700 hover:bg-rose-50 font-medium cursor-pointer"
                                  >
                                    Remove
                                  </button>
                                </div>
                              </div>
                            ))}
                          </div>
                        )}
                      </div>

                      {/* Add / Edit Session Form */}
                      <form
                        onSubmit={(e) => handleSaveSession(e, ev.id)}
                        className="p-3.5 rounded-lg border border-indigo-200 bg-white space-y-3"
                      >
                        <div className="flex items-center justify-between">
                          <h6 className="font-bold text-indigo-950">
                            {editingSessionId ? 'Edit Session' : 'Add Session (Uses Confirmed Reservation)'}
                          </h6>
                          {editingSessionId && (
                            <button
                              type="button"
                              onClick={() => {
                                setEditingSessionId(null);
                                setSessionTitle('');
                                setSessionDescription('');
                              }}
                              className="text-[11px] text-slate-500 hover:underline cursor-pointer"
                            >
                              Cancel Edit
                            </button>
                          )}
                        </div>

                        <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
                          <div className="sm:col-span-2">
                            <label className="block text-[11px] font-medium text-slate-700 mb-1">
                              Confirmed Reservation *
                            </label>
                            <select
                              data-testid={`session-reservation-select-${ev.id}`}
                              value={sessionReservationId}
                              onChange={(e) => handleSessionReservationSelect(e.target.value)}
                              className="w-full rounded border border-slate-300 px-2.5 py-1.5 text-xs bg-white"
                              required
                            >
                              {assignableReservations.map((r) => (
                                <option key={r.confirmedReservationId} value={r.confirmedReservationId}>
                                  {r.reservationReference} — {r.venueCode} ({formatUtcRange(r.eventStartUtc, r.eventEndUtc)})
                                  {r.linkedEventId === ev.id ? ' [Attached]' : ' [Attach Additional Reservation]'}
                                </option>
                              ))}
                            </select>
                          </div>

                          <div className="sm:col-span-2">
                            <label className="block text-[11px] font-medium text-slate-700 mb-1">Session Title *</label>
                            <input
                              data-testid={`session-title-input-${ev.id}`}
                              type="text"
                              value={sessionTitle}
                              onChange={(e) => setSessionTitle(e.target.value)}
                              placeholder="e.g. Afternoon Technical Workshop"
                              className="w-full rounded border border-slate-300 px-2.5 py-1.5 text-xs"
                              required
                            />
                          </div>

                          <div>
                            <label className="block text-[11px] font-medium text-slate-700 mb-1">Start (UTC) *</label>
                            <input
                              data-testid={`session-start-input-${ev.id}`}
                              type="datetime-local"
                              value={sessionStartLocal}
                              onChange={(e) => setSessionStartLocal(e.target.value)}
                              className="w-full rounded border border-slate-300 px-2.5 py-1.5 text-xs"
                              required
                            />
                          </div>

                          <div>
                            <label className="block text-[11px] font-medium text-slate-700 mb-1">End (UTC) *</label>
                            <input
                              data-testid={`session-end-input-${ev.id}`}
                              type="datetime-local"
                              value={sessionEndLocal}
                              onChange={(e) => setSessionEndLocal(e.target.value)}
                              className="w-full rounded border border-slate-300 px-2.5 py-1.5 text-xs"
                              required
                            />
                          </div>

                          <div className="sm:col-span-2">
                            <label className="block text-[11px] font-medium text-slate-700 mb-1">Session Description</label>
                            <input
                              type="text"
                              value={sessionDescription}
                              onChange={(e) => setSessionDescription(e.target.value)}
                              placeholder="Optional speaker or topic summary"
                              className="w-full rounded border border-slate-300 px-2.5 py-1.5 text-xs"
                            />
                          </div>
                        </div>

                        <div className="flex justify-end">
                          <button
                            type="submit"
                            data-testid={`submit-session-btn-${ev.id}`}
                            disabled={savingSession}
                            className="px-3.5 py-1.5 rounded-lg bg-indigo-600 hover:bg-indigo-700 text-white font-semibold flex items-center gap-1.5 disabled:opacity-50 cursor-pointer"
                          >
                            {savingSession ? (
                              <>
                                <RefreshCw className="w-3.5 h-3.5 animate-spin" />
                                <span>Saving...</span>
                              </>
                            ) : (
                              <>
                                <Plus className="w-3.5 h-3.5" />
                                <span>{editingSessionId ? 'Update Session' : 'Add Session'}</span>
                              </>
                            )}
                          </button>
                        </div>
                      </form>
                    </div>
                  )}
                </article>
              );
            })}
          </div>
        )}
      </section>

      {showCreateModal && unlinkedReservations.length > 0 && (
        <CreateEventModal
          availableReservations={unlinkedReservations}
          initialReservationId={createInitialReservationId}
          onCreated={async (created) => {
            setActionSuccess(`Created Draft event '${created.title}'. Add sessions or a banner, then Publish when ready.`);
            setExpandedEventId(created.id);
            setExpandedSubView('sessions');
            await loadWorkspace();
            onEventsChanged?.();
          }}
          onClose={() => setShowCreateModal(false)}
        />
      )}
    </div>
  );
};
