import type { BuildingDto, CreateVenuePayload, VenueType } from './types';

export interface CreateVenueFormValues {
  name: string;
  code: string;
  type: VenueType | '';
  managingUnit: string;
  buildingId: string;
  capacity: string;
  operatingHoursStart: string;
  operatingHoursEnd: string;
  minNoticeHours: string;
  defaultSetupMinutes: string;
  defaultCleanupMinutes: string;
  maxBookingHours: string;
  requiresEventApproval: boolean;
  generalRules: string;
}

export type CreateVenueFieldErrors = Partial<Record<keyof CreateVenueFormValues, string>>;

export const MAX_INT32 = 2_147_483_647;
export const MAX_NAME_LENGTH = 200;
export const MAX_CODE_LENGTH = 50;
export const MAX_MANAGING_UNIT_LENGTH = 200;
export const MAX_GENERAL_RULES_LENGTH = 4000;

export function getInitialCreateVenueFormValues(): CreateVenueFormValues {
  return {
    name: '',
    code: '',
    type: 'Central',
    managingUnit: '',
    buildingId: '',
    capacity: '100',
    operatingHoursStart: '08:00',
    operatingHoursEnd: '20:00',
    minNoticeHours: '24',
    defaultSetupMinutes: '30',
    defaultCleanupMinutes: '30',
    maxBookingHours: '8',
    requiresEventApproval: true,
    generalRules: '',
  };
}

function parseWholeNumber(raw: string): number | null {
  const trimmed = raw.trim();
  if (!trimmed || !/^-?\d+$/.test(trimmed)) {
    return null;
  }
  const parsed = Number(trimmed);
  return Number.isSafeInteger(parsed) ? parsed : null;
}

function parseTimeMinutes(raw: string): number | null {
  const trimmed = raw.trim();
  const match = /^([01]\d|2[0-3]):([0-5]\d)(?::[0-5]\d)?$/.exec(trimmed);
  if (!match) {
    return null;
  }
  return Number(match[1]) * 60 + Number(match[2]);
}

function validateWholeIntegerField(raw: string, min: number, max: number): number | null {
  const parsed = parseWholeNumber(raw);
  if (parsed === null || parsed < min || parsed > max) {
    return null;
  }
  return parsed;
}

export function validateCreateVenueForm(
  values: CreateVenueFormValues,
  buildings: BuildingDto[]
): { errors: CreateVenueFieldErrors; payload: CreateVenuePayload | null } {
  const errors: CreateVenueFieldErrors = {};

  const trimmedName = values.name.trim();
  if (!trimmedName) {
    errors.name = 'Venue name is required.';
  } else if (trimmedName.length > MAX_NAME_LENGTH) {
    errors.name = `Venue name cannot exceed ${MAX_NAME_LENGTH} characters.`;
  }

  const normalizedCode = values.code.trim().toUpperCase();
  if (!normalizedCode) {
    errors.code = 'Venue code is required.';
  } else if (normalizedCode.length > MAX_CODE_LENGTH) {
    errors.code = `Venue code cannot exceed ${MAX_CODE_LENGTH} characters.`;
  }

  if (values.type !== 'Central' && values.type !== 'Departmental') {
    errors.type = 'Venue type must be Central or Departmental.';
  }

  const trimmedUnit = values.managingUnit.trim();
  if (!trimmedUnit) {
    errors.managingUnit = 'Managing unit is required.';
  } else if (trimmedUnit.length > MAX_MANAGING_UNIT_LENGTH) {
    errors.managingUnit = `Managing unit cannot exceed ${MAX_MANAGING_UNIT_LENGTH} characters.`;
  }

  if (
    values.buildingId &&
    buildings.length > 0 &&
    !buildings.some((building) => building.id === values.buildingId)
  ) {
    errors.buildingId = 'Please select a valid building or choose None / Unassigned.';
  }

  const capacity = validateWholeIntegerField(values.capacity, 1, MAX_INT32);
  if (capacity === null) {
    errors.capacity = 'Capacity must be a whole number greater than zero.';
  }

  const startMinutes = parseTimeMinutes(values.operatingHoursStart);
  if (startMinutes === null) {
    errors.operatingHoursStart = 'Operating hours start must be a valid time (HH:mm).';
  }

  const endMinutes = parseTimeMinutes(values.operatingHoursEnd);
  if (endMinutes === null) {
    errors.operatingHoursEnd = 'Operating hours end must be a valid time (HH:mm).';
  } else if (startMinutes !== null && endMinutes <= startMinutes) {
    errors.operatingHoursEnd = 'Operating hours end time must be after start time.';
  }

  const minNoticeHours = validateWholeIntegerField(values.minNoticeHours, 0, MAX_INT32);
  if (minNoticeHours === null) {
    errors.minNoticeHours = 'Minimum notice hours must be a whole number of 0 or more.';
  }

  const defaultSetupMinutes = validateWholeIntegerField(values.defaultSetupMinutes, 0, MAX_INT32);
  if (defaultSetupMinutes === null) {
    errors.defaultSetupMinutes = 'Default setup buffer must be a whole number of 0 or more.';
  }

  const defaultCleanupMinutes = validateWholeIntegerField(values.defaultCleanupMinutes, 0, MAX_INT32);
  if (defaultCleanupMinutes === null) {
    errors.defaultCleanupMinutes = 'Default cleanup buffer must be a whole number of 0 or more.';
  }

  const maxBookingHours = validateWholeIntegerField(values.maxBookingHours, 1, 24);
  if (maxBookingHours === null) {
    errors.maxBookingHours = 'Maximum booking duration must be a whole number between 1 and 24 hours.';
  }

  const trimmedRules = values.generalRules.trim();
  if (trimmedRules.length > MAX_GENERAL_RULES_LENGTH) {
    errors.generalRules = `General venue rules cannot exceed ${MAX_GENERAL_RULES_LENGTH} characters.`;
  }

  if (
    Object.keys(errors).length > 0 ||
    (values.type !== 'Central' && values.type !== 'Departmental') ||
    capacity === null ||
    minNoticeHours === null ||
    defaultSetupMinutes === null ||
    defaultCleanupMinutes === null ||
    maxBookingHours === null
  ) {
    return { errors, payload: null };
  }

  return {
    errors: {},
    payload: {
      name: trimmedName,
      code: normalizedCode,
      type: values.type,
      managingUnit: trimmedUnit,
      capacity,
      operatingHoursStart: values.operatingHoursStart.trim().slice(0, 5),
      operatingHoursEnd: values.operatingHoursEnd.trim().slice(0, 5),
      minNoticeHours,
      defaultSetupMinutes,
      defaultCleanupMinutes,
      maxBookingHours,
      requiresEventApproval: values.requiresEventApproval,
      generalRules: trimmedRules || null,
      buildingId: values.buildingId || null,
    },
  };
}
