import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  AlertTriangle,
  Calendar,
  CheckCircle2,
  Clock,
  Info,
  QrCode,
  RefreshCw,
  Ticket,
  XCircle,
} from 'lucide-react';
import { cancelRegistration, fetchMyRegistrations, fetchMyTickets } from './api';
import { TicketQrModal } from './TicketQrModal';
import type { MyRegistrationDto, RegistrationStatus, TicketSummaryDto } from './types';
import {
  ADMISSION_MODE_BADGE_STYLES,
  ADMISSION_MODE_LABELS,
  CATEGORY_BADGE_STYLES,
  CATEGORY_LABELS,
  REGISTRATION_STATUS_LABELS,
  REGISTRATION_STATUS_STYLES,
  TICKET_STATUS_LABELS,
  TICKET_STATUS_STYLES,
  formatUtcRange,
  formatUtcTimestamp,
} from './eventUtils';

interface MyRegistrationsPanelProps {
  onRegistrationsChanged?: () => void;
  onBrowsePublicEvents?: () => void;
}

export const MyRegistrationsPanel: React.FC<MyRegistrationsPanelProps> = ({
  onRegistrationsChanged,
  onBrowsePublicEvents,
}) => {
  const [registrations, setRegistrations] = useState<MyRegistrationDto[]>([]);
  const [tickets, setTickets] = useState<TicketSummaryDto[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);

  const [statusFilter, setStatusFilter] = useState<'all' | RegistrationStatus>('all');
  const [confirmCancelId, setConfirmCancelId] = useState<string | null>(null);
  const [cancellingId, setCancellingId] = useState<string | null>(null);
  const [actionSuccess, setActionSuccess] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);

  const [activeTicketRef, setActiveTicketRef] = useState<string | null>(null);

  const loadData = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [myRegs, myTickets] = await Promise.all([
        fetchMyRegistrations(),
        fetchMyTickets(),
      ]);
      setRegistrations(myRegs);
      setTickets(myTickets);
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Failed to load your registrations and tickets.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    let ignore = false;
    async function initialLoad() {
      try {
        const [myRegs, myTickets] = await Promise.all([
          fetchMyRegistrations(),
          fetchMyTickets(),
        ]);
        if (!ignore) {
          setRegistrations(myRegs);
          setTickets(myTickets);
          setError(null);
        }
      } catch (err: unknown) {
        if (!ignore) {
          setError(err instanceof Error ? err.message : 'Failed to load your registrations and tickets.');
        }
      } finally {
        if (!ignore) {
          setLoading(false);
        }
      }
    }
    void initialLoad();
    return () => {
      ignore = true;
    };
  }, []);

  const filteredRegistrations = useMemo(() => {
    if (statusFilter === 'all') return registrations;
    return registrations.filter((r) => r.status === statusFilter);
  }, [registrations, statusFilter]);

  const handleConfirmCancel = async (reg: MyRegistrationDto) => {
    setActionError(null);
    setActionSuccess(null);
    setCancellingId(reg.id);
    try {
      await cancelRegistration(reg.id);
      setConfirmCancelId(null);
      setActionSuccess(
        reg.ticket
          ? `Cancelled registration for '${reg.eventTitle}'. Ticket ${reg.ticket.ticketReference} has been revoked and capacity restored.`
          : `Cancelled place reservation for '${reg.eventTitle}'. Capacity has been restored.`
      );
      await loadData();
      onRegistrationsChanged?.();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to cancel registration.');
    } finally {
      setCancellingId(null);
    }
  };

  if (loading) {
    return (
      <div
        data-testid="my-registrations-loading"
        className="bg-white border border-slate-200 rounded-xl p-10 text-center text-xs text-slate-500 flex items-center justify-center gap-2"
      >
        <RefreshCw className="w-4 h-4 animate-spin text-indigo-600" />
        <span>Loading your event registrations and digital tickets...</span>
      </div>
    );
  }

  if (error) {
    return (
      <div
        data-testid="my-registrations-error"
        role="alert"
        className="p-4 rounded-xl border border-rose-200 bg-rose-50 text-xs text-rose-800 flex items-center justify-between gap-3"
      >
        <div className="flex items-center gap-2">
          <AlertTriangle className="w-4 h-4 text-rose-600 shrink-0" />
          <span>{error}</span>
        </div>
        <button
          type="button"
          onClick={loadData}
          className="px-3 py-1 rounded bg-white border border-rose-200 text-rose-700 font-semibold hover:bg-rose-100 cursor-pointer"
        >
          Retry
        </button>
      </div>
    );
  }

  return (
    <div className="space-y-6">
      {/* Header */}
      <div className="bg-white border border-slate-200 rounded-xl p-4 shadow-xs flex flex-wrap items-center justify-between gap-3">
        <div>
          <h2 className="text-base font-bold text-slate-900">My Registrations &amp; Digital Tickets</h2>
          <p className="text-xs text-slate-500 mt-0.5">
            Track your confirmed registrations, pending seat reservations, and QR digital tickets.
          </p>
        </div>

        <div className="flex items-center gap-2">
          <button
            type="button"
            onClick={loadData}
            className="px-3 py-1.5 rounded-lg border border-slate-300 text-xs font-medium text-slate-700 hover:bg-slate-50 flex items-center gap-1.5 cursor-pointer"
          >
            <RefreshCw className="w-3.5 h-3.5" />
            <span>Refresh</span>
          </button>
          {onBrowsePublicEvents && (
            <button
              type="button"
              onClick={onBrowsePublicEvents}
              className="px-3 py-1.5 rounded-lg bg-indigo-600 hover:bg-indigo-700 text-white text-xs font-semibold cursor-pointer"
            >
              Browse Events
            </button>
          )}
        </div>
      </div>

      {actionSuccess && (
        <div
          data-testid="my-registrations-success"
          className="p-3 rounded-xl border border-emerald-200 bg-emerald-50 text-xs text-emerald-800 flex items-center gap-2"
        >
          <CheckCircle2 className="w-4 h-4 text-emerald-600 shrink-0" />
          <span>{actionSuccess}</span>
        </div>
      )}

      {actionError && (
        <div
          data-testid="my-registrations-action-error"
          role="alert"
          className="p-3 rounded-xl border border-rose-200 bg-rose-50 text-xs text-rose-800 flex items-center gap-2"
        >
          <AlertTriangle className="w-4 h-4 text-rose-600 shrink-0" />
          <span>{actionError}</span>
        </div>
      )}

      {/* Section 1: My Digital Tickets */}
      <section aria-label="My Digital Tickets" className="bg-white border border-slate-200 rounded-xl p-4 shadow-xs space-y-3">
        <div className="flex items-center justify-between">
          <h3 className="text-sm font-bold text-slate-900 flex items-center gap-1.5">
            <Ticket className="w-4 h-4 text-indigo-600" />
            My Digital Tickets ({tickets.length})
          </h3>
          <span className="text-[11px] text-slate-500">
            Issued for confirmed General Admission registrations
          </span>
        </div>

        {tickets.length === 0 ? (
          <div data-testid="my-tickets-empty" className="py-6 text-center text-xs text-slate-500 space-y-1">
            <QrCode className="w-7 h-7 text-slate-300 mx-auto" />
            <p className="font-semibold text-slate-700">No digital tickets issued yet.</p>
            <p>Register for a General Admission event to receive a QR digital pass.</p>
          </div>
        ) : (
          <div className="grid grid-cols-1 md:grid-cols-2 gap-3 text-xs">
            {tickets.map((t) => (
              <article
                key={t.ticketReference}
                data-testid={`my-ticket-card-${t.ticketReference}`}
                className={`p-3.5 rounded-xl border flex items-start justify-between gap-3 ${
                  t.status === 'Revoked'
                    ? 'border-rose-200 bg-rose-50/40'
                    : 'border-emerald-200 bg-emerald-50/30'
                }`}
              >
                <div className="space-y-1.5 min-w-0">
                  <div className="flex flex-wrap items-center gap-2">
                    <span className="font-mono text-[11px] font-bold text-slate-900 bg-white px-2 py-0.5 rounded border border-slate-200">
                      {t.ticketReference}
                    </span>
                    <span
                      data-testid={`ticket-status-badge-${t.ticketReference}`}
                      className={`px-2 py-0.5 text-[10px] font-bold rounded-full border ${
                        TICKET_STATUS_STYLES[t.status]
                      }`}
                    >
                      {TICKET_STATUS_LABELS[t.status]}
                    </span>
                  </div>

                  <p className="font-bold text-slate-900 truncate">{t.eventTitle}</p>

                  {t.firstSessionStartUtc && t.lastSessionEndUtc && (
                    <p className="text-[11px] text-slate-600 flex items-center gap-1">
                      <Clock className="w-3 h-3 text-slate-400 shrink-0" />
                      <span>{formatUtcRange(t.firstSessionStartUtc, t.lastSessionEndUtc)}</span>
                    </p>
                  )}

                  {t.status === 'Revoked' ? (
                    <p className="text-[11px] text-rose-700">
                      Revoked {t.revokedAtUtc ? `on ${formatUtcTimestamp(t.revokedAtUtc)}` : ''}
                      {t.revocationReason ? ` — ${t.revocationReason}` : ''}
                    </p>
                  ) : (
                    <p className="text-[11px] text-slate-500">Issued {formatUtcTimestamp(t.issuedAtUtc)}</p>
                  )}

                  <button
                    type="button"
                    data-testid={`view-ticket-btn-${t.ticketReference}`}
                    onClick={() => setActiveTicketRef(t.ticketReference)}
                    className="mt-1 inline-flex items-center gap-1.5 px-3 py-1.5 rounded-lg bg-indigo-600 hover:bg-indigo-700 text-white font-semibold cursor-pointer"
                  >
                    <QrCode className="w-3.5 h-3.5" />
                    <span>{t.status === 'Valid' ? 'View QR Ticket' : 'View Revocation Details'}</span>
                  </button>
                </div>

                {t.status === 'Valid' && t.qrCodeDataUrl ? (
                  <img
                    src={t.qrCodeDataUrl}
                    alt={`QR thumbnail for ${t.ticketReference}`}
                    className="w-16 h-16 rounded-lg border border-slate-200 bg-white p-1 shrink-0"
                  />
                ) : (
                  <div className="w-16 h-16 rounded-lg border border-rose-200 bg-white flex items-center justify-center text-rose-400 shrink-0">
                    <XCircle className="w-6 h-6" />
                  </div>
                )}
              </article>
            ))}
          </div>
        )}
      </section>

      {/* Section 2: My Event Registrations */}
      <section aria-label="My Event Registrations" className="bg-white border border-slate-200 rounded-xl p-4 shadow-xs space-y-3">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h3 className="text-sm font-bold text-slate-900 flex items-center gap-1.5">
            <Calendar className="w-4 h-4 text-indigo-600" />
            My Registration History ({filteredRegistrations.length})
          </h3>

          <div className="inline-flex bg-slate-100 p-0.5 rounded-lg border border-slate-200 text-xs">
            {(['all', 'Confirmed', 'AwaitingSeatSelection', 'Cancelled'] as const).map((st) => (
              <button
                key={st}
                type="button"
                data-testid={`my-reg-filter-${st}`}
                onClick={() => setStatusFilter(st)}
                className={`px-2.5 py-1 rounded-md font-semibold cursor-pointer ${
                  statusFilter === st ? 'bg-white text-indigo-700 shadow-xs' : 'text-slate-600'
                }`}
              >
                {st === 'all' ? 'All' : REGISTRATION_STATUS_LABELS[st]}
              </button>
            ))}
          </div>
        </div>

        {filteredRegistrations.length === 0 ? (
          <div data-testid="my-registrations-empty" className="py-8 text-center text-xs text-slate-500 space-y-1.5">
            <Calendar className="w-7 h-7 text-slate-300 mx-auto" />
            <p className="font-semibold text-slate-700">No registrations match this view.</p>
            <p>Browse published campus events to register or reserve a place.</p>
          </div>
        ) : (
          <div className="space-y-3 text-xs">
            {filteredRegistrations.map((reg) => {
              const isActive = reg.status !== 'Cancelled';
              const isCancelling = cancellingId === reg.id;

              return (
                <article
                  key={reg.id}
                  data-testid={`my-registration-card-${reg.id}`}
                  className="p-4 rounded-xl border border-slate-200 bg-slate-50/60 space-y-2.5"
                >
                  <div className="flex flex-col sm:flex-row sm:items-start justify-between gap-2">
                    <div className="space-y-1">
                      <div className="flex flex-wrap items-center gap-2">
                        <h4 className="text-sm font-bold text-slate-900">{reg.eventTitle}</h4>
                        <span
                          className={`px-2 py-0.5 text-[10px] font-bold rounded-full border ${
                            CATEGORY_BADGE_STYLES[reg.eventCategory]
                          }`}
                        >
                          {CATEGORY_LABELS[reg.eventCategory]}
                        </span>
                        <span
                          className={`px-2 py-0.5 text-[10px] font-semibold rounded-full border ${
                            ADMISSION_MODE_BADGE_STYLES[reg.admissionMode]
                          }`}
                        >
                          {ADMISSION_MODE_LABELS[reg.admissionMode]}
                        </span>
                        <span
                          data-testid={`my-registration-status-${reg.id}`}
                          className={`px-2 py-0.5 text-[10px] font-bold rounded-full border ${
                            REGISTRATION_STATUS_STYLES[reg.status]
                          }`}
                        >
                          {REGISTRATION_STATUS_LABELS[reg.status]}
                        </span>
                      </div>

                      <div className="flex flex-wrap items-center gap-3 text-[11px] text-slate-500">
                        <span>Registered: {formatUtcTimestamp(reg.registeredAtUtc)}</span>
                        {reg.cancelledAtUtc && (
                          <span className="text-rose-700">Cancelled: {formatUtcTimestamp(reg.cancelledAtUtc)}</span>
                        )}
                        {reg.firstSessionStartUtc && reg.lastSessionEndUtc && (
                          <span>Event: {formatUtcRange(reg.firstSessionStartUtc, reg.lastSessionEndUtc)}</span>
                        )}
                      </div>
                    </div>

                    <div className="flex flex-wrap items-center gap-2 shrink-0">
                      {reg.ticket && (
                        <button
                          type="button"
                          data-testid={`reg-open-ticket-${reg.id}`}
                          onClick={() => setActiveTicketRef(reg.ticket!.ticketReference)}
                          className="px-3 py-1.5 rounded-lg bg-indigo-50 hover:bg-indigo-100 text-indigo-800 font-semibold flex items-center gap-1 cursor-pointer"
                        >
                          <QrCode className="w-3.5 h-3.5" />
                          <span>{reg.ticket.ticketReference}</span>
                        </button>
                      )}

                      {isActive && (
                        confirmCancelId === reg.id ? (
                          <div className="flex items-center gap-1.5">
                            <button
                              type="button"
                              data-testid={`confirm-cancel-reg-btn-${reg.id}`}
                              disabled={isCancelling}
                              onClick={() => handleConfirmCancel(reg)}
                              className="px-2.5 py-1.5 rounded-lg bg-rose-600 hover:bg-rose-700 text-white font-semibold disabled:opacity-50 cursor-pointer"
                            >
                              {isCancelling ? 'Cancelling...' : 'Confirm Cancel'}
                            </button>
                            <button
                              type="button"
                              disabled={isCancelling}
                              onClick={() => setConfirmCancelId(null)}
                              className="px-2.5 py-1.5 rounded-lg border border-slate-300 bg-white text-slate-600 cursor-pointer"
                            >
                              Keep
                            </button>
                          </div>
                        ) : (
                          <button
                            type="button"
                            data-testid={`cancel-reg-btn-${reg.id}`}
                            onClick={() => setConfirmCancelId(reg.id)}
                            className="px-2.5 py-1.5 rounded-lg border border-rose-200 bg-white text-rose-700 hover:bg-rose-50 font-semibold cursor-pointer"
                          >
                            Cancel Registration
                          </button>
                        )
                      )}
                    </div>
                  </div>

                  {reg.seatSelectionPending && (
                    <div
                      data-testid={`my-registration-seating-notice-${reg.id}`}
                      className="p-2.5 rounded-lg border border-amber-200 bg-amber-50 text-amber-900 text-[11px] flex items-start gap-2"
                    >
                      <Info className="w-3.5 h-3.5 text-amber-700 shrink-0 mt-0.5" />
                      <span>
                        {reg.admissionNotice ??
                          'Your place is reserved against event capacity. Seat selection and digital pass issuance will be available in a later phase.'}
                      </span>
                    </div>
                  )}
                </article>
              );
            })}
          </div>
        )}
      </section>

      {activeTicketRef && (
        <TicketQrModal
          ticketReference={activeTicketRef}
          onClose={() => setActiveTicketRef(null)}
        />
      )}
    </div>
  );
};
