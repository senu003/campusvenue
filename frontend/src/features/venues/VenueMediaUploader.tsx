import React, { useEffect, useId, useRef, useState } from 'react';
import { AlertTriangle, CheckCircle2, RefreshCw, Upload, X } from 'lucide-react';
import type { VenueMediaCategory, VenueMediaDto, VenueMediaPublicationStatus } from './types';
import { uploadVenueMedia } from './api';
import { VENUE_MEDIA_CATEGORIES, VENUE_MEDIA_PUBLICATION_STATUSES, formatFileSize } from './mediaUtils';

interface VenueMediaUploaderProps {
  venueId: string;
  existingCount: number;
  maxFilesPerUpload?: number;
  maxMediaPerVenue?: number;
  maxFileSizeBytes?: number;
  disabled?: boolean;
  onUploadCompleted: (created: VenueMediaDto[]) => Promise<void> | void;
}

interface QueuedFile {
  id: string;
  file: File;
  previewUrl: string | null;
  validationError: string | null;
}

const ALLOWED_MIME_TYPES = new Set(['image/jpeg', 'image/png', 'image/webp']);
const ALLOWED_EXTENSIONS = new Set(['.jpg', '.jpeg', '.png', '.webp']);

function getFileExtension(filename: string): string {
  const dotIdx = filename.lastIndexOf('.');
  return dotIdx >= 0 ? filename.slice(dotIdx).toLowerCase() : '';
}

function createSafeObjectUrl(file: File): string | null {
  if (typeof URL !== 'undefined' && typeof URL.createObjectURL === 'function') {
    return URL.createObjectURL(file);
  }
  return null;
}

function revokeSafeObjectUrl(url: string | null): void {
  if (url && typeof URL !== 'undefined' && typeof URL.revokeObjectURL === 'function') {
    URL.revokeObjectURL(url);
  }
}

export const VenueMediaUploader: React.FC<VenueMediaUploaderProps> = ({
  venueId,
  existingCount,
  maxFilesPerUpload = 10,
  maxMediaPerVenue = 20,
  maxFileSizeBytes = 5 * 1024 * 1024,
  disabled = false,
  onUploadCompleted,
}) => {
  const inputId = useId();
  const fileInputRef = useRef<HTMLInputElement | null>(null);

  const [queuedFiles, setQueuedFiles] = useState<QueuedFile[]>([]);
  const [defaultCategory, setDefaultCategory] = useState<VenueMediaCategory>('Interior');
  const [defaultStatus, setDefaultStatus] = useState<VenueMediaPublicationStatus>('Published');
  const [isDragging, setIsDragging] = useState<boolean>(false);
  const [uploading, setUploading] = useState<boolean>(false);
  const [progress, setProgress] = useState<number>(0);
  const [uploadError, setUploadError] = useState<string | null>(null);
  const [uploadSuccess, setUploadSuccess] = useState<string | null>(null);

  const queuedRef = useRef<QueuedFile[]>(queuedFiles);
  useEffect(() => {
    queuedRef.current = queuedFiles;
  }, [queuedFiles]);

  useEffect(() => {
    return () => {
      for (const item of queuedRef.current) {
        revokeSafeObjectUrl(item.previewUrl);
      }
    };
  }, []);

  const validateSingleFile = (file: File): string | null => {
    if (file.size === 0) {
      return 'File is empty (0 bytes).';
    }
    if (file.size > maxFileSizeBytes) {
      return `Exceeds maximum size of ${formatFileSize(maxFileSizeBytes)}.`;
    }

    const ext = getFileExtension(file.name);
    const hasValidType = file.type ? ALLOWED_MIME_TYPES.has(file.type.toLowerCase()) : false;
    const hasValidExt = ALLOWED_EXTENSIONS.has(ext);
    if (!hasValidType && !hasValidExt) {
      return 'Unsupported format. Select JPEG, PNG, or WebP images.';
    }

    return null;
  };

  const enqueueFiles = (fileList: FileList | File[]) => {
    const files = Array.from(fileList);
    if (files.length === 0) return;

    setUploadError(null);
    setUploadSuccess(null);

    const remainingSlots = Math.max(0, maxMediaPerVenue - existingCount - queuedFiles.length);
    const remainingBatch = Math.max(0, maxFilesPerUpload - queuedFiles.length);
    const allowedToAdd = Math.min(remainingSlots, remainingBatch);

    if (allowedToAdd <= 0) {
      setUploadError(
        existingCount >= maxMediaPerVenue
          ? `Gallery already has the maximum of ${maxMediaPerVenue} photographs.`
          : `You can queue at most ${maxFilesPerUpload} photographs per upload.`
      );
      return;
    }

    const accepted = files.slice(0, allowedToAdd);
    if (files.length > allowedToAdd) {
      setUploadError(`Only ${allowedToAdd} more photograph(s) can be added to this upload queue.`);
    }

    const nextItems: QueuedFile[] = accepted.map((file, index) => ({
      id: `${file.name}-${file.size}-${Date.now()}-${index}`,
      file,
      previewUrl: createSafeObjectUrl(file),
      validationError: validateSingleFile(file),
    }));

    setQueuedFiles((prev) => [...prev, ...nextItems]);
  };

  const handleInputChange = (event: React.ChangeEvent<HTMLInputElement>) => {
    if (event.target.files) {
      enqueueFiles(event.target.files);
      event.target.value = '';
    }
  };

  const handleDrop = (event: React.DragEvent<HTMLDivElement>) => {
    event.preventDefault();
    setIsDragging(false);
    if (disabled || uploading) return;
    if (event.dataTransfer.files) {
      enqueueFiles(event.dataTransfer.files);
    }
  };

  const handleRemoveQueued = (id: string) => {
    setQueuedFiles((prev) => {
      const target = prev.find((item) => item.id === id);
      if (target) {
        revokeSafeObjectUrl(target.previewUrl);
      }
      return prev.filter((item) => item.id !== id);
    });
    setUploadError(null);
  };

  const handleClearQueue = () => {
    for (const item of queuedFiles) {
      revokeSafeObjectUrl(item.previewUrl);
    }
    setQueuedFiles([]);
    setUploadError(null);
  };

  const validQueued = queuedFiles.filter((item) => !item.validationError);
  const hasInvalidQueued = queuedFiles.some((item) => Boolean(item.validationError));

  const handleUpload = async () => {
    if (disabled || uploading || validQueued.length === 0 || hasInvalidQueued) return;

    setUploading(true);
    setProgress(0);
    setUploadError(null);
    setUploadSuccess(null);

    try {
      const created = await uploadVenueMedia(
        venueId,
        validQueued.map((item) => item.file),
        (pct) => setProgress(pct),
        {
          category: defaultCategory,
          publicationStatus: defaultStatus,
        }
      );

      for (const item of queuedFiles) {
        revokeSafeObjectUrl(item.previewUrl);
      }
      setQueuedFiles([]);
      setUploadSuccess(
        `Uploaded ${created.length} ${created.length === 1 ? 'photograph' : 'photographs'} successfully.`
      );
      await onUploadCompleted(created);
    } catch (err: unknown) {
      setUploadError(err instanceof Error ? err.message : 'Failed to upload venue photographs.');
    } finally {
      setUploading(false);
    }
  };

  return (
    <div
      data-testid="venue-media-uploader"
      className="p-4 rounded-lg border border-gray-200 bg-gray-50/70 space-y-3 text-xs"
    >
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-2">
        <div>
          <h4 className="font-bold text-gray-900 flex items-center gap-1.5">
            <Upload className="h-3.5 w-3.5 text-indigo-600" />
            Upload Venue Photographs
          </h4>
          <p className="text-[11px] text-gray-500 mt-0.5">
            Accepted formats: JPEG, PNG, WebP &bull; Max {formatFileSize(maxFileSizeBytes)} per file &bull; Up to {maxMediaPerVenue} photos per venue.
          </p>
        </div>
        <span className="text-[11px] font-medium text-gray-500">
          {existingCount} / {maxMediaPerVenue} used
        </span>
      </div>

      {/* Default Category & Publication Status for Uploaded Batch */}
      <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
        <div>
          <label htmlFor={`${inputId}-category`} className="block text-[11px] font-medium text-gray-600 mb-1">
            Category
          </label>
          <select
            id={`${inputId}-category`}
            data-testid="upload-category-select"
            value={defaultCategory}
            onChange={(e) => setDefaultCategory(e.target.value as VenueMediaCategory)}
            disabled={disabled || uploading}
            className="w-full text-xs rounded-md border-gray-300 shadow-sm bg-white"
          >
            {VENUE_MEDIA_CATEGORIES.map((cat) => (
              <option key={cat} value={cat}>
                {cat}
              </option>
            ))}
          </select>
        </div>
        <div>
          <label htmlFor={`${inputId}-status`} className="block text-[11px] font-medium text-gray-600 mb-1">
            Publication Status
          </label>
          <select
            id={`${inputId}-status`}
            data-testid="upload-status-select"
            value={defaultStatus}
            onChange={(e) => setDefaultStatus(e.target.value as VenueMediaPublicationStatus)}
            disabled={disabled || uploading}
            className="w-full text-xs rounded-md border-gray-300 shadow-sm bg-white"
          >
            {VENUE_MEDIA_PUBLICATION_STATUSES.map((st) => (
              <option key={st} value={st}>
                {st}
              </option>
            ))}
          </select>
        </div>
      </div>

      {/* Dropzone & File Input */}
      <div
        onDragOver={(e) => {
          e.preventDefault();
          if (!disabled && !uploading) setIsDragging(true);
        }}
        onDragLeave={() => setIsDragging(false)}
        onDrop={handleDrop}
        className={`rounded-lg border-2 border-dashed p-5 text-center transition-colors ${
          isDragging
            ? 'border-indigo-500 bg-indigo-50/70'
            : 'border-gray-300 bg-white hover:border-indigo-400'
        } ${disabled || uploading ? 'opacity-60 cursor-not-allowed' : ''}`}
      >
        <Upload className="h-6 w-6 text-indigo-500 mx-auto mb-2" />
        <label
          htmlFor={inputId}
          className={`inline-block font-semibold text-indigo-700 hover:text-indigo-800 ${
            disabled || uploading ? 'pointer-events-none' : 'cursor-pointer underline'
          }`}
        >
          Choose image files
        </label>
        <span className="text-gray-500"> or drag and drop multiple photographs here</span>
        <input
          ref={fileInputRef}
          id={inputId}
          data-testid="media-file-input"
          type="file"
          accept="image/jpeg,image/png,image/webp,.jpg,.jpeg,.png,.webp"
          multiple
          disabled={disabled || uploading}
          onChange={handleInputChange}
          className="sr-only"
        />
      </div>

      {uploadSuccess && (
        <div
          data-testid="media-upload-success"
          className="p-2.5 rounded-md border border-emerald-200 bg-emerald-50 text-emerald-800 flex items-center gap-2"
        >
          <CheckCircle2 className="h-4 w-4 text-emerald-600 shrink-0" />
          <span>{uploadSuccess}</span>
        </div>
      )}

      {uploadError && (
        <div
          data-testid="media-upload-error"
          role="alert"
          className="p-2.5 rounded-md border border-red-200 bg-red-50 text-red-700 flex items-center gap-2"
        >
          <AlertTriangle className="h-4 w-4 text-red-500 shrink-0" />
          <span>{uploadError}</span>
        </div>
      )}

      {/* Staged Preview List */}
      {queuedFiles.length > 0 && (
        <div className="space-y-3" data-testid="media-upload-queue">
          <div className="grid grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 gap-2.5">
            {queuedFiles.map((item) => (
              <div
                key={item.id}
                data-testid={`queued-file-${item.file.name}`}
                className={`p-2 rounded-md border bg-white flex items-center gap-2.5 ${
                  item.validationError ? 'border-red-300 bg-red-50/40' : 'border-gray-200'
                }`}
              >
                {item.previewUrl ? (
                  <img
                    src={item.previewUrl}
                    alt={`Preview of ${item.file.name}`}
                    className="h-12 w-12 object-cover rounded border border-gray-200 shrink-0"
                  />
                ) : (
                  <div className="h-12 w-12 rounded border border-gray-200 bg-gray-100 flex items-center justify-center text-[10px] text-gray-400 shrink-0">
                    IMG
                  </div>
                )}
                <div className="min-w-0 flex-1">
                  <p className="font-semibold text-gray-800 truncate">{item.file.name}</p>
                  <p className="text-[10px] text-gray-500">{formatFileSize(item.file.size)}</p>
                  {item.validationError && (
                    <p className="text-[10px] text-red-600 font-medium">{item.validationError}</p>
                  )}
                </div>
                <button
                  type="button"
                  onClick={() => handleRemoveQueued(item.id)}
                  disabled={uploading}
                  aria-label={`Remove ${item.file.name} from queue`}
                  className="p-1 text-gray-400 hover:text-red-600 disabled:opacity-50"
                >
                  <X className="h-4 w-4" />
                </button>
              </div>
            ))}
          </div>

          {uploading && (
            <div className="space-y-1" data-testid="media-upload-progress">
              <div className="flex items-center justify-between text-[11px] font-medium text-indigo-700">
                <span>Uploading photographs...</span>
                <span>{progress}%</span>
              </div>
              <div
                role="progressbar"
                aria-valuenow={progress}
                aria-valuemin={0}
                aria-valuemax={100}
                aria-label="Photograph upload progress"
                className="w-full h-2 bg-gray-200 rounded-full overflow-hidden"
              >
                <div
                  className="h-full bg-indigo-600 transition-all duration-150"
                  style={{ width: `${progress}%` }}
                />
              </div>
            </div>
          )}

          <div className="flex items-center justify-end gap-2">
            <button
              type="button"
              onClick={handleClearQueue}
              disabled={uploading}
              className="px-3 py-1.5 rounded-md border border-gray-300 bg-white text-gray-700 hover:bg-gray-50 disabled:opacity-50"
            >
              Clear Queue
            </button>
            <button
              type="button"
              data-testid="submit-media-upload-btn"
              onClick={handleUpload}
              disabled={disabled || uploading || validQueued.length === 0 || hasInvalidQueued}
              className="inline-flex items-center gap-1.5 px-4 py-1.5 rounded-md bg-indigo-600 text-white font-semibold hover:bg-indigo-700 disabled:opacity-50 shadow-sm"
            >
              {uploading ? (
                <>
                  <RefreshCw className="h-3.5 w-3.5 animate-spin" />
                  Uploading ({progress}%)
                </>
              ) : (
                <>
                  <Upload className="h-3.5 w-3.5" />
                  Upload {validQueued.length} {validQueued.length === 1 ? 'Photograph' : 'Photographs'}
                </>
              )}
            </button>
          </div>
        </div>
      )}
    </div>
  );
};
