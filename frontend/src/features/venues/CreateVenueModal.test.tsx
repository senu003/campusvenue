import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, fireEvent, within } from '@testing-library/react';
import { CreateVenueModal } from './CreateVenueModal';
import { VenuesScreen } from './VenuesScreen';
import * as api from './api';
import { createVenue, VenueAuthError, VenueConflictError, VenueForbiddenError } from './api';
import * as authApi from '../auth/api';
import type { BuildingDto, VenueDto } from './types';
import { useAuth } from '../auth/useAuth';
import type { AuthContextValue } from '../auth/context';

const createMockAuth = (overrides?: Partial<AuthContextValue>): AuthContextValue => ({
  user: {
    id: 'user-admin-1',
    email: 'admin@campus.internal',
    roles: ['UniversityAdmin'],
    mfaCompleted: true,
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

describe('Create Venue Feature', () => {
  const sampleBuildings: BuildingDto[] = [
    {
      id: 'bld-eng',
      name: 'Engineering Complex',
      code: 'ENG',
      venueCount: 1,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T00:00:00Z',
    },
    {
      id: 'bld-sci',
      name: 'Science Block',
      code: 'SCI',
      venueCount: 0,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T00:00:00Z',
    },
  ];

  const existingVenue: VenueDto = {
    id: 'venue-jg-hall',
    name: 'Civil Auditorium (J.G. Hall)',
    code: 'JG-HALL',
    type: 'Central',
    managingUnit: 'General Administration / Student Welfare',
    capacity: 600,
    operatingHoursStart: '08:00',
    operatingHoursEnd: '20:00',
    minNoticeHours: 72,
    defaultSetupMinutes: 45,
    defaultCleanupMinutes: 30,
    maxBookingHours: 8,
    requiresEventApproval: true,
    generalRules: 'No food inside auditorium.',
    isActive: true,
    createdAtUtc: '2026-11-19T00:00:00Z',
    updatedAtUtc: '2026-11-19T00:00:00Z',
    managers: [],
    buildingId: 'bld-eng',
    buildingName: 'Engineering Complex',
    buildingCode: 'ENG',
  };

  beforeEach(() => {
    vi.restoreAllMocks();
    vi.mocked(useAuth).mockReturnValue(createMockAuth());
  });

  describe('createVenue API client', () => {
    const validPayload = {
      name: 'Engineering Seminar Hall',
      code: 'ENG-SEM-101',
      type: 'Departmental' as const,
      managingUnit: 'Faculty of Engineering',
      capacity: 140,
      operatingHoursStart: '08:00',
      operatingHoursEnd: '18:00',
      minNoticeHours: 24,
      defaultSetupMinutes: 15,
      defaultCleanupMinutes: 15,
      maxBookingHours: 6,
      requiresEventApproval: false,
      generalRules: 'Power off AV rack after session.',
      buildingId: 'bld-eng',
    };

    it('posts to /api/venues with CSRF header and returns created VenueDto', async () => {
      vi.spyOn(authApi, 'getCachedAntiforgeryToken').mockReturnValue('xsrf-test-token');
      const createdDto: VenueDto = {
        ...existingVenue,
        id: 'venue-new-1',
        name: validPayload.name,
        code: validPayload.code,
        type: validPayload.type,
        managingUnit: validPayload.managingUnit,
        capacity: validPayload.capacity,
      };

      const fetchSpy = vi.spyOn(globalThis, 'fetch').mockResolvedValue({
        ok: true,
        status: 201,
        json: async () => createdDto,
      } as Response);

      const result = await createVenue(validPayload);

      expect(result).toEqual(createdDto);
      expect(fetchSpy).toHaveBeenCalledWith(
        '/api/venues',
        expect.objectContaining({
          method: 'POST',
          credentials: 'include',
          headers: expect.objectContaining({
            'Content-Type': 'application/json',
            Accept: 'application/json',
            'X-XSRF-TOKEN': 'xsrf-test-token',
          }),
          body: JSON.stringify(validPayload),
        })
      );
    });

    it('throws VenueConflictError on 409 duplicate venue code and typed auth/forbidden/server errors', async () => {
      vi.spyOn(authApi, 'getCachedAntiforgeryToken').mockReturnValue('xsrf-test-token');

      vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce({
        ok: false,
        status: 409,
        json: async () => ({ message: "A venue with code 'ENG-SEM-101' already exists." }),
      } as Response);

      await expect(createVenue(validPayload)).rejects.toThrow(VenueConflictError);

      vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce({
        ok: false,
        status: 403,
        json: async () => ({}),
      } as Response);

      await expect(createVenue(validPayload)).rejects.toThrow(VenueForbiddenError);

      vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce({
        ok: false,
        status: 401,
        json: async () => ({}),
      } as Response);

      await expect(createVenue(validPayload)).rejects.toThrow(VenueAuthError);

      vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce({
        ok: false,
        status: 500,
        json: async () => ({ title: 'Internal Server Error', detail: 'Database timeout occurred.' }),
      } as Response);

      await expect(createVenue(validPayload)).rejects.toThrow('Database timeout occurred.');
    });
  });

  describe('CreateVenueModal validation, loading, and error states', () => {
    it('does not render when unauthorized (canCreateVenue=false)', () => {
      render(
        <CreateVenueModal
          isOpen
          canCreateVenue={false}
          buildings={sampleBuildings}
          onClose={vi.fn()}
          onCreated={vi.fn()}
        />
      );

      expect(screen.queryByTestId('create-venue-modal')).not.toBeInTheDocument();
    });

    it('renders all backend-supported CreateVenue fields and no unsupported invented fields', () => {
      render(
        <CreateVenueModal
          isOpen
          canCreateVenue
          buildings={sampleBuildings}
          onClose={vi.fn()}
          onCreated={vi.fn()}
        />
      );

      expect(screen.getByTestId('create-venue-name')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-code')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-type')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-managing-unit')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-building')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-capacity')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-op-start')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-op-end')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-min-notice')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-setup-minutes')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-cleanup-minutes')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-max-booking-hours')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-general-rules')).toBeInTheDocument();
      expect(screen.getByTestId('create-venue-requires-approval')).toBeInTheDocument();

      // Unsupported fields must not exist
      expect(screen.queryByLabelText(/Location/i)).not.toBeInTheDocument();
      expect(screen.queryByLabelText(/^Description/i)).not.toBeInTheDocument();
    });

    it('validates all required fields, numeric constraints, max lengths, and operating hours before submission', async () => {
      const createSpy = vi.spyOn(api, 'createVenue');
      const onCreated = vi.fn();

      render(
        <CreateVenueModal
          isOpen
          canCreateVenue
          buildings={sampleBuildings}
          onClose={vi.fn()}
          onCreated={onCreated}
        />
      );

      // Fill invalid values across all constrained fields
      fireEvent.change(screen.getByTestId('create-venue-name'), { target: { value: '   ' } });
      fireEvent.change(screen.getByTestId('create-venue-code'), { target: { value: '' } });
      fireEvent.change(screen.getByTestId('create-venue-managing-unit'), { target: { value: '  ' } });
      fireEvent.change(screen.getByTestId('create-venue-capacity'), { target: { value: '0' } });
      fireEvent.change(screen.getByTestId('create-venue-op-start'), { target: { value: '18:00' } });
      fireEvent.change(screen.getByTestId('create-venue-op-end'), { target: { value: '17:00' } });
      fireEvent.change(screen.getByTestId('create-venue-min-notice'), { target: { value: '-1' } });
      fireEvent.change(screen.getByTestId('create-venue-setup-minutes'), { target: { value: '-5' } });
      fireEvent.change(screen.getByTestId('create-venue-cleanup-minutes'), { target: { value: '12.5' } });
      fireEvent.change(screen.getByTestId('create-venue-max-booking-hours'), { target: { value: '25' } });
      fireEvent.change(screen.getByTestId('create-venue-general-rules'), {
        target: { value: 'a'.repeat(4001) },
      });

      fireEvent.click(screen.getByTestId('submit-create-venue'));

      expect(createSpy).not.toHaveBeenCalled();
      expect(onCreated).not.toHaveBeenCalled();
      expect(screen.getByTestId('create-venue-error')).toHaveTextContent(
        /fix the highlighted validation errors/i
      );
      expect(screen.getByTestId('error-create-venue-name')).toHaveTextContent(/Venue name is required/i);
      expect(screen.getByTestId('error-create-venue-code')).toHaveTextContent(/Venue code is required/i);
      expect(screen.getByTestId('error-create-venue-managing-unit')).toHaveTextContent(
        /Managing unit is required/i
      );
      expect(screen.getByTestId('error-create-venue-capacity')).toHaveTextContent(
        /greater than zero/i
      );
      expect(screen.getByTestId('error-create-venue-op-end')).toHaveTextContent(
        /end time must be after start time/i
      );
      expect(screen.getByTestId('error-create-venue-min-notice')).toHaveTextContent(
        /0 or more/i
      );
      expect(screen.getByTestId('error-create-venue-setup-minutes')).toHaveTextContent(
        /0 or more/i
      );
      expect(screen.getByTestId('error-create-venue-cleanup-minutes')).toHaveTextContent(
        /0 or more/i
      );
      expect(screen.getByTestId('error-create-venue-max-booking-hours')).toHaveTextContent(
        /between 1 and 24 hours/i
      );
      expect(screen.getByTestId('error-create-venue-general-rules')).toHaveTextContent(
        /cannot exceed 4000 characters/i
      );

      // Editing a field clears its field error
      fireEvent.change(screen.getByTestId('create-venue-name'), {
        target: { value: 'Valid Name' },
      });
      expect(screen.queryByTestId('error-create-venue-name')).not.toBeInTheDocument();
    });

    it('shows loading state while submitting and blocks duplicate submissions', async () => {
      let resolveCreate!: (venue: VenueDto) => void;
      const createPromise = new Promise<VenueDto>((resolve) => {
        resolveCreate = resolve;
      });
      const createSpy = vi.spyOn(api, 'createVenue').mockReturnValue(createPromise);
      const onCreated = vi.fn().mockResolvedValue(undefined);

      render(
        <CreateVenueModal
          isOpen
          canCreateVenue
          buildings={sampleBuildings}
          onClose={vi.fn()}
          onCreated={onCreated}
        />
      );

      fireEvent.change(screen.getByTestId('create-venue-name'), {
        target: { value: 'Physics Theatre' },
      });
      fireEvent.change(screen.getByTestId('create-venue-code'), {
        target: { value: 'phy-th-1' },
      });
      fireEvent.change(screen.getByTestId('create-venue-managing-unit'), {
        target: { value: 'Department of Physics' },
      });

      const submitBtn = screen.getByTestId('submit-create-venue');
      fireEvent.click(submitBtn);

      await waitFor(() => {
        expect(submitBtn).toBeDisabled();
        expect(submitBtn).toHaveTextContent(/Creating Venue/i);
        expect(screen.getByTestId('create-venue-name')).toBeDisabled();
      });

      // Second click while in flight must not re-submit
      fireEvent.click(submitBtn);
      expect(createSpy).toHaveBeenCalledTimes(1);

      const created: VenueDto = {
        ...existingVenue,
        id: 'venue-phy-1',
        name: 'Physics Theatre',
        code: 'PHY-TH-1',
      };
      resolveCreate(created);

      await waitFor(() => {
        expect(onCreated).toHaveBeenCalledWith(created);
      });
    });

    it('displays duplicate venue code conflict error and preserves form input', async () => {
      vi.spyOn(api, 'createVenue').mockRejectedValueOnce(
        new VenueConflictError("A venue with code 'JG-HALL' already exists.")
      );

      render(
        <CreateVenueModal
          isOpen
          canCreateVenue
          buildings={sampleBuildings}
          onClose={vi.fn()}
          onCreated={vi.fn()}
        />
      );

      fireEvent.change(screen.getByTestId('create-venue-name'), {
        target: { value: 'Duplicate Hall' },
      });
      fireEvent.change(screen.getByTestId('create-venue-code'), {
        target: { value: 'jg-hall' },
      });
      fireEvent.change(screen.getByTestId('create-venue-managing-unit'), {
        target: { value: 'General Admin' },
      });

      fireEvent.click(screen.getByTestId('submit-create-venue'));

      await waitFor(() => {
        expect(screen.getByTestId('create-venue-error')).toHaveTextContent(
          "A venue with code 'JG-HALL' already exists."
        );
        expect(screen.getByTestId('error-create-venue-code')).toHaveTextContent(
          "A venue with code 'JG-HALL' already exists."
        );
      });

      // Inputs remain preserved so the user can edit the code
      expect(screen.getByTestId('create-venue-name')).toHaveValue('Duplicate Hall');
      expect(screen.getByTestId('create-venue-code')).toHaveValue('jg-hall');
    });

    it('displays server error banner when creation fails unexpectedly', async () => {
      vi.spyOn(api, 'createVenue').mockRejectedValueOnce(
        new Error('Database connection interrupted.')
      );

      render(
        <CreateVenueModal
          isOpen
          canCreateVenue
          buildings={sampleBuildings}
          onClose={vi.fn()}
          onCreated={vi.fn()}
        />
      );

      fireEvent.change(screen.getByTestId('create-venue-name'), {
        target: { value: 'Architecture Studio' },
      });
      fireEvent.change(screen.getByTestId('create-venue-code'), {
        target: { value: 'ARCH-1' },
      });
      fireEvent.change(screen.getByTestId('create-venue-managing-unit'), {
        target: { value: 'Faculty of Architecture' },
      });

      fireEvent.click(screen.getByTestId('submit-create-venue'));

      await waitFor(() => {
        expect(screen.getByTestId('create-venue-error')).toHaveTextContent(
          'Database connection interrupted.'
        );
      });
      expect(screen.getByTestId('create-venue-name')).toHaveValue('Architecture Studio');
    });
  });

  describe('VenuesScreen Create Venue integration & role enforcement', () => {
    beforeEach(() => {
      vi.spyOn(api, 'fetchVenues').mockResolvedValue([existingVenue]);
      vi.spyOn(api, 'fetchBuildings').mockResolvedValue(sampleBuildings);
      vi.spyOn(api, 'fetchCalendarCoverages').mockResolvedValue([]);
      vi.spyOn(api, 'fetchCalendarBlocks').mockResolvedValue([]);
    });

    it('hides Create Venue button for unauthorized roles and UniversityAdmin without MFA', async () => {
      const unauthorizedUsers: Array<AuthContextValue> = [
        createMockAuth({ isAuthenticated: false, user: null }),
        createMockAuth({
          user: {
            id: 'u-part',
            email: 'student@campus.internal',
            roles: ['Participant'],
            mfaCompleted: false,
          },
        }),
        createMockAuth({
          user: {
            id: 'u-coord',
            email: 'coord@campus.internal',
            roles: ['EventCoordinator'],
            mfaCompleted: false,
          },
        }),
        createMockAuth({
          user: {
            id: 'u-fac',
            email: 'fac@campus.internal',
            roles: ['FacilityAdmin'],
            mfaCompleted: true,
          },
        }),
        createMockAuth({
          user: {
            id: 'u-admin-nomfa',
            email: 'admin@campus.internal',
            roles: ['UniversityAdmin'],
            mfaCompleted: false,
          },
        }),
      ];

      for (const authState of unauthorizedUsers) {
        vi.mocked(useAuth).mockReturnValue(authState);
        const { unmount } = render(<VenuesScreen />);

        await waitFor(() => {
          expect(screen.getByText('Civil Auditorium (J.G. Hall)')).toBeInTheDocument();
        });

        expect(screen.queryByTestId('open-create-venue-modal')).not.toBeInTheDocument();
        expect(screen.queryByTestId('create-venue-modal')).not.toBeInTheDocument();
        unmount();
      }
    });

    it('creates a venue as MFA-verified UniversityAdmin, refreshes list, and opens it in Venue Management', async () => {
      const newVenue: VenueDto = {
        id: 'venue-eng-sem-101',
        name: 'Engineering Seminar Hall',
        code: 'ENG-SEM-101',
        type: 'Departmental',
        managingUnit: 'Faculty of Engineering',
        capacity: 180,
        operatingHoursStart: '07:30',
        operatingHoursEnd: '19:30',
        minNoticeHours: 48,
        defaultSetupMinutes: 20,
        defaultCleanupMinutes: 15,
        maxBookingHours: 6,
        requiresEventApproval: false,
        generalRules: 'Keep whiteboard clean after sessions.',
        isActive: true,
        createdAtUtc: '2026-12-09T00:00:00Z',
        updatedAtUtc: '2026-12-09T00:00:00Z',
        managers: [],
        buildingId: 'bld-eng',
        buildingName: 'Engineering Complex',
        buildingCode: 'ENG',
      };

      let venueCatalog = [existingVenue];
      const fetchVenuesSpy = vi.spyOn(api, 'fetchVenues').mockImplementation(async () => [...venueCatalog]);
      const fetchBuildingsSpy = vi.spyOn(api, 'fetchBuildings').mockResolvedValue(sampleBuildings);
      const fetchCoveragesSpy = vi.spyOn(api, 'fetchCalendarCoverages').mockResolvedValue([]);
      const fetchBlocksSpy = vi.spyOn(api, 'fetchCalendarBlocks').mockResolvedValue([]);
      const createVenueSpy = vi.spyOn(api, 'createVenue').mockImplementation(async () => {
        venueCatalog = [existingVenue, newVenue];
        return newVenue;
      });

      render(<VenuesScreen />);

      await waitFor(() => {
        expect(screen.getByTestId('open-create-venue-modal')).toBeInTheDocument();
      });

      // Open Create Venue modal
      fireEvent.click(screen.getByTestId('open-create-venue-modal'));
      const modal = screen.getByTestId('create-venue-modal');
      expect(modal).toBeInTheDocument();

      // Fill all backend-supported fields
      fireEvent.change(within(modal).getByTestId('create-venue-name'), {
        target: { value: '  Engineering Seminar Hall  ' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-code'), {
        target: { value: ' eng-sem-101 ' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-type'), {
        target: { value: 'Departmental' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-managing-unit'), {
        target: { value: 'Faculty of Engineering' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-building'), {
        target: { value: 'bld-eng' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-capacity'), {
        target: { value: '180' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-op-start'), {
        target: { value: '07:30' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-op-end'), {
        target: { value: '19:30' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-min-notice'), {
        target: { value: '48' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-setup-minutes'), {
        target: { value: '20' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-cleanup-minutes'), {
        target: { value: '15' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-max-booking-hours'), {
        target: { value: '6' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-general-rules'), {
        target: { value: 'Keep whiteboard clean after sessions.' },
      });
      fireEvent.click(within(modal).getByTestId('create-venue-requires-approval'));

      fireEvent.click(within(modal).getByTestId('submit-create-venue'));

      await waitFor(() => {
        expect(createVenueSpy).toHaveBeenCalledWith({
          name: 'Engineering Seminar Hall',
          code: 'ENG-SEM-101',
          type: 'Departmental',
          managingUnit: 'Faculty of Engineering',
          buildingId: 'bld-eng',
          capacity: 180,
          operatingHoursStart: '07:30',
          operatingHoursEnd: '19:30',
          minNoticeHours: 48,
          defaultSetupMinutes: 20,
          defaultCleanupMinutes: 15,
          maxBookingHours: 6,
          requiresEventApproval: false,
          generalRules: 'Keep whiteboard clean after sessions.',
        });
      });

      // Modal closes, venue list & management data refresh, and new venue opens in Venue Management
      await waitFor(() => {
        expect(screen.queryByTestId('create-venue-modal')).not.toBeInTheDocument();
        expect(screen.getByTestId('managing-venue-select')).toHaveValue('venue-eng-sem-101');
        expect(
          screen.getByText(/Venue "Engineering Seminar Hall" \(ENG-SEM-101\) created successfully\./i)
        ).toBeInTheDocument();
      });

      expect(fetchVenuesSpy).toHaveBeenCalledTimes(2);
      expect(fetchBuildingsSpy.mock.calls.length).toBeGreaterThanOrEqual(2);
      expect(fetchCoveragesSpy).toHaveBeenCalledWith('venue-eng-sem-101');
      expect(fetchBlocksSpy).toHaveBeenCalledWith('venue-eng-sem-101');
      expect(screen.getByTestId('assign-building-select')).toHaveValue('bld-eng');

      // Switch to Venue Rules & Policies subview to confirm fields reflect new venue
      fireEvent.click(screen.getByRole('button', { name: /Venue Rules & Policies/i }));
      expect(
        screen.getByText(/Manage Venue Rules & Operating Parameters for Engineering Seminar Hall/i)
      ).toBeInTheDocument();

      // Switch back to Catalog & Availability to confirm refreshed venue list displays the created venue
      fireEvent.click(screen.getByRole('button', { name: /Catalog & Availability/i }));
      await waitFor(() => {
        expect(screen.getByText('Engineering Seminar Hall')).toBeInTheDocument();
        expect(screen.getByText('ENG-SEM-101')).toBeInTheDocument();
      });
    });

    it('supports creating an unassigned venue with empty generalRules (null buildingId and null generalRules)', async () => {
      const unassignedVenue: VenueDto = {
        ...existingVenue,
        id: 'venue-open-ground',
        name: 'Central Open Grounds',
        code: 'OPEN-GRD',
        type: 'Central',
        managingUnit: 'General Administration',
        capacity: 1500,
        operatingHoursStart: '08:00',
        operatingHoursEnd: '20:00',
        minNoticeHours: 24,
        defaultSetupMinutes: 30,
        defaultCleanupMinutes: 30,
        maxBookingHours: 8,
        requiresEventApproval: true,
        generalRules: null,
        buildingId: null,
        buildingName: null,
        buildingCode: null,
      };

      let venueCatalog = [existingVenue];
      vi.spyOn(api, 'fetchVenues').mockImplementation(async () => [...venueCatalog]);
      const createVenueSpy = vi.spyOn(api, 'createVenue').mockImplementation(async () => {
        venueCatalog = [existingVenue, unassignedVenue];
        return unassignedVenue;
      });

      render(<VenuesScreen />);

      await waitFor(() => {
        expect(screen.getByTestId('open-create-venue-modal')).toBeInTheDocument();
      });

      fireEvent.click(screen.getByTestId('open-create-venue-modal'));
      const modal = screen.getByTestId('create-venue-modal');

      fireEvent.change(within(modal).getByTestId('create-venue-name'), {
        target: { value: 'Central Open Grounds' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-code'), {
        target: { value: 'open-grd' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-managing-unit'), {
        target: { value: 'General Administration' },
      });
      fireEvent.change(within(modal).getByTestId('create-venue-capacity'), {
        target: { value: '1500' },
      });

      fireEvent.click(within(modal).getByTestId('submit-create-venue'));

      await waitFor(() => {
        expect(createVenueSpy).toHaveBeenCalledWith({
          name: 'Central Open Grounds',
          code: 'OPEN-GRD',
          type: 'Central',
          managingUnit: 'General Administration',
          buildingId: null,
          capacity: 1500,
          operatingHoursStart: '08:00',
          operatingHoursEnd: '20:00',
          minNoticeHours: 24,
          defaultSetupMinutes: 30,
          defaultCleanupMinutes: 30,
          maxBookingHours: 8,
          requiresEventApproval: true,
          generalRules: null,
        });
        expect(screen.getByTestId('managing-venue-select')).toHaveValue('venue-open-ground');
      });
    });
  });
});
