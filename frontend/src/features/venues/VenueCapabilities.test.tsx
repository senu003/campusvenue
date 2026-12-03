import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, fireEvent } from '@testing-library/react';
import { VenueCapabilitiesPanel } from './VenueCapabilitiesPanel';
import { VenueCapabilitiesEditor } from './VenueCapabilitiesEditor';
import { VenuesScreen } from './VenuesScreen';
import * as api from './api';
import * as usersApi from '../users/api';
import type {
  AccessibilityFeatureDto,
  EquipmentTypeDto,
  VenueCapabilitiesDto,
  VenueDto,
  VenueEquipmentDto,
  VenueAccessibilityFeatureDto,
} from './types';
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

describe('Venue Capabilities Components', () => {
  const sampleEquipmentCatalog: EquipmentTypeDto[] = [
    {
      id: 'eq-proj',
      name: '4K Laser Projector',
      code: 'PROJ-4K',
      description: 'High-lumen auditorium projector',
      isActive: true,
      assignedVenueCount: 1,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T00:00:00Z',
    },
    {
      id: 'eq-mic',
      name: 'Wireless Microphone',
      code: 'MIC-WL',
      description: 'Dual handheld wireless mics',
      isActive: true,
      assignedVenueCount: 0,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T00:00:00Z',
    },
  ];

  const sampleAccessibilityCatalog: AccessibilityFeatureDto[] = [
    {
      id: 'acc-ramp',
      name: 'Wheelchair Step-Free Access',
      code: 'ACC-STEPFREE',
      description: 'Step-free ramp entrance',
      isActive: true,
      assignedVenueCount: 1,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T00:00:00Z',
    },
    {
      id: 'acc-loop',
      name: 'Hearing Induction Loop',
      code: 'ACC-LOOP',
      description: 'Assistive listening system',
      isActive: true,
      assignedVenueCount: 0,
      createdAtUtc: '2026-12-01T00:00:00Z',
      updatedAtUtc: '2026-12-01T00:00:00Z',
    },
  ];

  const assignedEquipment: VenueEquipmentDto[] = [
    {
      id: 've-1',
      equipmentTypeId: 'eq-proj',
      name: '4K Laser Projector',
      code: 'PROJ-4K',
      description: 'High-lumen auditorium projector',
      isActive: true,
      quantity: 2,
      notes: 'Ceiling mounted',
      assignedAtUtc: '2026-12-02T00:00:00Z',
      updatedAtUtc: '2026-12-02T00:00:00Z',
    },
  ];

  const assignedAccessibility: VenueAccessibilityFeatureDto[] = [
    {
      id: 'va-1',
      accessibilityFeatureId: 'acc-ramp',
      name: 'Wheelchair Step-Free Access',
      code: 'ACC-STEPFREE',
      description: 'Step-free ramp entrance',
      isActive: true,
      notes: 'Main foyer entrance',
      assignedAtUtc: '2026-12-02T00:00:00Z',
      updatedAtUtc: '2026-12-02T00:00:00Z',
    },
  ];

  const sampleVenue: VenueDto = {
    id: 'venue-jg-hall',
    name: 'Civil Auditorium (J.G. Hall)',
    code: 'JG-HALL',
    type: 'Central',
    managingUnit: 'General Administration',
    capacity: 600,
    operatingHoursStart: '08:00',
    operatingHoursEnd: '20:00',
    minNoticeHours: 72,
    defaultSetupMinutes: 45,
    defaultCleanupMinutes: 30,
    maxBookingHours: 8,
    requiresEventApproval: true,
    generalRules: null,
    isActive: true,
    createdAtUtc: '2026-11-19T00:00:00Z',
    updatedAtUtc: '2026-11-19T00:00:00Z',
    managers: [
      {
        userId: 'fac-1',
        email: 'facility@campus.internal',
        displayName: 'Facility Staff',
        assignedAtUtc: '2026-11-20T00:00:00Z',
      },
    ],
    equipment: assignedEquipment,
    accessibilityFeatures: assignedAccessibility,
  };

  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it('VenueCapabilitiesPanel displays equipment quantities, accessibility features, loading, error, and empty states', () => {
    const { rerender } = render(
      <VenueCapabilitiesPanel
        venueName="J.G. Hall"
        equipment={[]}
        accessibilityFeatures={[]}
        loading
      />
    );
    expect(screen.getByTestId('venue-capabilities-loading')).toBeInTheDocument();

    const onRetry = vi.fn();
    rerender(
      <VenueCapabilitiesPanel
        venueName="J.G. Hall"
        equipment={[]}
        accessibilityFeatures={[]}
        error="Network failure"
        onRetry={onRetry}
      />
    );
    expect(screen.getByTestId('venue-capabilities-error')).toHaveTextContent('Network failure');
    fireEvent.click(screen.getByRole('button', { name: /Retry/i }));
    expect(onRetry).toHaveBeenCalledTimes(1);

    rerender(
      <VenueCapabilitiesPanel
        venueName="J.G. Hall"
        equipment={[]}
        accessibilityFeatures={[]}
      />
    );
    expect(screen.getByTestId('venue-capabilities-empty')).toBeInTheDocument();

    rerender(
      <VenueCapabilitiesPanel
        venueName="J.G. Hall"
        equipment={assignedEquipment}
        accessibilityFeatures={assignedAccessibility}
      />
    );
    expect(screen.getByTestId('panel-equipment-PROJ-4K')).toHaveTextContent('4K Laser Projector');
    expect(screen.getByTestId('panel-equipment-PROJ-4K')).toHaveTextContent('Qty: 2');
    expect(screen.getByTestId('panel-accessibility-ACC-STEPFREE')).toHaveTextContent('Wheelchair Step-Free Access');
  });

  it('VenueCapabilitiesEditor loads capabilities, allows adding/updating/saving assignments, and prevents duplicate submissions', async () => {
    const capsResponse: VenueCapabilitiesDto = {
      venueId: sampleVenue.id,
      equipment: assignedEquipment,
      accessibilityFeatures: assignedAccessibility,
    };

    vi.spyOn(api, 'fetchEquipmentTypes').mockResolvedValue(sampleEquipmentCatalog);
    vi.spyOn(api, 'fetchAccessibilityFeatures').mockResolvedValue(sampleAccessibilityCatalog);
    vi.spyOn(api, 'fetchVenueCapabilities').mockResolvedValue(capsResponse);

    let resolveSave!: (value: VenueDto) => void;
    const savePromise = new Promise<VenueDto>((resolve) => {
      resolveSave = resolve;
    });
    const replaceSpy = vi.spyOn(api, 'replaceVenueCapabilities').mockReturnValue(savePromise);
    const onVenueUpdated = vi.fn().mockResolvedValue(undefined);

    render(
      <VenueCapabilitiesEditor
        venue={sampleVenue}
        canManageVenue
        canManageCatalog={false}
        onVenueUpdated={onVenueUpdated}
      />
    );

    expect(screen.getByTestId('capabilities-editor-loading')).toBeInTheDocument();

    await waitFor(() => {
      expect(screen.getByTestId('editor-equipment-row-PROJ-4K')).toBeInTheDocument();
      expect(screen.getByTestId('editor-accessibility-row-ACC-STEPFREE')).toBeInTheDocument();
    });

    // Add Wireless Microphone with quantity 3
    fireEvent.change(screen.getByTestId('add-equipment-select'), { target: { value: 'eq-mic' } });
    fireEvent.change(screen.getByTestId('add-equipment-qty'), { target: { value: '3' } });
    fireEvent.click(screen.getByTestId('add-equipment-btn'));

    expect(screen.getByTestId('editor-equipment-row-MIC-WL')).toBeInTheDocument();

    // Add Hearing Induction Loop
    fireEvent.change(screen.getByTestId('add-accessibility-select'), { target: { value: 'acc-loop' } });
    fireEvent.click(screen.getByTestId('add-accessibility-btn'));
    expect(screen.getByTestId('editor-accessibility-row-ACC-LOOP')).toBeInTheDocument();

    // Submit save
    const saveBtn = screen.getByTestId('save-venue-capabilities-btn');
    fireEvent.click(saveBtn);

    // Button disables during flight (duplicate submission prevention)
    await waitFor(() => {
      expect(saveBtn).toBeDisabled();
      expect(replaceSpy).toHaveBeenCalledTimes(1);
    });

    expect(replaceSpy).toHaveBeenCalledWith(sampleVenue.id, {
      equipment: [
        { equipmentTypeId: 'eq-proj', quantity: 2, notes: 'Ceiling mounted' },
        { equipmentTypeId: 'eq-mic', quantity: 3, notes: null },
      ],
      accessibilityFeatures: [
        { accessibilityFeatureId: 'acc-ramp', notes: 'Main foyer entrance' },
        { accessibilityFeatureId: 'acc-loop', notes: null },
      ],
    });

    // Resolve save
    resolveSave({
      ...sampleVenue,
      equipment: [
        ...assignedEquipment,
        {
          id: 've-2',
          equipmentTypeId: 'eq-mic',
          name: 'Wireless Microphone',
          code: 'MIC-WL',
          description: 'Dual handheld wireless mics',
          isActive: true,
          quantity: 3,
          notes: null,
          assignedAtUtc: '2026-12-03T00:00:00Z',
          updatedAtUtc: '2026-12-03T00:00:00Z',
        },
      ],
    });

    await waitFor(() => {
      expect(screen.getByTestId('capabilities-save-success')).toBeInTheDocument();
      expect(onVenueUpdated).toHaveBeenCalledTimes(1);
    });
  });

  it('VenueCapabilitiesEditor displays error state when loading fails and read-only view when user lacks permission', async () => {
    vi.spyOn(api, 'fetchEquipmentTypes').mockRejectedValueOnce(new Error('Catalog service unavailable'));
    vi.spyOn(api, 'fetchAccessibilityFeatures').mockResolvedValueOnce([]);
    vi.spyOn(api, 'fetchVenueCapabilities').mockResolvedValueOnce({
      venueId: sampleVenue.id,
      equipment: [],
      accessibilityFeatures: [],
    });

    const { unmount } = render(
      <VenueCapabilitiesEditor
        venue={sampleVenue}
        canManageVenue
        canManageCatalog={false}
        onVenueUpdated={vi.fn()}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId('capabilities-editor-error')).toHaveTextContent('Catalog service unavailable');
    });

    unmount();

    // Render as unassigned FacilityAdmin (canManageVenue = false)
    vi.spyOn(api, 'fetchEquipmentTypes').mockResolvedValue(sampleEquipmentCatalog);
    vi.spyOn(api, 'fetchAccessibilityFeatures').mockResolvedValue(sampleAccessibilityCatalog);
    vi.spyOn(api, 'fetchVenueCapabilities').mockResolvedValue({
      venueId: sampleVenue.id,
      equipment: assignedEquipment,
      accessibilityFeatures: assignedAccessibility,
    });

    render(
      <VenueCapabilitiesEditor
        venue={sampleVenue}
        canManageVenue={false}
        canManageCatalog={false}
        onVenueUpdated={vi.fn()}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId('capabilities-readonly-badge')).toBeInTheDocument();
      expect(screen.queryByTestId('save-venue-capabilities-btn')).not.toBeInTheDocument();
      expect(screen.queryByTestId('capabilities-catalog-section')).not.toBeInTheDocument();
      expect(screen.getByTestId('venue-capabilities-panel')).toBeInTheDocument();
    });
  });

  it('VenueCapabilitiesEditor renders global catalog management for UniversityAdmin with MFA', async () => {
    vi.spyOn(api, 'fetchEquipmentTypes').mockResolvedValue(sampleEquipmentCatalog);
    vi.spyOn(api, 'fetchAccessibilityFeatures').mockResolvedValue(sampleAccessibilityCatalog);
    vi.spyOn(api, 'fetchVenueCapabilities').mockResolvedValue({
      venueId: sampleVenue.id,
      equipment: assignedEquipment,
      accessibilityFeatures: assignedAccessibility,
    });

    const createEqSpy = vi.spyOn(api, 'createEquipmentType').mockResolvedValue({
      id: 'eq-stage',
      name: 'Stage Podium',
      code: 'PODIUM',
      description: 'Portable lectern',
      isActive: true,
      assignedVenueCount: 0,
      createdAtUtc: '2026-12-03T00:00:00Z',
      updatedAtUtc: '2026-12-03T00:00:00Z',
    });

    render(
      <VenueCapabilitiesEditor
        venue={sampleVenue}
        canManageVenue
        canManageCatalog
        onVenueUpdated={vi.fn()}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId('capabilities-catalog-section')).toBeInTheDocument();
      expect(screen.getByTestId('catalog-row-PROJ-4K')).toBeInTheDocument();
    });

    fireEvent.change(screen.getByTestId('catalog-item-name'), { target: { value: 'Stage Podium' } });
    fireEvent.change(screen.getByTestId('catalog-item-code'), { target: { value: 'podium' } });
    fireEvent.change(screen.getByTestId('catalog-item-description'), { target: { value: 'Portable lectern' } });
    fireEvent.click(screen.getByTestId('catalog-submit-btn'));

    await waitFor(() => {
      expect(createEqSpy).toHaveBeenCalledWith({
        name: 'Stage Podium',
        code: 'podium',
        description: 'Portable lectern',
      });
      expect(screen.getByTestId('catalog-success-banner')).toHaveTextContent('Stage Podium');
    });
  });

  it('VenuesScreen integrates capability display in catalog and capability management subview for authorized staff', async () => {
    vi.mocked(useAuth).mockReturnValue(
      createMockAuth({
        user: {
          id: 'fac-1',
          email: 'facility@campus.internal',
          roles: ['FacilityAdmin'],
          mfaCompleted: false,
        },
      })
    );

    vi.spyOn(api, 'fetchVenues').mockResolvedValue([sampleVenue]);
    vi.spyOn(api, 'fetchBuildings').mockResolvedValue([]);
    vi.spyOn(api, 'fetchCalendarCoverages').mockResolvedValue([]);
    vi.spyOn(api, 'fetchCalendarBlocks').mockResolvedValue([]);
    vi.spyOn(api, 'fetchReviewQueue').mockResolvedValue([]);
    vi.spyOn(api, 'fetchEquipmentTypes').mockResolvedValue(sampleEquipmentCatalog);
    vi.spyOn(api, 'fetchAccessibilityFeatures').mockResolvedValue(sampleAccessibilityCatalog);
    vi.spyOn(api, 'fetchVenueCapabilities').mockResolvedValue({
      venueId: sampleVenue.id,
      equipment: assignedEquipment,
      accessibilityFeatures: assignedAccessibility,
    });
    vi.spyOn(usersApi, 'fetchUserDirectory').mockResolvedValue({
      items: [],
      page: 1,
      pageSize: 20,
      totalCount: 0,
      totalPages: 0,
    });

    render(<VenuesScreen />);

    // Catalog view shows compact chips and detail panel with quantities & accessibility
    await waitFor(() => {
      expect(screen.getByTestId('venue-equipment-chip-PROJ-4K')).toHaveTextContent('×2');
      expect(screen.getByTestId('venue-accessibility-chip-ACC-STEPFREE')).toHaveTextContent('Wheelchair Step-Free Access');
      expect(screen.getByTestId('venue-capabilities-panel')).toBeInTheDocument();
    });

    // Switch to Calendar & Rules -> Capabilities subview
    fireEvent.click(screen.getByText(/Calendar & Rules/i));
    await waitFor(() => {
      expect(screen.getByTestId('tab-subview-capabilities')).toBeInTheDocument();
    });
    fireEvent.click(screen.getByTestId('tab-subview-capabilities'));

    await waitFor(() => {
      expect(screen.getByTestId('venue-capabilities-editor')).toBeInTheDocument();
      expect(screen.getByTestId('save-venue-capabilities-btn')).toBeInTheDocument();
      // FacilityAdmin cannot access Global Catalog section
      expect(screen.queryByTestId('capabilities-catalog-section')).not.toBeInTheDocument();
    });
  });
});
