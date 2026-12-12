import React, { useState } from 'react';
import { Calendar, Layers } from 'lucide-react';
import { useAuth } from '../auth/useAuth';
import { PublicEventsCalendar } from './PublicEventsCalendar';
import { EventManagementPanel } from './EventManagementPanel';

interface EventsScreenProps {
  preselectedReservationId?: string | null;
  onClearPreselectedReservation?: () => void;
}

export const EventsScreen: React.FC<EventsScreenProps> = ({
  preselectedReservationId,
  onClearPreselectedReservation,
}) => {
  const { user, isAuthenticated } = useAuth();
  const isUniAdminMfa = Boolean(user?.roles?.includes('UniversityAdmin') && user?.mfaCompleted);
  const canManageEvents = Boolean(
    isAuthenticated && (user?.roles?.includes('EventCoordinator') || isUniAdminMfa)
  );

  const [subTab, setSubTab] = useState<'public' | 'manage'>(() =>
    preselectedReservationId && canManageEvents ? 'manage' : 'public'
  );
  const [catalogRefreshKey, setCatalogRefreshKey] = useState<number>(0);

  const activeSubTab = subTab === 'manage' && canManageEvents ? 'manage' : 'public';

  return (
    <div className="space-y-6">
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
        <div>
          <h1 className="text-xl sm:text-2xl font-extrabold text-slate-900 tracking-tight">
            Campus Events &amp; Publication
          </h1>
          <p className="text-xs sm:text-sm text-slate-600 mt-0.5">
            Browse published campus events and calendar sessions, or create and publish coordinator events from confirmed reservations.
          </p>
        </div>

        <div className="inline-flex bg-slate-100 p-1 rounded-xl border border-slate-200 self-start sm:self-auto">
          <button
            type="button"
            data-testid="events-subtab-public"
            onClick={() => setSubTab('public')}
            className={`px-3.5 py-1.5 text-xs font-semibold rounded-lg flex items-center gap-1.5 transition cursor-pointer ${
              activeSubTab === 'public'
                ? 'bg-white text-indigo-700 shadow-xs'
                : 'text-slate-600 hover:text-slate-900'
            }`}
          >
            <Calendar className="w-3.5 h-3.5" />
            <span>Public Catalog &amp; Calendar</span>
          </button>

          {canManageEvents && (
            <button
              type="button"
              data-testid="events-subtab-manage"
              onClick={() => setSubTab('manage')}
              className={`px-3.5 py-1.5 text-xs font-semibold rounded-lg flex items-center gap-1.5 transition cursor-pointer ${
                activeSubTab === 'manage'
                  ? 'bg-white text-indigo-700 shadow-xs'
                  : 'text-slate-600 hover:text-slate-900'
              }`}
            >
              <Layers className="w-3.5 h-3.5" />
              <span>Manage My Events</span>
            </button>
          )}
        </div>
      </div>

      {activeSubTab === 'manage' && canManageEvents ? (
        <EventManagementPanel
          preselectedReservationId={preselectedReservationId}
          onClearPreselectedReservation={onClearPreselectedReservation}
          onEventsChanged={() => setCatalogRefreshKey((k) => k + 1)}
        />
      ) : (
        <PublicEventsCalendar key={catalogRefreshKey} />
      )}
    </div>
  );
};
