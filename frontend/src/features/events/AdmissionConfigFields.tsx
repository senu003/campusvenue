import React from 'react';
import { Info, Lock, ShieldCheck, Ticket, Users } from 'lucide-react';
import type { EventAdmissionMode } from './types';
import { ADMISSION_MODE_LABELS, EVENT_ADMISSION_MODES, formatUtcTimestamp } from './eventUtils';

interface AdmissionConfigFieldsProps {
  testIdPrefix: string;
  admissionMode: EventAdmissionMode;
  onAdmissionModeChange: (mode: EventAdmissionMode) => void;
  opensLocal: string;
  onOpensLocalChange: (val: string) => void;
  closesLocal: string;
  onClosesLocalChange: (val: string) => void;
  maxCapacity: string;
  onMaxCapacityChange: (val: string) => void;
  availableVenueCapacity: number;
  firstSessionStartUtc: string | null;
  activeRegistrationCount?: number;
}

export const AdmissionConfigFields: React.FC<AdmissionConfigFieldsProps> = ({
  testIdPrefix,
  admissionMode,
  onAdmissionModeChange,
  opensLocal,
  onOpensLocalChange,
  closesLocal,
  onClosesLocalChange,
  maxCapacity,
  onMaxCapacityChange,
  availableVenueCapacity,
  firstSessionStartUtc,
  activeRegistrationCount = 0,
}) => {
  const modeLocked = activeRegistrationCount > 0;
  const requiresRegistration = admissionMode !== 'Open';

  return (
    <div
      data-testid={`${testIdPrefix}-admission-config`}
      className="p-3.5 rounded-xl border border-slate-200 bg-slate-50 space-y-3 text-xs"
    >
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="font-bold text-slate-900 flex items-center gap-1.5">
          <Ticket className="w-4 h-4 text-indigo-600" />
          Admission &amp; Registration Policy
        </span>
        {modeLocked && (
          <span
            data-testid={`${testIdPrefix}-mode-locked-badge`}
            className="inline-flex items-center gap-1 px-2 py-0.5 rounded-full bg-amber-100 text-amber-800 text-[10px] font-semibold border border-amber-200"
          >
            <Lock className="w-3 h-3" />
            Mode locked ({activeRegistrationCount} active {activeRegistrationCount === 1 ? 'registration' : 'registrations'})
          </span>
        )}
      </div>

      <div>
        <label
          htmlFor={`${testIdPrefix}-admission-mode`}
          className="block font-semibold text-slate-700 mb-1"
        >
          Admission Mode *
        </label>
        <select
          id={`${testIdPrefix}-admission-mode`}
          data-testid={`${testIdPrefix}-admission-mode-select`}
          value={admissionMode}
          disabled={modeLocked}
          onChange={(e) => onAdmissionModeChange(e.target.value as EventAdmissionMode)}
          className="w-full rounded-lg border border-slate-300 px-2.5 py-1.5 text-xs bg-white disabled:bg-slate-100 disabled:text-slate-600"
        >
          {EVENT_ADMISSION_MODES.map((mode) => (
            <option key={mode} value={mode}>
              {ADMISSION_MODE_LABELS[mode]}
            </option>
          ))}
        </select>

        <p className="text-[11px] text-slate-600 mt-1.5 flex items-start gap-1.5">
          <Info className="w-3.5 h-3.5 text-indigo-500 shrink-0 mt-0.5" />
          <span>
            {admissionMode === 'GeneralAdmission' &&
              'Participants must register within the registration window up to the configured capacity and receive a confirmed digital QR ticket.'}
            {admissionMode === 'AssignedSeating' &&
              'Participants reserve a place against configured event capacity (Awaiting Seat Selection). Interactive 2D hall seat selection will be enabled in Phases 8–9.'}
            {admissionMode === 'Open' &&
              'Open entry — visitors see "No registration required" and no digital tickets are issued.'}
          </span>
        </p>
      </div>

      {requiresRegistration && (
        <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 pt-1">
          <div>
            <label
              htmlFor={`${testIdPrefix}-reg-opens`}
              className="block font-semibold text-slate-700 mb-1"
            >
              Registration Opens (UTC) *
            </label>
            <input
              id={`${testIdPrefix}-reg-opens`}
              data-testid={`${testIdPrefix}-reg-opens-input`}
              type="datetime-local"
              value={opensLocal}
              onChange={(e) => onOpensLocalChange(e.target.value)}
              className="w-full rounded-lg border border-slate-300 px-2.5 py-1.5 text-xs bg-white"
              required
            />
          </div>

          <div>
            <label
              htmlFor={`${testIdPrefix}-reg-closes`}
              className="block font-semibold text-slate-700 mb-1"
            >
              Registration Closes (UTC) *
            </label>
            <input
              id={`${testIdPrefix}-reg-closes`}
              data-testid={`${testIdPrefix}-reg-closes-input`}
              type="datetime-local"
              value={closesLocal}
              onChange={(e) => onClosesLocalChange(e.target.value)}
              className="w-full rounded-lg border border-slate-300 px-2.5 py-1.5 text-xs bg-white"
              required
            />
          </div>

          <div>
            <label
              htmlFor={`${testIdPrefix}-max-capacity`}
              className="block font-semibold text-slate-700 mb-1"
            >
              Max Capacity *
            </label>
            <input
              id={`${testIdPrefix}-max-capacity`}
              data-testid={`${testIdPrefix}-max-capacity-input`}
              type="number"
              min={Math.max(1, activeRegistrationCount)}
              max={availableVenueCapacity > 0 ? availableVenueCapacity : undefined}
              value={maxCapacity}
              onChange={(e) => onMaxCapacityChange(e.target.value)}
              placeholder={availableVenueCapacity > 0 ? `1 – ${availableVenueCapacity}` : 'Positive integer'}
              className="w-full rounded-lg border border-slate-300 px-2.5 py-1.5 text-xs bg-white"
              required
            />
          </div>

          <div className="sm:col-span-3 flex flex-wrap items-center justify-between gap-2 text-[11px] text-slate-500">
            <span className="inline-flex items-center gap-1">
              <Users className="w-3.5 h-3.5 text-slate-400" />
              Available venue capacity limit: <strong>{availableVenueCapacity > 0 ? availableVenueCapacity : 'N/A'}</strong>
              {activeRegistrationCount > 0 && (
                <> &bull; Active registrations: <strong>{activeRegistrationCount}</strong></>
              )}
            </span>
            {firstSessionStartUtc && (
              <span className="inline-flex items-center gap-1">
                <ShieldCheck className="w-3.5 h-3.5 text-emerald-600" />
                Must close before first session ({formatUtcTimestamp(firstSessionStartUtc)})
              </span>
            )}
          </div>
        </div>
      )}
    </div>
  );
};
