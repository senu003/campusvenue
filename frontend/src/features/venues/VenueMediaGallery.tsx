import React, { useEffect, useState } from 'react';
import {
  AlertTriangle,
  ChevronLeft,
  ChevronRight,
  Image as ImageIcon,
  Maximize2,
  RefreshCw,
  Star,
  X,
} from 'lucide-react';
import type { VenueMediaDto } from './types';
import { formatFileSize, getMediaContentUrl } from './mediaUtils';

interface VenueMediaGalleryProps {
  venueName?: string;
  media: VenueMediaDto[];
  compact?: boolean;
  loading?: boolean;
  error?: string | null;
  onRetry?: () => void;
}

export const VenueMediaGallery: React.FC<VenueMediaGalleryProps> = ({
  venueName,
  media,
  compact = false,
  loading = false,
  error = null,
  onRetry,
}) => {
  const orderedMedia = [...media].sort((a, b) => a.sortOrder - b.sortOrder);
  const coverItem = orderedMedia.find((item) => item.isCover) ?? orderedMedia[0] ?? null;

  const [selectedId, setSelectedId] = useState<string | null>(coverItem?.id ?? null);
  const [lightboxOpen, setLightboxOpen] = useState<boolean>(false);

  const foundIndex = selectedId ? orderedMedia.findIndex((item) => item.id === selectedId) : -1;
  const coverIndex = coverItem ? orderedMedia.findIndex((item) => item.id === coverItem.id) : 0;
  const activeIndex = foundIndex >= 0 ? foundIndex : Math.max(0, coverIndex);
  const activeItem = orderedMedia[activeIndex] ?? coverItem;

  useEffect(() => {
    if (!lightboxOpen) return;

    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setLightboxOpen(false);
      } else if (event.key === 'ArrowLeft' && orderedMedia.length > 1) {
        const prevIdx = (activeIndex - 1 + orderedMedia.length) % orderedMedia.length;
        setSelectedId(orderedMedia[prevIdx].id);
      } else if (event.key === 'ArrowRight' && orderedMedia.length > 1) {
        const nextIdx = (activeIndex + 1) % orderedMedia.length;
        setSelectedId(orderedMedia[nextIdx].id);
      }
    };

    window.addEventListener('keydown', handleKeyDown);
    return () => window.removeEventListener('keydown', handleKeyDown);
  }, [lightboxOpen, activeIndex, orderedMedia]);

  if (loading) {
    return (
      <div
        data-testid="venue-media-loading"
        className="flex items-center gap-2 p-4 rounded-lg border border-gray-200 bg-gray-50 text-xs text-gray-500"
      >
        <RefreshCw className="h-4 w-4 animate-spin text-indigo-600" />
        <span>Loading venue photographs...</span>
      </div>
    );
  }

  if (error) {
    return (
      <div
        data-testid="venue-media-error"
        role="alert"
        className="flex items-center justify-between gap-2 p-4 rounded-lg border border-red-200 bg-red-50 text-xs text-red-700"
      >
        <div className="flex items-center gap-2">
          <AlertTriangle className="h-4 w-4 text-red-500 shrink-0" />
          <span>{error}</span>
        </div>
        {onRetry && (
          <button
            type="button"
            onClick={onRetry}
            className="px-2.5 py-1 text-[11px] font-semibold rounded bg-white border border-red-200 text-red-700 hover:bg-red-100 shrink-0"
          >
            Retry
          </button>
        )}
      </div>
    );
  }

  if (orderedMedia.length === 0) {
    return (
      <div
        data-testid="venue-media-empty"
        className={
          compact
            ? 'mt-2 text-[11px] text-gray-400 italic flex items-center gap-1'
            : 'p-6 rounded-lg border border-dashed border-gray-200 bg-gray-50 text-xs text-gray-500 text-center space-y-1.5'
        }
      >
        <ImageIcon className={compact ? 'h-3 w-3 text-gray-400' : 'h-7 w-7 text-gray-300 mx-auto'} />
        <p className={compact ? '' : 'font-medium text-gray-600'}>
          No photographs uploaded{venueName && !compact ? ` for ${venueName}` : ''}.
        </p>
      </div>
    );
  }

  if (compact && coverItem) {
    return (
      <div
        data-testid="venue-media-compact"
        className="mt-2.5 flex items-center gap-2.5 p-2 rounded-md bg-gray-50 border border-gray-100"
      >
        <img
          src={getMediaContentUrl(coverItem)}
          alt={venueName ? `${venueName} cover photograph` : coverItem.originalFileName}
          className="h-12 w-16 object-cover rounded border border-gray-200 shrink-0 bg-white"
        />
        <div className="min-w-0 flex-1 text-[11px]">
          <div className="flex items-center gap-1.5">
            <span className="font-semibold text-gray-800 truncate">{coverItem.originalFileName}</span>
            {coverItem.isCover && (
              <span className="inline-flex items-center gap-0.5 text-[10px] px-1.5 py-0.5 rounded bg-indigo-50 text-indigo-700 font-semibold shrink-0">
                <Star className="h-2.5 w-2.5 fill-indigo-600" />
                Cover
              </span>
            )}
          </div>
          <p className="text-gray-500 mt-0.5">
            {orderedMedia.length} {orderedMedia.length === 1 ? 'photograph' : 'photographs'} &bull; {coverItem.width}&times;{coverItem.height}
          </p>
        </div>
      </div>
    );
  }

  if (!activeItem) {
    return null;
  }

  const handlePrev = () => {
    const prevIdx = (activeIndex - 1 + orderedMedia.length) % orderedMedia.length;
    setSelectedId(orderedMedia[prevIdx].id);
  };

  const handleNext = () => {
    const nextIdx = (activeIndex + 1) % orderedMedia.length;
    setSelectedId(orderedMedia[nextIdx].id);
  };

  return (
    <section
      aria-label={venueName ? `Photo gallery for ${venueName}` : 'Venue photo gallery'}
      data-testid="venue-media-gallery"
      className="bg-white rounded-lg border border-gray-200 shadow-sm p-5 space-y-4"
    >
      <div className="border-b border-gray-100 pb-2.5 flex items-center justify-between gap-2">
        <div>
          <h3 className="text-sm font-bold text-gray-900 flex items-center gap-1.5">
            <ImageIcon className="h-4 w-4 text-indigo-600" />
            Venue Photo Gallery{venueName ? ` — ${venueName}` : ''}
          </h3>
          <p className="text-xs text-gray-500 mt-0.5">
            Verified facility photographs for space inspection and event planning.
          </p>
        </div>
        <span className="text-[11px] text-gray-500 font-medium shrink-0">
          {orderedMedia.length} {orderedMedia.length === 1 ? 'photo' : 'photos'}
        </span>
      </div>

      {/* Main Featured Photo */}
      <div className="relative rounded-lg overflow-hidden border border-gray-200 bg-slate-900">
        <img
          data-testid="gallery-active-image"
          src={getMediaContentUrl(activeItem)}
          alt={
            activeItem.altText?.trim() ||
            (venueName ? `${venueName} — ${activeItem.originalFileName}` : activeItem.originalFileName)
          }
          className="w-full h-64 sm:h-80 object-contain bg-slate-950 mx-auto"
        />

        {activeItem.isCover && (
          <span
            data-testid="gallery-cover-badge"
            className="absolute top-3 left-3 inline-flex items-center gap-1 px-2.5 py-1 rounded-full text-[11px] font-semibold bg-indigo-600 text-white shadow"
          >
            <Star className="h-3 w-3 fill-white" />
            Cover Photo
          </span>
        )}

        <button
          type="button"
          data-testid="gallery-open-lightbox"
          onClick={() => setLightboxOpen(true)}
          aria-label="Enlarge photograph"
          className="absolute top-3 right-3 p-1.5 rounded-md bg-slate-900/75 text-white hover:bg-slate-900 focus:outline-none focus:ring-2 focus:ring-white"
        >
          <Maximize2 className="h-4 w-4" />
        </button>

        {orderedMedia.length > 1 && (
          <>
            <button
              type="button"
              data-testid="gallery-prev-btn"
              onClick={handlePrev}
              aria-label="Previous photograph"
              className="absolute left-3 top-1/2 -translate-y-1/2 p-1.5 rounded-full bg-slate-900/75 text-white hover:bg-slate-900 focus:outline-none focus:ring-2 focus:ring-white"
            >
              <ChevronLeft className="h-4 w-4" />
            </button>
            <button
              type="button"
              data-testid="gallery-next-btn"
              onClick={handleNext}
              aria-label="Next photograph"
              className="absolute right-3 top-1/2 -translate-y-1/2 p-1.5 rounded-full bg-slate-900/75 text-white hover:bg-slate-900 focus:outline-none focus:ring-2 focus:ring-white"
            >
              <ChevronRight className="h-4 w-4" />
            </button>
          </>
        )}
      </div>

      {/* Active Caption & Metadata */}
      <div className="space-y-1.5" aria-live="polite">
        <div className="flex flex-wrap items-center justify-between gap-2 text-xs text-gray-600">
          <div className="flex items-center gap-2 min-w-0">
            <span className="font-medium text-gray-800 truncate">{activeItem.originalFileName}</span>
            <span
              data-testid="gallery-active-category"
              className="px-2 py-0.5 rounded-full text-[10px] font-semibold bg-slate-100 text-slate-700 border border-slate-200 shrink-0"
            >
              {activeItem.category}
            </span>
            {activeItem.publicationStatus === 'Draft' && (
              <span
                data-testid="gallery-active-draft-badge"
                className="px-2 py-0.5 rounded-full text-[10px] font-semibold bg-amber-100 text-amber-800 shrink-0"
              >
                Draft
              </span>
            )}
          </div>
          <span className="text-[11px] text-gray-500">
            {activeItem.width}&times;{activeItem.height} px &bull; {formatFileSize(activeItem.sizeBytes)} &bull; Photo {activeIndex + 1} of {orderedMedia.length}
          </span>
        </div>
        {activeItem.caption && (
          <p data-testid="gallery-active-caption" className="text-xs text-gray-700 bg-gray-50 px-3 py-2 rounded border border-gray-100">
            {activeItem.caption}
          </p>
        )}
      </div>

      {/* Thumbnail Selector Strip */}
      {orderedMedia.length > 1 && (
        <div
          role="list"
          aria-label="Venue photograph thumbnails"
          className="grid grid-cols-3 sm:grid-cols-5 md:grid-cols-6 gap-2"
        >
          {orderedMedia.map((item, idx) => {
            const isSelected = item.id === activeItem.id;
            return (
              <button
                key={item.id}
                type="button"
                data-testid={`gallery-thumb-${item.id}`}
                onClick={() => setSelectedId(item.id)}
                aria-label={`View photograph ${idx + 1}: ${item.originalFileName}`}
                aria-current={isSelected ? 'true' : undefined}
                className={`relative group rounded-md overflow-hidden border-2 transition focus:outline-none focus:ring-2 focus:ring-indigo-500 ${
                  isSelected
                    ? 'border-indigo-600 shadow-sm'
                    : 'border-gray-200 hover:border-gray-400 opacity-85 hover:opacity-100'
                }`}
              >
              <img
                src={getMediaContentUrl(item)}
                alt={item.altText?.trim() || item.originalFileName}
                className="h-16 w-full object-cover bg-gray-100"
              />
                {item.isCover && (
                  <span className="absolute bottom-1 left-1 px-1 py-0.2 rounded text-[9px] font-bold bg-indigo-600/90 text-white">
                    Cover
                  </span>
                )}
              </button>
            );
          })}
        </div>
      )}

      {/* Lightbox Modal */}
      {lightboxOpen && (
        <div
          role="dialog"
          aria-modal="true"
          aria-label={`Enlarged view of ${activeItem.originalFileName}`}
          data-testid="gallery-lightbox-modal"
          className="fixed inset-0 z-50 bg-slate-950/85 flex items-center justify-center p-4"
        >
          <div className="relative max-w-4xl w-full bg-slate-900 rounded-xl border border-slate-700 p-4 space-y-3 shadow-2xl">
            <div className="flex items-center justify-between text-xs text-slate-200">
              <div className="flex items-center gap-2 min-w-0">
                <span className="font-semibold truncate">{activeItem.originalFileName}</span>
                {activeItem.isCover && (
                  <span className="px-2 py-0.5 rounded-full text-[10px] font-bold bg-indigo-600 text-white">
                    Cover
                  </span>
                )}
              </div>
              <button
                type="button"
                data-testid="gallery-close-lightbox"
                onClick={() => setLightboxOpen(false)}
                aria-label="Close lightbox"
                className="p-1 rounded text-slate-300 hover:text-white hover:bg-slate-800"
              >
                <X className="h-5 w-5" />
              </button>
            </div>
            <div className="relative flex items-center justify-center bg-black rounded-lg overflow-hidden max-h-[75vh]">
              <img
                src={getMediaContentUrl(activeItem)}
                alt={activeItem.altText?.trim() || activeItem.originalFileName}
                className="max-h-[72vh] w-auto object-contain"
              />
            </div>
            {activeItem.caption && (
              <p className="text-xs text-slate-200">{activeItem.caption}</p>
            )}
            <div className="flex items-center justify-between text-[11px] text-slate-400">
              <span>
                {activeItem.width}&times;{activeItem.height} px &bull; {formatFileSize(activeItem.sizeBytes)}
              </span>
              {orderedMedia.length > 1 && (
                <div className="flex items-center gap-2">
                  <button
                    type="button"
                    onClick={handlePrev}
                    className="px-2.5 py-1 rounded bg-slate-800 text-slate-200 hover:bg-slate-700"
                  >
                    Previous
                  </button>
                  <button
                    type="button"
                    onClick={handleNext}
                    className="px-2.5 py-1 rounded bg-slate-800 text-slate-200 hover:bg-slate-700"
                  >
                    Next
                  </button>
                </div>
              )}
            </div>
          </div>
        </div>
      )}
    </section>
  );
};
