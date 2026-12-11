import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  AlertTriangle,
  ArrowDown,
  ArrowUp,
  CheckCircle2,
  Edit2,
  Image as ImageIcon,
  RefreshCw,
  Replace,
  Save,
  Star,
  Trash2,
} from 'lucide-react';
import type {
  VenueDto,
  VenueMediaCategory,
  VenueMediaDto,
  VenueMediaPublicationStatus,
} from './types';
import {
  deleteVenueMedia,
  fetchVenueMedia,
  reorderVenueMedia,
  replaceVenueMedia,
  setVenueCoverMedia,
  updateVenueMediaMetadata,
} from './api';
import { VenueMediaGallery } from './VenueMediaGallery';
import {
  VENUE_MEDIA_CATEGORIES,
  VENUE_MEDIA_PUBLICATION_STATUSES,
  formatFileSize,
  getMediaContentUrl,
} from './mediaUtils';
import { VenueMediaUploader } from './VenueMediaUploader';

interface VenueMediaManagerProps {
  venue: VenueDto;
  canManageVenue: boolean;
  onVenueUpdated: () => Promise<void>;
}

export const VenueMediaManager: React.FC<VenueMediaManagerProps> = ({
  venue,
  canManageVenue,
  onVenueUpdated,
}) => {
  const [media, setMedia] = useState<VenueMediaDto[]>(() =>
    [...(venue.media ?? [])].sort((a, b) => a.sortOrder - b.sortOrder)
  );
  const [loading, setLoading] = useState<boolean>(true);
  const [loadError, setLoadError] = useState<string | null>(null);
  const [actionBusyId, setActionBusyId] = useState<string | null>(null);
  const [actionError, setActionError] = useState<string | null>(null);
  const [actionSuccess, setActionSuccess] = useState<string | null>(null);
  const [pendingDeleteId, setPendingDeleteId] = useState<string | null>(null);

  // Inline metadata editor state
  const [editingMetadataId, setEditingMetadataId] = useState<string | null>(null);
  const [captionInput, setCaptionInput] = useState<string>('');
  const [altTextInput, setAltTextInput] = useState<string>('');
  const [categoryInput, setCategoryInput] = useState<VenueMediaCategory>('Interior');
  const [statusInput, setStatusInput] = useState<VenueMediaPublicationStatus>('Published');

  const replaceInputRefs = useRef<Record<string, HTMLInputElement | null>>({});

  const loadMedia = useCallback(async () => {
    setLoading(true);
    setLoadError(null);
    try {
      const items = await fetchVenueMedia(venue.id);
      setMedia([...items].sort((a, b) => a.sortOrder - b.sortOrder));
    } catch (err: unknown) {
      setLoadError(err instanceof Error ? err.message : 'Failed to load venue photographs.');
    } finally {
      setLoading(false);
    }
  }, [venue.id]);

  useEffect(() => {
    let ignore = false;

    async function loadInitial() {
      try {
        const items = await fetchVenueMedia(venue.id);
        if (!ignore) {
          setMedia([...items].sort((a, b) => a.sortOrder - b.sortOrder));
          setLoadError(null);
          setLoading(false);
        }
      } catch (err: unknown) {
        if (!ignore) {
          setLoadError(err instanceof Error ? err.message : 'Failed to load venue photographs.');
          setLoading(false);
        }
      }
    }

    void loadInitial();

    return () => {
      ignore = true;
    };
  }, [venue.id]);

  const handleUploadCompleted = async () => {
    setActionError(null);
    setActionSuccess(null);
    await Promise.all([loadMedia(), onVenueUpdated()]);
  };

  const handleSetCover = async (item: VenueMediaDto) => {
    if (!canManageVenue || actionBusyId) return;
    setActionBusyId(item.id);
    setActionError(null);
    setActionSuccess(null);

    try {
      const updated = await setVenueCoverMedia(venue.id, item.id);
      setMedia([...updated].sort((a, b) => a.sortOrder - b.sortOrder));
      setActionSuccess(`"${item.originalFileName}" is now set as the cover photograph.`);
      await onVenueUpdated();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to update cover photograph.');
    } finally {
      setActionBusyId(null);
    }
  };

  const handleMove = async (index: number, direction: -1 | 1) => {
    const targetIndex = index + direction;
    if (!canManageVenue || actionBusyId || targetIndex < 0 || targetIndex >= media.length) return;

    const reordered = [...media];
    const [moved] = reordered.splice(index, 1);
    reordered.splice(targetIndex, 0, moved);

    setActionBusyId(moved.id);
    setActionError(null);
    setActionSuccess(null);

    try {
      const updated = await reorderVenueMedia(venue.id, {
        orderedMediaIds: reordered.map((item) => item.id),
      });
      setMedia([...updated].sort((a, b) => a.sortOrder - b.sortOrder));
      setActionSuccess('Gallery photograph order updated.');
      await onVenueUpdated();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to reorder photographs.');
    } finally {
      setActionBusyId(null);
    }
  };

  const handleReplaceFileSelected = async (
    item: VenueMediaDto,
    event: React.ChangeEvent<HTMLInputElement>
  ) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file || !canManageVenue || actionBusyId) return;

    setActionBusyId(item.id);
    setActionError(null);
    setActionSuccess(null);

    try {
      const updatedItem = await replaceVenueMedia(venue.id, item.id, file);
      setMedia((prev) =>
        prev
          .map((existing) => (existing.id === item.id ? updatedItem : existing))
          .sort((a, b) => a.sortOrder - b.sortOrder)
      );
      setActionSuccess(`Replaced photograph with "${updatedItem.originalFileName}".`);
      await onVenueUpdated();
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to replace photograph.');
    } finally {
      setActionBusyId(null);
    }
  };

  const handleStartEditMetadata = (item: VenueMediaDto) => {
    setPendingDeleteId(null);
    setEditingMetadataId(item.id);
    setCaptionInput(item.caption ?? '');
    setAltTextInput(item.altText ?? '');
    setCategoryInput(item.category);
    setStatusInput(item.publicationStatus);
    setActionError(null);
    setActionSuccess(null);
  };

  const handleSaveMetadata = async (item: VenueMediaDto) => {
    if (!canManageVenue || actionBusyId) return;
    setActionBusyId(item.id);
    setActionError(null);
    setActionSuccess(null);

    try {
      await updateVenueMediaMetadata(venue.id, item.id, {
        caption: captionInput.trim() || null,
        altText: altTextInput.trim() || null,
        category: categoryInput,
        publicationStatus: statusInput,
      });
      setEditingMetadataId(null);
      setActionSuccess(`Updated metadata for "${item.originalFileName}".`);
      await Promise.all([loadMedia(), onVenueUpdated()]);
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to update photograph metadata.');
    } finally {
      setActionBusyId(null);
    }
  };

  const handleConfirmDelete = async (item: VenueMediaDto) => {
    if (!canManageVenue || actionBusyId) return;
    setActionBusyId(item.id);
    setActionError(null);
    setActionSuccess(null);

    try {
      await deleteVenueMedia(venue.id, item.id);
      setPendingDeleteId(null);
      setActionSuccess(`Deleted photograph "${item.originalFileName}".`);
      await Promise.all([loadMedia(), onVenueUpdated()]);
    } catch (err: unknown) {
      setActionError(err instanceof Error ? err.message : 'Failed to delete photograph.');
    } finally {
      setActionBusyId(null);
    }
  };

  return (
    <section
      data-testid="venue-media-manager"
      className="bg-white p-5 rounded-lg border border-gray-200 shadow-sm space-y-5"
    >
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-2 border-b border-gray-100 pb-3">
        <div>
          <h3 className="text-sm font-bold text-gray-900 flex items-center gap-1.5">
            <ImageIcon className="h-4 w-4 text-indigo-600" />
            Manage Venue Photo Gallery — {venue.name} ({venue.code})
          </h3>
          <p className="text-xs text-gray-500 mt-0.5">
            Upload verified photographs, edit captions and alt text, manage draft/published status, select the cover image, reorder, replace, or remove photos.
          </p>
        </div>
        {!canManageVenue && (
          <span
            data-testid="media-readonly-badge"
            className="inline-flex items-center gap-1 text-xs font-semibold px-2.5 py-1 rounded-full bg-amber-100 text-amber-800 self-start sm:self-auto"
          >
            <AlertTriangle className="h-3.5 w-3.5" />
            Read-Only (Not Assigned to This Venue)
          </span>
        )}
      </div>

      {loading ? (
        <div
          data-testid="media-manager-loading"
          className="flex items-center justify-center p-8 text-xs text-gray-500 gap-2"
        >
          <RefreshCw className="h-4 w-4 animate-spin text-indigo-600" />
          Loading venue photo gallery...
        </div>
      ) : loadError ? (
        <div
          data-testid="media-manager-error"
          role="alert"
          className="p-3 bg-red-50 border border-red-200 rounded-md text-xs text-red-700 flex items-center justify-between gap-2"
        >
          <div className="flex items-center gap-2">
            <AlertTriangle className="h-4 w-4 text-red-600 shrink-0" />
            <span>{loadError}</span>
          </div>
          <button
            type="button"
            onClick={() => void loadMedia()}
            className="px-2.5 py-1 text-xs font-semibold rounded bg-white border border-red-200 text-red-700 hover:bg-red-100"
          >
            Retry
          </button>
        </div>
      ) : !canManageVenue ? (
        <VenueMediaGallery venueName={venue.name} media={media} />
      ) : (
        <div className="space-y-5">
          <VenueMediaUploader
            venueId={venue.id}
            existingCount={media.length}
            disabled={!canManageVenue}
            onUploadCompleted={handleUploadCompleted}
          />

          {actionSuccess && (
            <div
              data-testid="media-action-success"
              role="status"
              className="p-3 bg-emerald-50 border border-emerald-200 rounded-md text-xs text-emerald-800 flex items-center gap-2"
            >
              <CheckCircle2 className="h-4 w-4 text-emerald-600 shrink-0" />
              <span>{actionSuccess}</span>
            </div>
          )}

          {actionError && (
            <div
              data-testid="media-action-error"
              role="alert"
              className="p-3 bg-red-50 border border-red-200 rounded-md text-xs text-red-700 flex items-center gap-2"
            >
              <AlertTriangle className="h-4 w-4 text-red-600 shrink-0" />
              <span>{actionError}</span>
            </div>
          )}

          {media.length === 0 ? (
            <div
              data-testid="media-manager-empty"
              className="p-8 rounded-lg border border-dashed border-gray-200 bg-gray-50 text-center text-xs text-gray-500 space-y-1.5"
            >
              <ImageIcon className="h-8 w-8 text-gray-300 mx-auto" />
              <p className="font-semibold text-gray-700">No photographs uploaded for {venue.name} yet.</p>
              <p>Use the uploader above to add venue photographs. The first published photo becomes the default cover.</p>
            </div>
          ) : (
            <div className="grid grid-cols-1 md:grid-cols-2 xl:grid-cols-3 gap-4" data-testid="media-manager-grid">
              {media.map((item, index) => {
                const isBusy = actionBusyId === item.id;
                const isConfirmingDelete = pendingDeleteId === item.id;
                const isEditingMetadata = editingMetadataId === item.id;

                return (
                  <article
                    key={item.id}
                    data-testid={`media-card-${item.id}`}
                    className={`rounded-lg border bg-white overflow-hidden shadow-xs flex flex-col justify-between ${
                      item.isCover ? 'border-indigo-500 ring-1 ring-indigo-200' : 'border-gray-200'
                    }`}
                  >
                    <div className="relative bg-slate-100">
                      <img
                        src={getMediaContentUrl(item)}
                        alt={item.altText?.trim() || item.originalFileName}
                        className="w-full h-44 object-cover"
                      />
                      <span className="absolute top-2 left-2 px-2 py-0.5 rounded bg-slate-900/75 text-white text-[10px] font-mono font-semibold">
                        #{index + 1}
                      </span>
                      {item.isCover && (
                        <span
                          data-testid={`cover-badge-${item.id}`}
                          className="absolute top-2 right-2 inline-flex items-center gap-1 px-2 py-0.5 rounded-full bg-indigo-600 text-white text-[10px] font-bold shadow"
                        >
                          <Star className="h-3 w-3 fill-white" />
                          Cover Image
                        </span>
                      )}
                    </div>

                    <div className="p-3 space-y-3 text-xs">
                      <div className="space-y-1">
                        <div className="flex items-center justify-between gap-2">
                          <p className="font-semibold text-gray-900 truncate" title={item.originalFileName}>
                            {item.originalFileName}
                          </p>
                          <span
                            data-testid={`status-badge-${item.id}`}
                            className={`px-2 py-0.5 rounded-full text-[10px] font-semibold shrink-0 ${
                              item.publicationStatus === 'Published'
                                ? 'bg-emerald-100 text-emerald-800'
                                : 'bg-amber-100 text-amber-800'
                            }`}
                          >
                            {item.publicationStatus}
                          </span>
                        </div>
                        <p className="text-[11px] text-gray-500">
                          {item.category} &bull; {item.width}&times;{item.height} px &bull; {formatFileSize(item.sizeBytes)}
                        </p>
                        {item.caption && (
                          <p className="text-[11px] text-gray-700 line-clamp-2" data-testid={`caption-${item.id}`}>
                            {item.caption}
                          </p>
                        )}
                        {item.altText && (
                          <p className="text-[10px] text-gray-500 italic truncate" data-testid={`alt-text-${item.id}`}>
                            Alt: {item.altText}
                          </p>
                        )}
                      </div>

                      {isEditingMetadata ? (
                        <div
                          data-testid={`metadata-editor-${item.id}`}
                          className="p-2.5 rounded-md border border-indigo-200 bg-indigo-50/40 space-y-2"
                        >
                          <div>
                            <label htmlFor={`caption-input-${item.id}`} className="block text-[11px] font-medium text-gray-700 mb-0.5">
                              Caption
                            </label>
                            <input
                              id={`caption-input-${item.id}`}
                              data-testid={`caption-input-${item.id}`}
                              type="text"
                              maxLength={500}
                              value={captionInput}
                              onChange={(e) => setCaptionInput(e.target.value)}
                              placeholder="Optional photo description..."
                              className="w-full text-xs rounded border-gray-300 shadow-sm"
                            />
                          </div>
                          <div>
                            <label htmlFor={`alt-input-${item.id}`} className="block text-[11px] font-medium text-gray-700 mb-0.5">
                              Alternative Text (Accessibility)
                            </label>
                            <input
                              id={`alt-input-${item.id}`}
                              data-testid={`alt-input-${item.id}`}
                              type="text"
                              maxLength={300}
                              value={altTextInput}
                              onChange={(e) => setAltTextInput(e.target.value)}
                              placeholder="Describe image for screen readers..."
                              className="w-full text-xs rounded border-gray-300 shadow-sm"
                            />
                          </div>
                          <div className="grid grid-cols-2 gap-2">
                            <div>
                              <label htmlFor={`category-input-${item.id}`} className="block text-[11px] font-medium text-gray-700 mb-0.5">
                                Category
                              </label>
                              <select
                                id={`category-input-${item.id}`}
                                data-testid={`category-input-${item.id}`}
                                value={categoryInput}
                                onChange={(e) => setCategoryInput(e.target.value as VenueMediaCategory)}
                                className="w-full text-xs rounded border-gray-300 shadow-sm bg-white"
                              >
                                {VENUE_MEDIA_CATEGORIES.map((cat) => (
                                  <option key={cat} value={cat}>
                                    {cat}
                                  </option>
                                ))}
                              </select>
                            </div>
                            <div>
                              <label htmlFor={`status-input-${item.id}`} className="block text-[11px] font-medium text-gray-700 mb-0.5">
                                Status
                              </label>
                              <select
                                id={`status-input-${item.id}`}
                                data-testid={`status-input-${item.id}`}
                                value={statusInput}
                                onChange={(e) => setStatusInput(e.target.value as VenueMediaPublicationStatus)}
                                className="w-full text-xs rounded border-gray-300 shadow-sm bg-white"
                              >
                                {VENUE_MEDIA_PUBLICATION_STATUSES.map((st) => (
                                  <option key={st} value={st}>
                                    {st}
                                  </option>
                                ))}
                              </select>
                            </div>
                          </div>
                          <div className="flex items-center justify-end gap-2 pt-1">
                            <button
                              type="button"
                              onClick={() => setEditingMetadataId(null)}
                              disabled={isBusy}
                              className="px-2.5 py-1 rounded border border-gray-300 bg-white text-gray-700 hover:bg-gray-50 text-[11px]"
                            >
                              Cancel
                            </button>
                            <button
                              type="button"
                              data-testid={`save-metadata-${item.id}`}
                              onClick={() => void handleSaveMetadata(item)}
                              disabled={isBusy}
                              className="inline-flex items-center gap-1 px-2.5 py-1 rounded bg-indigo-600 text-white font-semibold hover:bg-indigo-700 text-[11px] disabled:opacity-50"
                            >
                              <Save className="h-3 w-3" />
                              {isBusy ? 'Saving...' : 'Save Details'}
                            </button>
                          </div>
                        </div>
                      ) : isConfirmingDelete ? (
                        <div
                          data-testid={`delete-confirm-box-${item.id}`}
                          className="p-2.5 rounded-md border border-red-200 bg-red-50 space-y-2"
                        >
                          <p className="text-[11px] font-semibold text-red-800">
                            Delete &ldquo;{item.originalFileName}&rdquo; permanently?
                          </p>
                          <div className="flex items-center justify-end gap-2">
                            <button
                              type="button"
                              onClick={() => setPendingDeleteId(null)}
                              disabled={isBusy}
                              className="px-2.5 py-1 rounded border border-gray-300 bg-white text-gray-700 hover:bg-gray-50 text-[11px]"
                            >
                              Cancel
                            </button>
                            <button
                              type="button"
                              data-testid={`confirm-delete-${item.id}`}
                              onClick={() => void handleConfirmDelete(item)}
                              disabled={isBusy}
                              className="px-2.5 py-1 rounded bg-red-600 text-white font-semibold hover:bg-red-700 text-[11px] disabled:opacity-50"
                            >
                              {isBusy ? 'Deleting...' : 'Confirm Delete'}
                            </button>
                          </div>
                        </div>
                      ) : (
                        <div className="flex flex-wrap items-center justify-between gap-1.5 pt-2 border-t border-gray-100">
                          <div className="flex items-center gap-1">
                            <button
                              type="button"
                              data-testid={`move-up-${item.id}`}
                              onClick={() => void handleMove(index, -1)}
                              disabled={index === 0 || Boolean(actionBusyId)}
                              aria-label={`Move ${item.originalFileName} earlier`}
                              title="Move earlier"
                              className="p-1.5 rounded border border-gray-200 text-gray-600 hover:bg-gray-50 disabled:opacity-40"
                            >
                              <ArrowUp className="h-3.5 w-3.5" />
                            </button>
                            <button
                              type="button"
                              data-testid={`move-down-${item.id}`}
                              onClick={() => void handleMove(index, 1)}
                              disabled={index === media.length - 1 || Boolean(actionBusyId)}
                              aria-label={`Move ${item.originalFileName} later`}
                              title="Move later"
                              className="p-1.5 rounded border border-gray-200 text-gray-600 hover:bg-gray-50 disabled:opacity-40"
                            >
                              <ArrowDown className="h-3.5 w-3.5" />
                            </button>
                          </div>

                          <div className="flex flex-wrap items-center gap-1.5">
                            <button
                              type="button"
                              data-testid={`edit-metadata-${item.id}`}
                              onClick={() => handleStartEditMetadata(item)}
                              disabled={Boolean(actionBusyId)}
                              className="inline-flex items-center gap-1 px-2 py-1 rounded bg-gray-100 text-gray-700 border border-gray-200 hover:bg-gray-200 text-[11px] font-medium disabled:opacity-50"
                            >
                              <Edit2 className="h-3 w-3" />
                              Details
                            </button>

                            {!item.isCover && (
                              <button
                                type="button"
                                data-testid={`set-cover-${item.id}`}
                                onClick={() => void handleSetCover(item)}
                                disabled={Boolean(actionBusyId) || item.publicationStatus === 'Draft'}
                                title={
                                  item.publicationStatus === 'Draft'
                                    ? 'Publish photograph before setting as cover'
                                    : 'Set as venue cover image'
                                }
                                className="inline-flex items-center gap-1 px-2 py-1 rounded bg-indigo-50 text-indigo-700 border border-indigo-200 hover:bg-indigo-100 text-[11px] font-semibold disabled:opacity-50"
                              >
                                <Star className="h-3 w-3" />
                                Set Cover
                              </button>
                            )}

                            <input
                              ref={(el) => {
                                replaceInputRefs.current[item.id] = el;
                              }}
                              data-testid={`replace-input-${item.id}`}
                              type="file"
                              accept="image/jpeg,image/png,image/webp,.jpg,.jpeg,.png,.webp"
                              aria-label={`Replace file for ${item.originalFileName}`}
                              onChange={(e) => void handleReplaceFileSelected(item, e)}
                              className="sr-only"
                            />
                            <button
                              type="button"
                              data-testid={`replace-media-${item.id}`}
                              onClick={() => replaceInputRefs.current[item.id]?.click()}
                              disabled={Boolean(actionBusyId)}
                              className="inline-flex items-center gap-1 px-2 py-1 rounded bg-gray-100 text-gray-700 border border-gray-200 hover:bg-gray-200 text-[11px] font-medium disabled:opacity-50"
                            >
                              <Replace className="h-3 w-3" />
                              Replace
                            </button>

                            <button
                              type="button"
                              data-testid={`delete-media-${item.id}`}
                              onClick={() => setPendingDeleteId(item.id)}
                              disabled={Boolean(actionBusyId)}
                              aria-label={`Delete ${item.originalFileName}`}
                              className="inline-flex items-center gap-1 px-2 py-1 rounded bg-red-50 text-red-700 border border-red-200 hover:bg-red-100 text-[11px] font-medium disabled:opacity-50"
                            >
                              <Trash2 className="h-3 w-3" />
                              Delete
                            </button>
                          </div>
                        </div>
                      )}
                    </div>
                  </article>
                );
              })}
            </div>
          )}
        </div>
      )}
    </section>
  );
};
