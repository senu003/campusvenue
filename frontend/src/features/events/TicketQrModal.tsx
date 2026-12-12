import React, { useEffect, useState } from 'react';
import {
  AlertTriangle,
  Calendar,
  MapPin,
  QrCode,
  RefreshCw,
  ShieldCheck,
  X,
  XCircle,
} from 'lucide-react';
import { fetchTicketDetail } from './api';
import type { TicketDetailDto } from './types';
import {
  CATEGORY_BADGE_STYLES,
  CATEGORY_LABELS,
  TICKET_STATUS_LABELS,
  TICKET_STATUS_STYLES,
  formatUtcRange,
  formatUtcTimestamp,
} from './eventUtils';

interface TicketQrModalProps {
  ticketReference: string;
  onClose: () => void;
}

export const TicketQrModal: React.FC<TicketQrModalProps> = ({ ticketReference, onClose }) => {
  const [ticket, setTicket] = useState<TicketDetailDto | null>(null);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);
  const [reloadNonce, setReloadNonce] = useState<number>(0);

  useEffect(() => {
    let ignore = false;
    async function load() {
      setLoading(true);
      setError(null);
      try {
        const data = await fetchTicketDetail(ticketReference);
        if (!ignore) {
          setTicket(data);
        }
      } catch (err: unknown) {
        if (!ignore) {
          setError(err instanceof Error ? err.message : 'Failed to load digital ticket.');
        }
      } finally {
        if (!ignore) {
          setLoading(false);
        }
      }
    }
    void load();
    return () => {
      ignore = true;
    };
  }, [ticketReference, reloadNonce]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        onClose();
      }
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onClose]);

  return (
    <div
      role="dialog"
      aria-modal="true"
      aria-label={`Digital Ticket ${ticketReference}`}
      data-testid="ticket-qr-modal"
      className="fixed inset-0 z-50 bg-slate-900/60 flex items-center justify-center p-4 overflow-y-auto"
    >
      <div className="bg-white rounded-2xl border border-slate-200 shadow-2xl max-w-xl w-full max-h-[90vh] flex flex-col overflow-hidden">
        <div className="px-5 py-4 border-b border-slate-200 flex items-center justify-between gap-3">
          <div className="flex items-center gap-2 min-w-0">
            <QrCode className="w-5 h-5 text-indigo-600 shrink-0" />
            <div className="min-w-0">
              <h2 className="text-base font-bold text-slate-900 truncate">Digital Event Ticket</h2>
              <p className="text-[11px] font-mono text-slate-500">{ticketReference}</p>
            </div>
          </div>
          <button
            type="button"
            data-testid="close-ticket-modal-btn"
            onClick={onClose}
            aria-label="Close digital ticket"
            className="p-1.5 rounded-lg text-slate-400 hover:text-slate-700 hover:bg-slate-100 cursor-pointer"
          >
            <X className="w-5 h-5" />
          </button>
        </div>

        <div className="p-5 overflow-y-auto space-y-4 text-xs">
          {loading ? (
            <div data-testid="ticket-modal-loading" className="py-10 flex items-center justify-center gap-2 text-slate-500">
              <RefreshCw className="w-4 h-4 animate-spin text-indigo-600" />
              <span>Loading digital ticket &amp; QR pass...</span>
            </div>
          ) : error ? (
            <div
              data-testid="ticket-modal-error"
              role="alert"
              className="p-4 rounded-xl border border-rose-200 bg-rose-50 text-rose-800 space-y-2"
            >
              <div className="flex items-center gap-2 font-semibold">
                <AlertTriangle className="w-4 h-4 text-rose-600 shrink-0" />
                <span>{error}</span>
              </div>
              <button
                type="button"
                onClick={() => setReloadNonce((n) => n + 1)}
                className="px-3 py-1 rounded bg-white border border-rose-200 text-rose-700 font-semibold hover:bg-rose-100 cursor-pointer"
              >
                Retry
              </button>
            </div>
          ) : ticket ? (
            <>
              <div className="p-4 rounded-xl border border-slate-200 bg-slate-50 space-y-2">
                <div className="flex flex-wrap items-center justify-between gap-2">
                  <span
                    className={`px-2 py-0.5 text-[10px] font-bold rounded-full border ${
                      CATEGORY_BADGE_STYLES[ticket.eventCategory]
                    }`}
                  >
                    {CATEGORY_LABELS[ticket.eventCategory]}
                  </span>
                  <span
                    data-testid="ticket-modal-status-badge"
                    className={`px-2.5 py-0.5 text-[11px] font-bold rounded-full border ${
                      TICKET_STATUS_STYLES[ticket.status]
                    }`}
                  >
                    {TICKET_STATUS_LABELS[ticket.status]}
                  </span>
                </div>

                <h3 className="text-base font-extrabold text-slate-900">{ticket.eventTitle}</h3>
                {ticket.organizingUnit && (
                  <p className="text-[11px] text-slate-600 font-medium">Hosted by {ticket.organizingUnit}</p>
                )}

                <div className="grid grid-cols-1 sm:grid-cols-2 gap-2 pt-2 border-t border-slate-200 text-[11px] text-slate-600">
                  <div>
                    <span className="text-slate-400 block">Ticket Reference</span>
                    <span data-testid="ticket-modal-reference" className="font-mono font-bold text-slate-900">
                      {ticket.ticketReference}
                    </span>
                  </div>
                  <div>
                    <span className="text-slate-400 block">Issued At</span>
                    <span className="font-medium text-slate-800">{formatUtcTimestamp(ticket.issuedAtUtc)}</span>
                  </div>
                </div>
              </div>

              {ticket.status === 'Revoked' ? (
                <div
                  data-testid="ticket-modal-revoked-notice"
                  role="alert"
                  className="p-5 rounded-xl border border-rose-200 bg-rose-50 text-rose-900 text-center space-y-2"
                >
                  <XCircle className="w-8 h-8 text-rose-600 mx-auto" />
                  <h4 className="text-sm font-bold">This Digital Ticket Has Been Revoked</h4>
                  <p className="text-xs text-rose-700">
                    {ticket.revocationReason ?? 'The underlying event registration was cancelled.'}
                  </p>
                  {ticket.revokedAtUtc && (
                    <p className="text-[11px] text-rose-600">
                      Revoked at: {formatUtcTimestamp(ticket.revokedAtUtc)}
                    </p>
                  )}
                </div>
              ) : (
                <div
                  data-testid="ticket-modal-qr-container"
                  className="p-5 rounded-xl border border-emerald-200 bg-white flex flex-col items-center text-center space-y-3"
                >
                  {ticket.qrCodeDataUrl ? (
                    <img
                      data-testid="ticket-modal-qr-image"
                      src={ticket.qrCodeDataUrl}
                      alt={`Digital ticket QR code for ${ticket.ticketReference}`}
                      className="w-52 h-52 rounded-lg border border-slate-200 p-2 bg-white"
                    />
                  ) : (
                    <p className="text-slate-500">QR image unavailable.</p>
                  )}
                  <div className="space-y-1">
                    <p className="inline-flex items-center gap-1.5 text-emerald-800 font-semibold text-xs">
                      <ShieldCheck className="w-4 h-4 text-emerald-600" />
                      Protected QR Pass (General Admission)
                    </p>
                    <p className="text-[11px] text-slate-500 max-w-sm">
                      Your QR pass is cryptographically protected and contains no personal contact information. Attendance check-in scanning will be introduced in a future phase.
                    </p>
                  </div>
                </div>
              )}

              {ticket.sessions.length > 0 && (
                <div className="space-y-2">
                  <h4 className="text-xs font-bold text-slate-800 flex items-center gap-1.5">
                    <Calendar className="w-3.5 h-3.5 text-indigo-600" />
                    Scheduled Sessions ({ticket.sessions.length})
                  </h4>
                  <div className="space-y-2">
                    {ticket.sessions.map((s) => (
                      <div key={s.sessionId} className="p-2.5 rounded-lg border border-slate-200 bg-slate-50/70 space-y-1">
                        <div className="flex flex-wrap items-center justify-between gap-2">
                          <span className="font-bold text-slate-900">{s.title}</span>
                          <span className="text-[11px] text-indigo-800 font-medium">
                            {formatUtcRange(s.startUtc, s.endUtc)}
                          </span>
                        </div>
                        <div className="flex items-center gap-1 text-[11px] text-slate-600">
                          <MapPin className="w-3 h-3 text-slate-400" />
                          <span>
                            {s.venueName} ({s.venueCode})
                            {s.buildingName ? ` — ${s.buildingName}` : ''}
                          </span>
                        </div>
                      </div>
                    ))}
                  </div>
                </div>
              )}
            </>
          ) : null}
        </div>
      </div>
    </div>
  );
};
