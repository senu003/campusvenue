import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, fireEvent } from '@testing-library/react';
import { EventsScreen } from './EventsScreen';
import * as eventsApi from './api';
import type {
  EligibleReservationDto,
  EventBannerDto,
  ManagedEventDto,
  PagedPublicEventsResponse,
  PublicCalendarResponse,
  PublicEventDetailDto,
} from './types';
import { useAuth } from '../auth/useAuth';
import type { AuthContextValue } from '../auth/context';

const createMockAuth = (overrides?: Partial<AuthContextValue>): AuthContextValue => ({
  user: {
    id: 'coord-user-1',
    email: 'coordinator@campus.internal',
    roles: ['EventCoordinator'],
    mfaCompleted: false,
    ...overrides?.user,
  },
  isAuthenticated: overrides?.isAuthenticated ?? true,
  isLoading: overrides?.isLoading ?? false,
  error: overrides?.error ?? null,
  pendingTwoFactor: overrides?.pendingTwoFactor ?? false,
  login: vi.fn(),
  logout: vi.fn(),
  verifyChallenge: vi.fn(),
  cancelTwoFactorChallenge: vi.fn(),
  checkSession: vi.fn(),
  clearSession: vi.fn(),
  clearError: vi.fn(),
  ...overrides,
});

vi.mock('../auth/useAuth', () => ({
  useAuth: vi.fn(() => createMockAuth()),
}));

describe('EventsScreen & Phase 6 UI Component Tests', () => {
  const sampleBanner: EventBannerDto = {
    originalFileName: 'ai-summit.png',
    contentType: 'image/png',
    sizeBytes: 245760,
    width: 1200,
    height: 630,
    altText: 'AI Summit Keynote Banner',
    contentUrl: '/api/events/evt-pub-1/banner',
    updatedAtUtc: '2026-12-12T07:00:00Z',
  };

  const samplePublicList: PagedPublicEventsResponse = {
    items: [
      {
        id: 'evt-pub-1',
        title: 'Annual AI & Robotics Symposium',
        description: 'Keynotes, live demonstrations, and student research presentations.',
        category: 'Conference',
        organizingUnit: 'Faculty of Engineering',
        status: 'Published',
        hasBanner: true,
        banner: sampleBanner,
        publishedAtUtc: '2026-12-12T07:00:00Z',
        firstSessionStartUtc: '2026-12-20T04:00:00Z',
        lastSessionEndUtc: '2026-12-20T10:00:00Z',
        sessionCount: 2,
        venueNames: ['Civil Auditorium (J.G. Hall)'],
        sessions: [
          {
            id: 'sess-1',
            eventId: 'evt-pub-1',
            title: 'Opening Keynote',
            description: 'Main hall keynote',
            startUtc: '2026-12-20T04:00:00Z',
            endUtc: '2026-12-20T06:00:00Z',
            venueId: 'venue-jg',
            venueName: 'Civil Auditorium (J.G. Hall)',
            venueCode: 'JG-HALL',
            buildingName: 'Civil Engineering Complex',
            buildingCode: 'BLD-CIVIL',
            venueCapacity: 600,
          },
          {
            id: 'sess-2',
            eventId: 'evt-pub-1',
            title: 'Robotics Showcase',
            description: null,
            startUtc: '2026-12-20T07:00:00Z',
            endUtc: '2026-12-20T10:00:00Z',
            venueId: 'venue-jg',
            venueName: 'Civil Auditorium (J.G. Hall)',
            venueCode: 'JG-HALL',
            buildingName: 'Civil Engineering Complex',
            buildingCode: 'BLD-CIVIL',
            venueCapacity: 600,
          },
        ],
      },
    ],
    page: 1,
    pageSize: 9,
    totalCount: 1,
    totalPages: 1,
  };

  const sampleDetail: PublicEventDetailDto = {
    ...samplePublicList.items[0],
    createdAtUtc: '2026-12-12T06:00:00Z',
    updatedAtUtc: '2026-12-12T07:00:00Z',
  };

  const now = new Date();
  const sampleDateUtc = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), 15, 4, 0, 0));
  const sampleEndUtc = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), 15, 6, 0, 0));

  const sampleCalendar: PublicCalendarResponse = {
    fromUtc: new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), 1)).toISOString(),
    toUtc: new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + 1, 1)).toISOString(),
    sessions: [
      {
        sessionId: 'sess-1',
        eventId: 'evt-pub-1',
        eventTitle: 'Annual AI & Robotics Symposium',
        eventCategory: 'Conference',
        organizingUnit: 'Faculty of Engineering',
        hasBanner: true,
        banner: sampleBanner,
        sessionTitle: 'Opening Keynote',
        sessionDescription: 'Main hall keynote',
        startUtc: sampleDateUtc.toISOString(),
        endUtc: sampleEndUtc.toISOString(),
        venueId: 'venue-jg',
        venueName: 'Civil Auditorium (J.G. Hall)',
        venueCode: 'JG-HALL',
        buildingName: 'Civil Engineering Complex',
        buildingCode: 'BLD-CIVIL',
        venueCapacity: 600,
      },
    ],
  };

  const sampleEligibleReservations: EligibleReservationDto[] = [
    {
      confirmedReservationId: 'res-unlinked-1',
      reservationReference: 'RES-20261220-NEW001',
      venueId: 'venue-jg',
      venueName: 'Civil Auditorium (J.G. Hall)',
      venueCode: 'JG-HALL',
      venueIsActive: true,
      venueCapacity: 600,
      buildingName: 'Civil Engineering Complex',
      buildingCode: 'BLD-CIVIL',
      coordinatorId: 'coord-user-1',
      coordinatorEmail: 'coordinator@campus.internal',
      suggestedEventTitle: 'Winter Engineering Colloquium',
      expectedAttendance: 220,
      eventStartUtc: '2026-12-21T04:00:00Z',
      eventEndUtc: '2026-12-21T10:00:00Z',
      confirmedAtUtc: '2026-12-12T05:00:00Z',
      linkedEventId: null,
      linkedEventTitle: null,
      linkedEventStatus: null,
    },
  ];

  const sampleManagedDraftEvent: ManagedEventDto = {
    id: 'evt-draft-1',
    title: 'Winter Engineering Colloquium',
    description: 'Draft colloquium program',
    category: 'Academic',
    organizingUnit: 'Department of Civil Engineering',
    status: 'Draft',
    coordinatorId: 'coord-user-1',
    coordinatorEmail: 'coordinator@campus.internal',
    hasBanner: false,
    banner: null,
    publishedAtUtc: null,
    createdAtUtc: '2026-12-12T06:00:00Z',
    updatedAtUtc: '2026-12-12T06:00:00Z',
    firstSessionStartUtc: '2026-12-21T04:00:00Z',
    lastSessionEndUtc: '2026-12-21T06:00:00Z',
    linkedReservations: [
      {
        confirmedReservationId: 'res-unlinked-1',
        reservationReference: 'RES-20261220-NEW001',
        venueId: 'venue-jg',
        venueName: 'Civil Auditorium (J.G. Hall)',
        venueCode: 'JG-HALL',
        venueIsActive: true,
        venueCapacity: 600,
        buildingName: 'Civil Engineering Complex',
        buildingCode: 'BLD-CIVIL',
        eventStartUtc: '2026-12-21T04:00:00Z',
        eventEndUtc: '2026-12-21T10:00:00Z',
        attachedAtUtc: '2026-12-12T06:00:00Z',
        sessionCount: 1,
      },
    ],
    sessions: [
      {
        id: 'sess-draft-1',
        eventId: 'evt-draft-1',
        confirmedReservationId: 'res-unlinked-1',
        reservationReference: 'RES-20261220-NEW001',
        venueId: 'venue-jg',
        venueName: 'Civil Auditorium (J.G. Hall)',
        venueCode: 'JG-HALL',
        buildingName: 'Civil Engineering Complex',
        buildingCode: 'BLD-CIVIL',
        venueCapacity: 600,
        title: 'Opening Address',
        description: null,
        startUtc: '2026-12-21T04:00:00Z',
        endUtc: '2026-12-21T06:00:00Z',
        createdAtUtc: '2026-12-12T06:00:00Z',
        updatedAtUtc: '2026-12-12T06:00:00Z',
      },
    ],
  };

  beforeEach(() => {
    vi.restoreAllMocks();
    vi.mocked(useAuth).mockReturnValue(createMockAuth());
    vi.spyOn(eventsApi, 'fetchPublicEventFilters').mockResolvedValue({
      categories: ['Academic', 'Conference', 'Workshop', 'Seminar', 'Cultural', 'StudentClub', 'Sports', 'General'],
      venues: [
        {
          venueId: 'venue-jg',
          venueName: 'Civil Auditorium (J.G. Hall)',
          venueCode: 'JG-HALL',
          buildingName: 'Civil Engineering Complex',
          buildingCode: 'BLD-CIVIL',
        },
      ],
    });
    vi.spyOn(eventsApi, 'fetchPublicEvents').mockResolvedValue(samplePublicList);
    vi.spyOn(eventsApi, 'fetchPublicEventCalendar').mockResolvedValue(sampleCalendar);
    vi.spyOn(eventsApi, 'fetchPublicEventDetail').mockResolvedValue(sampleDetail);
    vi.spyOn(eventsApi, 'fetchEligibleReservations').mockResolvedValue(sampleEligibleReservations);
    vi.spyOn(eventsApi, 'fetchMyEvents').mockResolvedValue([sampleManagedDraftEvent]);
  });

  it('renders loading, error with retry recovery, and empty states for public listing', async () => {
    vi.mocked(useAuth).mockReturnValue(createMockAuth({ isAuthenticated: false, user: null }));

    const fetchSpy = vi
      .spyOn(eventsApi, 'fetchPublicEvents')
      .mockRejectedValueOnce(new Error('Service temporarily unavailable'))
      .mockResolvedValueOnce({ items: [], page: 1, pageSize: 9, totalCount: 0, totalPages: 0 });

    render(<EventsScreen />);

    expect(screen.getByTestId('public-events-loading')).toBeInTheDocument();

    await waitFor(() => {
      expect(screen.getByTestId('public-events-error')).toBeInTheDocument();
      expect(screen.getByText(/Service temporarily unavailable/i)).toBeInTheDocument();
    });

    // Manage tab must not be rendered for anonymous users
    expect(screen.queryByTestId('events-subtab-manage')).not.toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /Retry/i }));

    await waitFor(() => {
      expect(fetchSpy).toHaveBeenCalledTimes(2);
      expect(screen.getByTestId('public-events-empty')).toBeInTheDocument();
    });
  });

  it('displays published events, opens multi-session detail modal, and switches to campus calendar', async () => {
    vi.mocked(useAuth).mockReturnValue(createMockAuth({ user: { id: 'part-1', email: 'student@campus.internal', roles: ['Participant'], mfaCompleted: false } }));

    render(<EventsScreen />);

    await waitFor(() => {
      expect(screen.getByTestId('public-event-card-evt-pub-1')).toBeInTheDocument();
      expect(screen.getByText('Annual AI & Robotics Symposium')).toBeInTheDocument();
      expect(screen.getByText('2 sessions')).toBeInTheDocument();
    });

    // Participant cannot see Manage My Events tab
    expect(screen.queryByTestId('events-subtab-manage')).not.toBeInTheDocument();

    // Open event details
    fireEvent.click(screen.getByTestId('view-event-detail-evt-pub-1'));
    await waitFor(() => {
      expect(screen.getByTestId('event-detail-modal')).toBeInTheDocument();
      expect(screen.getByTestId('event-detail-banner')).toBeInTheDocument();
      expect(screen.getByText(/1\. Opening Keynote/i)).toBeInTheDocument();
      expect(screen.getByText(/2\. Robotics Showcase/i)).toBeInTheDocument();
    });

    fireEvent.click(screen.getByTestId('close-event-detail-btn'));
    expect(screen.queryByTestId('event-detail-modal')).not.toBeInTheDocument();

    // Switch to Campus Calendar view
    fireEvent.click(screen.getByTestId('view-mode-calendar'));

    await waitFor(() => {
      expect(eventsApi.fetchPublicEventCalendar).toHaveBeenCalled();
      expect(screen.getByTestId('calendar-agenda-item-sess-1')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByTestId('calendar-next-month'));
    await waitFor(() => {
      expect(eventsApi.fetchPublicEventCalendar).toHaveBeenCalledTimes(2);
    });
  });

  it('hides Manage My Events from password-only UniversityAdmin without MFA', async () => {
    vi.mocked(useAuth).mockReturnValue(
      createMockAuth({
        user: {
          id: 'admin-no-mfa',
          email: 'admin@campus.internal',
          roles: ['UniversityAdmin'],
          mfaCompleted: false,
        },
      })
    );

    render(<EventsScreen />);

    await waitFor(() => {
      expect(screen.getByTestId('public-event-card-evt-pub-1')).toBeInTheDocument();
    });

    expect(screen.queryByTestId('events-subtab-manage')).not.toBeInTheDocument();
  });

  it('supports coordinator multi-session event creation, banner upload, publish, and draft deletion', async () => {
    const createdEvent: ManagedEventDto = {
      ...sampleManagedDraftEvent,
      id: 'evt-created-2',
      title: 'Split Symposium',
    };
    const publishedEvent: ManagedEventDto = {
      ...createdEvent,
      status: 'Published',
      publishedAtUtc: '2026-12-12T08:00:00Z',
    };

    const createSpy = vi.spyOn(eventsApi, 'createEvent').mockResolvedValue(createdEvent);
    const addSessionSpy = vi.spyOn(eventsApi, 'addEventSession').mockResolvedValue({
      ...createdEvent,
      sessions: [
        ...createdEvent.sessions,
        {
          ...createdEvent.sessions[0],
          id: 'sess-draft-2',
          title: 'Afternoon Workshop',
          startUtc: '2026-12-21T07:00:00Z',
          endUtc: '2026-12-21T09:00:00Z',
        },
      ],
    });
    const uploadBannerSpy = vi.spyOn(eventsApi, 'uploadEventBanner').mockResolvedValue({
      ...sampleBanner,
      contentUrl: '/api/events/evt-created-2/banner',
    });
    const publishSpy = vi.spyOn(eventsApi, 'publishEvent').mockResolvedValue(publishedEvent);
    const unpublishSpy = vi.spyOn(eventsApi, 'unpublishEvent').mockResolvedValue(createdEvent);
    const deleteSpy = vi.spyOn(eventsApi, 'deleteDraftEvent').mockResolvedValue(undefined);

    vi.spyOn(eventsApi, 'fetchMyEvents')
      .mockResolvedValueOnce([]) // initial load
      .mockResolvedValueOnce([createdEvent]) // after create
      .mockResolvedValueOnce([createdEvent]) // after add session
      .mockResolvedValueOnce([{ ...createdEvent, hasBanner: true, banner: { ...sampleBanner, contentUrl: '/api/events/evt-created-2/banner' } }]) // after banner upload
      .mockResolvedValueOnce([publishedEvent]) // after publish
      .mockResolvedValueOnce([createdEvent]) // after unpublish
      .mockResolvedValueOnce([]); // after delete

    render(<EventsScreen />);

    fireEvent.click(screen.getByTestId('events-subtab-manage'));

    await waitFor(() => {
      expect(screen.getByTestId('eligible-reservation-card-res-unlinked-1')).toBeInTheDocument();
      expect(screen.getByTestId('managed-events-empty')).toBeInTheDocument();
    });

    // 1. Open Create Event modal and switch to multi-session split mode
    fireEvent.click(screen.getByTestId('create-event-btn-res-unlinked-1'));
    expect(screen.getByTestId('create-event-modal')).toBeInTheDocument();

    fireEvent.change(screen.getByTestId('create-event-title-input'), { target: { value: 'Split Symposium' } });
    fireEvent.click(screen.getByTestId('schedule-mode-multi'));
    fireEvent.click(screen.getByTestId('add-initial-session-row-btn'));
    expect(screen.getByTestId('create-session-row-1')).toBeInTheDocument();

    fireEvent.click(screen.getByTestId('submit-create-event-btn'));

    await waitFor(() => {
      expect(createSpy).toHaveBeenCalledTimes(1);
      expect(createSpy.mock.calls[0][0].sessions).toHaveLength(2);
      expect(screen.getByTestId('managed-event-card-evt-created-2')).toBeInTheDocument();
    });

    // 2. Add another session
    fireEvent.change(screen.getByTestId('session-title-input-evt-created-2'), {
      target: { value: 'Afternoon Workshop' },
    });
    fireEvent.change(screen.getByTestId('session-start-input-evt-created-2'), {
      target: { value: '2026-12-21T07:00' },
    });
    fireEvent.change(screen.getByTestId('session-end-input-evt-created-2'), {
      target: { value: '2026-12-21T09:00' },
    });
    fireEvent.click(screen.getByTestId('submit-session-btn-evt-created-2'));

    await waitFor(() => {
      expect(addSessionSpy).toHaveBeenCalledWith('evt-created-2', expect.objectContaining({
        title: 'Afternoon Workshop',
      }));
    });

    // 3. Upload event banner
    fireEvent.click(screen.getByTestId('manage-banner-btn-evt-created-2'));
    expect(screen.getByTestId('event-banner-manager-evt-created-2')).toBeInTheDocument();

    const fileInput = screen.getByTestId('banner-file-input-evt-created-2');
    const pngFile = new File([new Uint8Array([0x89, 0x50, 0x4e, 0x47])], 'banner.png', { type: 'image/png' });
    fireEvent.change(fileInput, { target: { files: [pngFile] } });

    await waitFor(() => {
      expect(uploadBannerSpy).toHaveBeenCalledWith(
        'evt-created-2',
        pngFile,
        '',
        expect.any(Function)
      );
    });

    // 4. Publish -> Unpublish -> Delete Draft
    fireEvent.click(screen.getByTestId('publish-event-btn-evt-created-2'));
    await waitFor(() => {
      expect(publishSpy).toHaveBeenCalledWith('evt-created-2');
      expect(screen.getByTestId('event-status-badge-evt-created-2')).toHaveTextContent('Published');
    });

    fireEvent.click(screen.getByTestId('unpublish-event-btn-evt-created-2'));
    await waitFor(() => {
      expect(unpublishSpy).toHaveBeenCalledWith('evt-created-2');
      expect(screen.getByTestId('event-status-badge-evt-created-2')).toHaveTextContent('Draft');
    });

    fireEvent.click(screen.getByTestId('delete-event-btn-evt-created-2'));
    fireEvent.click(screen.getByTestId('confirm-delete-event-btn-evt-created-2'));

    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith('evt-created-2');
    });
  });
});
