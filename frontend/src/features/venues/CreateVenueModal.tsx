import React, { useEffect, useState } from 'react';
import { AlertTriangle, Building2, Plus, RefreshCw, X } from 'lucide-react';
import type { BuildingDto, VenueDto, VenueType } from './types';
import { createVenue, VenueConflictError } from './api';
import {
  getInitialCreateVenueFormValues,
  MAX_CODE_LENGTH,
  MAX_GENERAL_RULES_LENGTH,
  MAX_MANAGING_UNIT_LENGTH,
  MAX_NAME_LENGTH,
  validateCreateVenueForm,
  type CreateVenueFieldErrors,
  type CreateVenueFormValues,
} from './createVenueValidation';

interface CreateVenueModalProps {
  isOpen: boolean;
  canCreateVenue: boolean;
  buildings: BuildingDto[];
  loadingBuildings?: boolean;
  onClose: () => void;
  onCreated: (venue: VenueDto) => Promise<void> | void;
}

const CreateVenueModalContent: React.FC<Omit<CreateVenueModalProps, 'isOpen'>> = ({
  canCreateVenue,
  buildings,
  loadingBuildings = false,
  onClose,
  onCreated,
}) => {
  const [values, setValues] = useState<CreateVenueFormValues>(getInitialCreateVenueFormValues);
  const [fieldErrors, setFieldErrors] = useState<CreateVenueFieldErrors>({});
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState<boolean>(false);

  useEffect(() => {
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape' && !isSubmitting) {
        onClose();
      }
    };

    window.addEventListener('keydown', handleKeyDown);
    return () => {
      window.removeEventListener('keydown', handleKeyDown);
    };
  }, [isSubmitting, onClose]);

  const updateField = <K extends keyof CreateVenueFormValues>(
    field: K,
    value: CreateVenueFormValues[K]
  ) => {
    setValues((prev) => ({ ...prev, [field]: value }));
    setFieldErrors((prev) => (prev[field] ? { ...prev, [field]: undefined } : prev));
    if (submitError) {
      setSubmitError(null);
    }
  };

  const handleClose = () => {
    if (isSubmitting) return;
    onClose();
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSubmitting) return;

    if (!canCreateVenue) {
      setSubmitError(
        'You are not authorized to create venues. UniversityAdmin role with completed MFA is required.'
      );
      return;
    }

    const { errors, payload } = validateCreateVenueForm(values, buildings);
    if (!payload || Object.keys(errors).length > 0) {
      setFieldErrors(errors);
      setSubmitError('Please fix the highlighted validation errors before creating the venue.');
      return;
    }

    setIsSubmitting(true);
    setFieldErrors({});
    setSubmitError(null);

    try {
      const createdVenue = await createVenue(payload);
      await onCreated(createdVenue);
    } catch (err: unknown) {
      const message = err instanceof Error ? err.message : 'Failed to create venue.';
      setSubmitError(message);

      if (err instanceof VenueConflictError || /already exists/i.test(message)) {
        setFieldErrors({ code: message });
      }
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <div
      data-testid="create-venue-modal"
      role="dialog"
      aria-modal="true"
      aria-labelledby="create-venue-modal-title"
      className="fixed inset-0 z-50 overflow-y-auto bg-gray-900/50 flex items-center justify-center p-4"
    >
      <div className="bg-white rounded-xl shadow-xl max-w-2xl w-full p-6 space-y-5 text-xs border border-gray-200 max-h-[90vh] overflow-y-auto">
        <div className="flex items-start justify-between border-b border-gray-100 pb-3">
          <div>
            <h3
              id="create-venue-modal-title"
              className="text-base font-bold text-gray-900 flex items-center gap-2"
            >
              <Building2 className="h-5 w-5 text-indigo-600" />
              Create New Venue
            </h3>
            <p className="text-xs text-gray-500 mt-0.5">
              Register a campus venue with capacity, building assignment, operating hours, buffers, and booking rules.
            </p>
          </div>
          <button
            type="button"
            onClick={handleClose}
            disabled={isSubmitting}
            aria-label="Close create venue dialog"
            className="text-gray-400 hover:text-gray-600 disabled:opacity-50"
          >
            <X className="h-5 w-5" />
          </button>
        </div>

        {submitError && (
          <div
            data-testid="create-venue-error"
            role="alert"
            className="p-3 bg-red-50 border border-red-200 text-xs text-red-700 rounded-md flex items-center gap-2"
          >
            <AlertTriangle className="h-4 w-4 text-red-600 shrink-0" />
            <span>{submitError}</span>
          </div>
        )}

        <form onSubmit={handleSubmit} noValidate className="space-y-5">
          {/* Identity & Building Assignment */}
          <div className="space-y-3">
            <h4 className="text-[11px] font-bold uppercase tracking-wider text-gray-500 border-b border-gray-100 pb-1">
              Venue Details &amp; Assignment
            </h4>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
              <div>
                <label htmlFor="create-venue-name" className="block font-semibold text-gray-700 mb-1">
                  Venue Name *
                </label>
                <input
                  id="create-venue-name"
                  data-testid="create-venue-name"
                  type="text"
                  maxLength={MAX_NAME_LENGTH}
                  placeholder="e.g. Engineering Seminar Hall"
                  value={values.name}
                  onChange={(e) => updateField('name', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.name)}
                  aria-describedby={fieldErrors.name ? 'create-venue-name-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 ${
                    fieldErrors.name ? 'border-red-400' : 'border-gray-300'
                  }`}
                />
                {fieldErrors.name && (
                  <p id="create-venue-name-error" data-testid="error-create-venue-name" className="mt-1 text-[11px] text-red-600">
                    {fieldErrors.name}
                  </p>
                )}
              </div>

              <div>
                <label htmlFor="create-venue-code" className="block font-semibold text-gray-700 mb-1">
                  Venue Code *
                </label>
                <input
                  id="create-venue-code"
                  data-testid="create-venue-code"
                  type="text"
                  maxLength={MAX_CODE_LENGTH}
                  placeholder="e.g. ENG-SEM-101"
                  value={values.code}
                  onChange={(e) => updateField('code', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.code)}
                  aria-describedby={fieldErrors.code ? 'create-venue-code-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 uppercase font-mono ${
                    fieldErrors.code ? 'border-red-400' : 'border-gray-300'
                  }`}
                />
                {fieldErrors.code ? (
                  <p id="create-venue-code-error" data-testid="error-create-venue-code" className="mt-1 text-[11px] text-red-600">
                    {fieldErrors.code}
                  </p>
                ) : (
                  <p className="mt-1 text-[10px] text-gray-400">
                    Normalized to uppercase and must be unique.
                  </p>
                )}
              </div>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
              <div>
                <label htmlFor="create-venue-type" className="block font-semibold text-gray-700 mb-1">
                  Venue Type *
                </label>
                <select
                  id="create-venue-type"
                  data-testid="create-venue-type"
                  value={values.type}
                  onChange={(e) => updateField('type', e.target.value as VenueType | '')}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.type)}
                  aria-describedby={fieldErrors.type ? 'create-venue-type-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 bg-white ${
                    fieldErrors.type ? 'border-red-400' : 'border-gray-300'
                  }`}
                >
                  <option value="Central">Central (Campus-Wide)</option>
                  <option value="Departmental">Departmental (Locally Managed)</option>
                </select>
                {fieldErrors.type && (
                  <p id="create-venue-type-error" data-testid="error-create-venue-type" className="mt-1 text-[11px] text-red-600">
                    {fieldErrors.type}
                  </p>
                )}
              </div>

              <div>
                <label htmlFor="create-venue-managing-unit" className="block font-semibold text-gray-700 mb-1">
                  Managing Unit *
                </label>
                <input
                  id="create-venue-managing-unit"
                  data-testid="create-venue-managing-unit"
                  type="text"
                  maxLength={MAX_MANAGING_UNIT_LENGTH}
                  placeholder="e.g. Faculty of Engineering / Academic Affairs"
                  value={values.managingUnit}
                  onChange={(e) => updateField('managingUnit', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.managingUnit)}
                  aria-describedby={fieldErrors.managingUnit ? 'create-venue-managing-unit-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 ${
                    fieldErrors.managingUnit ? 'border-red-400' : 'border-gray-300'
                  }`}
                />
                {fieldErrors.managingUnit && (
                  <p
                    id="create-venue-managing-unit-error"
                    data-testid="error-create-venue-managing-unit"
                    className="mt-1 text-[11px] text-red-600"
                  >
                    {fieldErrors.managingUnit}
                  </p>
                )}
              </div>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
              <div>
                <label htmlFor="create-venue-building" className="block font-semibold text-gray-700 mb-1">
                  Building Assignment (Optional)
                </label>
                <select
                  id="create-venue-building"
                  data-testid="create-venue-building"
                  value={values.buildingId}
                  onChange={(e) => updateField('buildingId', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.buildingId)}
                  aria-describedby={fieldErrors.buildingId ? 'create-venue-building-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 bg-white ${
                    fieldErrors.buildingId ? 'border-red-400' : 'border-gray-300'
                  }`}
                >
                  <option value="">None / Unassigned</option>
                  {buildings.map((building) => (
                    <option key={building.id} value={building.id}>
                      {building.name} ({building.code})
                    </option>
                  ))}
                </select>
                {fieldErrors.buildingId ? (
                  <p id="create-venue-building-error" data-testid="error-create-venue-building" className="mt-1 text-[11px] text-red-600">
                    {fieldErrors.buildingId}
                  </p>
                ) : loadingBuildings ? (
                  <p className="mt-1 text-[10px] text-gray-400">Refreshing building directory...</p>
                ) : null}
              </div>

              <div>
                <label htmlFor="create-venue-capacity" className="block font-semibold text-gray-700 mb-1">
                  Maximum Capacity *
                </label>
                <input
                  id="create-venue-capacity"
                  data-testid="create-venue-capacity"
                  type="number"
                  min={1}
                  step={1}
                  value={values.capacity}
                  onChange={(e) => updateField('capacity', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.capacity)}
                  aria-describedby={fieldErrors.capacity ? 'create-venue-capacity-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 ${
                    fieldErrors.capacity ? 'border-red-400' : 'border-gray-300'
                  }`}
                />
                {fieldErrors.capacity && (
                  <p id="create-venue-capacity-error" data-testid="error-create-venue-capacity" className="mt-1 text-[11px] text-red-600">
                    {fieldErrors.capacity}
                  </p>
                )}
              </div>
            </div>
          </div>

          {/* Operating Parameters */}
          <div className="space-y-3">
            <h4 className="text-[11px] font-bold uppercase tracking-wider text-gray-500 border-b border-gray-100 pb-1">
              Operating Hours &amp; Turnaround Buffers
            </h4>

            <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
              <div>
                <label htmlFor="create-venue-op-start" className="block font-semibold text-gray-700 mb-1">
                  Operating Hours Start *
                </label>
                <input
                  id="create-venue-op-start"
                  data-testid="create-venue-op-start"
                  type="time"
                  value={values.operatingHoursStart}
                  onChange={(e) => updateField('operatingHoursStart', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.operatingHoursStart)}
                  aria-describedby={fieldErrors.operatingHoursStart ? 'create-venue-op-start-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 ${
                    fieldErrors.operatingHoursStart ? 'border-red-400' : 'border-gray-300'
                  }`}
                />
                {fieldErrors.operatingHoursStart && (
                  <p id="create-venue-op-start-error" data-testid="error-create-venue-op-start" className="mt-1 text-[11px] text-red-600">
                    {fieldErrors.operatingHoursStart}
                  </p>
                )}
              </div>

              <div>
                <label htmlFor="create-venue-op-end" className="block font-semibold text-gray-700 mb-1">
                  Operating Hours End *
                </label>
                <input
                  id="create-venue-op-end"
                  data-testid="create-venue-op-end"
                  type="time"
                  value={values.operatingHoursEnd}
                  onChange={(e) => updateField('operatingHoursEnd', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.operatingHoursEnd)}
                  aria-describedby={fieldErrors.operatingHoursEnd ? 'create-venue-op-end-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 ${
                    fieldErrors.operatingHoursEnd ? 'border-red-400' : 'border-gray-300'
                  }`}
                />
                {fieldErrors.operatingHoursEnd && (
                  <p id="create-venue-op-end-error" data-testid="error-create-venue-op-end" className="mt-1 text-[11px] text-red-600">
                    {fieldErrors.operatingHoursEnd}
                  </p>
                )}
              </div>

              <div>
                <label htmlFor="create-venue-max-booking-hours" className="block font-semibold text-gray-700 mb-1">
                  Max Booking Duration (Hours) *
                </label>
                <input
                  id="create-venue-max-booking-hours"
                  data-testid="create-venue-max-booking-hours"
                  type="number"
                  min={1}
                  max={24}
                  step={1}
                  value={values.maxBookingHours}
                  onChange={(e) => updateField('maxBookingHours', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.maxBookingHours)}
                  aria-describedby={fieldErrors.maxBookingHours ? 'create-venue-max-booking-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 ${
                    fieldErrors.maxBookingHours ? 'border-red-400' : 'border-gray-300'
                  }`}
                />
                {fieldErrors.maxBookingHours && (
                  <p
                    id="create-venue-max-booking-error"
                    data-testid="error-create-venue-max-booking-hours"
                    className="mt-1 text-[11px] text-red-600"
                  >
                    {fieldErrors.maxBookingHours}
                  </p>
                )}
              </div>
            </div>

            <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
              <div>
                <label htmlFor="create-venue-min-notice" className="block font-semibold text-gray-700 mb-1">
                  Min Notice (Hours) *
                </label>
                <input
                  id="create-venue-min-notice"
                  data-testid="create-venue-min-notice"
                  type="number"
                  min={0}
                  step={1}
                  value={values.minNoticeHours}
                  onChange={(e) => updateField('minNoticeHours', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.minNoticeHours)}
                  aria-describedby={fieldErrors.minNoticeHours ? 'create-venue-min-notice-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 ${
                    fieldErrors.minNoticeHours ? 'border-red-400' : 'border-gray-300'
                  }`}
                />
                {fieldErrors.minNoticeHours && (
                  <p id="create-venue-min-notice-error" data-testid="error-create-venue-min-notice" className="mt-1 text-[11px] text-red-600">
                    {fieldErrors.minNoticeHours}
                  </p>
                )}
              </div>

              <div>
                <label htmlFor="create-venue-setup-minutes" className="block font-semibold text-gray-700 mb-1">
                  Default Setup (Minutes) *
                </label>
                <input
                  id="create-venue-setup-minutes"
                  data-testid="create-venue-setup-minutes"
                  type="number"
                  min={0}
                  step={1}
                  value={values.defaultSetupMinutes}
                  onChange={(e) => updateField('defaultSetupMinutes', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.defaultSetupMinutes)}
                  aria-describedby={fieldErrors.defaultSetupMinutes ? 'create-venue-setup-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 ${
                    fieldErrors.defaultSetupMinutes ? 'border-red-400' : 'border-gray-300'
                  }`}
                />
                {fieldErrors.defaultSetupMinutes && (
                  <p id="create-venue-setup-error" data-testid="error-create-venue-setup-minutes" className="mt-1 text-[11px] text-red-600">
                    {fieldErrors.defaultSetupMinutes}
                  </p>
                )}
              </div>

              <div>
                <label htmlFor="create-venue-cleanup-minutes" className="block font-semibold text-gray-700 mb-1">
                  Default Cleanup (Minutes) *
                </label>
                <input
                  id="create-venue-cleanup-minutes"
                  data-testid="create-venue-cleanup-minutes"
                  type="number"
                  min={0}
                  step={1}
                  value={values.defaultCleanupMinutes}
                  onChange={(e) => updateField('defaultCleanupMinutes', e.target.value)}
                  disabled={isSubmitting}
                  aria-invalid={Boolean(fieldErrors.defaultCleanupMinutes)}
                  aria-describedby={fieldErrors.defaultCleanupMinutes ? 'create-venue-cleanup-error' : undefined}
                  className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 ${
                    fieldErrors.defaultCleanupMinutes ? 'border-red-400' : 'border-gray-300'
                  }`}
                />
                {fieldErrors.defaultCleanupMinutes && (
                  <p id="create-venue-cleanup-error" data-testid="error-create-venue-cleanup-minutes" className="mt-1 text-[11px] text-red-600">
                    {fieldErrors.defaultCleanupMinutes}
                  </p>
                )}
              </div>
            </div>
          </div>

          {/* Policies & Approval */}
          <div className="space-y-3">
            <h4 className="text-[11px] font-bold uppercase tracking-wider text-gray-500 border-b border-gray-100 pb-1">
              Booking Policies
            </h4>

            <div>
              <div className="flex items-center justify-between mb-1">
                <label htmlFor="create-venue-general-rules" className="block font-semibold text-gray-700">
                  General Venue-Use Rules &amp; Policies (Optional)
                </label>
                <span className="text-[10px] text-gray-400">
                  {values.generalRules.length}/{MAX_GENERAL_RULES_LENGTH}
                </span>
              </div>
              <textarea
                id="create-venue-general-rules"
                data-testid="create-venue-general-rules"
                rows={3}
                maxLength={MAX_GENERAL_RULES_LENGTH}
                placeholder="Optional rules regarding sound systems, food/drinks, setup policies, and cleanup guidelines..."
                value={values.generalRules}
                onChange={(e) => updateField('generalRules', e.target.value)}
                disabled={isSubmitting}
                aria-invalid={Boolean(fieldErrors.generalRules)}
                aria-describedby={fieldErrors.generalRules ? 'create-venue-rules-error' : undefined}
                className={`w-full text-xs rounded-md shadow-sm focus:border-indigo-500 focus:ring-indigo-500 font-mono ${
                  fieldErrors.generalRules ? 'border-red-400' : 'border-gray-300'
                }`}
              />
              {fieldErrors.generalRules && (
                <p id="create-venue-rules-error" data-testid="error-create-venue-general-rules" className="mt-1 text-[11px] text-red-600">
                  {fieldErrors.generalRules}
                </p>
              )}
            </div>

            <label
              htmlFor="create-venue-requires-approval"
              className="flex items-center gap-2 cursor-pointer pt-1 text-gray-700 font-medium"
            >
              <input
                id="create-venue-requires-approval"
                data-testid="create-venue-requires-approval"
                type="checkbox"
                checked={values.requiresEventApproval}
                onChange={(e) => updateField('requiresEventApproval', e.target.checked)}
                disabled={isSubmitting}
                className="rounded border-gray-300 text-indigo-600 focus:ring-indigo-500"
              />
              <span>Student events require Student Welfare division approval</span>
            </label>
          </div>

          <div className="flex items-center justify-end gap-2 pt-3 border-t border-gray-100">
            <button
              type="button"
              onClick={handleClose}
              disabled={isSubmitting}
              className="px-3 py-1.5 text-xs font-medium rounded-md border border-gray-300 text-gray-700 hover:bg-gray-50 disabled:opacity-50"
            >
              Cancel
            </button>
            <button
              type="submit"
              data-testid="submit-create-venue"
              disabled={isSubmitting}
              className="px-4 py-1.5 text-xs font-semibold rounded-md bg-indigo-600 text-white hover:bg-indigo-700 disabled:opacity-50 flex items-center gap-1.5 shadow-sm"
            >
              {isSubmitting ? (
                <>
                  <RefreshCw className="h-3.5 w-3.5 animate-spin" />
                  <span>Creating Venue...</span>
                </>
              ) : (
                <>
                  <Plus className="h-3.5 w-3.5" />
                  <span>Create Venue</span>
                </>
              )}
            </button>
          </div>
        </form>
      </div>
    </div>
  );
};

export const CreateVenueModal: React.FC<CreateVenueModalProps> = ({
  isOpen,
  canCreateVenue,
  buildings,
  loadingBuildings,
  onClose,
  onCreated,
}) => {
  if (!isOpen || !canCreateVenue) {
    return null;
  }

  return (
    <CreateVenueModalContent
      canCreateVenue={canCreateVenue}
      buildings={buildings}
      loadingBuildings={loadingBuildings}
      onClose={onClose}
      onCreated={onCreated}
    />
  );
};
