import React, { useState } from 'react';
import { Calendar, Layers, Ticket } from 'lucide-react';
import { useAuth } from '../auth/useAuth';
import { PublicEventsCalendar } from './PublicEventsCalendar';
import { EventManagementPanel } from './EventManagementPanel';
import { MyRegistrationsPanel } from './MyRegistrationsPanel';

interface EventsScreenProps {
  preselectedReservationId?: string | null;
  onClearPreselectedReservation?: () => void;
  onNavigateToLogin?: () => void;
}

export const EventsScreen: React.FC<EventsScreenProps> = ({
  preselectedReservationId,
  onClearPreselectedReservation,
  onNavigateToLogin,
}) => {
  const { user, isAuthenticated } = useAuth();
  const isUniAdminMfa = Boolean(user?.roles?.includes('UniversityAdmin') && user?.mfaCompleted);
  const canManageEvents = Boolean(
    isAuthenticated && (user?.roles?.includes('EventCoordinator') || isUniAdminMfa)
  );

  const [subTab, setSubTab] = useState<'public' | 'my-registrations' | 'manage'>(() =>
    preselectedReservationId && canManageEvents ? 'manage' : 'public'
  );
  const [catalogRefreshKey, setCatalogRefreshKey] = useState<number>(0);

  const activeSubTab =
    subTab === 'manage' && canManageEvents
      ? 'manage'
      : subTab === 'my-registrations' && isAuthenticated
      ? 'my-registrations'
      : 'public';

  return (
    <div className="space-y-6">
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3">
        <div>
          <h1 className="text-xl sm:text-2xl font-extrabold text-slate-900 tracking-tight">
            Campus Events &amp; Registration
          </h1>
          <p className="text-xs sm:text-sm text-slate-600 mt-0.5">
            Browse published campus events, register or reserve places, view your digital QR tickets, or manage coordinator events.
          </p>
        </div>

        <div className="inline-flex flex-wrap bg-slate-100 p-1 rounded-xl border border-slate-200 self-start sm:self-auto gap-0.5">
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

          {isAuthenticated && (
            <button
              type="button"
              data-testid="events-subtab-my-registrations"
              onClick={() => setSubTab('my-registrations')}
              className={`px-3.5 py-1.5 text-xs font-semibold rounded-lg flex items-center gap-1.5 transition cursor-pointer ${
                activeSubTab === 'my-registrations'
                  ? 'bg-white text-indigo-700 shadow-xs'
                  : 'text-slate-600 hover:text-slate-900'
              }`}
            >
              <Ticket className="w-3.5 h-3.5" />
              <span>My Registrations &amp; Tickets</span>
            </button>
          )}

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
      ) : activeSubTab === 'my-registrations' && isAuthenticated ? (
        <MyRegistrationsPanel
          onRegistrationsChanged={() => setCatalogRefreshKey((k) => k + 1)}
          onBrowsePublicEvents={() => setSubTab('public')}
        />
      ) : (
        <PublicEventsCalendar
          key={catalogRefreshKey}
          onSignInRequested={onNavigateToLogin}
        />
      )}
    </div>
  );
};
