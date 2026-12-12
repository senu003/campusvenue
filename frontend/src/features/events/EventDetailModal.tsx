import React, { useEffect } from 'react';
import { Building2, Calendar, Clock, MapPin, Users, X } from 'lucide-react';
import type { PublicEventDetailDto } from './types';
import {
  CATEGORY_BADGE_STYLES,
  CATEGORY_LABELS,
  formatUtcRange,
  getEventBannerUrl,
} from './eventUtils';

interface EventDetailModalProps {
  event: PublicEventDetailDto | null;
  loading: boolean;
  error: string | null;
  onClose: () => void;
  onRetry?: () => void;
}

export const EventDetailModal: React.FC<EventDetailModalProps> = ({
  event,
  loading,
  error,
  onClose,
  onRetry,
}) => {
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
    </div>
  );
};
