import React, { useCallback, useEffect, useState } from 'react';
import {
  AlertTriangle,
  Building2,
  Calendar,
  CheckCircle2,
  Clock,
  Info,
  LogIn,
  MapPin,
  QrCode,
  RefreshCw,
  Ticket,
  Users,
  X,
} from 'lucide-react';
import {
  cancelRegistration,
  fetchEventRegistrationAvailability,
  registerForEvent,
} from './api';
import { TicketQrModal } from './TicketQrModal';
import type {
  EventRegistrationAvailabilityDto,
  PublicEventDetailDto,
} from './types';
import {
  ADMISSION_MODE_BADGE_STYLES,
  ADMISSION_MODE_LABELS,
  CATEGORY_BADGE_STYLES,
  CATEGORY_LABELS,
  REGISTRATION_STATUS_LABELS,
  REGISTRATION_STATUS_STYLES,
  formatUtcRange,
  formatUtcTimestamp,
  getEventBannerUrl,
} from './eventUtils';
import { useAuth } from '../auth/useAuth';

interface EventDetailModalProps {
  event: PublicEventDetailDto | null;
  loading: boolean;
  error: string | null;
  onClose: () => void;
  onRetry?: () => void;
  onSignInRequested?: () => void;
  onRegistrationChanged?: () => void;
}

export const EventDetailModal: React.FC<EventDetailModalProps> = ({
  event,
  loading,
  error,
  onClose,
  onRetry,
  onSignInRequested,
  onRegistrationChanged,
}) => {
  const { isAuthenticated } = useAuth();

  const [availabilityState, setAvailabilityState] = useState<EventRegistrationAvailabilityDto | null>(null);
  const [availLoading, setAvailLoading] = useState<boolean>(false);
  const [availError, setAvailError] = useState<string | null>(null);
  const [availReloadNonce, setAvailReloadNonce] = useState<number>(0);

  const [submittingReg, setSubmittingReg] = useState<boolean>(false);
  const [confirmCancelOpen, setConfirmCancelOpen] = useState<boolean>(false);
  const [cancellingReg, setCancellingReg] = useState<boolean>(false);
  const [regSuccess, setRegSuccess] = useState<string | null>(null);
  const [regError, setRegError] = useState<string | null>(null);
  const [activeTicketRef, setActiveTicketRef] = useState<string | null>(null);

  const eventId = event?.id ?? null;
  const availability = eventId && availabilityState?.eventId === eventId ? availabilityState : null;

  const refreshAvailability = useCallback(async () => {
    if (!eventId) return;
    setAvailLoading(true);
    setAvailError(null);
    try {
      const data = await fetchEventRegistrationAvailability(eventId);
      setAvailabilityState(data);
    } catch (err: unknown) {
      setAvailError(err instanceof Error ? err.message : 'Failed to load registration availability.');
    } finally {
      setAvailLoading(false);
    }
  }, [eventId]);

  useEffect(() => {
    if (!eventId) {
      return;
    }
    let ignore = false;
    async function loadAvailability() {
      setAvailLoading(true);
      setAvailError(null);
      try {
        const data = await fetchEventRegistrationAvailability(eventId!);
        if (!ignore) {
          setAvailabilityState(data);
        }
      } catch (err: unknown) {
        if (!ignore) {
          setAvailError(err instanceof Error ? err.message : 'Failed to load registration availability.');
        }
      } finally {
        if (!ignore) {
          setAvailLoading(false);
        }
      }
    }
    void loadAvailability();
    return () => {
      ignore = true;
    };
  }, [eventId, isAuthenticated, availReloadNonce]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !activeTicketRef) {
        onClose();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onClose, activeTicketRef]);

  const handleRegister = async () => {
    if (!event) return;
    setRegError(null);
    setRegSuccess(null);
    setSubmittingReg(true);
    try {
      const result = await registerForEvent(event.id);
      if (result.ticket) {
        setRegSuccess(
          `Registration confirmed! Digital ticket ${result.ticket.ticketReference} has been issued.`
        );
      } else if (result.seatSelectionPending) {
        setRegSuccess(
          'Place reserved (Awaiting Seat Selection). Interactive seat selection and ticket issuance will become available in a later phase.'
        );
      } else {
        setRegSuccess('Registration completed.');
      }
      await refreshAvailability();
      onRegistrationChanged?.();
    } catch (err: unknown) {
      setRegError(err instanceof Error ? err.message : 'Failed to complete registration.');
      await refreshAvailability();
    } finally {
      setSubmittingReg(false);
    }
  };

  const handleConfirmCancel = async () => {
    if (!availability?.myRegistration) return;
    setRegError(null);
    setRegSuccess(null);
    setCancellingReg(true);
    try {
      const cancelled = await cancelRegistration(availability.myRegistration.registrationId);
      setConfirmCancelOpen(false);
      setRegSuccess(
        cancelled.ticket
          ? `Registration cancelled. Ticket ${cancelled.ticket.ticketReference} has been revoked and capacity restored.`
          : 'Place reservation cancelled and capacity restored.'
      );
      await refreshAvailability();
      onRegistrationChanged?.();
    } catch (err: unknown) {
      setRegError(err instanceof Error ? err.message : 'Failed to cancel registration.');
    } finally {
      setCancellingReg(false);
    }
  };

  const myReg = availability?.myRegistration ?? null;
  const hasActiveReg = myReg !== null && myReg.status !== 'Cancelled';
  const effectiveMode = availability?.admissionMode ?? event?.admissionMode ?? 'Open';

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-label={event ? `Event details: ${event.title}` : 'Event details'}
      data-testid="event-detail-modal"
      className="fixed inset-0 z-50 bg-slate-900/60 flex items-center justify-center p-4 overflow-y-auto"
    >
      <div className="bg-white rounded-2xl border border-slate-200 shadow-2xl max-w-3xl w-full max-h-[90vh] flex flex-col overflow-hidden">
        <div className="px-5 py-4 border-b border-slate-200 flex items-center justify-between gap-3">
          <div className="min-w-0">
            <h2 className="text-base sm:text-lg font-bold text-slate-900 truncate">
              {event ? event.title : 'Event Details'}
            </h2>
            {event && (
              <div className="flex flex-wrap items-center gap-2 mt-1">
                <span
                  className={`px-2 py-0.5 text-[11px] font-semibold rounded-full border ${
                    CATEGORY_BADGE_STYLES[event.category]
                  }`}
                >
                  {CATEGORY_LABELS[event.category]}
                </span>
                <span
                  data-testid="detail-admission-mode-badge"
                  className={`px-2 py-0.5 text-[11px] font-semibold rounded-full border ${
                    ADMISSION_MODE_BADGE_STYLES[effectiveMode]
                  }`}
                >
                  {ADMISSION_MODE_LABELS[effectiveMode]}
                </span>
                {event.organizingUnit && (
                  <span className="text-xs text-slate-600 font-medium">
                    Hosted by {event.organizingUnit}
                  </span>
                )}
              </div>
            )}
          </div>
          <button
            type="button"
            data-testid="close-event-detail-btn"
            onClick={onClose}
            aria-label="Close event details"
            className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 hover:bg-slate-100 cursor-pointer"
          >
            <X className="w-5 h-5" />
          </button>
        </div>

        <div className="p-5 overflow-y-auto space-y-5 text-xs">
          {loading ? (
            <div data-testid="event-detail-loading" className="py-10 text-center text-slate-500">
              Loading event details and session schedule...
            </div>
          ) : error ? (
            <div
              data-testid="event-detail-error"
              role="alert"
              className="p-4 rounded-xl border border-rose-200 bg-rose-50 text-rose-800 space-y-2"
            >
              <p className="font-semibold">{error}</p>
              {onRetry && (
                <button
                  type="button"
                  onClick={onRetry}
                  className="px-3 py-1 rounded bg-white border border-rose-200 text-rose-700 font-semibold hover:bg-rose-100 cursor-pointer"
                >
                  Retry
                </button>
              )}
            </div>
          ) : event ? (
            <>
              {event.hasBanner && event.banner && (
                <div className="rounded-xl overflow-hidden border border-slate-200 bg-slate-950">
                  <img
                    data-testid="event-detail-banner"
                    src={getEventBannerUrl(event.banner)}
                    alt={event.banner.altText?.trim() || `${event.title} banner`}
                    className="w-full max-h-64 object-cover"
                  />
                </div>
              )}

              {event.description && (
                <div className="bg-slate-50 border border-slate-200 rounded-xl p-4 text-slate-700 leading-relaxed whitespace-pre-line">
                  {event.description}
                </div>
              )}

              {/* Admission & Registration Card */}
              <section
                aria-label="Admission and Registration"
                data-testid="event-registration-section"
                className="p-4 rounded-xl border border-indigo-200 bg-indigo-50/40 space-y-3"
              >
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <h3 className="text-sm font-bold text-slate-900 flex items-center gap-1.5">
                    <Ticket className="w-4 h-4 text-indigo-600" />
                    Admission &amp; Registration
                  </h3>
                  {availability?.maxRegistrationCapacity !== null && availability?.maxRegistrationCapacity !== undefined && (
                    <span
                      data-testid="detail-capacity-badge"
                      className="px-2.5 py-0.5 rounded-full bg-white border border-indigo-200 text-indigo-900 font-semibold text-[11px]"
                    >
                      {availability.activeRegistrationCount} / {availability.maxRegistrationCapacity} registered
                      {' '}&bull;{' '}
                      {availability.isFull ? 'Full' : `${availability.remainingCapacity ?? 0} spots left`}
                    </span>
                  )}
                </div>

                {availLoading ? (
                  <div data-testid="detail-availability-loading" className="flex items-center gap-2 text-slate-500">
                    <RefreshCw className="w-3.5 h-3.5 animate-spin text-indigo-600" />
                    <span>Checking registration availability...</span>
                  </div>
                ) : availError ? (
                  <div
                    data-testid="detail-availability-error"
                    role="alert"
                    className="p-3 rounded-lg border border-rose-200 bg-rose-50 text-rose-800 flex items-center justify-between gap-2"
                  >
                    <span>{availError}</span>
                    <button
                      type="button"
                      onClick={() => setAvailReloadNonce((n) => n + 1)}
                      className="px-2.5 py-1 rounded bg-white border border-rose-200 font-semibold cursor-pointer"
                    >
                      Retry
                    </button>
                  </div>
                ) : availability ? (
                  <div className="space-y-3">
                    {availability.admissionMode === 'Open' ? (
                      <div
                        data-testid="detail-open-admission-notice"
                        className="p-3 rounded-lg border border-slate-200 bg-white text-slate-700 flex items-start gap-2"
                      >
                        <Info className="w-4 h-4 text-slate-500 shrink-0 mt-0.5" />
                        <div>
                          <p className="font-bold text-slate-900">No registration required</p>
                          <p className="text-[11px] text-slate-600 mt-0.5">
                            This is an Open admission event. No prior registration or digital ticket is needed to attend.
                          </p>
                        </div>
                      </div>
                    ) : (
                      <>
                        <div className="flex flex-wrap items-center gap-3 text-[11px] text-slate-700">
                          {availability.registrationOpensAtUtc && availability.registrationClosesAtUtc && (
                            <span>
                              Registration window:{' '}
                              <strong>
                                {formatUtcRange(
                                  availability.registrationOpensAtUtc,
                                  availability.registrationClosesAtUtc
                                )}
                              </strong>
                            </span>
                          )}
                          <span
                            data-testid="detail-window-status"
                            className={`px-2 py-0.5 rounded-full text-[10px] font-bold border ${
                              availability.windowStatus === 'Open'
                                ? 'bg-emerald-100 text-emerald-800 border-emerald-200'
                                : availability.windowStatus === 'NotYetOpen'
                                ? 'bg-amber-100 text-amber-800 border-amber-200'
                                : 'bg-rose-100 text-rose-800 border-rose-200'
                            }`}
                          >
                            {availability.windowStatus === 'Open'
                              ? 'Window Open'
                              : availability.windowStatus === 'NotYetOpen'
                              ? 'Opens Soon'
                              : 'Window Closed'}
                          </span>
                        </div>

                        {availability.admissionMode === 'AssignedSeating' && (
                          <div
                            data-testid="detail-assigned-seating-notice"
                            className="p-3 rounded-lg border border-amber-200 bg-amber-50 text-amber-900 flex items-start gap-2 text-[11px]"
                          >
                            <Info className="w-4 h-4 text-amber-700 shrink-0 mt-0.5" />
                            <div>
                              <p className="font-bold">Assigned Seating (Seat Selection Coming in a Later Phase)</p>
                              <p className="mt-0.5">
                                Registering reserves a place against the event&apos;s capacity as <strong>Awaiting Seat Selection</strong>. Interactive 2D seat selection and ticket issuance will become available in Phases 8–9.
                              </p>
                            </div>
                          </div>
                        )}

                        {regSuccess && (
                          <div
                            data-testid="detail-registration-success"
                            className="p-3 rounded-lg border border-emerald-200 bg-emerald-50 text-emerald-800 flex items-center gap-2"
                          >
                            <CheckCircle2 className="w-4 h-4 text-emerald-600 shrink-0" />
                            <span>{regSuccess}</span>
                          </div>
                        )}

                        {regError && (
                          <div
                            data-testid="detail-registration-error"
                            role="alert"
                            className="p-3 rounded-lg border border-rose-200 bg-rose-50 text-rose-800 flex items-center gap-2"
                          >
                            <AlertTriangle className="w-4 h-4 text-rose-600 shrink-0" />
                            <span>{regError}</span>
                          </div>
                        )}

                        {!isAuthenticated ? (
                          <div className="p-3 rounded-lg border border-slate-200 bg-white flex flex-wrap items-center justify-between gap-2">
                            <span className="text-slate-700">
                              Sign in with your university account to{' '}
                              {availability.admissionMode === 'AssignedSeating'
                                ? 'reserve a place.'
                                : 'register and receive a digital ticket.'}
                            </span>
                            {onSignInRequested && (
                              <button
                                type="button"
                                data-testid="detail-signin-to-register-btn"
                                onClick={onSignInRequested}
                                className="px-3 py-1.5 rounded-lg bg-sky-600 hover:bg-sky-700 text-white font-semibold inline-flex items-center gap-1.5 cursor-pointer"
                              >
                                <LogIn className="w-3.5 h-3.5" />
                                <span>Sign In to Register</span>
                              </button>
                            )}
                          </div>
                        ) : hasActiveReg && myReg ? (
                          <div
                            data-testid="detail-my-active-registration"
                            className="p-3.5 rounded-lg border border-emerald-200 bg-white space-y-2.5"
                          >
                            <div className="flex flex-wrap items-center justify-between gap-2">
                              <div className="flex flex-wrap items-center gap-2">
                                <span
                                  data-testid="detail-my-reg-status"
                                  className={`px-2 py-0.5 rounded-full text-[10px] font-bold border ${
                                    REGISTRATION_STATUS_STYLES[myReg.status]
                                  }`}
                                >
                                  {REGISTRATION_STATUS_LABELS[myReg.status]}
                                </span>
                                <span className="text-[11px] text-slate-500">
                                  Registered {formatUtcTimestamp(myReg.registeredAtUtc)}
                                </span>
                              </div>

                              <div className="flex flex-wrap items-center gap-2">
                                {myReg.ticketReference && (
                                  <button
                                    type="button"
                                    data-testid="detail-view-ticket-btn"
                                    onClick={() => setActiveTicketRef(myReg.ticketReference)}
                                    className="px-3 py-1.5 rounded-lg bg-indigo-600 hover:bg-indigo-700 text-white font-semibold inline-flex items-center gap-1.5 cursor-pointer"
                                  >
                                    <QrCode className="w-3.5 h-3.5" />
                                    <span>View Ticket ({myReg.ticketReference})</span>
                                  </button>
                                )}

                                {confirmCancelOpen ? (
                                  <div className="flex items-center gap-1.5">
                                    <button
                                      type="button"
                                      data-testid="detail-confirm-cancel-btn"
                                      disabled={cancellingReg}
                                      onClick={handleConfirmCancel}
                                      className="px-2.5 py-1.5 rounded-lg bg-rose-600 hover:bg-rose-700 text-white font-semibold disabled:opacity-50 cursor-pointer"
                                    >
                                      {cancellingReg ? 'Cancelling...' : 'Confirm Cancel'}
                                    </button>
                                    <button
                                      type="button"
                                      disabled={cancellingReg}
                                      onClick={() => setConfirmCancelOpen(false)}
                                      className="px-2.5 py-1.5 rounded-lg border border-slate-300 bg-white text-slate-700 cursor-pointer"
                                    >
                                      Keep
                                    </button>
                                  </div>
                                ) : (
                                  <button
                                    type="button"
                                    data-testid="detail-cancel-reg-btn"
                                    onClick={() => setConfirmCancelOpen(true)}
                                    className="px-3 py-1.5 rounded-lg border border-rose-200 bg-white text-rose-700 hover:bg-rose-50 font-semibold cursor-pointer"
                                  >
                                    Cancel Registration
                                  </button>
                                )}
                              </div>
                            </div>
                          </div>
                        ) : availability.canRegister ? (
                          <div className="flex flex-wrap items-center justify-between gap-3 pt-1">
                            <span className="text-slate-700">
                              {availability.admissionMode === 'AssignedSeating'
                                ? 'Places are available. Reserve your place now; seat selection unlocks in a later phase.'
                                : 'Confirm your registration to receive an immediate digital QR ticket.'}
                            </span>
                            <button
                              type="button"
                              data-testid="detail-register-btn"
                              disabled={submittingReg}
                              onClick={handleRegister}
                              className="px-4 py-2 rounded-lg bg-indigo-600 hover:bg-indigo-700 text-white font-bold inline-flex items-center gap-1.5 disabled:opacity-50 cursor-pointer"
                            >
                              {submittingReg ? (
                                <>
                                  <RefreshCw className="w-3.5 h-3.5 animate-spin" />
                                  <span>Processing...</span>
                                </>
                              ) : availability.admissionMode === 'AssignedSeating' ? (
                                <>
                                  <Ticket className="w-3.5 h-3.5" />
                                  <span>Reserve Place (Seat Pending)</span>
                                </>
                              ) : (
                                <>
                                  <Ticket className="w-3.5 h-3.5" />
                                  <span>Register for Event</span>
                                </>
                              )}
                            </button>
                          </div>
                        ) : (
                          <div
                            data-testid="detail-unavailable-reason"
                            className="p-3 rounded-lg border border-slate-200 bg-white text-slate-600"
                          >
                            {availability.unavailableReason ?? 'Registration is currently unavailable for this event.'}
                          </div>
                        )}
                      </>
                    )}
                  </div>
                ) : null}
              </section>

              <div className="space-y-3">
                <div className="flex items-center justify-between">
                  <h3 className="text-sm font-bold text-slate-900 flex items-center gap-1.5">
                    <Calendar className="w-4 h-4 text-indigo-600" />
                    Scheduled Sessions ({event.sessions.length})
                  </h3>
                  {event.firstSessionStartUtc && event.lastSessionEndUtc && (
                    <span className="text-[11px] text-slate-500">
                      {formatUtcRange(event.firstSessionStartUtc, event.lastSessionEndUtc)}
                    </span>
                  )}
                </div>

                {event.sessions.length === 0 ? (
                  <p className="text-slate-500 italic">No sessions scheduled yet.</p>
                ) : (
                  <div className="space-y-2.5">
                    {event.sessions.map((session, index) => (
                      <article
                        key={session.id}
                        data-testid={`detail-session-${session.id}`}
                        className="p-3.5 rounded-xl border border-slate-200 bg-white space-y-1.5"
                      >
                        <div className="flex flex-wrap items-center justify-between gap-2">
                          <span className="font-bold text-slate-900 text-xs sm:text-sm">
                            {index + 1}. {session.title}
                          </span>
                          <span className="inline-flex items-center gap-1 px-2 py-0.5 rounded-md bg-indigo-50 text-indigo-800 font-medium text-[11px]">
                            <Clock className="w-3 h-3" />
                            {formatUtcRange(session.startUtc, session.endUtc)}
                          </span>
                        </div>
                        {session.description && (
                          <p className="text-slate-600 text-xs">{session.description}</p>
                        )}
                        <div className="flex flex-wrap items-center gap-3 text-[11px] text-slate-500 pt-1">
                          <span className="inline-flex items-center gap-1 font-medium text-slate-700">
                            <MapPin className="w-3.5 h-3.5 text-indigo-500" />
                            {session.venueName} ({session.venueCode})
                          </span>
                          {session.buildingName && (
                            <span className="inline-flex items-center gap-1">
                              <Building2 className="w-3.5 h-3.5 text-slate-400" />
                              {session.buildingName}
                              {session.buildingCode ? ` (${session.buildingCode})` : ''}
                            </span>
                          )}
                          <span className="inline-flex items-center gap-1">
                            <Users className="w-3.5 h-3.5 text-slate-400" />
                            Capacity {session.venueCapacity}
                          </span>
                        </div>
                      </article>
                    ))}
                  </div>
                )}
              </div>
            </>
          ) : null}
        </div>
      </div>

      {activeTicketRef && (
        <TicketQrModal
          ticketReference={activeTicketRef}
          onClose={() => setActiveTicketRef(null)}
        />
      )}
    </div>
  );
};
