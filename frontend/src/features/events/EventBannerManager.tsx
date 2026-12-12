import React, { useId, useState } from 'react';
import { AlertTriangle, CheckCircle2, Image as ImageIcon, RefreshCw, Trash2, Upload } from 'lucide-react';
import { deleteEventBanner, updateEventBannerMetadata, uploadEventBanner } from './api';
import type { EventBannerDto } from './types';
import { formatFileSize, getEventBannerUrl } from './eventUtils';

interface EventBannerManagerProps {
  eventId: string;
  eventTitle: string;
  banner: EventBannerDto | null;
  onChanged: () => Promise<void> | void;
}

const MAX_BANNER_BYTES = 5 * 1024 * 1024;
const ALLOWED_TYPES = new Set(['image/jpeg', 'image/png', 'image/webp']);
const ALLOWED_EXTS = new Set(['.jpg', '.jpeg', '.png', '.webp']);

export const EventBannerManager: React.FC<EventBannerManagerProps> = ({
  eventId,
  eventTitle,
  banner,
  onChanged,
}) => {
  const inputId = useId();
  const [altText, setAltText] = useState<string>(banner?.altText ?? '');
  const [uploading, setUploading] = useState<boolean>(false);
  const [progress, setProgress] = useState<number>(0);
  const [savingAlt, setSavingAlt] = useState<boolean>(false);
  const [deleting, setDeleting] = useState<boolean>(false);
  const [confirmDelete, setConfirmDelete] = useState<boolean>(false);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);

  const handleFileSelected = async (event: React.ChangeEvent<HTMLInputElement>) => {
    const file = event.target.files?.[0];
    event.target.value = '';
    if (!file) return;

    setError(null);
    setSuccess(null);

    if (file.size === 0) {
      setError('Selected banner file is empty.');
      return;
    }

    if (file.size > MAX_BANNER_BYTES) {
      setError(`Banner exceeds maximum size of ${formatFileSize(MAX_BANNER_BYTES)}.`);
      return;
    }

    const dotIdx = file.name.lastIndexOf('.');
    const ext = dotIdx >= 0 ? file.name.slice(dotIdx).toLowerCase() : '';
    const validType = file.type ? ALLOWED_TYPES.has(file.type.toLowerCase()) : false;
    if (!validType && !ALLOWED_EXTS.has(ext)) {
      setError('Unsupported format. Upload a JPEG, PNG, or WebP banner image.');
      return;
    }

    setUploading(true);
    setProgress(0);
    try {
      const uploaded = await uploadEventBanner(
        eventId,
        file,
        altText,
        (pct) => setProgress(pct)
      );
      setAltText(uploaded.altText ?? '');
      setSuccess('Event banner saved successfully.');
      await onChanged();
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Failed to upload event banner.');
    } finally {
      setUploading(false);
    }
  };

  const handleSaveAltText = async () => {
    setError(null);
    setSuccess(null);
    setSavingAlt(true);
    try {
      await updateEventBannerMetadata(eventId, { altText: altText.trim() || null });
      setSuccess('Banner alt text updated.');
      await onChanged();
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Failed to update banner alt text.');
    } finally {
      setSavingAlt(false);
    }
  };

  const handleDeleteBanner = async () => {
    setError(null);
    setSuccess(null);
    setDeleting(true);
    try {
      await deleteEventBanner(eventId);
      setConfirmDelete(false);
      setAltText('');
      setSuccess('Event banner removed.');
      await onChanged();
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : 'Failed to remove event banner.');
    } finally {
      setDeleting(false);
    }
  };

  return (
    <div
      data-testid={`event-banner-manager-${eventId}`}
      className="p-4 rounded-xl border border-slate-200 bg-slate-50/70 space-y-3 text-xs"
    >
      <div className="flex items-center justify-between gap-2">
        <h5 className="font-bold text-slate-900 flex items-center gap-1.5">
          <ImageIcon className="w-4 h-4 text-indigo-600" />
          Event Banner
        </h5>
        <span className="text-[11px] text-slate-500">JPEG, PNG, or WebP &bull; Max 5 MB</span>
      </div>

      {banner ? (
        <div className="space-y-2.5">
          <div className="rounded-lg overflow-hidden border border-slate-200 bg-slate-950">
            <img
              data-testid={`event-banner-preview-${eventId}`}
              src={getEventBannerUrl(banner)}
              alt={banner.altText?.trim() || `${eventTitle} banner`}
              className="w-full max-h-48 object-cover"
            />
          </div>
          <div className="flex flex-wrap items-center justify-between gap-2 text-[11px] text-slate-600">
            <span>
              {banner.originalFileName} &bull; {banner.width}&times;{banner.height} px &bull;{' '}
              {formatFileSize(banner.sizeBytes)}
            </span>
            {confirmDelete ? (
              <div className="flex items-center gap-2">
                <span className="text-rose-700 font-semibold">Remove banner?</span>
                <button
                  type="button"
                  data-testid={`confirm-delete-banner-${eventId}`}
                  disabled={deleting}
                  onClick={handleDeleteBanner}
                  className="px-2.5 py-1 bg-rose-600 text-white rounded font-semibold hover:bg-rose-700 disabled:opacity-50 cursor-pointer"
                >
                  {deleting ? 'Removing...' : 'Yes, Remove'}
                </button>
                <button
                  type="button"
                  onClick={() => setConfirmDelete(false)}
                  className="px-2 py-1 border border-slate-300 bg-white rounded text-slate-600 cursor-pointer"
                >
                  Cancel
                </button>
              </div>
            ) : (
              <button
                type="button"
                data-testid={`delete-banner-btn-${eventId}`}
                onClick={() => setConfirmDelete(true)}
                className="inline-flex items-center gap-1 px-2.5 py-1 border border-rose-200 text-rose-700 bg-white hover:bg-rose-50 rounded font-medium cursor-pointer"
              >
                <Trash2 className="w-3 h-3" />
                <span>Remove Banner</span>
              </button>
            )}
          </div>
        </div>
      ) : (
        <p className="text-slate-500 italic">No banner image uploaded yet.</p>
      )}

      <div className="grid grid-cols-1 sm:grid-cols-3 gap-2 items-end">
        <div className="sm:col-span-2">
          <label htmlFor={`${inputId}-alt`} className="block text-[11px] font-medium text-slate-600 mb-1">
            Banner Alternative Text (Accessibility)
          </label>
          <input
            id={`${inputId}-alt`}
            data-testid={`banner-alt-input-${eventId}`}
            type="text"
            maxLength={300}
            value={altText}
            onChange={(e) => setAltText(e.target.value)}
            placeholder="Describe the event banner image..."
            className="w-full rounded-lg border border-slate-300 px-2.5 py-1.5 text-xs bg-white"
          />
        </div>
        {banner && (
          <button
            type="button"
            data-testid={`save-banner-alt-btn-${eventId}`}
            disabled={savingAlt}
            onClick={handleSaveAltText}
            className="px-3 py-1.5 rounded-lg border border-slate-300 bg-white hover:bg-slate-100 font-semibold text-slate-700 disabled:opacity-50 cursor-pointer"
          >
            {savingAlt ? 'Saving...' : 'Save Alt Text'}
          </button>
        )}
      </div>

      <div>
        <label
          htmlFor={inputId}
          className={`inline-flex items-center gap-1.5 px-3.5 py-1.5 rounded-lg bg-indigo-600 hover:bg-indigo-700 text-white font-semibold shadow-xs ${
            uploading ? 'opacity-60 pointer-events-none' : 'cursor-pointer'
          }`}
        >
          {uploading ? (
            <>
              <RefreshCw className="w-3.5 h-3.5 animate-spin" />
              <span>Uploading ({progress}%)...</span>
            </>
          ) : (
            <>
              <Upload className="w-3.5 h-3.5" />
              <span>{banner ? 'Replace Banner Image' : 'Upload Banner Image'}</span>
            </>
          )}
        </label>
        <input
          id={inputId}
          data-testid={`banner-file-input-${eventId}`}
          type="file"
          accept="image/jpeg,image/png,image/webp,.jpg,.jpeg,.png,.webp"
          disabled={uploading}
          onChange={handleFileSelected}
          className="sr-only"
        />
      </div>

      {success && (
        <div className="p-2 rounded-lg border border-emerald-200 bg-emerald-50 text-emerald-800 flex items-center gap-1.5">
          <CheckCircle2 className="w-4 h-4 text-emerald-600 shrink-0" />
          <span>{success}</span>
        </div>
      )}

      {error && (
        <div role="alert" className="p-2 rounded-lg border border-rose-200 bg-rose-50 text-rose-700 flex items-center gap-1.5">
          <AlertTriangle className="w-4 h-4 text-rose-600 shrink-0" />
          <span>{error}</span>
        </div>
      )}
    </div>
  );
};
