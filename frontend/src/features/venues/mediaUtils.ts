import type {
  VenueMediaCategory,
  VenueMediaDto,
  VenueMediaPublicationStatus,
} from './types';

export const VENUE_MEDIA_CATEGORIES: VenueMediaCategory[] = [
  'Interior',
  'Exterior',
  'Stage',
  'Seating',
  'Equipment',
  'Accessibility',
  'FloorPlan',
  'General',
];

export const VENUE_MEDIA_PUBLICATION_STATUSES: VenueMediaPublicationStatus[] = [
  'Published',
  'Draft',
];

export function formatFileSize(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

/**
 * Appends a version query parameter derived from updatedAtUtc so in-place media
 * replacements bypass stale browser HTTP caching for published images.
 */
export function getMediaContentUrl(
  item: Pick<VenueMediaDto, 'contentUrl' | 'updatedAtUtc'>
): string {
  const version = item.updatedAtUtc?.trim();
  if (!version) {
    return item.contentUrl;
  }

  const separator = item.contentUrl.includes('?') ? '&' : '?';
  return `${item.contentUrl}${separator}v=${encodeURIComponent(version)}`;
}
