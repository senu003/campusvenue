import React from 'react';
import { Accessibility, AlertTriangle, CheckCircle2, RefreshCw, Wrench } from 'lucide-react';
import type { VenueAccessibilityFeatureDto, VenueEquipmentDto } from './types';

interface VenueCapabilitiesPanelProps {
  venueName?: string;
  equipment: VenueEquipmentDto[];
  accessibilityFeatures: VenueAccessibilityFeatureDto[];
  compact?: boolean;
  loading?: boolean;
  error?: string | null;
  onRetry?: () => void;
}

export const VenueCapabilitiesPanel: React.FC<VenueCapabilitiesPanelProps> = ({
  venueName,
  equipment,
  accessibilityFeatures,
  compact = false,
  loading = false,
  error = null,
  onRetry,
}) => {
  if (loading) {
    return (
      <div
        data-testid="venue-capabilities-loading"
        className="flex items-center gap-2 p-3 rounded-md border border-gray-200 bg-gray-50 text-xs text-gray-500"
      >
        <RefreshCw className="h-3.5 w-3.5 animate-spin text-indigo-600" />
        <span>Loading venue capabilities...</span>
      </div>
    );
  }

  if (error) {
    return (
      <div
        data-testid="venue-capabilities-error"
        role="alert"
        className="flex items-center justify-between gap-2 p-3 rounded-md border border-red-200 bg-red-50 text-xs text-red-700"
      >
        <div className="flex items-center gap-2">
          <AlertTriangle className="h-4 w-4 text-red-500 shrink-0" />
          <span>{error}</span>
        </div>
        {onRetry && (
          <button
            type="button"
            onClick={onRetry}
            className="px-2 py-1 text-[11px] font-semibold rounded bg-white border border-red-200 text-red-700 hover:bg-red-100 shrink-0"
          >
            Retry
          </button>
        )}
      </div>
    );
  }

  const hasEquipment = equipment.length > 0;
  const hasAccessibility = accessibilityFeatures.length > 0;

  if (!hasEquipment && !hasAccessibility) {
    return (
      <div
        data-testid="venue-capabilities-empty"
        className={
          compact
            ? 'mt-2 text-[11px] text-gray-400 italic'
            : 'p-4 rounded-md border border-dashed border-gray-200 bg-gray-50 text-xs text-gray-500 text-center'
        }
      >
        No equipment or accessibility capabilities recorded{venueName ? ` for ${venueName}` : ''}.
      </div>
    );
  }

  if (compact) {
    return (
      <div data-testid="venue-capabilities-compact" className="mt-2.5 space-y-1.5">
        {hasEquipment && (
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="inline-flex items-center gap-1 text-[10px] font-semibold text-gray-500 uppercase tracking-wide mr-0.5">
              <Wrench className="h-3 w-3 text-indigo-500" />
              Equipment:
            </span>
            {equipment.map((item) => (
              <span
                key={item.id || item.equipmentTypeId}
                data-testid={`venue-equipment-chip-${item.code}`}
                className={`inline-flex items-center gap-1 text-[11px] px-2 py-0.5 rounded border font-medium ${
                  item.isActive
                    ? 'bg-slate-50 text-slate-700 border-slate-200'
                    : 'bg-amber-50 text-amber-800 border-amber-200'
                }`}
              >
                <span>{item.name}</span>
                <span className="font-mono text-[10px] font-bold text-indigo-700">×{item.quantity}</span>
                {!item.isActive && <span className="text-[9px] uppercase">(Inactive)</span>}
              </span>
            ))}
          </div>
        )}

        {hasAccessibility && (
          <div className="flex flex-wrap items-center gap-1.5">
            <span className="inline-flex items-center gap-1 text-[10px] font-semibold text-gray-500 uppercase tracking-wide mr-0.5">
              <Accessibility className="h-3 w-3 text-emerald-600" />
              Accessibility:
            </span>
            {accessibilityFeatures.map((feat) => (
              <span
                key={feat.id || feat.accessibilityFeatureId}
                data-testid={`venue-accessibility-chip-${feat.code}`}
                className={`inline-flex items-center gap-1 text-[11px] px-2 py-0.5 rounded border font-medium ${
                  feat.isActive
                    ? 'bg-emerald-50 text-emerald-800 border-emerald-200'
                    : 'bg-amber-50 text-amber-800 border-amber-200'
                }`}
              >
                <CheckCircle2 className="h-3 w-3 text-emerald-600 shrink-0" />
                <span>{feat.name}</span>
                {!feat.isActive && <span className="text-[9px] uppercase">(Inactive)</span>}
              </span>
            ))}
          </div>
        )}
      </div>
    );
  }

  return (
    <section
      aria-label={venueName ? `Capabilities for ${venueName}` : 'Venue Capabilities'}
      data-testid="venue-capabilities-panel"
      className="bg-white rounded-lg border border-gray-200 shadow-sm p-5 space-y-4"
    >
      <div className="border-b border-gray-100 pb-2.5 flex items-center justify-between">
        <div>
          <h3 className="text-sm font-bold text-gray-900">
            Venue Capabilities{venueName ? ` — ${venueName}` : ''}
          </h3>
          <p className="text-xs text-gray-500 mt-0.5">
            Structured audio-visual equipment inventory and physical accessibility features.
          </p>
        </div>
        <span className="text-[11px] text-gray-500 font-medium">
          {equipment.length} equipment • {accessibilityFeatures.length} accessibility
        </span>
      </div>

      <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
        {/* Equipment Column */}
        <div className="space-y-2">
          <h4 className="text-xs font-semibold text-gray-700 flex items-center gap-1.5">
            <Wrench className="h-3.5 w-3.5 text-indigo-600" />
            Equipment &amp; Quantities
          </h4>
          {!hasEquipment ? (
            <p className="text-xs text-gray-400 italic p-3 bg-gray-50 rounded border border-gray-100">
              No equipment assigned to this venue.
            </p>
          ) : (
            <ul className="space-y-2">
              {equipment.map((item) => (
                <li
                  key={item.id || item.equipmentTypeId}
                  data-testid={`panel-equipment-${item.code}`}
                  className="p-2.5 rounded-md border border-gray-200 bg-gray-50/60 text-xs flex items-start justify-between gap-2"
                >
                  <div className="space-y-0.5">
                    <div className="flex items-center gap-1.5 flex-wrap">
                      <span className="font-semibold text-gray-900">{item.name}</span>
                      <span className="font-mono text-[10px] px-1.5 py-0.5 rounded bg-white border border-gray-200 text-gray-500">
                        {item.code}
                      </span>
                      {!item.isActive && (
                        <span className="text-[10px] px-1.5 py-0.5 rounded bg-amber-100 text-amber-800 font-semibold">
                          Inactive
                        </span>
                      )}
                    </div>
                    {item.notes && <p className="text-[11px] text-gray-600">{item.notes}</p>}
                  </div>
                  <span className="shrink-0 inline-flex items-center px-2 py-0.5 rounded-full text-[11px] font-bold bg-indigo-100 text-indigo-800">
                    Qty: {item.quantity}
                  </span>
                </li>
              ))}
            </ul>
          )}
        </div>

        {/* Accessibility Column */}
        <div className="space-y-2">
          <h4 className="text-xs font-semibold text-gray-700 flex items-center gap-1.5">
            <Accessibility className="h-3.5 w-3.5 text-emerald-600" />
            Accessibility Features
          </h4>
          {!hasAccessibility ? (
            <p className="text-xs text-gray-400 italic p-3 bg-gray-50 rounded border border-gray-100">
              No accessibility features assigned to this venue.
            </p>
          ) : (
            <ul className="space-y-2">
              {accessibilityFeatures.map((feat) => (
                <li
                  key={feat.id || feat.accessibilityFeatureId}
                  data-testid={`panel-accessibility-${feat.code}`}
                  className="p-2.5 rounded-md border border-emerald-200 bg-emerald-50/40 text-xs space-y-0.5"
                >
                  <div className="flex items-center gap-1.5 flex-wrap">
                    <CheckCircle2 className="h-3.5 w-3.5 text-emerald-600 shrink-0" />
                    <span className="font-semibold text-gray-900">{feat.name}</span>
                    <span className="font-mono text-[10px] px-1.5 py-0.5 rounded bg-white border border-emerald-200 text-gray-500">
                      {feat.code}
                    </span>
                    {!feat.isActive && (
                      <span className="text-[10px] px-1.5 py-0.5 rounded bg-amber-100 text-amber-800 font-semibold">
                        Inactive
                      </span>
                    )}
                  </div>
                  {feat.notes && <p className="text-[11px] text-gray-600 pl-5">{feat.notes}</p>}
                </li>
              ))}
            </ul>
          )}
        </div>
      </div>
    </section>
  );
};
