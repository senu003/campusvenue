export interface VenueManagerDto {
  userId: string;
  email: string;
  displayName: string | null;
  assignedAtUtc: string;
}

export interface VenueDto {
  id: string;
  name: string;
  code: string;
  type: string;
  managingUnit: string;
  capacity: number;
  operatingHoursStart: string;
  operatingHoursEnd: string;
  minNoticeHours: number;
  defaultSetupMinutes: number;
  defaultCleanupMinutes: number;
  maxBookingHours: number;
  requiresEventApproval: boolean;
  generalRules: string | null;
  isActive: boolean;
  createdAtUtc: string;
  updatedAtUtc: string;
  managers: VenueManagerDto[];
  buildingId?: string | null;
  buildingName?: string | null;
  buildingCode?: string | null;
  equipment?: VenueEquipmentDto[];
  accessibilityFeatures?: VenueAccessibilityFeatureDto[];
  media?: VenueMediaDto[];
}

export type VenueMediaCategory =
  | 'General'
  | 'Exterior'
  | 'Interior'
  | 'Stage'
  | 'Seating'
  | 'Equipment'
  | 'Accessibility'
  | 'FloorPlan';

export type VenueMediaPublicationStatus = 'Draft' | 'Published';

export interface VenueMediaDto {
  id: string;
  venueId: string;
  originalFileName: string;
  contentType: string;
  sizeBytes: number;
  width: number;
  height: number;
  sortOrder: number;
  isCover: boolean;
  caption: string | null;
  altText: string | null;
  category: VenueMediaCategory;
  publicationStatus: VenueMediaPublicationStatus;
  uploadedAtUtc: string;
  updatedAtUtc: string;
  contentUrl: string;
}

export interface ReorderVenueMediaPayload {
  orderedMediaIds: string[];
}

export interface UpdateVenueMediaMetadataPayload {
  caption: string | null;
  altText: string | null;
  category: VenueMediaCategory;
  publicationStatus: VenueMediaPublicationStatus;
}

export interface EquipmentTypeDto {
  id: string;
  name: string;
  code: string;
  description: string | null;
  isActive: boolean;
  assignedVenueCount: number;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface CreateEquipmentTypePayload {
  name: string;
  code: string;
  description?: string | null;
}

export interface UpdateEquipmentTypePayload {
  name: string;
  code: string;
  description?: string | null;
  isActive: boolean;
}

export interface AccessibilityFeatureDto {
  id: string;
  name: string;
  code: string;
  description: string | null;
  isActive: boolean;
  assignedVenueCount: number;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface CreateAccessibilityFeaturePayload {
  name: string;
  code: string;
  description?: string | null;
}

export interface UpdateAccessibilityFeaturePayload {
  name: string;
  code: string;
  description?: string | null;
  isActive: boolean;
}

export interface VenueEquipmentDto {
  id: string;
  equipmentTypeId: string;
  name: string;
  code: string;
  description: string | null;
  isActive: boolean;
  quantity: number;
  notes: string | null;
  assignedAtUtc: string;
  updatedAtUtc: string;
}

export interface VenueAccessibilityFeatureDto {
  id: string;
  accessibilityFeatureId: string;
  name: string;
  code: string;
  description: string | null;
  isActive: boolean;
  notes: string | null;
  assignedAtUtc: string;
  updatedAtUtc: string;
}

export interface VenueCapabilitiesDto {
  venueId: string;
  equipment: VenueEquipmentDto[];
  accessibilityFeatures: VenueAccessibilityFeatureDto[];
}

export interface VenueEquipmentAssignmentItem {
  equipmentTypeId: string;
  quantity: number;
  notes?: string | null;
}

export interface VenueAccessibilityAssignmentItem {
  accessibilityFeatureId: string;
  notes?: string | null;
}

export interface ReplaceVenueCapabilitiesPayload {
  equipment: VenueEquipmentAssignmentItem[];
  accessibilityFeatures: VenueAccessibilityAssignmentItem[];
}

export interface BuildingDto {
  id: string;
  name: string;
  code: string;
  venueCount: number;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface CreateBuildingPayload {
  name: string;
  code: string;
}

export interface UpdateBuildingPayload {
  name: string;
  code: string;
}

export interface AssignVenueBuildingPayload {
  buildingId: string | null;
}

export type VenueType = 'Central' | 'Departmental';

export interface CreateVenuePayload {
  name: string;
  code: string;
  type: VenueType;
  managingUnit: string;
  capacity: number;
  operatingHoursStart: string;
  operatingHoursEnd: string;
  minNoticeHours: number;
  defaultSetupMinutes: number;
  defaultCleanupMinutes: number;
  maxBookingHours: number;
  requiresEventApproval: boolean;
  generalRules: string | null;
  buildingId: string | null;
}

export interface UpdateVenueRulesPayload {
  operatingHoursStart: string;
  operatingHoursEnd: string;
  capacity: number;
  minNoticeHours: number;
  defaultSetupMinutes: number;
  defaultCleanupMinutes: number;
  maxBookingHours: number;
  requiresEventApproval: boolean;
  generalRules: string | null;
}

export interface ConflictDetailsDto {
  blockId: string;
  title: string;
  blockType: string;
  startUtc: string;
  endUtc: string;
  isBufferConflictOnly: boolean;
  conflictScope: 'Event' | 'SetupBuffer' | 'CleanupBuffer' | string;
}

export interface CoverageDetailsDto {
  sourceName: string;
  sourceReference: string | null;
  coversFromUtc: string;
  coversToUtc: string;
  verifiedBy: string;
  verifiedAtUtc: string;
}

export type AvailabilityStatusType = 'Available' | 'Unavailable' | 'Availability unverified';

export interface CheckAvailabilityResponse {
  venueId: string;
  venueName: string;
  venueCode: string;
  status: AvailabilityStatusType;
  reason: string;
  isAvailable: boolean;
  eventStartUtc: string;
  eventEndUtc: string;
  occupiedStartUtc: string;
  occupiedEndUtc: string;
  setupMinutes: number;
  cleanupMinutes: number;
  conflictDetails: ConflictDetailsDto | null;
  coverageDetails: CoverageDetailsDto | null;
}

export interface CheckAvailabilityRequest {
  eventStartUtc: string;
  eventEndUtc: string;
  setupMinutes?: number;
  cleanupMinutes?: number;
}

export interface VenueCalendarCoverageDto {
  id: string;
  venueId: string;
  sourceName: string;
  sourceReference: string | null;
  coversFromUtc: string;
  coversToUtc: string;
  verifiedByUserId: string;
  verifiedByUserEmail: string;
  verifiedAtUtc: string;
  notes: string | null;
  createdAtUtc: string;
}

export interface CreateCoverageRequest {
  sourceName: string;
  sourceReference?: string;
  coversFromUtc: string;
  coversToUtc: string;
  notes?: string;
}

export interface VenueCalendarBlockDto {
  id: string;
  venueId: string;
  title: string;
  blockType: string;
  startUtc: string;
  endUtc: string;
  createdByUserId: string;
  createdByUserEmail: string;
  createdAtUtc: string;
}

export interface CreateBlockRequest {
  title: string;
  blockType: string;
  startUtc: string;
  endUtc: string;
}

export type BookingRequestStatusType =
  | 'PendingReview'
  | 'ApprovedWithConditions'
  | 'AwaitingConfirmation'
  | 'Confirmed'
  | 'Rejected'
  | 'Cancelled';

export interface BookingNotificationDto {
  id: string;
  bookingRequestId: string;
  recipientUserId: string;
  recipientEmail: string;
  notificationType: string;
  subject: string;
  sentAtUtc: string;
  createdAtUtc: string;
}

export interface BookingRequestDto {
  id: string;
  venueId: string;
  venueName: string;
  venueCode: string;
  requesterId: string;
  requesterEmail: string;
  requesterName: string | null;
  eventTitle: string;
  description: string | null;
  expectedAttendance: number;
  eventStartUtc: string;
  eventEndUtc: string;
  setupMinutes: number;
  cleanupMinutes: number;
  status: BookingRequestStatusType;
  reviewNotes: string | null;
  conditions: string | null;
  conditionsAccepted: boolean | null;
  reviewedByUserId: string | null;
  reviewedByEmail: string | null;
  reviewedAtUtc: string | null;
  idempotencyKey: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
  notifications: BookingNotificationDto[];
  reservationReference?: string | null;
  confirmedReservationId?: string | null;
  confirmedAtUtc?: string | null;
}

export interface CreateBookingRequestPayload {
  eventTitle: string;
  description?: string;
  expectedAttendance: number;
  eventStartUtc: string;
  eventEndUtc: string;
  setupMinutes?: number;
  cleanupMinutes?: number;
  idempotencyKey?: string;
}

export interface ReviewBookingRequestPayload {
  decision: 'Approve' | 'ApproveWithConditions' | 'Reject';
  notes?: string;
  conditions?: string;
}

export interface RespondConditionsPayload {
  accept: boolean;
}

export interface AssignVenueManagerPayload {
  userId: string;
}

export interface AssignVenueManagerResponse {
  message: string;
}

export type RecommendationRejectionCategory =
  | 'InsufficientCapacity'
  | 'SlotUnavailable'
  | 'BufferConflict'
  | 'AvailabilityUnverified'
  | 'MissingEquipment'
  | 'InsufficientEquipmentQuantity'
  | 'MissingAccessibilityFeature'
  | string;

export interface RequiredEquipmentItem {
  equipmentTypeId: string;
  minQuantity: number;
}

export interface RecommendVenuesRequest {
  eventStartUtc: string;
  eventEndUtc: string;
  expectedAttendance: number;
  setupMinutes?: number | null;
  cleanupMinutes?: number | null;
  requiredEquipment?: RequiredEquipmentItem[];
  requiredAccessibilityFeatureIds?: string[];
  preferredBuildingId?: string | null;
  preferredVenueType?: VenueType | null;
  includeRejected?: boolean;
  maxResults?: number | null;
}

export interface RecommendationScoreComponentDto {
  key: string;
  label: string;
  score: number;
  maxScore: number;
  summary: string;
}

export interface EquipmentMatchDetailDto {
  equipmentTypeId: string;
  name: string;
  code: string;
  requiredQuantity: number;
  availableQuantity: number;
  isSatisfied: boolean;
}

export interface AccessibilityMatchDetailDto {
  accessibilityFeatureId: string;
  name: string;
  code: string;
  isSatisfied: boolean;
}

export interface VenueRejectionReasonDto {
  category: RecommendationRejectionCategory;
  title: string;
  detail: string;
}

export interface RecommendedVenueDto {
  rank: number;
  totalScore: number;
  maxPossibleScore: number;
  capacityUtilizationPercent: number;
  venue: VenueDto;
  availability: CheckAvailabilityResponse;
  hasAssignedManagers: boolean;
  canRequestBooking: boolean;
  preferredBuildingMatched: boolean;
  preferredVenueTypeMatched: boolean;
  scoreBreakdown: RecommendationScoreComponentDto[];
  equipmentMatches: EquipmentMatchDetailDto[];
  accessibilityMatches: AccessibilityMatchDetailDto[];
  explanations: string[];
  warnings: string[];
}

export interface RejectedVenueDto {
  venue: VenueDto;
  availability: CheckAvailabilityResponse;
  rejectionReasons: VenueRejectionReasonDto[];
  equipmentMatches: EquipmentMatchDetailDto[];
  accessibilityMatches: AccessibilityMatchDetailDto[];
}

export interface RecommendVenuesResponse {
  eventStartUtc: string;
  eventEndUtc: string;
  expectedAttendance: number;
  requestedSetupMinutes: number | null;
  requestedCleanupMinutes: number | null;
  totalEvaluatedVenues: number;
  eligibleCount: number;
  rejectedCount: number;
  recommendedVenues: RecommendedVenueDto[];
  rejectedVenues: RejectedVenueDto[];
}
