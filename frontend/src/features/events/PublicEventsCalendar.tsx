import React, { useCallback, useEffect, useMemo, useState } from 'react';
import {
  AlertTriangle,
  Calendar as CalendarIcon,
  ChevronLeft,
  ChevronRight,
  Clock,
  Filter,
  Image as ImageIcon,
  List,
  MapPin,
  RefreshCw,
  Search,
  Ticket,
} from 'lucide-react';
import {
  fetchPublicEventCalendar,
  fetchPublicEventDetail,
  fetchPublicEventFilters,
  fetchPublicEvents,
} from './api';
import { EventDetailModal } from './EventDetailModal';
import type {
  PublicCalendarSessionDto,
  PublicEventDetailDto,
  PublicEventFilterVenueDto,
  PublicEventSummaryDto,
} from './types';
import {
  ADMISSION_MODE_BADGE_STYLES,
  ADMISSION_MODE_LABELS,
  CATEGORY_BADGE_STYLES,
  CATEGORY_LABELS,
  EVENT_CATEGORIES,
  formatUtcRange,
  getEventBannerUrl,
  toUtcDateKey,
} from './eventUtils';

const WEEKDAY_LABELS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

interface PublicEventsCalendarProps {
  onSignInRequested?: () => void;
  onRegistrationChanged?: () => void;
}

export const PublicEventsCalendar: React.FC<PublicEventsCalendarProps> = ({
  onSignInRequested,
  onRegistrationChanged,
}) => {
  const [viewMode, setViewMode] = useState<'list' | 'calendar'>('list');

  // Shared filter inputs
  const [searchInput, setSearchInput] = useState<string>('');
  const [appliedSearch, setAppliedSearch] = useState<string>('');
  const [selectedCategory, setSelectedCategory] = useState<string>('');
  const [selectedVenueId, setSelectedVenueId] = useState<string>('');
  const [upcomingOnly, setUpcomingOnly] = useState<boolean>(false);

  // Filter options from server
  const [venueFilters, setVenueFilters] = useState<PublicEventFilterVenueDto[]>([]);

  // Public list state
  const [page, setPage] = useState<number>(1);
  const [totalCount, setTotalCount] = useState<number>(0);
  const [totalPages, setTotalPages] = useState<number>(0);
  const [events, setEvents] = useState<PublicEventSummaryDto[]>([]);
  const [loadingList, setLoadingList] = useState<boolean>(true);
  const [listError, setListError] = useState<string | null>(null);

  // Calendar state (UTC month cursor)
  const [monthCursor, setMonthCursor] = useState<{ year: number; month: number }>(() => {
    const now = new Date();
    return { year: now.getUTCFullYear(), month: now.getUTCMonth() };
  });
  const [calendarSessions, setCalendarSessions] = useState<PublicCalendarSessionDto[]>([]);
  const [loadingCalendar, setLoadingCalendar] = useState<boolean>(false);
  const [calendarError, setCalendarError] = useState<string | null>(null);
  const [selectedDateKey, setSelectedDateKey] = useState<string | null>(null);

  // Detail modal state
  const [activeEventId, setActiveEventId] = useState<string | null>(null);
  const [detailEvent, setDetailEvent] = useState<PublicEventDetailDto | null>(null);
  const [loadingDetail, setLoadingDetail] = useState<boolean>(false);
  const [detailError, setDetailError] = useState<string | null>(null);

  const loadList = useCallback(async () => {
    setLoadingList(true);
    setListError(null);
    try {
      const res = await fetchPublicEvents({
        search: appliedSearch || undefined,
        category: selectedCategory || undefined,
        venueId: selectedVenueId || undefined,
        upcomingOnly,
        page,
        pageSize: 9,
      });
      setEvents(res.items);
      setTotalCount(res.totalCount);
      setTotalPages(res.totalPages);
    } catch (err: unknown) {
      setListError(err instanceof Error ? err.message : 'Failed to load public events.');
    } finally {
      setLoadingList(false);
    }
  }, [appliedSearch, selectedCategory, selectedVenueId, upcomingOnly, page]);

  const loadCalendar = useCallback(async () => {
    setLoadingCalendar(true);
    setCalendarError(null);
    try {
      const from = new Date(Date.UTC(monthCursor.year, monthCursor.month, 1, 0, 0, 0));
      const to = new Date(Date.UTC(monthCursor.year, monthCursor.month + 1, 1, 0, 0, 0));
      const res = await fetchPublicEventCalendar({
        fromUtc: from.toISOString(),
        toUtc: to.toISOString(),
        category: selectedCategory || undefined,
        venueId: selectedVenueId || undefined,
        search: appliedSearch || undefined,
      });
      setCalendarSessions(res.sessions);
    } catch (err: unknown) {
      setCalendarError(err instanceof Error ? err.message : 'Failed to load campus calendar.');
    } finally {
      setLoadingCalendar(false);
    }
  }, [monthCursor, selectedCategory, selectedVenueId, appliedSearch]);

  useEffect(() => {
    let ignore = false;
    async function fetchInitialFilters() {
      try {
        const filters = await fetchPublicEventFilters();
        if (!ignore) {
          setVenueFilters(filters.venues);
        }
      } catch {
        // Non-blocking: category list has static fallback
      }
    }
    void fetchInitialFilters();
    return () => {
      ignore = true;
    };
  }, []);

  useEffect(() => {
    let ignore = false;

    async function syncPublicView() {
      if (viewMode === 'list') {
        try {
          const res = await fetchPublicEvents({
            search: appliedSearch || undefined,
            category: selectedCategory || undefined,
            venueId: selectedVenueId || undefined,
            upcomingOnly,
            page,
            pageSize: 9,
          });
          if (!ignore) {
            setEvents(res.items);
            setTotalCount(res.totalCount);
            setTotalPages(res.totalPages);
            setListError(null);
            setLoadingList(false);
          }
        } catch (err: unknown) {
          if (!ignore) {
            setListError(err instanceof Error ? err.message : 'Failed to load public events.');
            setLoadingList(false);
          }
        }
      } else {
        try {
          const from = new Date(Date.UTC(monthCursor.year, monthCursor.month, 1, 0, 0, 0));
          const to = new Date(Date.UTC(monthCursor.year, monthCursor.month + 1, 1, 0, 0, 0));
          const res = await fetchPublicEventCalendar({
            fromUtc: from.toISOString(),
            toUtc: to.toISOString(),
            category: selectedCategory || undefined,
            venueId: selectedVenueId || undefined,
            search: appliedSearch || undefined,
          });
          if (!ignore) {
            setCalendarSessions(res.sessions);
            setCalendarError(null);
            setLoadingCalendar(false);
          }
        } catch (err: unknown) {
          if (!ignore) {
            setCalendarError(err instanceof Error ? err.message : 'Failed to load campus calendar.');
            setLoadingCalendar(false);
          }
        }
      }
    }

    void syncPublicView();
    return () => {
      ignore = true;
    };
  }, [viewMode, appliedSearch, selectedCategory, selectedVenueId, upcomingOnly, page, monthCursor]);

  const openEventDetail = async (eventId: string) => {
    setActiveEventId(eventId);
    setDetailEvent(null);
    setLoadingDetail(true);
    setDetailError(null);
    try {
      const detail = await fetchPublicEventDetail(eventId);
      setDetailEvent(detail);
    } catch (err: unknown) {
      setDetailError(err instanceof Error ? err.message : 'Failed to load event details.');
    } finally {
      setLoadingDetail(false);
    }
  };

  const handleSearchSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    setPage(1);
    setAppliedSearch(searchInput.trim());
  };

  const handleResetFilters = () => {
    setSearchInput('');
    setAppliedSearch('');
    setSelectedCategory('');
    setSelectedVenueId('');
    setUpcomingOnly(false);
    setPage(1);
  };

  // Build UTC calendar grid cells for monthCursor
  const monthGrid = useMemo(() => {
    const firstDay = new Date(Date.UTC(monthCursor.year, monthCursor.month, 1));
    const daysInMonth = new Date(Date.UTC(monthCursor.year, monthCursor.month + 1, 0)).getUTCDate();
    const startWeekday = firstDay.getUTCDay();

    const sessionsByDay = new Map<string, PublicCalendarSessionDto[]>();
    for (const session of calendarSessions) {
      const key = toUtcDateKey(new Date(session.startUtc));
      const existing = sessionsByDay.get(key) ?? [];
      existing.push(session);
      sessionsByDay.set(key, existing);
    }

    const cells: Array<{
      dateKey: string | null;
      dayNumber: number | null;
      sessions: PublicCalendarSessionDto[];
    }> = [];

    for (let i = 0; i < startWeekday; i++) {
      cells.push({ dateKey: null, dayNumber: null, sessions: [] });
    }

    for (let day = 1; day <= daysInMonth; day++) {
      const cellDate = new Date(Date.UTC(monthCursor.year, monthCursor.month, day));
      const key = toUtcDateKey(cellDate);
      cells.push({
        dateKey: key,
        dayNumber: day,
        sessions: sessionsByDay.get(key) ?? [],
      });
    }

    return cells;
  }, [monthCursor, calendarSessions]);

  const monthHeading = useMemo(() => {
    return new Intl.DateTimeFormat('en-US', {
      month: 'long',
      year: 'numeric',
      timeZone: 'UTC',
    }).format(new Date(Date.UTC(monthCursor.year, monthCursor.month, 1)));
  }, [monthCursor]);

  const selectedDaySessions = useMemo(() => {
    if (!selectedDateKey) return calendarSessions;
    return calendarSessions.filter((s) => toUtcDateKey(new Date(s.startUtc)) === selectedDateKey);
  }, [calendarSessions, selectedDateKey]);

  const shiftMonth = (delta: number) => {
    setSelectedDateKey(null);
    setMonthCursor((prev) => {
      const next = new Date(Date.UTC(prev.year, prev.month + delta, 1));
      return { year: next.getUTCFullYear(), month: next.getUTCMonth() };
    });
  };

  return (
    <div className="space-y-5">
      {/* Header & View Mode Toggle */}
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 bg-white border border-slate-200 rounded-xl p-4 shadow-xs">
        <div>
          <h2 className="text-base font-bold text-slate-900">Public Campus Events & Calendar</h2>
          <p className="text-xs text-slate-500 mt-0.5">
            Discover published academic conferences, workshops, seminars, and cultural events across campus venues.
          </p>
        </div>

        <div className="inline-flex items-center bg-slate-100 p-1 rounded-lg border border-slate-200 self-start sm:self-auto">
          <button
            type="button"
            data-testid="view-mode-list"
            onClick={() => setViewMode('list')}
            className={`px-3 py-1.5 text-xs font-semibold rounded-md flex items-center gap-1.5 transition cursor-pointer ${
              viewMode === 'list'
                ? 'bg-white text-indigo-700 shadow-xs'
                : 'text-slate-600 hover:text-slate-900'
            }`}
          >
            <List className="w-3.5 h-3.5" />
            <span>Event Listing</span>
          </button>
          <button
            type="button"
            data-testid="view-mode-calendar"
            onClick={() => setViewMode('calendar')}
            className={`px-3 py-1.5 text-xs font-semibold rounded-md flex items-center gap-1.5 transition cursor-pointer ${
              viewMode === 'calendar'
                ? 'bg-white text-indigo-700 shadow-xs'
                : 'text-slate-600 hover:text-slate-900'
            }`}
          >
            <CalendarIcon className="w-3.5 h-3.5" />
            <span>Campus Calendar</span>
          </button>
        </div>
      </div>

      {/* Filters Bar */}
      <form
        onSubmit={handleSearchSubmit}
        className="bg-white border border-slate-200 rounded-xl p-4 shadow-xs grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-5 gap-3 items-end text-xs"
      >
        <div className="lg:col-span-2">
          <label htmlFor="public-events-search" className="block font-medium text-slate-700 mb-1">
            Search Events or Venues
          </label>
          <div className="relative">
            <Search className="w-3.5 h-3.5 text-slate-400 absolute left-2.5 top-2.5" />
            <input
              id="public-events-search"
              data-testid="public-events-search"
              type="text"
              value={searchInput}
              onChange={(e) => setSearchInput(e.target.value)}
              placeholder="Title, organizer, session, or venue..."
              className="w-full pl-8 pr-3 py-1.5 rounded-lg border border-slate-300 text-xs focus:ring-indigo-500 focus:border-indigo-500"
            />
          </div>
        </div>

        <div>
          <label htmlFor="public-events-category" className="block font-medium text-slate-700 mb-1">
            Category
          </label>
          <select
            id="public-events-category"
            data-testid="public-events-category-filter"
            value={selectedCategory}
            onChange={(e) => {
              setSelectedCategory(e.target.value);
              setPage(1);
            }}
            className="w-full py-1.5 px-2.5 rounded-lg border border-slate-300 text-xs bg-white"
          >
            <option value="">All Categories</option>
            {EVENT_CATEGORIES.map((cat) => (
              <option key={cat} value={cat}>
                {CATEGORY_LABELS[cat]}
              </option>
            ))}
          </select>
        </div>

        <div>
          <label htmlFor="public-events-venue" className="block font-medium text-slate-700 mb-1">
            Venue
          </label>
          <select
            id="public-events-venue"
            data-testid="public-events-venue-filter"
            value={selectedVenueId}
            onChange={(e) => {
              setSelectedVenueId(e.target.value);
              setPage(1);
            }}
            className="w-full py-1.5 px-2.5 rounded-lg border border-slate-300 text-xs bg-white"
          >
            <option value="">All Venues</option>
            {venueFilters.map((v) => (
              <option key={v.venueId} value={v.venueId}>
                {v.venueName} ({v.venueCode})
              </option>
            ))}
          </select>
        </div>

        <div className="flex items-center gap-2">
          <button
            type="submit"
            data-testid="public-events-search-btn"
            className="flex-1 px-3 py-1.5 bg-indigo-600 hover:bg-indigo-700 text-white rounded-lg font-semibold flex items-center justify-center gap-1.5 cursor-pointer"
          >
            <Filter className="w-3.5 h-3.5" />
            <span>Apply</span>
          </button>
          {(appliedSearch || selectedCategory || selectedVenueId || upcomingOnly) && (
            <button
              type="button"
              onClick={handleResetFilters}
              className="px-2.5 py-1.5 border border-slate-300 rounded-lg text-slate-600 hover:bg-slate-50 cursor-pointer"
            >
              Reset
            </button>
          )}
        </div>

        {viewMode === 'list' && (
          <div className="sm:col-span-2 lg:col-span-5 flex items-center justify-between pt-1 border-t border-slate-100">
            <label className="inline-flex items-center gap-2 text-xs text-slate-700 cursor-pointer">
              <input
                type="checkbox"
                data-testid="public-events-upcoming-toggle"
                checked={upcomingOnly}
                onChange={(e) => {
                  setUpcomingOnly(e.target.checked);
                  setPage(1);
                }}
                className="rounded border-slate-300 text-indigo-600 focus:ring-indigo-500"
              />
              <span>Show upcoming events only</span>
            </label>
            <span className="text-[11px] text-slate-500">
              {totalCount} published {totalCount === 1 ? 'event' : 'events'}
            </span>
          </div>
        )}
      </form>

      {/* =================================================================== */}
      {/* LIST VIEW                                                           */}
      {/* =================================================================== */}
      {viewMode === 'list' && (
        <div className="space-y-4">
          {loadingList ? (
            <div
              data-testid="public-events-loading"
              className="bg-white border border-slate-200 rounded-xl p-10 text-center text-xs text-slate-500 flex items-center justify-center gap-2"
            >
              <RefreshCw className="w-4 h-4 animate-spin text-indigo-600" />
              <span>Loading published campus events...</span>
            </div>
          ) : listError ? (
            <div
              data-testid="public-events-error"
              role="alert"
              className="p-4 rounded-xl border border-rose-200 bg-rose-50 text-xs text-rose-800 flex items-center justify-between gap-3"
            >
              <div className="flex items-center gap-2">
                <AlertTriangle className="w-4 h-4 text-rose-600 shrink-0" />
                <span>{listError}</span>
              </div>
              <button
                type="button"
                onClick={loadList}
                className="px-3 py-1 rounded bg-white border border-rose-200 text-rose-700 font-semibold hover:bg-rose-100 cursor-pointer"
              >
                Retry
              </button>
            </div>
          ) : events.length === 0 ? (
            <div
              data-testid="public-events-empty"
              className="bg-white border border-slate-200 rounded-xl p-12 text-center text-xs text-slate-500 space-y-2"
            >
              <CalendarIcon className="w-8 h-8 text-slate-300 mx-auto" />
              <p className="font-semibold text-slate-700">No published events match your criteria.</p>
              <p>Try clearing filters or switching to the monthly Campus Calendar view.</p>
            </div>
          ) : (
            <>
              <div className="grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4">
                {events.map((ev) => (
                  <article
                    key={ev.id}
                    data-testid={`public-event-card-${ev.id}`}
                    className="bg-white border border-slate-200 rounded-xl overflow-hidden shadow-xs hover:shadow-md transition flex flex-col"
                  >
                    {ev.hasBanner && ev.banner ? (
                      <div className="h-40 bg-slate-900 overflow-hidden">
                        <img
                          src={getEventBannerUrl(ev.banner)}
                          alt={ev.banner.altText?.trim() || `${ev.title} banner`}
                          className="w-full h-full object-cover"
                        />
                      </div>
                    ) : (
                      <div className="h-24 bg-gradient-to-r from-indigo-50 to-sky-50 border-b border-slate-100 flex items-center justify-center text-indigo-300">
                        <ImageIcon className="w-7 h-7" />
                      </div>
                    )}

                    <div className="p-4 flex-1 flex flex-col justify-between space-y-3 text-xs">
                      <div className="space-y-2">
                        <div className="flex flex-wrap items-center justify-between gap-2">
                          <div className="flex flex-wrap items-center gap-1.5">
                            <span
                              className={`px-2 py-0.5 text-[10px] font-bold rounded-full border ${
                                CATEGORY_BADGE_STYLES[ev.category]
                              }`}
                            >
                              {CATEGORY_LABELS[ev.category]}
                            </span>
                            <span
                              data-testid={`public-event-admission-${ev.id}`}
                              className={`px-2 py-0.5 text-[10px] font-semibold rounded-full border ${
                                ADMISSION_MODE_BADGE_STYLES[ev.admissionMode]
                              }`}
                            >
                              {ADMISSION_MODE_LABELS[ev.admissionMode]}
                            </span>
                          </div>
                          <span className="text-[11px] font-semibold text-indigo-700">
                            {ev.sessionCount} {ev.sessionCount === 1 ? 'session' : 'sessions'}
                          </span>
                        </div>

                        <h3 className="text-sm font-bold text-slate-900 line-clamp-2">{ev.title}</h3>

                        {ev.organizingUnit && (
                          <p className="text-[11px] font-medium text-slate-500">{ev.organizingUnit}</p>
                        )}

                        {ev.description && (
                          <p className="text-slate-600 line-clamp-2">{ev.description}</p>
                        )}
                      </div>

                      <div className="space-y-2 pt-2 border-t border-slate-100">
                        <div className="flex items-center gap-1.5 text-[11px] text-slate-700 font-medium">
                          <Clock className="w-3.5 h-3.5 text-indigo-500 shrink-0" />
                          <span className="truncate">
                            {formatUtcRange(ev.firstSessionStartUtc, ev.lastSessionEndUtc)}
                          </span>
                        </div>

                        {ev.venueNames.length > 0 && (
                          <div className="flex items-center gap-1.5 text-[11px] text-slate-600">
                            <MapPin className="w-3.5 h-3.5 text-slate-400 shrink-0" />
                            <span className="truncate">{ev.venueNames.join(', ')}</span>
                          </div>
                        )}

                        <div
                          data-testid={`public-event-capacity-${ev.id}`}
                          className="flex items-center gap-1.5 text-[11px] text-slate-600"
                        >
                          <Ticket className="w-3.5 h-3.5 text-slate-400 shrink-0" />
                          {ev.admissionMode === 'Open' ? (
                            <span>No registration required</span>
                          ) : (
                            <span>
                              {ev.activeRegistrationCount}/{ev.maxRegistrationCapacity ?? 0} registered
                              {' '}&bull;{' '}
                              {ev.remainingCapacity === 0
                                ? 'Full'
                                : `${ev.remainingCapacity ?? 0} spots left`}
                            </span>
                          )}
                        </div>

                        <button
                          type="button"
                          data-testid={`view-event-detail-${ev.id}`}
                          onClick={() => openEventDetail(ev.id)}
                          className="w-full mt-2 py-1.5 px-3 bg-indigo-50 hover:bg-indigo-100 text-indigo-800 rounded-lg font-semibold transition cursor-pointer"
                        >
                          View Schedule & Details
                        </button>
                      </div>
                    </div>
                  </article>
                ))}
              </div>

              {totalPages > 1 && (
                <div className="flex items-center justify-between bg-white border border-slate-200 rounded-xl px-4 py-2.5 text-xs">
                  <span className="text-slate-500">
                    Page {page} of {totalPages}
                  </span>
                  <div className="flex items-center gap-2">
                    <button
                      type="button"
                      disabled={page <= 1}
                      onClick={() => setPage((p) => Math.max(1, p - 1))}
                      className="px-3 py-1 rounded border border-slate-300 text-slate-700 hover:bg-slate-50 disabled:opacity-50 cursor-pointer"
                    >
                      Previous
                    </button>
                    <button
                      type="button"
                      disabled={page >= totalPages}
                      onClick={() => setPage((p) => Math.min(totalPages, p + 1))}
                      className="px-3 py-1 rounded border border-slate-300 text-slate-700 hover:bg-slate-50 disabled:opacity-50 cursor-pointer"
                    >
                      Next
                    </button>
                  </div>
                </div>
              )}
            </>
          )}
        </div>
      )}

      {/* =================================================================== */}
      {/* MONTHLY CALENDAR VIEW                                               */}
      {/* =================================================================== */}
      {viewMode === 'calendar' && (
        <div className="space-y-4">
          <div className="bg-white border border-slate-200 rounded-xl p-4 shadow-xs space-y-4">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <div className="flex items-center gap-2">
                <button
                  type="button"
                  data-testid="calendar-prev-month"
                  onClick={() => shiftMonth(-1)}
                  aria-label="Previous month"
                  className="p-1.5 rounded-lg border border-slate-200 hover:bg-slate-50 cursor-pointer"
                >
                  <ChevronLeft className="w-4 h-4" />
                </button>
                <h3 data-testid="calendar-month-heading" className="text-sm sm:text-base font-bold text-slate-900 min-w-36 text-center">
                  {monthHeading} (UTC)
                </h3>
                <button
                  type="button"
                  data-testid="calendar-next-month"
                  onClick={() => shiftMonth(1)}
                  aria-label="Next month"
                  className="p-1.5 rounded-lg border border-slate-200 hover:bg-slate-50 cursor-pointer"
                >
                  <ChevronRight className="w-4 h-4" />
                </button>
              </div>

              <button
                type="button"
                onClick={() => {
                  const now = new Date();
                  setSelectedDateKey(null);
                  setMonthCursor({ year: now.getUTCFullYear(), month: now.getUTCMonth() });
                }}
                className="px-3 py-1 text-xs font-semibold rounded-lg border border-slate-300 text-slate-700 hover:bg-slate-50 cursor-pointer"
              >
                Current Month
              </button>
            </div>

            {loadingCalendar ? (
              <div
                data-testid="public-calendar-loading"
                className="py-12 flex items-center justify-center gap-2 text-xs text-slate-500"
              >
                <RefreshCw className="w-4 h-4 animate-spin text-indigo-600" />
                <span>Loading campus event calendar...</span>
              </div>
            ) : calendarError ? (
              <div
                data-testid="public-calendar-error"
                role="alert"
                className="p-4 rounded-xl border border-rose-200 bg-rose-50 text-xs text-rose-800 flex items-center justify-between gap-2"
              >
                <span>{calendarError}</span>
                <button
                  type="button"
                  onClick={loadCalendar}
                  className="px-3 py-1 rounded bg-white border border-rose-200 font-semibold cursor-pointer"
                >
                  Retry
                </button>
              </div>
            ) : (
              <>
                <div className="grid grid-cols-7 gap-1 text-center text-[11px] font-bold text-slate-500 uppercase">
                  {WEEKDAY_LABELS.map((day) => (
                    <div key={day} className="py-1">
                      {day}
                    </div>
                  ))}
                </div>

                <div className="grid grid-cols-7 gap-1.5">
                  {monthGrid.map((cell, idx) =>
                    cell.dateKey === null ? (
                      <div key={`pad-${idx}`} className="min-h-24 rounded-lg bg-slate-50/60 border border-slate-100" />
                    ) : (
                      <div
                        key={cell.dateKey}
                        data-testid={`calendar-day-${cell.dateKey}`}
                        onClick={() =>
                          setSelectedDateKey((prev) => (prev === cell.dateKey ? null : cell.dateKey))
                        }
                        className={`min-h-24 rounded-lg border p-1.5 text-left transition cursor-pointer flex flex-col gap-1 ${
                          selectedDateKey === cell.dateKey
                            ? 'border-indigo-500 bg-indigo-50/40 ring-1 ring-indigo-500'
                            : 'border-slate-200 bg-white hover:border-indigo-300'
                        }`}
                      >
                        <div className="flex items-center justify-between">
                          <span className="text-[11px] font-bold text-slate-700">{cell.dayNumber}</span>
                          {cell.sessions.length > 0 && (
                            <span className="text-[10px] font-semibold px-1.5 rounded-full bg-indigo-100 text-indigo-800">
                              {cell.sessions.length}
                            </span>
                          )}
                        </div>
                        <div className="space-y-1 overflow-hidden">
                          {cell.sessions.slice(0, 2).map((sess) => (
                            <button
                              key={sess.sessionId}
                              type="button"
                              onClick={(e) => {
                                e.stopPropagation();
                                void openEventDetail(sess.eventId);
                              }}
                              className="w-full text-left px-1.5 py-0.5 rounded bg-indigo-50 hover:bg-indigo-100 text-indigo-900 text-[10px] font-medium truncate cursor-pointer"
                              title={`${sess.eventTitle} — ${sess.sessionTitle} (${sess.venueCode})`}
                            >
                              {new Date(sess.startUtc).toISOString().slice(11, 16)} {sess.eventTitle}
                            </button>
                          ))}
                          {cell.sessions.length > 2 && (
                            <span className="block text-[10px] text-slate-500 pl-1">
                              +{cell.sessions.length - 2} more
                            </span>
                          )}
                        </div>
                      </div>
                    )
                  )}
                </div>
              </>
            )}
          </div>

          {/* Agenda list for selected day or full month */}
          <div className="bg-white border border-slate-200 rounded-xl p-4 shadow-xs space-y-3">
            <div className="flex items-center justify-between">
              <h4 className="text-xs sm:text-sm font-bold text-slate-900">
                {selectedDateKey
                  ? `Sessions on ${selectedDateKey} (UTC)`
                  : `All Sessions in ${monthHeading} (${selectedDaySessions.length})`}
              </h4>
              {selectedDateKey && (
                <button
                  type="button"
                  onClick={() => setSelectedDateKey(null)}
                  className="text-xs font-semibold text-indigo-700 hover:underline cursor-pointer"
                >
                  Show Full Month
                </button>
              )}
            </div>

            {selectedDaySessions.length === 0 ? (
              <p data-testid="calendar-agenda-empty" className="text-xs text-slate-500 py-4 text-center">
                No published sessions scheduled in this period.
              </p>
            ) : (
              <div className="divide-y divide-slate-100">
                {selectedDaySessions.map((sess) => (
                  <div
                    key={sess.sessionId}
                    data-testid={`calendar-agenda-item-${sess.sessionId}`}
                    className="py-2.5 flex flex-col sm:flex-row sm:items-center justify-between gap-2 text-xs"
                  >
                    <div className="space-y-0.5">
                      <div className="flex items-center gap-2 flex-wrap">
                        <span className="font-bold text-slate-900">{sess.eventTitle}</span>
                        <span className="text-slate-400">/</span>
                        <span className="font-medium text-indigo-800">{sess.sessionTitle}</span>
                      </div>
                      <div className="flex flex-wrap items-center gap-3 text-[11px] text-slate-500">
                        <span>{formatUtcRange(sess.startUtc, sess.endUtc)}</span>
                        <span>
                          {sess.venueName} ({sess.venueCode})
                        </span>
                      </div>
                    </div>
                    <button
                      type="button"
                      onClick={() => openEventDetail(sess.eventId)}
                      className="px-3 py-1 bg-indigo-50 hover:bg-indigo-100 text-indigo-800 rounded-md font-semibold self-start sm:self-auto cursor-pointer"
                    >
                      Details
                    </button>
                  </div>
                ))}
              </div>
            )}
          </div>
        </div>
      )}

      {activeEventId && (
        <EventDetailModal
          event={detailEvent}
          loading={loadingDetail}
          error={detailError}
          onClose={() => {
            setActiveEventId(null);
            setDetailEvent(null);
          }}
          onRetry={() => {
            if (activeEventId) {
              void openEventDetail(activeEventId);
            }
          }}
          onSignInRequested={onSignInRequested}
          onRegistrationChanged={() => {
            void loadList();
            onRegistrationChanged?.();
          }}
        />
      )}
    </div>
  );
};
