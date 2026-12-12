import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, fireEvent } from '@testing-library/react';
import { VenueRecommendationsPanel } from './VenueRecommendationsPanel';
import { VenuesScreen } from './VenuesScreen';
import * as api from './api';
import * as usersApi from '../users/api';
import type {
  AccessibilityFeatureDto,
  BuildingDto,
  EquipmentTypeDto,
  RecommendVenuesResponse,
  VenueDto,
} from './types';
import { useAuth } from '../auth/useAuth';
import type { AuthContextValue } from '../auth/context';

const createMockAuth = (overrides?: Partial<AuthContextValue>): AuthContextValue => ({
  user: {
    id: 'user-coord-1',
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

describe('Venue Recommendations Components', () => {
  const buildings: BuildingDto[] = [
    {
      id: 'bld-eng',
      name: 'Engineering Complex',
      code: 'BLD-ENG',
      venueCount: 1,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T00:00:00Z',
    },
  ];

  const equipmentCatalog: EquipmentTypeDto[] = [
    {
      id: 'eq-proj',
      name: '4K Projector',
      code: 'PROJ-4K',
      description: 'Auditorium laser projector',
      isActive: true,
      assignedVenueCount: 2,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T00:00:00Z',
    },
  ];

  const accessibilityCatalog: AccessibilityFeatureDto[] = [
    {
      id: 'acc-ramp',
      name: 'Wheelchair Step-Free Access',
      code: 'ACC-RAMP',
      description: 'Step-free ramp access',
      isActive: true,
      assignedVenueCount: 1,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T00:00:00Z',
    },
  ];

  const sampleVenue1: VenueDto = {
    id: 'venue-eng-101',
    name: 'Engineering Seminar 101',
    code: 'ENG-101',
    type: 'Departmental',
    managingUnit: 'Faculty of Engineering',
    capacity: 100,
    operatingHoursStart: '08:00',
    operatingHoursEnd: '20:00',
    minNoticeHours: 24,
    defaultSetupMinutes: 15,
    defaultCleanupMinutes: 15,
    maxBookingHours: 8,
    requiresEventApproval: false,
    generalRules: 'Keep room tidy.',
    isActive: true,
    createdAtUtc: '2026-11-19T00:00:00Z',
    updatedAtUtc: '2026-11-19T00:00:00Z',
    buildingId: 'bld-eng',
    buildingName: 'Engineering Complex',
    buildingCode: 'BLD-ENG',
    managers: [
      {
        userId: 'mgr-1',
        email: 'manager@campus.internal',
        displayName: 'Manager',
        assignedAtUtc: '2026-11-20T00:00:00Z',
      },
    ],
  };

  const sampleVenueRejected: VenueDto = {
    ...sampleVenue1,
    id: 'venue-small-1',
    name: 'Tutorial Room 12',
    code: 'TUT-12',
    capacity: 30,
  };

  const mockRecommendationResponse: RecommendVenuesResponse = {
    eventStartUtc: '2026-12-20T03:30:00.000Z',
    eventEndUtc: '2026-12-20T05:30:00.000Z',
    expectedAttendance: 80,
    requestedSetupMinutes: null,
    requestedCleanupMinutes: null,
    totalEvaluatedVenues: 2,
    eligibleCount: 1,
    rejectedCount: 1,
    recommendedVenues: [
      {
        rank: 1,
        totalScore: 88.5,
        maxPossibleScore: 100,
        capacityUtilizationPercent: 80,
        venue: sampleVenue1,
        availability: {
          venueId: sampleVenue1.id,
          venueName: sampleVenue1.name,
          venueCode: sampleVenue1.code,
          status: 'Available',
          reason: 'Venue is available for the requested event window and required setup/cleanup buffers.',
          isAvailable: true,
          eventStartUtc: '2026-12-20T03:30:00.000Z',
          eventEndUtc: '2026-12-20T05:30:00.000Z',
          occupiedStartUtc: '2026-12-20T03:15:00.000Z',
          occupiedEndUtc: '2026-12-20T05:45:00.000Z',
          setupMinutes: 15,
          cleanupMinutes: 15,
          conflictDetails: null,
          coverageDetails: {
            sourceName: 'Engineering Timetable',
            sourceReference: 'Term 2',
            coversFromUtc: '2026-12-01T00:00:00Z',
            coversToUtc: '2026-12-31T00:00:00Z',
            verifiedBy: 'admin@campus.internal',
            verifiedAtUtc: '2026-12-01T00:00:00Z',
          },
        },
        hasAssignedManagers: true,
        canRequestBooking: true,
        preferredBuildingMatched: true,
        preferredVenueTypeMatched: false,
        scoreBreakdown: [
          {
            key: 'capacity',
            label: 'Capacity Fit',
            score: 32,
            maxScore: 40,
            summary: 'Fits 80 attendees in 100-seat venue (80% utilization, 20 spare seats).',
          },
          {
            key: 'equipment',
            label: 'Equipment Match',
            score: 23,
            maxScore: 25,
            summary: 'Matched all 1 required equipment item(s).',
          },
          {
            key: 'accessibility',
            label: 'Accessibility Fit',
            score: 15,
            maxScore: 15,
            summary: 'Satisfies all 1 required accessibility feature(s).',
          },
          {
            key: 'schedule',
            label: 'Schedule & Buffer Fit',
            score: 8.5,
            maxScore: 10,
            summary: 'Verified available within operating hours.',
          },
          {
            key: 'readiness_preference',
            label: 'Readiness & Preferences',
            score: 10,
            maxScore: 10,
            summary: 'Operational readiness: 1 manager(s) assigned; matches preferred building.',
          },
        ],
        equipmentMatches: [
          {
            equipmentTypeId: 'eq-proj',
            name: '4K Projector',
            code: 'PROJ-4K',
            requiredQuantity: 2,
            availableQuantity: 2,
            isSatisfied: true,
          },
        ],
        accessibilityMatches: [
          {
            accessibilityFeatureId: 'acc-ramp',
            name: 'Wheelchair Step-Free Access',
            code: 'ACC-RAMP',
            isSatisfied: true,
          },
        ],
        explanations: ['Fits 80 attendees in 100-seat venue.'],
        warnings: [],
      },
    ],
    rejectedVenues: [
      {
        venue: sampleVenueRejected,
        availability: {
          venueId: sampleVenueRejected.id,
          venueName: sampleVenueRejected.name,
          venueCode: sampleVenueRejected.code,
          status: 'Unavailable',
          reason: 'Conflict detected with setup buffer.',
          isAvailable: false,
          eventStartUtc: '2026-12-20T03:30:00.000Z',
          eventEndUtc: '2026-12-20T05:30:00.000Z',
          occupiedStartUtc: '2026-12-20T03:15:00.000Z',
          occupiedEndUtc: '2026-12-20T05:45:00.000Z',
          setupMinutes: 15,
          cleanupMinutes: 15,
          conflictDetails: null,
          coverageDetails: null,
        },
        rejectionReasons: [
          {
            category: 'InsufficientCapacity',
            title: 'Insufficient Capacity',
            detail: 'Venue capacity (30) is below expected attendance (80; short by 50 seats).',
          },
          {
            category: 'BufferConflict',
            title: 'Setup / Cleanup Buffer Conflict',
            detail: 'Conflict detected with setup buffer.',
          },
        ],
        equipmentMatches: [],
        accessibilityMatches: [],
      },
    ],
  };

  beforeEach(() => {
    vi.restoreAllMocks();
    vi.spyOn(api, 'fetchEquipmentTypes').mockResolvedValue(equipmentCatalog);
    vi.spyOn(api, 'fetchAccessibilityFeatures').mockResolvedValue(accessibilityCatalog);
  });

  it('submits requirement inputs, shows loading state, and renders ranked venue scores and rejection explanations', async () => {
    let resolveSearch!: (value: RecommendVenuesResponse) => void;
    const pendingPromise = new Promise<RecommendVenuesResponse>((resolve) => {
      resolveSearch = resolve;
    });
    const recSpy = vi.spyOn(api, 'recommendVenues').mockReturnValue(pendingPromise);

    render(
      <VenueRecommendationsPanel
        buildings={buildings}
        isEventCoordinator
        onViewVenueInCatalog={vi.fn()}
        onRequestVenueBooking={vi.fn()}
      />
    );

    expect(screen.getByTestId('recommendations-initial')).toBeInTheDocument();

    await waitFor(() => {
      expect(screen.getByTestId('rec-equip-checkbox-PROJ-4K')).toBeInTheDocument();
      expect(screen.getByTestId('rec-acc-checkbox-ACC-RAMP')).toBeInTheDocument();
    });

    fireEvent.change(screen.getByTestId('rec-attendance'), { target: { value: '80' } });
    fireEvent.change(screen.getByTestId('rec-preferred-building'), { target: { value: 'bld-eng' } });
    fireEvent.click(screen.getByTestId('rec-equip-checkbox-PROJ-4K'));
    fireEvent.change(screen.getByTestId('rec-equip-qty-PROJ-4K'), { target: { value: '2' } });
    fireEvent.click(screen.getByTestId('rec-acc-checkbox-ACC-RAMP'));

    fireEvent.click(screen.getByTestId('find-recommendations-btn'));

    expect(screen.getByTestId('recommendations-loading')).toBeInTheDocument();
    expect(recSpy).toHaveBeenCalledWith(
      expect.objectContaining({
        expectedAttendance: 80,
        preferredBuildingId: 'bld-eng',
        requiredEquipment: [{ equipmentTypeId: 'eq-proj', minQuantity: 2 }],
        requiredAccessibilityFeatureIds: ['acc-ramp'],
      })
    );

    resolveSearch(mockRecommendationResponse);

    await waitFor(() => {
      expect(screen.getByTestId('recommended-venue-card-ENG-101')).toBeInTheDocument();
      expect(screen.getByTestId('recommendation-rank-ENG-101')).toHaveTextContent('#1 Best Match');
      expect(screen.getByTestId('recommendation-score-ENG-101')).toHaveTextContent('88.5');
      expect(screen.getByTestId('score-breakdown-ENG-101')).toHaveTextContent('Fits 80 attendees in 100-seat venue');
      expect(screen.getByTestId('rejected-venue-row-TUT-12')).toHaveTextContent('short by 50 seats');
      expect(screen.getByTestId('rejected-venue-row-TUT-12')).toHaveTextContent('Setup / Cleanup Buffer Conflict');
    });
  });

  it('renders empty eligible state when all venues are rejected', async () => {
    vi.spyOn(api, 'recommendVenues').mockResolvedValue({
      ...mockRecommendationResponse,
      eligibleCount: 0,
      recommendedVenues: [],
    });

    render(
      <VenueRecommendationsPanel
        buildings={buildings}
        isEventCoordinator
        onViewVenueInCatalog={vi.fn()}
        onRequestVenueBooking={vi.fn()}
      />
    );

    fireEvent.click(screen.getByTestId('find-recommendations-btn'));

    await waitFor(() => {
      expect(screen.getByTestId('recommendations-empty')).toBeInTheDocument();
      expect(screen.getByText(/No Eligible Venues Found/i)).toBeInTheDocument();
      expect(screen.getByTestId('rejected-venue-row-TUT-12')).toBeInTheDocument();
    });
  });

  it('renders error state with retry action and client-side time validation', async () => {
    const recSpy = vi
      .spyOn(api, 'recommendVenues')
      .mockRejectedValueOnce(new Error('Recommendation service timeout'))
      .mockResolvedValueOnce(mockRecommendationResponse);

    render(
      <VenueRecommendationsPanel
        buildings={buildings}
        isEventCoordinator
        onViewVenueInCatalog={vi.fn()}
        onRequestVenueBooking={vi.fn()}
      />
    );

    // Invalid time window caught client-side before API call
    fireEvent.change(screen.getByTestId('rec-start-time'), { target: { value: '14:00' } });
    fireEvent.change(screen.getByTestId('rec-end-time'), { target: { value: '12:00' } });
    fireEvent.click(screen.getByTestId('find-recommendations-btn'));

    expect(screen.getByTestId('recommendations-validation-error')).toHaveTextContent(
      /Event end time must be strictly after event start time/i
    );
    expect(recSpy).not.toHaveBeenCalled();

    // Fix time window -> API fails -> retry succeeds
    fireEvent.change(screen.getByTestId('rec-end-time'), { target: { value: '16:00' } });
    fireEvent.click(screen.getByTestId('find-recommendations-btn'));

    await waitFor(() => {
      expect(screen.getByTestId('recommendations-error')).toHaveTextContent('Recommendation service timeout');
    });

    fireEvent.click(screen.getByTestId('recommendations-retry-btn'));

    await waitFor(() => {
      expect(screen.getByTestId('recommended-venue-card-ENG-101')).toBeInTheDocument();
    });
  });

  it('integrates Find Best Venue tab into VenuesScreen and launches booking request modal from #1 recommendation', async () => {
    vi.spyOn(api, 'fetchVenues').mockResolvedValue([sampleVenue1]);
    vi.spyOn(api, 'fetchBuildings').mockResolvedValue(buildings);
    vi.spyOn(api, 'fetchCalendarCoverages').mockResolvedValue([]);
    vi.spyOn(api, 'fetchCalendarBlocks').mockResolvedValue([]);
    vi.spyOn(api, 'fetchMyBookingRequests').mockResolvedValue([]);
    vi.spyOn(api, 'fetchReviewQueue').mockResolvedValue([]);
    vi.spyOn(usersApi, 'fetchUserDirectory').mockResolvedValue({
      items: [],
      page: 1,
      pageSize: 20,
      totalCount: 0,
      totalPages: 0,
    });
    vi.spyOn(api, 'recommendVenues').mockResolvedValue(mockRecommendationResponse);

    render(<VenuesScreen />);

    await waitFor(() => {
      expect(screen.getByTestId('tab-recommendations')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByTestId('tab-recommendations'));

    await waitFor(() => {
      expect(screen.getByTestId('venue-recommendations-panel')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByTestId('find-recommendations-btn'));

    await waitFor(() => {
      expect(screen.getByTestId('request-recommended-ENG-101')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByTestId('request-recommended-ENG-101'));

    await waitFor(() => {
      expect(screen.getByRole('heading', { name: /Submit Booking Request/i })).toBeInTheDocument();
    });
  });

  it('hides Request This Venue button and shows coordinator notice when user lacks EventCoordinator role', async () => {
    vi.mocked(useAuth).mockReturnValue(
      createMockAuth({
        user: {
          id: 'user-part-1',
          email: 'student@campus.internal',
          roles: ['Participant'],
          mfaCompleted: false,
        },
      })
    );

    vi.spyOn(api, 'fetchVenues').mockResolvedValue([sampleVenue1]);
    vi.spyOn(api, 'fetchBuildings').mockResolvedValue(buildings);
    vi.spyOn(api, 'fetchCalendarCoverages').mockResolvedValue([]);
    vi.spyOn(api, 'fetchCalendarBlocks').mockResolvedValue([]);
    vi.spyOn(api, 'fetchMyBookingRequests').mockResolvedValue([]);
    vi.spyOn(usersApi, 'fetchUserDirectory').mockResolvedValue({
      items: [],
      page: 1,
      pageSize: 20,
      totalCount: 0,
      totalPages: 0,
    });
    vi.spyOn(api, 'recommendVenues').mockResolvedValue({
      ...mockRecommendationResponse,
      recommendedVenues: [
        {
          ...mockRecommendationResponse.recommendedVenues[0],
          canRequestBooking: false,
        },
      ],
    });

    render(<VenuesScreen />);

    await waitFor(() => {
      expect(screen.getByTestId('tab-recommendations')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByTestId('tab-recommendations'));
    fireEvent.click(screen.getByTestId('find-recommendations-btn'));

    await waitFor(() => {
      expect(screen.getByTestId('recommended-venue-card-ENG-101')).toBeInTheDocument();
      expect(screen.queryByTestId('request-recommended-ENG-101')).not.toBeInTheDocument();
      expect(screen.getByText(/Event Coordinator role required to submit booking requests/i)).toBeInTheDocument();
    });
  });
});
