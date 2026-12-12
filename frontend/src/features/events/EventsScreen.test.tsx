import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, fireEvent } from '@testing-library/react';
import { EventsScreen } from './EventsScreen';
import * as eventsApi from './api';
import type {
  EligibleReservationDto,
  EventAttendeesResponse,
  EventBannerDto,
  EventRegistrationAvailabilityDto,
  ManagedEventDto,
  MyRegistrationDto,
  PagedPublicEventsResponse,
  PublicCalendarResponse,
  PublicEventDetailDto,
  TicketDetailDto,
  TicketSummaryDto,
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

describe('EventsScreen & Phase 6 / Phase 7 UI Component Tests', () => {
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
        admissionMode: 'GeneralAdmission',
        registrationOpensAtUtc: '2026-12-10T00:00:00Z',
        registrationClosesAtUtc: '2026-12-20T03:00:00Z',
        maxRegistrationCapacity: 120,
        activeRegistrationCount: 15,
        remainingCapacity: 105,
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
    admissionMode: 'GeneralAdmission',
    registrationOpensAtUtc: '2026-12-10T00:00:00Z',
    registrationClosesAtUtc: '2026-12-21T03:00:00Z',
    maxRegistrationCapacity: 150,
    availableVenueCapacity: 600,
    activeRegistrationCount: 0,
    confirmedRegistrationCount: 0,
    awaitingSeatSelectionCount: 0,
    cancelledRegistrationCount: 0,
    remainingCapacity: 150,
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

  const sampleAvailabilityGeneral: EventRegistrationAvailabilityDto = {
    eventId: 'evt-pub-1',
    eventStatus: 'Published',
    admissionMode: 'GeneralAdmission',
    registrationRequired: true,
    registrationOpensAtUtc: '2026-12-10T00:00:00Z',
    registrationClosesAtUtc: '2026-12-20T03:00:00Z',
    maxRegistrationCapacity: 120,
    activeRegistrationCount: 15,
    remainingCapacity: 105,
    windowStatus: 'Open',
    isFull: false,
    canRegister: true,
    unavailableReason: null,
    myRegistration: null,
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
    vi.spyOn(eventsApi, 'fetchEventRegistrationAvailability').mockResolvedValue(sampleAvailabilityGeneral);
    vi.spyOn(eventsApi, 'fetchMyRegistrations').mockResolvedValue([]);
    vi.spyOn(eventsApi, 'fetchMyTickets').mockResolvedValue([]);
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

  it('displays admission modes on public cards and handles Open, GeneralAdmission, AssignedSeating, QR ticket modal, and cancellation', async () => {
    const openEvent = {
      ...samplePublicList.items[0],
      id: 'evt-open-1',
      title: 'Campus Art Fair',
      admissionMode: 'Open' as const,
      registrationOpensAtUtc: null,
      registrationClosesAtUtc: null,
      maxRegistrationCapacity: null,
      activeRegistrationCount: 0,
      remainingCapacity: null,
    };
    const seatedEvent = {
      ...samplePublicList.items[0],
      id: 'evt-seated-1',
      title: 'Annual Convocation Concert',
      admissionMode: 'AssignedSeating' as const,
      maxRegistrationCapacity: 180,
      activeRegistrationCount: 2,
      remainingCapacity: 178,
    };

    vi.spyOn(eventsApi, 'fetchPublicEvents').mockResolvedValue({
      items: [samplePublicList.items[0], seatedEvent, openEvent],
      page: 1,
      pageSize: 9,
      totalCount: 3,
      totalPages: 1,
    });

    vi.spyOn(eventsApi, 'fetchPublicEventDetail').mockImplementation(async (eventId: string) => {
      if (eventId === 'evt-open-1') {
        return { ...sampleDetail, ...openEvent };
      }
      if (eventId === 'evt-seated-1') {
        return { ...sampleDetail, ...seatedEvent };
      }
      return sampleDetail;
    });

    const registeredAvailability: EventRegistrationAvailabilityDto = {
      ...sampleAvailabilityGeneral,
      activeRegistrationCount: 16,
      remainingCapacity: 104,
      canRegister: false,
      unavailableReason: 'You already have an active registration for this event.',
      myRegistration: {
        registrationId: 'reg-1',
        status: 'Confirmed',
        admissionMode: 'GeneralAdmission',
        registeredAtUtc: '2026-12-12T10:00:00Z',
        cancelledAtUtc: null,
        ticketReference: 'TCK-20261212-ABC12345',
        ticketStatus: 'Valid',
      },
    };

    const seatedBeforeAvailability: EventRegistrationAvailabilityDto = {
      ...sampleAvailabilityGeneral,
      eventId: 'evt-seated-1',
      admissionMode: 'AssignedSeating',
      maxRegistrationCapacity: 180,
      activeRegistrationCount: 2,
      remainingCapacity: 178,
      myRegistration: null,
    };

    const seatedAfterAvailability: EventRegistrationAvailabilityDto = {
      ...seatedBeforeAvailability,
      activeRegistrationCount: 3,
      remainingCapacity: 177,
      canRegister: false,
      unavailableReason: 'You already have an active registration for this event.',
      myRegistration: {
        registrationId: 'reg-seat-1',
        status: 'AwaitingSeatSelection',
        admissionMode: 'AssignedSeating',
        registeredAtUtc: '2026-12-12T10:05:00Z',
        cancelledAtUtc: null,
        ticketReference: null,
        ticketStatus: null,
      },
    };

    const availSpy = vi
      .spyOn(eventsApi, 'fetchEventRegistrationAvailability')
      .mockImplementation(async (eventId: string) => {
        if (eventId === 'evt-open-1') {
          return {
            eventId: 'evt-open-1',
            eventStatus: 'Published',
            admissionMode: 'Open',
            registrationRequired: false,
            registrationOpensAtUtc: null,
            registrationClosesAtUtc: null,
            maxRegistrationCapacity: null,
            activeRegistrationCount: 0,
            remainingCapacity: null,
            windowStatus: 'NotApplicable',
            isFull: false,
            canRegister: false,
            unavailableReason: 'Open admission event — no registration required.',
            myRegistration: null,
          };
        }
        if (eventId === 'evt-seated-1') {
          return seatedBeforeAvailability;
        }
        return sampleAvailabilityGeneral;
      });

    const registerSpy = vi.spyOn(eventsApi, 'registerForEvent').mockImplementation(async (eventId: string) => {
      if (eventId === 'evt-seated-1') {
        availSpy.mockResolvedValueOnce(seatedAfterAvailability);
        return {
          id: 'reg-seat-1',
          eventId: 'evt-seated-1',
          eventTitle: 'Annual Convocation Concert',
          eventCategory: 'Conference',
          organizingUnit: 'Faculty of Engineering',
          admissionMode: 'AssignedSeating',
          status: 'AwaitingSeatSelection',
          seatSelectionPending: true,
          admissionNotice: 'Seat selection will become available in a later phase (Phases 8–9).',
          registeredAtUtc: '2026-12-12T10:05:00Z',
          cancelledAtUtc: null,
          firstSessionStartUtc: '2026-12-20T04:00:00Z',
          lastSessionEndUtc: '2026-12-20T10:00:00Z',
          ticket: null,
        };
      }

      availSpy.mockResolvedValueOnce(registeredAvailability);
      return {
        id: 'reg-1',
        eventId: 'evt-pub-1',
        eventTitle: 'Annual AI & Robotics Symposium',
        eventCategory: 'Conference',
        organizingUnit: 'Faculty of Engineering',
        admissionMode: 'GeneralAdmission',
        status: 'Confirmed',
        seatSelectionPending: false,
        admissionNotice: null,
        registeredAtUtc: '2026-12-12T10:00:00Z',
        cancelledAtUtc: null,
        firstSessionStartUtc: '2026-12-20T04:00:00Z',
        lastSessionEndUtc: '2026-12-20T10:00:00Z',
        ticket: {
          ticketReference: 'TCK-20261212-ABC12345',
          status: 'Valid',
          issuedAtUtc: '2026-12-12T10:00:00Z',
          revokedAtUtc: null,
          revocationReason: null,
        },
      };
    });

    const ticketDetail: TicketDetailDto = {
      ticketReference: 'TCK-20261212-ABC12345',
      status: 'Valid',
      admissionMode: 'GeneralAdmission',
      issuedAtUtc: '2026-12-12T10:00:00Z',
      revokedAtUtc: null,
      revocationReason: null,
      eventId: 'evt-pub-1',
      eventTitle: 'Annual AI & Robotics Symposium',
      eventCategory: 'Conference',
      organizingUnit: 'Faculty of Engineering',
      firstSessionStartUtc: '2026-12-20T04:00:00Z',
      lastSessionEndUtc: '2026-12-20T10:00:00Z',
      sessions: [],
      qrPayload: 'CV1.CfDJ8ProtectedSampleToken',
      qrCodeSvg: '<svg></svg>',
      qrCodeDataUrl: 'data:image/svg+xml;base64,PHN2Zz48L3N2Zz4=',
    };
    const ticketSpy = vi.spyOn(eventsApi, 'fetchTicketDetail').mockResolvedValue(ticketDetail);
    const cancelSpy = vi.spyOn(eventsApi, 'cancelRegistration').mockImplementation(async () => {
      availSpy.mockResolvedValueOnce(sampleAvailabilityGeneral);
      return {
        id: 'reg-1',
        eventId: 'evt-pub-1',
        eventTitle: 'Annual AI & Robotics Symposium',
        eventCategory: 'Conference',
        organizingUnit: 'Faculty of Engineering',
        admissionMode: 'GeneralAdmission',
        status: 'Cancelled',
        seatSelectionPending: false,
        admissionNotice: null,
        registeredAtUtc: '2026-12-12T10:00:00Z',
        cancelledAtUtc: '2026-12-12T10:15:00Z',
        firstSessionStartUtc: '2026-12-20T04:00:00Z',
        lastSessionEndUtc: '2026-12-20T10:00:00Z',
        ticket: {
          ticketReference: 'TCK-20261212-ABC12345',
          status: 'Revoked',
          issuedAtUtc: '2026-12-12T10:00:00Z',
          revokedAtUtc: '2026-12-12T10:15:00Z',
          revocationReason: 'Registration cancelled by participant.',
        },
      };
    });

    vi.mocked(useAuth).mockReturnValue(
      createMockAuth({ user: { id: 'part-1', email: 'student@campus.internal', roles: ['Participant'], mfaCompleted: false } })
    );
    const onNavigateToLogin = vi.fn();
    render(<EventsScreen onNavigateToLogin={onNavigateToLogin} />);

    // Verify admission info on cards
    await waitFor(() => {
      expect(screen.getByTestId('public-event-admission-evt-pub-1')).toHaveTextContent('General Admission');
      expect(screen.getByTestId('public-event-capacity-evt-pub-1')).toHaveTextContent('15/120 registered');
      expect(screen.getByTestId('public-event-capacity-evt-pub-1')).toHaveTextContent('105 spots left');
      expect(screen.getByTestId('public-event-admission-evt-seated-1')).toHaveTextContent('Assigned Seating');
      expect(screen.getByTestId('public-event-capacity-evt-open-1')).toHaveTextContent('No registration required');
    });

    // 1. Open admission event modal shows "No registration required"
    fireEvent.click(screen.getByTestId('view-event-detail-evt-open-1'));
    await waitFor(() => {
      expect(screen.getByTestId('detail-open-admission-notice')).toHaveTextContent('No registration required');
    });
    fireEvent.click(screen.getByTestId('close-event-detail-btn'));

    // 2. GeneralAdmission registration + Digital Ticket QR view + Cancel flow
    fireEvent.click(screen.getByTestId('view-event-detail-evt-pub-1'));
    await waitFor(() => {
      expect(screen.getByTestId('detail-register-btn')).toHaveTextContent('Register for Event');
    });
    fireEvent.click(screen.getByTestId('detail-register-btn'));

    await waitFor(() => {
      expect(registerSpy).toHaveBeenCalledWith('evt-pub-1');
      expect(screen.getByTestId('detail-registration-success')).toBeInTheDocument();
      expect(screen.getByTestId('detail-my-reg-status')).toHaveTextContent('Confirmed');
    });

    fireEvent.click(screen.getByTestId('detail-view-ticket-btn'));
    await waitFor(() => {
      expect(ticketSpy).toHaveBeenCalledWith('TCK-20261212-ABC12345');
      expect(screen.getByTestId('ticket-qr-modal')).toBeInTheDocument();
      expect(screen.getByTestId('ticket-modal-reference')).toHaveTextContent('TCK-20261212-ABC12345');
      expect(screen.getByTestId('ticket-modal-qr-image')).toBeInTheDocument();
    });
    fireEvent.click(screen.getByTestId('close-ticket-modal-btn'));

    // Cancel registration with confirmation
    fireEvent.click(screen.getByTestId('detail-cancel-reg-btn'));
    fireEvent.click(screen.getByTestId('detail-confirm-cancel-btn'));
    await waitFor(() => {
      expect(cancelSpy).toHaveBeenCalledWith('reg-1');
    });
    fireEvent.click(screen.getByTestId('close-event-detail-btn'));

    // 3. AssignedSeating reservation shows pending notice & AwaitingSeatSelection state
    fireEvent.click(screen.getByTestId('view-event-detail-evt-seated-1'));
    await waitFor(() => {
      expect(screen.getByTestId('detail-assigned-seating-notice')).toHaveTextContent('Phases 8–9');
      expect(screen.getByTestId('detail-register-btn')).toHaveTextContent('Reserve Place (Seat Pending)');
    });
    fireEvent.click(screen.getByTestId('detail-register-btn'));
    await waitFor(() => {
      expect(registerSpy).toHaveBeenCalledWith('evt-seated-1');
      expect(screen.getByTestId('detail-my-reg-status')).toHaveTextContent('Awaiting Seat Selection');
      expect(screen.queryByTestId('detail-view-ticket-btn')).not.toBeInTheDocument();
    });
  });

  it('supports My Registrations & Tickets loading, error, empty, populated, and revoked ticket states plus role visibility', async () => {
    // Anonymous user cannot see My Registrations tab and gets sign-in prompt in event detail
    vi.mocked(useAuth).mockReturnValue(createMockAuth({ isAuthenticated: false, user: null }));
    const onNavigateToLogin = vi.fn();
    const { rerender } = render(<EventsScreen onNavigateToLogin={onNavigateToLogin} />);

    expect(screen.queryByTestId('events-subtab-my-registrations')).not.toBeInTheDocument();

    await waitFor(() => {
      expect(screen.getByTestId('view-event-detail-evt-pub-1')).toBeInTheDocument();
    });
    fireEvent.click(screen.getByTestId('view-event-detail-evt-pub-1'));
    await waitFor(() => {
      expect(screen.getByTestId('detail-signin-to-register-btn')).toBeInTheDocument();
    });
    fireEvent.click(screen.getByTestId('detail-signin-to-register-btn'));
    expect(onNavigateToLogin).toHaveBeenCalledTimes(1);

    // Authenticated Participant switches to My Registrations & Tickets -> error -> retry -> empty
    vi.mocked(useAuth).mockReturnValue(
      createMockAuth({ user: { id: 'part-1', email: 'student@campus.internal', roles: ['Participant'], mfaCompleted: false } })
    );
    const myRegsSpy = vi
      .spyOn(eventsApi, 'fetchMyRegistrations')
      .mockRejectedValueOnce(new Error('Failed loading registrations'))
      .mockResolvedValueOnce([]);
    vi.spyOn(eventsApi, 'fetchMyTickets').mockResolvedValue([]);

    rerender(<EventsScreen onNavigateToLogin={onNavigateToLogin} />);
    expect(screen.getByTestId('events-subtab-my-registrations')).toBeInTheDocument();

    fireEvent.click(screen.getByTestId('events-subtab-my-registrations'));
    await waitFor(() => {
      expect(screen.getByTestId('my-registrations-error')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: /Retry/i }));
    await waitFor(() => {
      expect(myRegsSpy).toHaveBeenCalledTimes(2);
      expect(screen.getByTestId('my-tickets-empty')).toBeInTheDocument();
      expect(screen.getByTestId('my-registrations-empty')).toBeInTheDocument();
    });

    // Populated registrations + revoked ticket state
    const sampleTicketRevoked: TicketSummaryDto = {
      ticketReference: 'TCK-20261212-REV99999',
      status: 'Revoked',
      admissionMode: 'GeneralAdmission',
      issuedAtUtc: '2026-12-12T08:00:00Z',
      revokedAtUtc: '2026-12-12T09:00:00Z',
      revocationReason: 'Registration cancelled by participant.',
      eventId: 'evt-pub-1',
      eventTitle: 'Annual AI & Robotics Symposium',
      eventCategory: 'Conference',
      organizingUnit: 'Faculty of Engineering',
      firstSessionStartUtc: '2026-12-20T04:00:00Z',
      lastSessionEndUtc: '2026-12-20T10:00:00Z',
      qrCodeDataUrl: null,
    };
    const sampleMyReg: MyRegistrationDto = {
      id: 'reg-hist-1',
      eventId: 'evt-seated-1',
      eventTitle: 'Annual Convocation Concert',
      eventCategory: 'Cultural',
      organizingUnit: 'Student Union',
      eventStatus: 'Published',
      admissionMode: 'AssignedSeating',
      status: 'AwaitingSeatSelection',
      seatSelectionPending: true,
      admissionNotice: 'Interactive 2D seat selection will be released in Phases 8–9.',
      registeredAtUtc: '2026-12-12T08:30:00Z',
      cancelledAtUtc: null,
      firstSessionStartUtc: '2026-12-22T12:00:00Z',
      lastSessionEndUtc: '2026-12-22T15:00:00Z',
      sessions: [],
      ticket: null,
    };

    myRegsSpy.mockResolvedValue([sampleMyReg]);
    vi.spyOn(eventsApi, 'fetchMyTickets').mockResolvedValue([sampleTicketRevoked]);
    vi.spyOn(eventsApi, 'fetchTicketDetail').mockResolvedValue({
      ...sampleTicketRevoked,
      sessions: [],
      qrPayload: null,
      qrCodeSvg: null,
      qrCodeDataUrl: null,
    });

    fireEvent.click(screen.getByRole('button', { name: /Refresh/i }));
    await waitFor(() => {
      expect(screen.getByTestId('my-ticket-card-TCK-20261212-REV99999')).toBeInTheDocument();
      expect(screen.getByTestId('ticket-status-badge-TCK-20261212-REV99999')).toHaveTextContent('Revoked');
      expect(screen.getByTestId('my-registration-card-reg-hist-1')).toBeInTheDocument();
      expect(screen.getByTestId('my-registration-seating-notice-reg-hist-1')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByTestId('view-ticket-btn-TCK-20261212-REV99999'));
    await waitFor(() => {
      expect(screen.getByTestId('ticket-modal-revoked-notice')).toBeInTheDocument();
      expect(screen.queryByTestId('ticket-modal-qr-container')).not.toBeInTheDocument();
    });
  });

  it('allows coordinator to view attendee roster counts and configure admission settings', async () => {
    const attendeesResponse: EventAttendeesResponse = {
      summary: {
        eventId: 'evt-draft-1',
        eventTitle: 'Winter Engineering Colloquium',
        eventStatus: 'Draft',
        admissionMode: 'GeneralAdmission',
        registrationOpensAtUtc: '2026-12-10T00:00:00Z',
        registrationClosesAtUtc: '2026-12-21T03:00:00Z',
        maxRegistrationCapacity: 150,
        activeRegistrationCount: 1,
        remainingCapacity: 149,
        confirmedCount: 1,
        awaitingSeatSelectionCount: 0,
        cancelledCount: 0,
        totalRegistrationCount: 1,
        validTicketsCount: 1,
        revokedTicketsCount: 0,
      },
      items: [
        {
          registrationId: 'reg-att-1',
          participantEmail: 'participant@demo.campus.internal',
          admissionMode: 'GeneralAdmission',
          status: 'Confirmed',
          registeredAtUtc: '2026-12-12T08:00:00Z',
          cancelledAtUtc: null,
          ticketReference: 'TCK-20261212-DEMO01',
          ticketStatus: 'Valid',
        },
      ],
      page: 1,
      pageSize: 20,
      totalCount: 1,
      totalPages: 1,
    };

    const attendeesSpy = vi.spyOn(eventsApi, 'fetchEventAttendees').mockResolvedValue(attendeesResponse);

    render(<EventsScreen />);
    fireEvent.click(screen.getByTestId('events-subtab-manage'));

    await waitFor(() => {
      expect(screen.getByTestId('managed-event-card-evt-draft-1')).toBeInTheDocument();
    });

    // Open Attendees sub-view
    fireEvent.click(screen.getByTestId('manage-attendees-btn-evt-draft-1'));
    await waitFor(() => {
      expect(attendeesSpy).toHaveBeenCalledWith('evt-draft-1', expect.any(Object));
      expect(screen.getByTestId('event-attendees-panel-evt-draft-1')).toBeInTheDocument();
      expect(screen.getByTestId('attendee-row-reg-att-1')).toHaveTextContent('participant@demo.campus.internal');
      expect(screen.getByTestId('summary-active-evt-draft-1')).toHaveTextContent('1');
    });

    // Open Edit sub-view and inspect admission config
    fireEvent.click(screen.getByTestId('edit-event-btn-evt-draft-1'));
    await waitFor(() => {
      expect(screen.getByTestId('edit-event-evt-draft-1-admission-config')).toBeInTheDocument();
      expect(screen.getByTestId('edit-event-evt-draft-1-admission-mode-select')).toBeInTheDocument();
    });
  });
});
