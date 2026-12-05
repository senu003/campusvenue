import type { VenueMediaCategory, VenueMediaPublicationStatus } from './types';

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
