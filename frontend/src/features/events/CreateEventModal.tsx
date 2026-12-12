import React, { useMemo, useState } from 'react';
import { AlertTriangle, Calendar, Plus, RefreshCw, Trash2, X } from 'lucide-react';
import { createEvent } from './api';
import { AdmissionConfigFields } from './AdmissionConfigFields';
import type {
  CreateEventSessionInput,
  EligibleReservationDto,
  EventAdmissionMode,
  EventCategory,
  ManagedEventDto,
} from './types';
import {
  CATEGORY_LABELS,
  EVENT_CATEGORIES,
  computeDefaultAdmissionWindow,
  formatUtcRange,
  isoToUtcDateTimeLocalInput,
  utcDateTimeLocalInputToIso,
} from './eventUtils';

interface CreateEventModalProps {
  availableReservations: EligibleReservationDto[];
  initialReservationId?: string | null;
  onCreated: (created: ManagedEventDto) => Promise<void> | void;
  onClose: () => void;
}

interface DraftSessionRow {
  localId: string;
  title: string;
  description: string;
  startLocal: string;
  endLocal: string;
}

export const CreateEventModal: React.FC<CreateEventModalProps> = ({
  availableReservations,
  initialReservationId,
  onCreated,
  onClose,
}) => {
  const defaultReservation = useMemo(() => {
    if (initialReservationId) {
      const matched = availableReservations.find((r) => r.confirmedReservationId === initialReservationId);
      if (matched) return matched;
    }
    return availableReservations[0] ?? null;
  }, [availableReservations, initialReservationId]);

  const [selectedReservationId, setSelectedReservationId] = useState<string>(
    defaultReservation?.confirmedReservationId ?? ''
  );

  const activeReservation = useMemo(
    () => availableReservations.find((r) => r.confirmedReservationId === selectedReservationId) ?? null,
    [availableReservations, selectedReservationId]
  );

  const [title, setTitle] = useState<string>(defaultReservation?.suggestedEventTitle ?? '');
  const [description, setDescription] = useState<string>('');
  const [category, setCategory] = useState<EventCategory>('Academic');
  const [organizingUnit, setOrganizingUnit] = useState<string>('');
  const [scheduleMode, setScheduleMode] = useState<'single' | 'multi'>('single');

  const initialWindow = useMemo(
    () => computeDefaultAdmissionWindow(defaultReservation?.eventStartUtc),
    [defaultReservation?.eventStartUtc]
  );
  const [admissionMode, setAdmissionMode] = useState<EventAdmissionMode>('GeneralAdmission');
  const [regOpensLocal, setRegOpensLocal] = useState<string>(initialWindow.opensLocal);
  const [regClosesLocal, setRegClosesLocal] = useState<string>(initialWindow.closesLocal);
  const [maxCapacityInput, setMaxCapacityInput] = useState<string>(() => {
    if (!defaultReservation) return '50';
    const initialCap = Math.min(
      Math.max(1, defaultReservation.expectedAttendance || 1),
      Math.max(1, defaultReservation.venueCapacity || 1)
    );
    return String(initialCap);
  });

  const [sessionRows, setSessionRows] = useState<DraftSessionRow[]>(() => {
    if (!defaultReservation) return [];
    return [
      {
        localId: 'sess-1',
        title: 'Opening Session',
        description: '',
        startLocal: isoToUtcDateTimeLocalInput(defaultReservation.eventStartUtc),
        endLocal: isoToUtcDateTimeLocalInput(defaultReservation.eventEndUtc),
      },
    ];
  });

  const [submitting, setSubmitting] = useState<boolean>(false);
  const [error, setError] = useState<string | null>(null);

  const handleReservationChange = (newResId: string) => {
    setSelectedReservationId(newResId);
    const nextRes = availableReservations.find((r) => r.confirmedReservationId === newResId);
    if (nextRes) {
      if (!title.trim() || title === activeReservation?.suggestedEventTitle) {
        setTitle(nextRes.suggestedEventTitle);
      }
      const nextWindow = computeDefaultAdmissionWindow(nextRes.eventStartUtc);
      setRegOpensLocal(nextWindow.opensLocal);
      setRegClosesLocal(nextWindow.closesLocal);
      const nextCap = Math.min(
        Math.max(1, nextRes.expectedAttendance || 1),
        Math.max(1, nextRes.venueCapacity || 1)
      );
      setMaxCapacityInput(String(nextCap));
      setSessionRows([
        {
          localId: `sess-${Date.now()}`,
          title: 'Main Session',
          description: '',
          startLocal: isoToUtcDateTimeLocalInput(nextRes.eventStartUtc),
          endLocal: isoToUtcDateTimeLocalInput(nextRes.eventEndUtc),
        },
      ]);
    }
  };

  const handleAddSessionRow = () => {
    if (!activeReservation) return;
    setSessionRows((prev) => [
      ...prev,
      {
        localId: `sess-${Date.now()}-${prev.length + 1}`,
        title: `Session ${prev.length + 1}`,
        description: '',
        startLocal: isoToUtcDateTimeLocalInput(activeReservation.eventStartUtc),
        endLocal: isoToUtcDateTimeLocalInput(activeReservation.eventEndUtc),
      },
    ]);
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setError(null);

    if (!selectedReservationId) {
      setError('Select an unlinked confirmed reservation first.');
      return;
    }

    if (!title.trim()) {
      setError('Event title is required.');
      return;
    }

    let sessionsPayload: CreateEventSessionInput[] | undefined;
    if (scheduleMode === 'multi') {
      if (sessionRows.length === 0) {
        setError('Add at least one session or switch to single-session mode.');
        return;
      }

      const converted: CreateEventSessionInput[] = [];
      for (const row of sessionRows) {
        if (!row.title.trim()) {
          setError('Every session must have a title.');
          return;
        }
        const startIso = utcDateTimeLocalInputToIso(row.startLocal);
        const endIso = utcDateTimeLocalInputToIso(row.endLocal);
        if (!startIso || !endIso) {
          setError(`Provide valid UTC start and end timestamps for session '${row.title}'.`);
          return;
        }
        if (new Date(endIso) <= new Date(startIso)) {
          setError(`Session '${row.title}' end time must be after start time.`);
          return;
        }
        converted.push({
          title: row.title.trim(),
          description: row.description.trim() || null,
          startUtc: startIso,
          endUtc: endIso,
          confirmedReservationId: selectedReservationId,
        });
      }
      sessionsPayload = converted;
    }

    let opensUtcIso: string | null = null;
    let closesUtcIso: string | null = null;
    let parsedMaxCapacity: number | null = null;

    if (admissionMode !== 'Open') {
      opensUtcIso = utcDateTimeLocalInputToIso(regOpensLocal);
      closesUtcIso = utcDateTimeLocalInputToIso(regClosesLocal);
      if (!opensUtcIso || !closesUtcIso) {
        setError('Provide valid UTC registration opening and closing timestamps.');
        return;
      }
      if (new Date(closesUtcIso) <= new Date(opensUtcIso)) {
        setError('Registration closing time must be strictly after opening time.');
        return;
      }
      const parsedCap = Number.parseInt(maxCapacityInput, 10);
      if (!Number.isFinite(parsedCap) || parsedCap <= 0) {
        setError('Maximum registration capacity must be a positive integer.');
        return;
      }
      if (activeReservation && activeReservation.venueCapacity > 0 && parsedCap > activeReservation.venueCapacity) {
        setError(`Maximum registration capacity (${parsedCap}) cannot exceed venue capacity (${activeReservation.venueCapacity}).`);
        return;
      }
      parsedMaxCapacity = parsedCap;
    }

    setSubmitting(true);
    try {
      const created = await createEvent({
        confirmedReservationId: selectedReservationId,
        title: title.trim(),
        description: description.trim() || null,
        category,
        organizingUnit: organizingUnit.trim() || null,
        sessions: sessionsPayload,
        admissionMode,
        registrationOpensAtUtc: opensUtcIso,
        registrationClosesAtUtc: closesUtcIso,
        maxRegistrationCapacity: parsedMaxCapacity,
      });
      await onCreated(created);
      onClose();
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Failed to create event.');
    } finally {
      setSubmitting(false);
    }
  };

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-label="Create Event from Confirmed Reservation"
      data-testid="create-event-modal"
      className="fixed inset-0 z-50 bg-slate-900/60 flex items-center justify-center p-4 overflow-y-auto"
    >
      <div className="bg-white rounded-2xl border border-slate-200 shadow-2xl max-w-2xl w-full max-h-[90vh] flex flex-col overflow-hidden">
        <div className="px-5 py-4 border-b border-slate-200 flex items-center justify-between">
          <div>
            <h3 className="text-base font-bold text-slate-900 flex items-center gap-2">
              <Calendar className="w-4 h-4 text-indigo-600" />
              Create Draft Event from Confirmed Reservation
            </h3>
            <p className="text-[11px] text-slate-500 mt-0.5">
              Events always begin in Draft status and inherit venue scheduling from confirmed reservations.
            </p>
          </div>
          <button
            type="button"
            onClick={onClose}
            aria-label="Close modal"
            className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 hover:bg-slate-100 cursor-pointer"
          >
            <X className="w-5 h-5" />
          </button>
        </div>

        <form onSubmit={handleSubmit} className="p-5 overflow-y-auto space-y-4 text-xs">
          {error && (
            <div
              data-testid="create-event-error"
              role="alert"
              className="p-3 rounded-lg border border-rose-200 bg-rose-50 text-rose-800 flex items-center gap-2"
            >
              <AlertTriangle className="w-4 h-4 text-rose-600 shrink-0" />
              <span>{error}</span>
            </div>
          )}

          <div>
            <label htmlFor="create-event-reservation" className="block font-semibold text-slate-700 mb-1">
              Confirmed Reservation *
            </label>
            <select
              id="create-event-reservation"
              data-testid="create-event-reservation-select"
              value={selectedReservationId}
              onChange={(e) => handleReservationChange(e.target.value)}
              className="w-full rounded-lg border border-slate-300 px-3 py-2 text-xs bg-white"
              required
            >
              {availableReservations.map((res) => (
                <option key={res.confirmedReservationId} value={res.confirmedReservationId}>
                  {res.reservationReference} — {res.venueName} ({res.venueCode}) &bull; {formatUtcRange(res.eventStartUtc, res.eventEndUtc)}
                </option>
              ))}
            </select>
            {activeReservation && (
              <p className="text-[11px] text-slate-500 mt-1">
                Approved event window: <strong>{formatUtcRange(activeReservation.eventStartUtc, activeReservation.eventEndUtc)}</strong>
              </p>
            )}
          </div>

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div className="sm:col-span-2">
              <label htmlFor="create-event-title" className="block font-semibold text-slate-700 mb-1">
                Event Title *
              </label>
              <input
                id="create-event-title"
                data-testid="create-event-title-input"
                type="text"
                maxLength={200}
                value={title}
                onChange={(e) => setTitle(e.target.value)}
                placeholder="e.g. Annual University AI & Robotics Symposium"
                className="w-full rounded-lg border border-slate-300 px-3 py-2 text-xs"
                required
              />
            </div>

            <div>
              <label htmlFor="create-event-category" className="block font-semibold text-slate-700 mb-1">
                Category
              </label>
              <select
                id="create-event-category"
                data-testid="create-event-category-select"
                value={category}
                onChange={(e) => setCategory(e.target.value as EventCategory)}
                className="w-full rounded-lg border border-slate-300 px-3 py-2 text-xs bg-white"
              >
                {EVENT_CATEGORIES.map((cat) => (
                  <option key={cat} value={cat}>
                    {CATEGORY_LABELS[cat]}
                  </option>
                ))}
              </select>
            </div>

            <div>
              <label htmlFor="create-event-unit" className="block font-semibold text-slate-700 mb-1">
                Organizing Faculty / Society
              </label>
              <input
                id="create-event-unit"
                data-testid="create-event-unit-input"
                type="text"
                maxLength={200}
                value={organizingUnit}
                onChange={(e) => setOrganizingUnit(e.target.value)}
                placeholder="e.g. Department of Computer Science"
                className="w-full rounded-lg border border-slate-300 px-3 py-2 text-xs"
              />
            </div>
          </div>

          <div>
            <label htmlFor="create-event-description" className="block font-semibold text-slate-700 mb-1">
              Public Event Description
            </label>
            <textarea
              id="create-event-description"
              data-testid="create-event-description-input"
              rows={3}
              maxLength={4000}
              value={description}
              onChange={(e) => setDescription(e.target.value)}
              placeholder="Overview, speakers, agenda highlights, and audience guidance..."
              className="w-full rounded-lg border border-slate-300 px-3 py-2 text-xs"
            />
          </div>

          <AdmissionConfigFields
            testIdPrefix="create-event"
            admissionMode={admissionMode}
            onAdmissionModeChange={setAdmissionMode}
            opensLocal={regOpensLocal}
            onOpensLocalChange={setRegOpensLocal}
            closesLocal={regClosesLocal}
            onClosesLocalChange={setRegClosesLocal}
            maxCapacity={maxCapacityInput}
            onMaxCapacityChange={setMaxCapacityInput}
            availableVenueCapacity={activeReservation?.venueCapacity ?? 0}
            firstSessionStartUtc={
              scheduleMode === 'multi' && sessionRows.length > 0
                ? utcDateTimeLocalInputToIso(sessionRows[0].startLocal)
                : activeReservation?.eventStartUtc ?? null
            }
          />

          <div className="p-3.5 rounded-xl border border-slate-200 bg-slate-50 space-y-3">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span className="font-bold text-slate-800">Initial Session Schedule</span>
              <div className="inline-flex bg-white p-0.5 rounded-lg border border-slate-200">
                <button
                  type="button"
                  data-testid="schedule-mode-single"
                  onClick={() => setScheduleMode('single')}
                  className={`px-2.5 py-1 rounded-md text-[11px] font-semibold cursor-pointer ${
                    scheduleMode === 'single' ? 'bg-indigo-600 text-white' : 'text-slate-600'
                  }`}
                >
                  Full Reservation Window
                </button>
                <button
                  type="button"
                  data-testid="schedule-mode-multi"
                  onClick={() => setScheduleMode('multi')}
                  className={`px-2.5 py-1 rounded-md text-[11px] font-semibold cursor-pointer ${
                    scheduleMode === 'multi' ? 'bg-indigo-600 text-white' : 'text-slate-600'
                  }`}
                >
                  Split Multi-Sessions
                </button>
              </div>
            </div>

            {scheduleMode === 'single' ? (
              <p className="text-[11px] text-slate-600">
                Creates one initial session matching the confirmed reservation window. You can split or add sessions across additional confirmed reservations afterward.
              </p>
            ) : (
              <div className="space-y-2.5">
                {sessionRows.map((row, idx) => (
                  <div
                    key={row.localId}
                    data-testid={`create-session-row-${idx}`}
                    className="p-3 rounded-lg border border-slate-200 bg-white space-y-2"
                  >
                    <div className="flex items-center justify-between gap-2">
                      <span className="font-semibold text-slate-700">Session #{idx + 1}</span>
                      {sessionRows.length > 1 && (
                        <button
                          type="button"
                          onClick={() =>
                            setSessionRows((prev) => prev.filter((item) => item.localId !== row.localId))
                          }
                          className="text-rose-600 hover:text-rose-800 p-1 cursor-pointer"
                          aria-label={`Remove session ${idx + 1}`}
                        >
                          <Trash2 className="w-3.5 h-3.5" />
                        </button>
                      )}
                    </div>
                    <input
                      type="text"
                      value={row.title}
                      onChange={(e) =>
                        setSessionRows((prev) =>
                          prev.map((item) =>
                            item.localId === row.localId ? { ...item, title: e.target.value } : item
                          )
                        )
                      }
                      placeholder="Session title"
                      className="w-full rounded border border-slate-300 px-2.5 py-1.5 text-xs"
                      required
                    />
                    <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
                      <div>
                        <label className="block text-[10px] text-slate-500 mb-0.5">Start (UTC)</label>
                        <input
                          type="datetime-local"
                          value={row.startLocal}
                          onChange={(e) =>
                            setSessionRows((prev) =>
                              prev.map((item) =>
                                item.localId === row.localId ? { ...item, startLocal: e.target.value } : item
                              )
                            )
                          }
                          className="w-full rounded border border-slate-300 px-2 py-1 text-xs"
                          required
                        />
                      </div>
                      <div>
                        <label className="block text-[10px] text-slate-500 mb-0.5">End (UTC)</label>
                        <input
                          type="datetime-local"
                          value={row.endLocal}
                          onChange={(e) =>
                            setSessionRows((prev) =>
                              prev.map((item) =>
                                item.localId === row.localId ? { ...item, endLocal: e.target.value } : item
                              )
                            )
                          }
                          className="w-full rounded border border-slate-300 px-2 py-1 text-xs"
                          required
                        />
                      </div>
                    </div>
                  </div>
                ))}

                <button
                  type="button"
                  data-testid="add-initial-session-row-btn"
                  onClick={handleAddSessionRow}
                  className="inline-flex items-center gap-1 text-indigo-700 font-semibold hover:underline cursor-pointer"
                >
                  <Plus className="w-3.5 h-3.5" />
                  <span>Add Another Session</span>
                </button>
              </div>
            )}
          </div>

          <div className="flex justify-end gap-2 pt-3 border-t border-slate-200">
            <button
              type="button"
              onClick={onClose}
              className="px-4 py-2 rounded-lg border border-slate-300 text-slate-700 hover:bg-slate-50 cursor-pointer"
            >
              Cancel
            </button>
            <button
              type="submit"
              data-testid="submit-create-event-btn"
              disabled={submitting}
              className="px-4 py-2 rounded-lg bg-indigo-600 hover:bg-indigo-700 text-white font-semibold flex items-center gap-1.5 disabled:opacity-50 cursor-pointer"
            >
              {submitting ? (
                <>
                  <RefreshCw className="w-3.5 h-3.5 animate-spin" />
                  <span>Creating Draft...</span>
                </>
              ) : (
                <>
                  <Plus className="w-3.5 h-3.5" />
                  <span>Create Draft Event</span>
                </>
              )}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};
