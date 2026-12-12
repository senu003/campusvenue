import React, { useEffect, useState, useCallback } from 'react';
import {
  Accessibility,
  AlertCircle,
  AlertTriangle,
  Award,
  Building2,
  CalendarCheck,
  CheckCircle2,
  ChevronDown,
  ChevronUp,
  Clock,
  RefreshCw,
  Send,
  ShieldCheck,
  SlidersHorizontal,
  Sparkles,
  Users,
  Wrench,
  XCircle,
} from 'lucide-react';
import type {
  AccessibilityFeatureDto,
  BuildingDto,
  CheckAvailabilityResponse,
  EquipmentTypeDto,
  RecommendVenuesRequest,
  RecommendVenuesResponse,
  RecommendedVenueDto,
  RejectedVenueDto,
  VenueDto,
  VenueType,
} from './types';
import {
  fetchAccessibilityFeatures,
  fetchEquipmentTypes,
  recommendVenues,
} from './api';
import { getMediaContentUrl } from './mediaUtils';

interface VenueRecommendationsPanelProps {
  buildings: BuildingDto[];
  isEventCoordinator: boolean;
  onViewVenueInCatalog: (venue: VenueDto) => void;
  onRequestVenueBooking: (
    venue: VenueDto,
    availability: CheckAvailabilityResponse,
    expectedAttendance: number
  ) => void;
}

function getDefaultEventDate(): string {
  const date = new Date();
  date.setDate(date.getDate() + 5);
  return date.toISOString().split('T')[0];
}

function getRejectionBadgeStyle(category: string): string {
  switch (category) {
    case 'InsufficientCapacity':
      return 'bg-orange-100 text-orange-800 border-orange-200';
    case 'AvailabilityUnverified':
      return 'bg-amber-100 text-amber-800 border-amber-200';
    case 'BufferConflict':
      return 'bg-yellow-100 text-yellow-800 border-yellow-200';
    case 'MissingEquipment':
    case 'InsufficientEquipmentQuantity':
      return 'bg-purple-100 text-purple-800 border-purple-200';
    case 'MissingAccessibilityFeature':
      return 'bg-sky-100 text-sky-800 border-sky-200';
    default:
      return 'bg-rose-100 text-rose-800 border-rose-200';
  }
}

function getScoreBarWidthClass(score: number, maxScore: number): string {
  if (maxScore <= 0 || score <= 0) return 'w-0';
  const ratio = score / maxScore;
  if (ratio >= 0.96) return 'w-full';
  if (ratio >= 0.88) return 'w-11/12';
  if (ratio >= 0.8) return 'w-5/6';
  if (ratio >= 0.72) return 'w-3/4';
  if (ratio >= 0.64) return 'w-2/3';
  if (ratio >= 0.55) return 'w-7/12';
  if (ratio >= 0.46) return 'w-1/2';
  if (ratio >= 0.38) return 'w-5/12';
  if (ratio >= 0.3) return 'w-1/3';
  if (ratio >= 0.22) return 'w-1/4';
  if (ratio >= 0.12) return 'w-1/6';
  return 'w-1/12';
}

export const VenueRecommendationsPanel: React.FC<VenueRecommendationsPanelProps> = ({
  buildings,
  isEventCoordinator,
  onViewVenueInCatalog,
  onRequestVenueBooking,
}) => {
  // Catalog metadata for requirement pickers
  const [equipmentCatalog, setEquipmentCatalog] = useState<EquipmentTypeDto[]>([]);
  const [accessibilityCatalog, setAccessibilityCatalog] = useState<AccessibilityFeatureDto[]>([]);
  const [loadingCatalogs, setLoadingCatalogs] = useState<boolean>(true);
  const [catalogError, setCatalogError] = useState<string | null>(null);

  // Requirement inputs
  const [eventDate, setEventDate] = useState<string>(getDefaultEventDate);
  const [startTime, setStartTime] = useState<string>('09:00');
  const [endTime, setEndTime] = useState<string>('11:00');
  const [expectedAttendance, setExpectedAttendance] = useState<string>('60');
  const [useVenueDefaultBuffers, setUseVenueDefaultBuffers] = useState<boolean>(true);
  const [setupMinutes, setSetupMinutes] = useState<string>('30');
  const [cleanupMinutes, setCleanupMinutes] = useState<string>('30');
  const [selectedEquipmentQuantities, setSelectedEquipmentQuantities] = useState<Record<string, number>>({});
  const [selectedAccessibilityIds, setSelectedAccessibilityIds] = useState<string[]>([]);
  const [preferredBuildingId, setPreferredBuildingId] = useState<string>('');
  const [preferredVenueType, setPreferredVenueType] = useState<VenueType | ''>('');
  const [includeRejected, setIncludeRejected] = useState<boolean>(true);

  // Search state
  const [searching, setSearching] = useState<boolean>(false);
  const [searchError, setSearchError] = useState<string | null>(null);
  const [validationError, setValidationError] = useState<string | null>(null);
  const [result, setResult] = useState<RecommendVenuesResponse | null>(null);
  const [showRejectedSection, setShowRejectedSection] = useState<boolean>(true);

  const loadCapabilityCatalogs = useCallback(async () => {
    setLoadingCatalogs(true);
    setCatalogError(null);
    try {
      const [eqData, accData] = await Promise.all([
        fetchEquipmentTypes(false),
        fetchAccessibilityFeatures(false),
      ]);
      setEquipmentCatalog(eqData);
      setAccessibilityCatalog(accData);
    } catch (err: unknown) {
      setCatalogError(
        err instanceof Error
          ? err.message
          : 'Failed to load equipment and accessibility options.'
      );
    } finally {
      setLoadingCatalogs(false);
    }
  }, []);

  useEffect(() => {
    let ignore = false;

    async function loadInitialCatalogs() {
      try {
        const [eqData, accData] = await Promise.all([
          fetchEquipmentTypes(false),
          fetchAccessibilityFeatures(false),
        ]);
        if (!ignore) {
          setEquipmentCatalog(eqData);
          setAccessibilityCatalog(accData);
          setCatalogError(null);
        }
      } catch (err: unknown) {
        if (!ignore) {
          setCatalogError(
            err instanceof Error
              ? err.message
              : 'Failed to load equipment and accessibility options.'
          );
        }
      } finally {
        if (!ignore) {
          setLoadingCatalogs(false);
        }
      }
    }

    void loadInitialCatalogs();

    return () => {
      ignore = true;
    };
  }, []);

  const toggleEquipmentRequirement = (equipmentTypeId: string, checked: boolean) => {
    setSelectedEquipmentQuantities((prev) => {
      if (!checked) {
        const next = { ...prev };
        delete next[equipmentTypeId];
        return next;
      }
      return {
        ...prev,
        [equipmentTypeId]: prev[equipmentTypeId] ?? 1,
      };
    });
  };

  const updateEquipmentQuantity = (equipmentTypeId: string, rawValue: string) => {
    const parsed = parseInt(rawValue, 10);
    const safeQuantity = Number.isFinite(parsed) && parsed > 0 ? parsed : 1;
    setSelectedEquipmentQuantities((prev) => ({
      ...prev,
      [equipmentTypeId]: safeQuantity,
    }));
  };

  const toggleAccessibilityRequirement = (featureId: string) => {
    setSelectedAccessibilityIds((prev) =>
      prev.includes(featureId)
        ? prev.filter((id) => id !== featureId)
        : [...prev, featureId]
    );
  };

  const buildRequestPayload = (): RecommendVenuesRequest | null => {
    setValidationError(null);

    if (!eventDate || !startTime || !endTime) {
      setValidationError('Event date, start time, and end time are required.');
      return null;
    }

    const startDate = new Date(`${eventDate}T${startTime}:00+05:30`);
    const endDate = new Date(`${eventDate}T${endTime}:00+05:30`);
    if (Number.isNaN(startDate.getTime()) || Number.isNaN(endDate.getTime())) {
      setValidationError('Please enter a valid event date and start/end time.');
      return null;
    }

    if (endDate <= startDate) {
      setValidationError('Event end time must be strictly after event start time.');
      return null;
    }

    const parsedAttendance = parseInt(expectedAttendance, 10);
    if (!Number.isInteger(parsedAttendance) || parsedAttendance <= 0) {
      setValidationError('Expected attendance must be a positive whole number.');
      return null;
    }

    let setupOverride: number | null = null;
    let cleanupOverride: number | null = null;
    if (!useVenueDefaultBuffers) {
      const parsedSetup = parseInt(setupMinutes, 10);
      const parsedCleanup = parseInt(cleanupMinutes, 10);
      if (!Number.isInteger(parsedSetup) || parsedSetup < 0 || parsedSetup > 480) {
        setValidationError('Setup buffer minutes must be between 0 and 480.');
        return null;
      }
      if (!Number.isInteger(parsedCleanup) || parsedCleanup < 0 || parsedCleanup > 480) {
        setValidationError('Cleanup buffer minutes must be between 0 and 480.');
        return null;
      }
      setupOverride = parsedSetup;
      cleanupOverride = parsedCleanup;
    }

    const requiredEquipment = Object.entries(selectedEquipmentQuantities).map(
      ([equipmentTypeId, minQuantity]) => ({
        equipmentTypeId,
        minQuantity,
      })
    );

    return {
      eventStartUtc: startDate.toISOString(),
      eventEndUtc: endDate.toISOString(),
      expectedAttendance: parsedAttendance,
      setupMinutes: setupOverride,
      cleanupMinutes: cleanupOverride,
      requiredEquipment,
      requiredAccessibilityFeatureIds: selectedAccessibilityIds,
      preferredBuildingId: preferredBuildingId || null,
      preferredVenueType: preferredVenueType || null,
      includeRejected,
    };
  };

  const executeRecommendationSearch = async () => {
    const payload = buildRequestPayload();
    if (!payload) {
      return;
    }

    setSearching(true);
    setSearchError(null);

    try {
      const data = await recommendVenues(payload);
      setResult(data);
    } catch (err: unknown) {
      setSearchError(
        err instanceof Error
          ? err.message
          : 'Failed to calculate venue recommendations.'
      );
    } finally {
      setSearching(false);
    }
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    await executeRecommendationSearch();
  };

  return (
    <div className="grid grid-cols-1 lg:grid-cols-12 gap-6" data-testid="venue-recommendations-panel">
      {/* Left Column: Event Requirement Inputs */}
      <div className="lg:col-span-5">
        <form
          onSubmit={handleSubmit}
          className="bg-white rounded-lg border border-gray-200 shadow-sm p-5 space-y-5 text-xs"
          data-testid="recommendation-search-form"
        >
          <div className="border-b border-gray-100 pb-3">
            <h2 className="text-base font-bold text-gray-900 flex items-center gap-2">
              <Sparkles className="h-4 w-4 text-indigo-600" />
              Explainable Venue Finder
            </h2>
            <p className="text-xs text-gray-500 mt-1">
              Enter your event schedule, headcount, and required equipment or accessibility features.
              CampusVenue deterministically filters and ranks spaces with transparent rationales.
            </p>
          </div>

          {validationError && (
            <div
              role="alert"
              data-testid="recommendations-validation-error"
              className="p-3 rounded-md border border-red-200 bg-red-50 text-red-700 flex items-start gap-2"
            >
              <AlertTriangle className="h-4 w-4 text-red-500 shrink-0 mt-0.5" />
              <span>{validationError}</span>
            </div>
          )}

          {/* Date & Time Window */}
          <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
            <div>
              <label htmlFor="rec-event-date" className="block font-medium text-gray-700 mb-1">
                Event Date
              </label>
              <input
                id="rec-event-date"
                data-testid="rec-event-date"
                type="date"
                value={eventDate}
                onChange={(e) => setEventDate(e.target.value)}
                className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500"
                required
              />
            </div>
            <div>
              <label htmlFor="rec-start-time" className="block font-medium text-gray-700 mb-1">
                Start (Local)
              </label>
              <input
                id="rec-start-time"
                data-testid="rec-start-time"
                type="time"
                value={startTime}
                onChange={(e) => setStartTime(e.target.value)}
                className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500"
                required
              />
            </div>
            <div>
              <label htmlFor="rec-end-time" className="block font-medium text-gray-700 mb-1">
                End (Local)
              </label>
              <input
                id="rec-end-time"
                data-testid="rec-end-time"
                type="time"
                value={endTime}
                onChange={(e) => setEndTime(e.target.value)}
                className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500"
                required
              />
            </div>
          </div>

          {/* Expected Attendance & Buffer Policy */}
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div>
              <label htmlFor="rec-attendance" className="block font-medium text-gray-700 mb-1">
                Expected Attendance
              </label>
              <input
                id="rec-attendance"
                data-testid="rec-attendance"
                type="number"
                min={1}
                value={expectedAttendance}
                onChange={(e) => setExpectedAttendance(e.target.value)}
                className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500"
                required
              />
            </div>

            <div className="flex flex-col justify-end">
              <label className="flex items-center gap-2 p-2 rounded-md border border-gray-200 bg-gray-50 cursor-pointer">
                <input
                  type="checkbox"
                  data-testid="rec-use-default-buffers"
                  checked={useVenueDefaultBuffers}
                  onChange={(e) => setUseVenueDefaultBuffers(e.target.checked)}
                  className="rounded border-gray-300 text-indigo-600 focus:ring-indigo-500"
                />
                <span className="text-gray-700 font-medium">Use each venue&apos;s default buffers</span>
              </label>
            </div>
          </div>

          {!useVenueDefaultBuffers && (
            <div className="grid grid-cols-2 gap-3 p-3 bg-gray-50 rounded-md border border-gray-200">
              <div>
                <label htmlFor="rec-setup-minutes" className="block font-medium text-gray-700 mb-1">
                  Setup Buffer (min)
                </label>
                <input
                  id="rec-setup-minutes"
                  data-testid="rec-setup-minutes"
                  type="number"
                  min={0}
                  max={480}
                  value={setupMinutes}
                  onChange={(e) => setSetupMinutes(e.target.value)}
                  className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500"
                />
              </div>
              <div>
                <label htmlFor="rec-cleanup-minutes" className="block font-medium text-gray-700 mb-1">
                  Cleanup Buffer (min)
                </label>
                <input
                  id="rec-cleanup-minutes"
                  data-testid="rec-cleanup-minutes"
                  type="number"
                  min={0}
                  max={480}
                  value={cleanupMinutes}
                  onChange={(e) => setCleanupMinutes(e.target.value)}
                  className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500"
                />
              </div>
            </div>
          )}

          {/* Optional Building & Venue Type Preferences (No Proximity) */}
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 pt-1 border-t border-gray-100">
            <div>
              <label htmlFor="rec-preferred-building" className="block font-medium text-gray-700 mb-1">
                Preferred Building (Optional)
              </label>
              <select
                id="rec-preferred-building"
                data-testid="rec-preferred-building"
                value={preferredBuildingId}
                onChange={(e) => setPreferredBuildingId(e.target.value)}
                className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500 bg-white"
              >
                <option value="">No building preference</option>
                {buildings.map((b) => (
                  <option key={b.id} value={b.id}>
                    {b.name} ({b.code})
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label htmlFor="rec-preferred-type" className="block font-medium text-gray-700 mb-1">
                Preferred Venue Type (Optional)
              </label>
              <select
                id="rec-preferred-type"
                data-testid="rec-preferred-type"
                value={preferredVenueType}
                onChange={(e) => setPreferredVenueType(e.target.value as VenueType | '')}
                className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500 bg-white"
              >
                <option value="">Any venue type</option>
                <option value="Central">Central</option>
                <option value="Departmental">Departmental</option>
              </select>
            </div>
          </div>

          {/* Required Equipment & Accessibility Capabilities */}
          <div className="space-y-3 pt-2 border-t border-gray-100">
            <div className="flex items-center justify-between">
              <span className="font-semibold text-gray-800 flex items-center gap-1.5">
                <SlidersHorizontal className="h-3.5 w-3.5 text-indigo-600" />
                Required Equipment &amp; Accessibility
              </span>
              {loadingCatalogs && (
                <span className="text-[11px] text-gray-400 flex items-center gap-1">
                  <RefreshCw className="h-3 w-3 animate-spin" />
                  Loading options...
                </span>
              )}
            </div>

            {catalogError && (
              <div
                role="alert"
                data-testid="rec-catalog-error"
                className="p-2.5 rounded border border-amber-200 bg-amber-50 text-amber-800 flex items-center justify-between gap-2"
              >
                <span>{catalogError}</span>
                <button
                  type="button"
                  onClick={() => void loadCapabilityCatalogs()}
                  className="px-2 py-0.5 rounded bg-white border border-amber-300 text-amber-800 font-semibold hover:bg-amber-100"
                >
                  Retry
                </button>
              </div>
            )}

            {/* Required Equipment */}
            <div className="space-y-1.5">
              <p className="text-[11px] font-semibold text-gray-600 flex items-center gap-1">
                <Wrench className="h-3 w-3 text-indigo-500" />
                Required Equipment &amp; Minimum Quantity
              </p>
              {equipmentCatalog.length === 0 && !loadingCatalogs ? (
                <p className="text-[11px] text-gray-400 italic">No active equipment types in catalog.</p>
              ) : (
                <div className="space-y-1.5 max-h-40 overflow-y-auto pr-1">
                  {equipmentCatalog.map((eq) => {
                    const isChecked = Object.prototype.hasOwnProperty.call(selectedEquipmentQuantities, eq.id);
                    const qty = selectedEquipmentQuantities[eq.id] ?? 1;
                    return (
                      <div
                        key={eq.id}
                        className={`flex items-center justify-between gap-2 p-2 rounded border ${
                          isChecked ? 'border-indigo-300 bg-indigo-50/40' : 'border-gray-200 bg-gray-50/40'
                        }`}
                      >
                        <label className="flex items-center gap-2 cursor-pointer flex-1 min-w-0">
                          <input
                            type="checkbox"
                            data-testid={`rec-equip-checkbox-${eq.code}`}
                            checked={isChecked}
                            onChange={(e) => toggleEquipmentRequirement(eq.id, e.target.checked)}
                            className="rounded border-gray-300 text-indigo-600 focus:ring-indigo-500"
                          />
                          <span className="truncate font-medium text-gray-800">{eq.name}</span>
                          <span className="font-mono text-[10px] text-gray-400">{eq.code}</span>
                        </label>
                        {isChecked && (
                          <div className="flex items-center gap-1 shrink-0">
                            <label htmlFor={`rec-equip-qty-${eq.code}`} className="text-[10px] text-gray-500">
                              Min:
                            </label>
                            <input
                              id={`rec-equip-qty-${eq.code}`}
                              data-testid={`rec-equip-qty-${eq.code}`}
                              type="number"
                              min={1}
                              max={100}
                              value={qty}
                              onChange={(e) => updateEquipmentQuantity(eq.id, e.target.value)}
                              className="w-14 text-xs rounded border-gray-300 py-0.5 px-1.5"
                            />
                          </div>
                        )}
                      </div>
                    );
                  })}
                </div>
              )}
            </div>

            {/* Required Accessibility Features */}
            <div className="space-y-1.5">
              <p className="text-[11px] font-semibold text-gray-600 flex items-center gap-1">
                <Accessibility className="h-3 w-3 text-emerald-600" />
                Required Accessibility Features
              </p>
              {accessibilityCatalog.length === 0 && !loadingCatalogs ? (
                <p className="text-[11px] text-gray-400 italic">No active accessibility features in catalog.</p>
              ) : (
                <div className="space-y-1.5 max-h-36 overflow-y-auto pr-1">
                  {accessibilityCatalog.map((feat) => {
                    const isChecked = selectedAccessibilityIds.includes(feat.id);
                    return (
                      <label
                        key={feat.id}
                        className={`flex items-center gap-2 p-2 rounded border cursor-pointer ${
                          isChecked ? 'border-emerald-300 bg-emerald-50/40' : 'border-gray-200 bg-gray-50/40'
                        }`}
                      >
                        <input
                          type="checkbox"
                          data-testid={`rec-acc-checkbox-${feat.code}`}
                          checked={isChecked}
                          onChange={() => toggleAccessibilityRequirement(feat.id)}
                          className="rounded border-gray-300 text-emerald-600 focus:ring-emerald-500"
                        />
                        <span className="truncate font-medium text-gray-800">{feat.name}</span>
                        <span className="font-mono text-[10px] text-gray-400">{feat.code}</span>
                      </label>
                    );
                  })}
                </div>
              )}
            </div>
          </div>

          <label className="flex items-center gap-2 pt-1 cursor-pointer">
            <input
              type="checkbox"
              data-testid="rec-include-rejected"
              checked={includeRejected}
              onChange={(e) => setIncludeRejected(e.target.checked)}
              className="rounded border-gray-300 text-indigo-600 focus:ring-indigo-500"
            />
            <span className="text-gray-700 font-medium">Include excluded venues &amp; rejection reasons</span>
          </label>

          <button
            type="submit"
            data-testid="find-recommendations-btn"
            disabled={searching}
            className="w-full inline-flex justify-center items-center py-2.5 px-4 border border-transparent shadow-sm text-xs font-semibold rounded-md text-white bg-indigo-600 hover:bg-indigo-700 focus:outline-none focus:ring-2 focus:ring-offset-2 focus:ring-indigo-500 disabled:opacity-50"
          >
            {searching ? (
              <>
                <RefreshCw className="h-4 w-4 animate-spin mr-2" />
                Ranking Eligible Venues...
              </>
            ) : (
              <>
                <Sparkles className="h-4 w-4 mr-1.5" />
                Find Recommended Venues
              </>
            )}
          </button>
        </form>
      </div>

      {/* Right Column: Ranked Results & Explanations */}
      <div className="lg:col-span-7 space-y-5">
        {searching && (
          <div
            data-testid="recommendations-loading"
            className="bg-white rounded-lg border border-gray-200 p-10 flex flex-col items-center justify-center gap-3 text-xs text-gray-500"
          >
            <RefreshCw className="h-6 w-6 animate-spin text-indigo-600" />
            <p className="font-medium text-gray-700">
              Evaluating capacity, availability intervals, buffers, and capabilities across active venues...
            </p>
          </div>
        )}

        {!searching && searchError && (
          <div
            role="alert"
            data-testid="recommendations-error"
            className="bg-red-50 border border-red-200 rounded-lg p-5 space-y-3 text-xs text-red-800"
          >
            <div className="flex items-start gap-2">
              <AlertTriangle className="h-5 w-5 text-red-500 shrink-0 mt-0.5" />
              <div className="space-y-1">
                <h3 className="text-sm font-bold text-red-900">Recommendation Search Failed</h3>
                <p>{searchError}</p>
              </div>
            </div>
            <button
              type="button"
              data-testid="recommendations-retry-btn"
              onClick={() => void executeRecommendationSearch()}
              className="inline-flex items-center gap-1.5 px-3 py-1.5 rounded bg-white border border-red-300 text-red-700 font-semibold hover:bg-red-100"
            >
              <RefreshCw className="h-3.5 w-3.5" />
              Retry Search
            </button>
          </div>
        )}

        {!searching && !searchError && !result && (
          <div
            data-testid="recommendations-initial"
            className="bg-white rounded-lg border border-dashed border-gray-300 p-10 text-center space-y-2 text-xs text-gray-500"
          >
            <Award className="h-8 w-8 text-indigo-400 mx-auto" />
            <h3 className="text-sm font-bold text-gray-800">Ready to Recommend Campus Venues</h3>
            <p className="max-w-md mx-auto">
              Specify your event window, expected headcount, and required equipment or accessibility features, then click{' '}
              <strong>Find Recommended Venues</strong> to view ranked matches and transparent score breakdowns.
            </p>
          </div>
        )}

        {!searching && !searchError && result && (
          <>
            {/* Summary Banner */}
            <div
              data-testid="recommendations-summary"
              className="bg-white rounded-lg border border-gray-200 shadow-xs p-4 flex flex-wrap items-center justify-between gap-3 text-xs"
            >
              <div className="space-y-0.5">
                <h3 className="text-sm font-bold text-gray-900">Recommendation Results</h3>
                <p className="text-gray-500">
                  Evaluated <strong>{result.totalEvaluatedVenues}</strong> active venue(s) for{' '}
                  <strong>{result.expectedAttendance}</strong> attendees.
                </p>
              </div>
              <div className="flex items-center gap-2">
                <span className="px-2.5 py-1 rounded-full font-semibold bg-emerald-100 text-emerald-800">
                  {result.eligibleCount} Eligible
                </span>
                <span className="px-2.5 py-1 rounded-full font-semibold bg-gray-100 text-gray-700">
                  {result.rejectedCount} Excluded
                </span>
              </div>
            </div>

            {/* Empty Eligible State */}
            {result.recommendedVenues.length === 0 ? (
              <div
                data-testid="recommendations-empty"
                className="bg-white rounded-lg border border-amber-200 p-8 text-center space-y-2 text-xs"
              >
                <AlertCircle className="h-8 w-8 text-amber-500 mx-auto" />
                <h3 className="text-sm font-bold text-gray-900">No Eligible Venues Found</h3>
                <p className="text-gray-600 max-w-md mx-auto">
                  None of the {result.totalEvaluatedVenues} active venue(s) satisfied all capacity, schedule availability,
                  equipment, and accessibility constraints. Review the exclusion reasons below or adjust your requirements.
                </p>
              </div>
            ) : (
              <div className="space-y-4" data-testid="recommended-venues-list">
                {result.recommendedVenues.map((rec) => (
                  <RecommendedVenueCard
                    key={rec.venue.id}
                    recommendation={rec}
                    expectedAttendance={result.expectedAttendance}
                    isEventCoordinator={isEventCoordinator}
                    onViewVenueInCatalog={onViewVenueInCatalog}
                    onRequestVenueBooking={onRequestVenueBooking}
                  />
                ))}
              </div>
            )}

            {/* Rejected / Excluded Venues Section */}
            {result.rejectedVenues.length > 0 && (
              <div
                data-testid="rejected-venues-section"
                className="bg-white rounded-lg border border-gray-200 shadow-xs overflow-hidden"
              >
                <button
                  type="button"
                  data-testid="toggle-rejected-venues-btn"
                  onClick={() => setShowRejectedSection((prev) => !prev)}
                  className="w-full px-4 py-3 bg-gray-50 border-b border-gray-200 flex items-center justify-between text-xs font-bold text-gray-800 hover:bg-gray-100"
                >
                  <span className="flex items-center gap-2">
                    <XCircle className="h-4 w-4 text-rose-500" />
                    Excluded Venues &amp; Rejection Reasons ({result.rejectedVenues.length})
                  </span>
                  {showRejectedSection ? (
                    <ChevronUp className="h-4 w-4 text-gray-500" />
                  ) : (
                    <ChevronDown className="h-4 w-4 text-gray-500" />
                  )}
                </button>

                {showRejectedSection && (
                  <div className="divide-y divide-gray-100">
                    {result.rejectedVenues.map((rej) => (
                      <RejectedVenueRow
                        key={rej.venue.id}
                        rejected={rej}
                        onViewVenueInCatalog={onViewVenueInCatalog}
                      />
                    ))}
                  </div>
                )}
              </div>
            )}
          </>
        )}
      </div>
    </div>
  );
};

interface RecommendedVenueCardProps {
  recommendation: RecommendedVenueDto;
  expectedAttendance: number;
  isEventCoordinator: boolean;
  onViewVenueInCatalog: (venue: VenueDto) => void;
  onRequestVenueBooking: (
    venue: VenueDto,
    availability: CheckAvailabilityResponse,
    expectedAttendance: number
  ) => void;
}

const RecommendedVenueCard: React.FC<RecommendedVenueCardProps> = ({
  recommendation,
  expectedAttendance,
  isEventCoordinator,
  onViewVenueInCatalog,
  onRequestVenueBooking,
}) => {
  const {
    rank,
    totalScore,
    maxPossibleScore,
    capacityUtilizationPercent,
    venue,
    availability,
    hasAssignedManagers,
    canRequestBooking,
    preferredBuildingMatched,
    preferredVenueTypeMatched,
    scoreBreakdown,
    equipmentMatches,
    accessibilityMatches,
    warnings,
  } = recommendation;

  const coverPhoto =
    venue.media?.find((m) => m.isCover && m.publicationStatus === 'Published') ??
    venue.media?.find((m) => m.publicationStatus === 'Published');

  return (
    <article
      data-testid={`recommended-venue-card-${venue.code}`}
      className={`bg-white rounded-lg border shadow-sm p-5 space-y-4 text-xs ${
        rank === 1 ? 'border-indigo-400 ring-1 ring-indigo-100' : 'border-gray-200'
      }`}
    >
      {/* Header Row */}
      <div className="flex flex-col sm:flex-row sm:items-start justify-between gap-3 border-b border-gray-100 pb-3">
        <div className="flex items-start gap-3">
          {coverPhoto && (
            <img
              src={getMediaContentUrl(coverPhoto)}
              alt={coverPhoto.altText || venue.name}
              className="w-16 h-16 rounded-md object-cover border border-gray-200 shrink-0"
            />
          )}
          <div className="space-y-1">
            <div className="flex items-center flex-wrap gap-2">
              <span
                data-testid={`recommendation-rank-${venue.code}`}
                className={`px-2 py-0.5 rounded-full text-[11px] font-bold ${
                  rank === 1
                    ? 'bg-indigo-600 text-white'
                    : 'bg-indigo-50 text-indigo-700 border border-indigo-200'
                }`}
              >
                #{rank} {rank === 1 ? 'Best Match' : 'Match'}
              </span>
              <h4 className="text-sm font-bold text-gray-900">{venue.name}</h4>
              <span className="font-mono text-[11px] text-gray-400">{venue.code}</span>
            </div>

            <div className="flex flex-wrap items-center gap-2 text-[11px] text-gray-600">
              <span className="inline-flex items-center gap-1">
                <Users className="h-3.5 w-3.5 text-gray-400" />
                {venue.capacity} seats ({capacityUtilizationPercent.toFixed(0)}% utilization)
              </span>
              <span>&bull;</span>
              <span>{venue.type} Managed</span>
              <span>&bull;</span>
              <span className="inline-flex items-center gap-1">
                <Building2 className="h-3.5 w-3.5 text-indigo-500" />
                {venue.buildingName ? `${venue.buildingName} (${venue.buildingCode})` : 'Unassigned'}
              </span>
              {preferredBuildingMatched && (
                <span className="px-1.5 py-0.5 rounded bg-indigo-100 text-indigo-800 font-semibold text-[10px]">
                  Preferred Building
                </span>
              )}
              {preferredVenueTypeMatched && (
                <span className="px-1.5 py-0.5 rounded bg-purple-100 text-purple-800 font-semibold text-[10px]">
                  Preferred Type
                </span>
              )}
            </div>
          </div>
        </div>

        {/* Score Pill */}
        <div className="text-left sm:text-right shrink-0">
          <div
            data-testid={`recommendation-score-${venue.code}`}
            className="inline-flex items-baseline gap-1 px-3 py-1.5 rounded-lg bg-emerald-50 border border-emerald-200"
          >
            <span className="text-base font-extrabold text-emerald-800">{totalScore.toFixed(1)}</span>
            <span className="text-[11px] font-semibold text-emerald-700">/ {maxPossibleScore}</span>
          </div>
          <div className="text-[10px] text-gray-500 mt-1">Deterministic Match Score</div>
        </div>
      </div>

      {/* Score Breakdown */}
      <div className="space-y-2" data-testid={`score-breakdown-${venue.code}`}>
        <h5 className="text-[11px] font-bold uppercase tracking-wider text-gray-500">
          Score Breakdown &amp; Explanations
        </h5>
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
          {scoreBreakdown.map((comp) => {
            const widthClass = getScoreBarWidthClass(comp.score, comp.maxScore);
            return (
              <div key={comp.key} className="p-2.5 rounded-md bg-gray-50 border border-gray-100 space-y-1">
                <div className="flex items-center justify-between text-[11px]">
                  <span className="font-semibold text-gray-800">{comp.label}</span>
                  <span className="font-mono font-bold text-indigo-700">
                    {comp.score.toFixed(1)} / {comp.maxScore}
                  </span>
                </div>
                <div className="w-full h-1.5 bg-gray-200 rounded-full overflow-hidden">
                  <div className={`h-full bg-indigo-600 rounded-full ${widthClass}`} />
                </div>
                <p className="text-[11px] text-gray-600 leading-snug">{comp.summary}</p>
              </div>
            );
          })}
        </div>
      </div>

      {/* Matched Capabilities (if requested) */}
      {(equipmentMatches.length > 0 || accessibilityMatches.length > 0) && (
        <div className="flex flex-wrap gap-1.5 pt-1">
          {equipmentMatches.map((eq) => (
            <span
              key={eq.equipmentTypeId}
              className="inline-flex items-center gap-1 px-2 py-0.5 rounded bg-emerald-50 border border-emerald-200 text-emerald-800 text-[11px] font-medium"
            >
              <CheckCircle2 className="h-3 w-3 text-emerald-600" />
              {eq.name}: {eq.availableQuantity} available (min {eq.requiredQuantity})
            </span>
          ))}
          {accessibilityMatches.map((acc) => (
            <span
              key={acc.accessibilityFeatureId}
              className="inline-flex items-center gap-1 px-2 py-0.5 rounded bg-emerald-50 border border-emerald-200 text-emerald-800 text-[11px] font-medium"
            >
              <CheckCircle2 className="h-3 w-3 text-emerald-600" />
              {acc.name}
            </span>
          ))}
        </div>
      )}

      {/* Availability & Coverage Summary */}
      <div className="p-2.5 rounded-md bg-emerald-50/50 border border-emerald-200 text-[11px] text-emerald-950 flex flex-wrap items-center justify-between gap-2">
        <span className="inline-flex items-center gap-1.5 font-medium">
          <CalendarCheck className="h-3.5 w-3.5 text-emerald-600" />
          Verified Available &bull; Occupied +{availability.setupMinutes}m / +{availability.cleanupMinutes}m buffers
        </span>
        {availability.coverageDetails && (
          <span className="inline-flex items-center gap-1 text-emerald-800">
            <ShieldCheck className="h-3.5 w-3.5 text-emerald-600" />
            Source: {availability.coverageDetails.sourceName}
          </span>
        )}
      </div>

      {/* Warnings */}
      {warnings.length > 0 && (
        <div className="space-y-1.5">
          {warnings.map((warning, idx) => (
            <div
              key={idx}
              className="p-2.5 rounded-md bg-amber-50 border border-amber-200 text-[11px] text-amber-900 flex items-start gap-2"
            >
              <AlertTriangle className="h-3.5 w-3.5 text-amber-600 shrink-0 mt-0.5" />
              <span>{warning}</span>
            </div>
          ))}
        </div>
      )}

      {/* Actions */}
      <div className="flex flex-wrap items-center justify-end gap-2 pt-2 border-t border-gray-100">
        <button
          type="button"
          onClick={() => onViewVenueInCatalog(venue)}
          className="px-3 py-1.5 rounded-md border border-gray-300 text-gray-700 font-medium hover:bg-gray-50 inline-flex items-center gap-1"
        >
          <Clock className="h-3.5 w-3.5 text-gray-500" />
          View in Catalog
        </button>

        {canRequestBooking ? (
          <button
            type="button"
            data-testid={`request-recommended-${venue.code}`}
            onClick={() => onRequestVenueBooking(venue, availability, expectedAttendance)}
            className="px-3.5 py-1.5 rounded-md bg-emerald-600 hover:bg-emerald-700 text-white font-semibold inline-flex items-center gap-1.5 shadow-xs"
          >
            <Send className="h-3.5 w-3.5" />
            Request This Venue
          </button>
        ) : !hasAssignedManagers ? (
          <span className="text-[11px] text-amber-700 italic px-2">
            Requires assigned manager before booking
          </span>
        ) : !isEventCoordinator ? (
          <span className="text-[11px] text-gray-500 italic px-2">
            Event Coordinator role required to submit booking requests
          </span>
        ) : null}
      </div>
    </article>
  );
};

interface RejectedVenueRowProps {
  rejected: RejectedVenueDto;
  onViewVenueInCatalog: (venue: VenueDto) => void;
}

const RejectedVenueRow: React.FC<RejectedVenueRowProps> = ({
  rejected,
  onViewVenueInCatalog,
}) => {
  const { venue, rejectionReasons } = rejected;

  return (
    <div data-testid={`rejected-venue-row-${venue.code}`} className="p-4 space-y-2 text-xs">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <div className="flex items-center flex-wrap gap-2">
          <span className="font-bold text-gray-900">{venue.name}</span>
          <span className="font-mono text-[11px] text-gray-400">{venue.code}</span>
          <span className="text-[11px] text-gray-500">
            (Capacity: {venue.capacity}{venue.buildingName ? ` • ${venue.buildingName}` : ''})
          </span>
        </div>
        <button
          type="button"
          onClick={() => onViewVenueInCatalog(venue)}
          className="text-[11px] font-semibold text-indigo-600 hover:text-indigo-800"
        >
          Inspect in Catalog &rarr;
        </button>
      </div>

      <ul className="space-y-1.5">
        {rejectionReasons.map((reason, idx) => (
          <li
            key={`${reason.category}-${idx}`}
            className="flex items-start gap-2 text-[11px] text-gray-700"
          >
            <span
              className={`shrink-0 px-2 py-0.5 rounded border text-[10px] font-semibold ${getRejectionBadgeStyle(reason.category)}`}
            >
              {reason.title}
            </span>
            <span className="pt-0.5">{reason.detail}</span>
          </li>
        ))}
      </ul>
    </div>
  );
};
