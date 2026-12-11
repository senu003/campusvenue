import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor, fireEvent } from '@testing-library/react';
import { VenueMediaGallery } from './VenueMediaGallery';
import { VenueMediaUploader } from './VenueMediaUploader';
import { VenueMediaManager } from './VenueMediaManager';
import { VenuesScreen } from './VenuesScreen';
import { getMediaContentUrl } from './mediaUtils';
import * as api from './api';
import * as usersApi from '../users/api';
import type { VenueDto, VenueMediaDto } from './types';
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

describe('Venue Media Components', () => {
  const sampleMedia: VenueMediaDto[] = [
    {
      id: 'media-1',
      venueId: 'venue-jg-hall',
      originalFileName: 'auditorium-stage.jpg',
      contentType: 'image/jpeg',
      sizeBytes: 245760,
      width: 1920,
      height: 1080,
      sortOrder: 0,
      isCover: true,
      caption: 'Main auditorium stage and podium setup',
      altText: 'View of the main stage inside J.G. Hall',
      category: 'Stage',
      publicationStatus: 'Published',
      uploadedAtUtc: '2026-12-03T10:00:00Z',
      updatedAtUtc: '2026-12-03T10:00:00Z',
      contentUrl: '/api/venues/venue-jg-hall/media/media-1/content',
    },
    {
      id: 'media-2',
      venueId: 'venue-jg-hall',
      originalFileName: 'auditorium-seating.png',
      contentType: 'image/png',
      sizeBytes: 512000,
      width: 1600,
      height: 900,
      sortOrder: 1,
      isCover: false,
      caption: null,
      altText: null,
      category: 'Seating',
      publicationStatus: 'Published',
      uploadedAtUtc: '2026-12-03T10:05:00Z',
      updatedAtUtc: '2026-12-03T10:05:00Z',
      contentUrl: '/api/venues/venue-jg-hall/media/media-2/content',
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
    media: sampleMedia,
  };

  beforeEach(() => {
    vi.restoreAllMocks();
    vi.mocked(useAuth).mockReturnValue(createMockAuth());
  });

  it('renders gallery loading, error with retry, empty state, metadata, alt text, and interactive lightbox', () => {
    const onRetry = vi.fn();

    const { rerender } = render(<VenueMediaGallery media={[]} loading />);
    expect(screen.getByTestId('venue-media-loading')).toBeInTheDocument();

    rerender(<VenueMediaGallery media={[]} error="Unable to load photographs" onRetry={onRetry} />);
    expect(screen.getByTestId('venue-media-error')).toHaveTextContent('Unable to load photographs');
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(onRetry).toHaveBeenCalledTimes(1);

    rerender(<VenueMediaGallery venueName="J.G. Hall" media={[]} />);
    expect(screen.getByTestId('venue-media-empty')).toHaveTextContent('No photographs uploaded for J.G. Hall');

    rerender(<VenueMediaGallery venueName="J.G. Hall" media={sampleMedia} />);
    expect(screen.getByTestId('venue-media-gallery')).toBeInTheDocument();
    expect(screen.getByTestId('gallery-cover-badge')).toHaveTextContent('Cover Photo');
    expect(screen.getByTestId('gallery-active-image')).toHaveAttribute('src', getMediaContentUrl(sampleMedia[0]));
    expect(screen.getByTestId('gallery-active-image')).toHaveAttribute('alt', 'View of the main stage inside J.G. Hall');
    expect(screen.getByTestId('gallery-active-category')).toHaveTextContent('Stage');
    expect(screen.getByTestId('gallery-active-caption')).toHaveTextContent('Main auditorium stage and podium setup');

    // Switch via thumbnail
    fireEvent.click(screen.getByTestId('gallery-thumb-media-2'));
    expect(screen.getByTestId('gallery-active-image')).toHaveAttribute('src', getMediaContentUrl(sampleMedia[1]));
    expect(screen.getByTestId('gallery-active-category')).toHaveTextContent('Seating');

    // Open and close lightbox
    fireEvent.click(screen.getByTestId('gallery-open-lightbox'));
    expect(screen.getByTestId('gallery-lightbox-modal')).toBeInTheDocument();
    fireEvent.click(screen.getByTestId('gallery-close-lightbox'));
    expect(screen.queryByTestId('gallery-lightbox-modal')).not.toBeInTheDocument();
  });

  it('queues files with previews, blocks invalid types, shows upload progress, and submits with category/status', async () => {
    const createObjectUrlMock = vi.fn(() => 'blob:mock-preview-1');
    const revokeObjectUrlMock = vi.fn();
    vi.stubGlobal('URL', {
      ...URL,
      createObjectURL: createObjectUrlMock,
      revokeObjectURL: revokeObjectUrlMock,
    });

    const uploadSpy = vi.spyOn(api, 'uploadVenueMedia').mockImplementation(async (_venueId, _files, onProgress) => {
      onProgress?.(60);
      return [sampleMedia[0]];
    });
    const onUploadCompleted = vi.fn();

    render(
      <VenueMediaUploader
        venueId="venue-jg-hall"
        existingCount={0}
        onUploadCompleted={onUploadCompleted}
      />
    );

    fireEvent.change(screen.getByTestId('upload-category-select'), { target: { value: 'Exterior' } });
    fireEvent.change(screen.getByTestId('upload-status-select'), { target: { value: 'Draft' } });

    const fileInput = screen.getByTestId('media-file-input');

    // Invalid file extension/MIME rejected in queue
    const badFile = new File(['<svg></svg>'], 'diagram.svg', { type: 'image/svg+xml' });
    fireEvent.change(fileInput, { target: { files: [badFile] } });
    expect(screen.getByTestId('queued-file-diagram.svg')).toHaveTextContent('Unsupported format');
    expect(screen.getByTestId('submit-media-upload-btn')).toBeDisabled();

    // Remove invalid file and add valid PNG
    fireEvent.click(screen.getByRole('button', { name: 'Remove diagram.svg from queue' }));
    const goodFile = new File([new Uint8Array([0x89, 0x50, 0x4e, 0x47])], 'hall.png', { type: 'image/png' });
    fireEvent.change(fileInput, { target: { files: [goodFile] } });

    expect(screen.getByTestId('queued-file-hall.png')).toBeInTheDocument();
    expect(screen.getByAltText('Preview of hall.png')).toHaveAttribute('src', 'blob:mock-preview-1');

    fireEvent.click(screen.getByTestId('submit-media-upload-btn'));

    await waitFor(() => {
      expect(uploadSpy).toHaveBeenCalledWith(
        'venue-jg-hall',
        [goodFile],
        expect.any(Function),
        { category: 'Exterior', publicationStatus: 'Draft' }
      );
      expect(onUploadCompleted).toHaveBeenCalledTimes(1);
    });
    expect(screen.getByTestId('media-upload-success')).toHaveTextContent('Uploaded 1 photograph successfully');
  });

  it('supports cover selection, reordering, metadata editing, replacement, and delete confirmation in VenueMediaManager', async () => {
    let currentMedia = [...sampleMedia];
    vi.spyOn(api, 'fetchVenueMedia').mockImplementation(async () => [...currentMedia]);
    const setCoverSpy = vi.spyOn(api, 'setVenueCoverMedia').mockImplementation(async (_v, id) => {
      currentMedia = currentMedia.map((m) => ({ ...m, isCover: m.id === id }));
      return [...currentMedia];
    });
    const reorderSpy = vi.spyOn(api, 'reorderVenueMedia').mockImplementation(async (_v, payload) => {
      currentMedia = payload.orderedMediaIds.map((id, idx) => ({
        ...currentMedia.find((m) => m.id === id)!,
        sortOrder: idx,
      }));
      return [...currentMedia];
    });
    const updateMetadataSpy = vi.spyOn(api, 'updateVenueMediaMetadata').mockImplementation(async (_v, id, payload) => {
      currentMedia = currentMedia.map((m) =>
        m.id === id
          ? {
              ...m,
              caption: payload.caption,
              altText: payload.altText,
              category: payload.category,
              publicationStatus: payload.publicationStatus,
              isCover: payload.publicationStatus === 'Draft' ? false : m.isCover,
            }
          : m
      );
      return currentMedia.find((m) => m.id === id)!;
    });
    const replaceSpy = vi.spyOn(api, 'replaceVenueMedia').mockResolvedValue({
      ...sampleMedia[0],
      originalFileName: 'replaced-stage.webp',
      contentType: 'image/webp',
      updatedAtUtc: '2026-12-03T11:30:00Z',
    });
    const deleteSpy = vi.spyOn(api, 'deleteVenueMedia').mockImplementation(async (_v, id) => {
      currentMedia = currentMedia.filter((m) => m.id !== id);
    });
    const onVenueUpdated = vi.fn().mockResolvedValue(undefined);

    render(
      <VenueMediaManager
        venue={sampleVenue}
        canManageVenue
        onVenueUpdated={onVenueUpdated}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId('media-manager-grid')).toBeInTheDocument();
    });

    // Metadata editing (caption, alt text, category, publication status -> Draft disables Set Cover)
    fireEvent.click(screen.getByTestId('edit-metadata-media-2'));
    fireEvent.change(screen.getByTestId('caption-input-media-2'), { target: { value: 'Updated seating caption' } });
    fireEvent.change(screen.getByTestId('alt-input-media-2'), { target: { value: 'Balcony seats view' } });
    fireEvent.change(screen.getByTestId('category-input-media-2'), { target: { value: 'Accessibility' } });
    fireEvent.change(screen.getByTestId('status-input-media-2'), { target: { value: 'Draft' } });
    fireEvent.click(screen.getByTestId('save-metadata-media-2'));

    await waitFor(() => {
      expect(updateMetadataSpy).toHaveBeenCalledWith('venue-jg-hall', 'media-2', {
        caption: 'Updated seating caption',
        altText: 'Balcony seats view',
        category: 'Accessibility',
        publicationStatus: 'Draft',
      });
      expect(screen.getByTestId('status-badge-media-2')).toHaveTextContent('Draft');
      expect(screen.getByTestId('caption-media-2')).toHaveTextContent('Updated seating caption');
      expect(screen.getByTestId('set-cover-media-2')).toBeDisabled();
    });

    // Publish media-2 again so Set Cover is enabled
    fireEvent.click(screen.getByTestId('edit-metadata-media-2'));
    fireEvent.change(screen.getByTestId('status-input-media-2'), { target: { value: 'Published' } });
    fireEvent.click(screen.getByTestId('save-metadata-media-2'));

    await waitFor(() => {
      expect(screen.getByTestId('set-cover-media-2')).not.toBeDisabled();
    });

    // Cover selection
    fireEvent.click(screen.getByTestId('set-cover-media-2'));
    await waitFor(() => {
      expect(setCoverSpy).toHaveBeenCalledWith('venue-jg-hall', 'media-2');
      expect(screen.getByTestId('cover-badge-media-2')).toBeInTheDocument();
    });

    // Reorder: move media-2 up
    fireEvent.click(screen.getByTestId('move-up-media-2'));
    await waitFor(() => {
      expect(reorderSpy).toHaveBeenCalledWith('venue-jg-hall', {
        orderedMediaIds: ['media-2', 'media-1'],
      });
    });

    // Replace media-1 and verify cache-busting src version updates immediately
    const replacementFile = new File([new Uint8Array([1, 2, 3])], 'replaced-stage.webp', { type: 'image/webp' });
    fireEvent.change(screen.getByTestId('replace-input-media-1'), { target: { files: [replacementFile] } });
    await waitFor(() => {
      expect(replaceSpy).toHaveBeenCalledWith('venue-jg-hall', 'media-1', replacementFile);
      expect(screen.getByText('replaced-stage.webp')).toBeInTheDocument();
      const replacedCardImg = screen.getByTestId('media-card-media-1').querySelector('img');
      expect(replacedCardImg).toHaveAttribute(
        'src',
        '/api/venues/venue-jg-hall/media/media-1/content?v=2026-12-03T11%3A30%3A00Z'
      );
    });

    // Delete with confirmation
    fireEvent.click(screen.getByTestId('delete-media-media-2'));
    expect(screen.getByTestId('delete-confirm-box-media-2')).toBeInTheDocument();
    expect(deleteSpy).not.toHaveBeenCalled();

    fireEvent.click(screen.getByTestId('confirm-delete-media-2'));
    await waitFor(() => {
      expect(deleteSpy).toHaveBeenCalledWith('venue-jg-hall', 'media-2');
      expect(onVenueUpdated).toHaveBeenCalled();
    });
  });

  it('handles manager loading/error states and enforces read-only mode for unassigned FacilityAdmin', async () => {
    vi.spyOn(api, 'fetchVenueMedia')
      .mockRejectedValueOnce(new Error('Network failure'))
      .mockResolvedValueOnce(sampleMedia);

    const { rerender } = render(
      <VenueMediaManager
        venue={sampleVenue}
        canManageVenue={false}
        onVenueUpdated={vi.fn().mockResolvedValue(undefined)}
      />
    );

    expect(screen.getByTestId('media-manager-loading')).toBeInTheDocument();

    await waitFor(() => {
      expect(screen.getByTestId('media-manager-error')).toHaveTextContent('Network failure');
    });

    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    await waitFor(() => {
      expect(screen.getByTestId('venue-media-gallery')).toBeInTheDocument();
    });

    expect(screen.getByTestId('media-readonly-badge')).toBeInTheDocument();
    expect(screen.queryByTestId('venue-media-uploader')).not.toBeInTheDocument();
    expect(screen.queryByTestId('delete-media-media-1')).not.toBeInTheDocument();

    // Empty state for authorized manager
    vi.spyOn(api, 'fetchVenueMedia').mockResolvedValueOnce([]);
    rerender(
      <VenueMediaManager
        venue={{ ...sampleVenue, id: 'venue-empty', media: [] }}
        canManageVenue
        onVenueUpdated={vi.fn().mockResolvedValue(undefined)}
      />
    );

    await waitFor(() => {
      expect(screen.getByTestId('media-manager-empty')).toBeInTheDocument();
    });
  });

  it('integrates Photo Gallery cleanly into VenuesScreen catalog and management tabs', async () => {
    vi.spyOn(api, 'fetchVenues').mockResolvedValue([sampleVenue]);
    vi.spyOn(api, 'fetchBuildings').mockResolvedValue([]);
    vi.spyOn(api, 'fetchCalendarCoverages').mockResolvedValue([]);
    vi.spyOn(api, 'fetchCalendarBlocks').mockResolvedValue([]);
    vi.spyOn(api, 'fetchVenueMedia').mockResolvedValue(sampleMedia);
    vi.spyOn(usersApi, 'fetchUserDirectory').mockResolvedValue({
      items: [],
      totalCount: 0,
      page: 1,
      pageSize: 20,
      totalPages: 0,
    });

    render(<VenuesScreen />);

    await waitFor(() => {
      expect(screen.getByTestId('venue-media-compact')).toBeInTheDocument();
      expect(screen.getByTestId('venue-media-gallery')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByRole('button', { name: /Calendar & Rules/i }));
    await waitFor(() => {
      expect(screen.getByTestId('tab-subview-media')).toBeInTheDocument();
    });

    fireEvent.click(screen.getByTestId('tab-subview-media'));
    await waitFor(() => {
      expect(screen.getByTestId('venue-media-manager')).toBeInTheDocument();
      expect(screen.getByTestId('venue-media-uploader')).toBeInTheDocument();
    });
  });

  it('builds cache-busted media content URLs for gallery and manager images', () => {
    expect(
      getMediaContentUrl({
        contentUrl: '/api/venues/v1/media/m1/content',
        updatedAtUtc: '2026-12-09T12:00:00Z',
      })
    ).toBe('/api/venues/v1/media/m1/content?v=2026-12-09T12%3A00%3A00Z');

    expect(
      getMediaContentUrl({
        contentUrl: '/api/venues/v1/media/m1/content?size=thumb',
        updatedAtUtc: '2026-12-09T12:00:00Z',
      })
    ).toBe('/api/venues/v1/media/m1/content?size=thumb&v=2026-12-09T12%3A00%3A00Z');

    expect(
      getMediaContentUrl({
        contentUrl: '/api/venues/v1/media/m1/content',
        updatedAtUtc: '   ',
      })
    ).toBe('/api/venues/v1/media/m1/content');
  });
});
