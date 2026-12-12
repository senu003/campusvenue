import React, { useEffect, useState } from 'react';
import { AlertTriangle, RefreshCw, Search, Users } from 'lucide-react';
import { fetchEventAttendees } from './api';
import type { EventAttendeesResponse, RegistrationStatus } from './types';
import {
  ADMISSION_MODE_LABELS,
  REGISTRATION_STATUS_LABELS,
  REGISTRATION_STATUS_STYLES,
  TICKET_STATUS_LABELS,
  TICKET_STATUS_STYLES,
  formatUtcTimestamp,
} from './eventUtils';

interface EventAttendeesPanelProps {
  eventId: string;
}

export const EventAttendeesPanel: React.FC<EventAttendeesPanelProps> = ({ eventId }) => {
  const [data, setData] = useState<EventAttendeesResponse | null>(null);
  const [loading, setLoading] = useState<boolean>(true);
  const [error, setError] = useState<string | null>(null);

  const [statusFilter, setStatusFilter] = useState<'' | RegistrationStatus>('');
  const [searchInput, setSearchInput] = useState<string>('');
  const [appliedSearch, setAppliedSearch] = useState<string>('');
  const [page, setPage] = useState<number>(1);
  const [reloadNonce, setReloadNonce] = useState<number>(0);

  useEffect(() => {
    let ignore = false;
    async function load() {
      setLoading(true);
      setError(null);
      try {
        const res = await fetchEventAttendees(eventId, {
          status: statusFilter || undefined,
          search: appliedSearch || undefined,
          page,
          pageSize: 15,
        });
        if (!ignore) {
          setData(res);
        }
      } catch (err: unknown) {
        if (!ignore) {
          setError(err instanceof Error ? err.message : 'Failed to load attendee list.');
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
  }, [eventId, statusFilter, appliedSearch, page, reloadNonce]);

  const handleSearch = (e: React.FormEvent) => {
    e.preventDefault();
    setPage(1);
    setAppliedSearch(searchInput.trim());
  };

  if (loading && !data) {
    return (
      <div
        data-testid={`event-attendees-loading-${eventId}`}
        className="p-6 rounded-xl border border-slate-200 bg-slate-50/70 text-xs text-slate-500 flex items-center justify-center gap-2"
      >
        <RefreshCw className="w-4 h-4 animate-spin text-indigo-600" />
        <span>Loading registration summary and attendee roster...</span>
      </div>
    );
  }

  if (error) {
    return (
      <div
        data-testid={`event-attendees-error-${eventId}`}
        role="alert"
        className="p-4 rounded-xl border border-rose-200 bg-rose-50 text-xs text-rose-800 flex items-center justify-between gap-2"
      >
        <div className="flex items-center gap-2">
          <AlertTriangle className="w-4 h-4 text-rose-600 shrink-0" />
          <span>{error}</span>
        </div>
        <button
          type="button"
          onClick={() => setReloadNonce((n) => n + 1)}
          className="px-3 py-1 rounded bg-white border border-rose-200 text-rose-700 font-semibold cursor-pointer"
        >
          Retry
        </button>
      </div>
    );
  }

  if (!data) return null;

  const { summary } = data;

  return (
    <div
      data-testid={`event-attendees-panel-${eventId}`}
      className="p-4 rounded-xl border border-slate-200 bg-slate-50/70 space-y-4 text-xs"
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div>
          <h5 className="font-bold text-slate-900 flex items-center gap-1.5">
            <Users className="w-4 h-4 text-indigo-600" />
            Registration Summary &amp; Attendee Roster
          </h5>
          <p className="text-[11px] text-slate-500">
            Admission Mode: <strong>{ADMISSION_MODE_LABELS[summary.admissionMode]}</strong>
            {summary.maxRegistrationCapacity !== null && (
              <> &bull; Capacity: <strong>{summary.activeRegistrationCount} / {summary.maxRegistrationCapacity}</strong> ({summary.remainingCapacity ?? 0} remaining)</>
            )}
          </p>
        </div>

        <button
          type="button"
          onClick={() => setReloadNonce((n) => n + 1)}
          className="px-2.5 py-1 rounded border border-slate-300 bg-white text-slate-700 hover:bg-slate-50 flex items-center gap-1 cursor-pointer"
        >
          <RefreshCw className={`w-3 h-3 ${loading ? 'animate-spin' : ''}`} />
          <span>Refresh</span>
        </button>
      </div>

      {/* Summary metrics */}
      <div className="grid grid-cols-2 sm:grid-cols-5 gap-2">
        <div className="p-2.5 rounded-lg border border-slate-200 bg-white">
          <span className="text-[10px] text-slate-500 block">Active</span>
          <span data-testid={`summary-active-${eventId}`} className="text-sm font-extrabold text-slate-900">
            {summary.activeRegistrationCount}
          </span>
        </div>
        <div className="p-2.5 rounded-lg border border-slate-200 bg-white">
          <span className="text-[10px] text-slate-500 block">Confirmed</span>
          <span className="text-sm font-extrabold text-emerald-700">{summary.confirmedCount}</span>
        </div>
        <div className="p-2.5 rounded-lg border border-slate-200 bg-white">
          <span className="text-[10px] text-slate-500 block">Awaiting Seat</span>
          <span className="text-sm font-extrabold text-amber-700">{summary.awaitingSeatSelectionCount}</span>
        </div>
        <div className="p-2.5 rounded-lg border border-slate-200 bg-white">
          <span className="text-[10px] text-slate-500 block">Cancelled</span>
          <span className="text-sm font-extrabold text-rose-700">{summary.cancelledCount}</span>
        </div>
        <div className="p-2.5 rounded-lg border border-slate-200 bg-white">
          <span className="text-[10px] text-slate-500 block">Valid Tickets</span>
          <span className="text-sm font-extrabold text-indigo-700">{summary.validTicketsCount}</span>
        </div>
      </div>

      {/* Filters */}
      <form onSubmit={handleSearch} className="flex flex-wrap items-center gap-2">
        <div className="relative flex-1 min-w-44">
          <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2.5 top-2" />
          <input
            type="text"
            data-testid={`attendee-search-${eventId}`}
            value={searchInput}
            onChange={(e) => setSearchInput(e.target.value)}
            placeholder="Search attendee email or ticket ref..."
            className="w-full pl-8 pr-2.5 py-1.5 rounded-lg border border-slate-300 bg-white text-xs"
          />
        </div>

        <select
          data-testid={`attendee-status-filter-${eventId}`}
          value={statusFilter}
          onChange={(e) => {
            setStatusFilter(e.target.value as '' | RegistrationStatus);
            setPage(1);
          }}
          className="rounded-lg border border-slate-300 bg-white px-2.5 py-1.5 text-xs"
        >
          <option value="">All Statuses</option>
          <option value="Confirmed">Confirmed</option>
          <option value="AwaitingSeatSelection">Awaiting Seat Selection</option>
          <option value="Cancelled">Cancelled</option>
        </select>

        <button
          type="submit"
          className="px-3 py-1.5 rounded-lg bg-indigo-600 text-white font-semibold cursor-pointer"
        >
          Filter
        </button>
      </form>

      {/* Roster */}
      {data.items.length === 0 ? (
        <p data-testid={`event-attendees-empty-${eventId}`} className="py-5 text-center text-slate-500">
          {summary.admissionMode === 'Open'
            ? 'Open admission events do not collect attendee registrations.'
            : 'No attendee registrations match the current filters.'}
        </p>
      ) : (
        <div className="overflow-x-auto rounded-lg border border-slate-200 bg-white">
          <table className="w-full text-left border-collapse text-xs">
            <thead>
              <tr className="border-b border-slate-200 bg-slate-50 text-[11px] font-bold text-slate-600">
                <th className="py-2 px-3">Participant</th>
                <th className="py-2 px-3">Status</th>
                <th className="py-2 px-3">Ticket Reference</th>
                <th className="py-2 px-3">Registered (UTC)</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100">
              {data.items.map((att) => (
                <tr key={att.registrationId} data-testid={`attendee-row-${att.registrationId}`}>
                  <td className="py-2 px-3 font-medium text-slate-900">{att.participantEmail}</td>
                  <td className="py-2 px-3">
                    <span
                      className={`px-2 py-0.5 text-[10px] font-bold rounded-full border ${
                        REGISTRATION_STATUS_STYLES[att.status]
                      }`}
                    >
                      {REGISTRATION_STATUS_LABELS[att.status]}
                    </span>
                  </td>
                  <td className="py-2 px-3">
                    {att.ticketReference ? (
                      <div className="flex items-center gap-1.5">
                        <span className="font-mono text-[11px] text-slate-800">{att.ticketReference}</span>
                        {att.ticketStatus && (
                          <span
                            className={`px-1.5 py-0.5 text-[10px] font-semibold rounded border ${
                              TICKET_STATUS_STYLES[att.ticketStatus]
                            }`}
                          >
                            {TICKET_STATUS_LABELS[att.ticketStatus]}
                          </span>
                        )}
                      </div>
                    ) : (
                      <span className="text-slate-400 italic">
                        {att.status === 'AwaitingSeatSelection' ? 'Pending seat selection' : 'None'}
                      </span>
                    )}
                  </td>
                  <td className="py-2 px-3 text-[11px] text-slate-600">
                    {formatUtcTimestamp(att.registeredAtUtc)}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {data.totalPages > 1 && (
        <div className="flex items-center justify-between text-[11px] text-slate-600">
          <span>
            Page {data.page} of {data.totalPages} ({data.totalCount} total)
          </span>
          <div className="flex items-center gap-2">
            <button
              type="button"
              disabled={page <= 1}
              onClick={() => setPage((p) => Math.max(1, p - 1))}
              className="px-2.5 py-1 rounded border border-slate-300 bg-white disabled:opacity-50 cursor-pointer"
            >
              Previous
            </button>
            <button
              type="button"
              disabled={page >= data.totalPages}
              onClick={() => setPage((p) => Math.min(data.totalPages, p + 1))}
              className="px-2.5 py-1 rounded border border-slate-300 bg-white disabled:opacity-50 cursor-pointer"
            >
              Next
            </button>
          </div>
        </div>
      )}
    </div>
  );
};
