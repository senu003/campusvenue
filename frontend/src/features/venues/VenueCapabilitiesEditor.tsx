import React, { useCallback, useEffect, useState } from 'react';
import {
  Accessibility,
  AlertTriangle,
  CheckCircle2,
  Plus,
  RefreshCw,
  Save,
  Trash2,
  Wrench,
} from 'lucide-react';
import type {
  AccessibilityFeatureDto,
  EquipmentTypeDto,
  VenueAccessibilityFeatureDto,
  VenueDto,
  VenueEquipmentDto,
} from './types';
import {
  fetchAccessibilityFeatures,
  fetchEquipmentTypes,
  fetchVenueCapabilities,
  replaceVenueCapabilities,
} from './api';
import { VenueCapabilitiesPanel } from './VenueCapabilitiesPanel';
import { CapabilitiesCatalogSection } from './CapabilitiesCatalogSection';

interface VenueCapabilitiesEditorProps {
  venue: VenueDto;
  canManageVenue: boolean;
  canManageCatalog: boolean;
  onVenueUpdated: () => Promise<void>;
}

interface DraftEquipmentRow {
  equipmentTypeId: string;
  name: string;
  code: string;
  isActive: boolean;
  quantity: number;
  notes: string;
}

interface DraftAccessibilityRow {
  accessibilityFeatureId: string;
  name: string;
  code: string;
  isActive: boolean;
  notes: string;
}

function toDraftEquipment(items: VenueEquipmentDto[]): DraftEquipmentRow[] {
  return items.map((item) => ({
    equipmentTypeId: item.equipmentTypeId,
    name: item.name,
    code: item.code,
    isActive: item.isActive,
    quantity: item.quantity,
    notes: item.notes ?? '',
  }));
}

function toDraftAccessibility(items: VenueAccessibilityFeatureDto[]): DraftAccessibilityRow[] {
  return items.map((item) => ({
    accessibilityFeatureId: item.accessibilityFeatureId,
    name: item.name,
    code: item.code,
    isActive: item.isActive,
    notes: item.notes ?? '',
  }));
}

export const VenueCapabilitiesEditor: React.FC<VenueCapabilitiesEditorProps> = ({
  venue,
  canManageVenue,
  canManageCatalog,
  onVenueUpdated,
}) => {
  const [equipmentCatalog, setEquipmentCatalog] = useState<EquipmentTypeDto[]>([]);
  const [accessibilityCatalog, setAccessibilityCatalog] = useState<AccessibilityFeatureDto[]>([]);
  const [loading, setLoading] = useState<boolean>(true);
  const [loadError, setLoadError] = useState<string | null>(null);

  const [draftEquipment, setDraftEquipment] = useState<DraftEquipmentRow[]>(() =>
    toDraftEquipment(venue.equipment ?? [])
  );
  const [draftAccessibility, setDraftAccessibility] = useState<DraftAccessibilityRow[]>(() =>
    toDraftAccessibility(venue.accessibilityFeatures ?? [])
  );

  // Add-equipment selector state
  const [selectedEquipmentId, setSelectedEquipmentId] = useState<string>('');
  const [newQuantity, setNewQuantity] = useState<number>(1);
  const [newEquipmentNotes, setNewEquipmentNotes] = useState<string>('');

  // Add-accessibility selector state
  const [selectedFeatureId, setSelectedFeatureId] = useState<string>('');
  const [newFeatureNotes, setNewFeatureNotes] = useState<string>('');

  const [isSaving, setIsSaving] = useState<boolean>(false);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [saveSuccess, setSaveSuccess] = useState<string | null>(null);

  const fetchCapabilitiesAndCatalogs = useCallback(async () => {
    const [eqCatalog, accCatalog, venueCaps] = await Promise.all([
      fetchEquipmentTypes(canManageCatalog),
      fetchAccessibilityFeatures(canManageCatalog),
      fetchVenueCapabilities(venue.id),
    ]);
    return { eqCatalog, accCatalog, venueCaps };
  }, [venue.id, canManageCatalog]);

  const reloadCapabilitiesAndCatalogs = useCallback(async () => {
    setLoading(true);
    setLoadError(null);
    try {
      const { eqCatalog, accCatalog, venueCaps } = await fetchCapabilitiesAndCatalogs();
      setEquipmentCatalog(eqCatalog);
      setAccessibilityCatalog(accCatalog);
      setDraftEquipment(toDraftEquipment(venueCaps.equipment));
      setDraftAccessibility(toDraftAccessibility(venueCaps.accessibilityFeatures));
    } catch (err: unknown) {
      setLoadError(err instanceof Error ? err.message : 'Failed to load venue capabilities.');
    } finally {
      setLoading(false);
    }
  }, [fetchCapabilitiesAndCatalogs]);

  useEffect(() => {
    let ignore = false;

    async function loadInitial() {
      try {
        const { eqCatalog, accCatalog, venueCaps } = await fetchCapabilitiesAndCatalogs();
        if (!ignore) {
          setEquipmentCatalog(eqCatalog);
          setAccessibilityCatalog(accCatalog);
          setDraftEquipment(toDraftEquipment(venueCaps.equipment));
          setDraftAccessibility(toDraftAccessibility(venueCaps.accessibilityFeatures));
          setLoadError(null);
          setLoading(false);
        }
      } catch (err: unknown) {
        if (!ignore) {
          setLoadError(err instanceof Error ? err.message : 'Failed to load venue capabilities.');
          setLoading(false);
        }
      }
    }

    void loadInitial();

    return () => {
      ignore = true;
    };
  }, [fetchCapabilitiesAndCatalogs]);

  const activeEquipmentOptions = equipmentCatalog.filter(
    (item) => item.isActive && !draftEquipment.some((row) => row.equipmentTypeId === item.id)
  );

  const activeAccessibilityOptions = accessibilityCatalog.filter(
    (item) => item.isActive && !draftAccessibility.some((row) => row.accessibilityFeatureId === item.id)
  );

  const handleAddEquipmentRow = () => {
    if (!selectedEquipmentId) return;
    if (newQuantity <= 0 || !Number.isInteger(newQuantity)) {
      setSaveError('Equipment quantity must be a positive whole number.');
      return;
    }

    const catalogItem = equipmentCatalog.find((e) => e.id === selectedEquipmentId);
    if (!catalogItem || !catalogItem.isActive) return;

    if (draftEquipment.some((row) => row.equipmentTypeId === catalogItem.id)) {
      setSaveError(`Equipment "${catalogItem.name}" is already assigned to this venue.`);
      return;
    }

    setSaveError(null);
    setSaveSuccess(null);
    setDraftEquipment((prev) => [
      ...prev,
      {
        equipmentTypeId: catalogItem.id,
        name: catalogItem.name,
        code: catalogItem.code,
        isActive: catalogItem.isActive,
        quantity: newQuantity,
        notes: newEquipmentNotes.trim(),
      },
    ]);
    setSelectedEquipmentId('');
    setNewQuantity(1);
    setNewEquipmentNotes('');
  };

  const handleUpdateEquipmentQuantity = (equipmentTypeId: string, quantity: number) => {
    setSaveError(null);
    setSaveSuccess(null);
    setDraftEquipment((prev) =>
      prev.map((row) =>
        row.equipmentTypeId === equipmentTypeId ? { ...row, quantity } : row
      )
    );
  };

  const handleUpdateEquipmentNotes = (equipmentTypeId: string, notes: string) => {
    setSaveError(null);
    setSaveSuccess(null);
    setDraftEquipment((prev) =>
      prev.map((row) =>
        row.equipmentTypeId === equipmentTypeId ? { ...row, notes } : row
      )
    );
  };

  const handleRemoveEquipmentRow = (equipmentTypeId: string) => {
    setSaveError(null);
    setSaveSuccess(null);
    setDraftEquipment((prev) => prev.filter((row) => row.equipmentTypeId !== equipmentTypeId));
  };

  const handleAddAccessibilityRow = () => {
    if (!selectedFeatureId) return;

    const catalogItem = accessibilityCatalog.find((f) => f.id === selectedFeatureId);
    if (!catalogItem || !catalogItem.isActive) return;

    if (draftAccessibility.some((row) => row.accessibilityFeatureId === catalogItem.id)) {
      setSaveError(`Accessibility feature "${catalogItem.name}" is already assigned to this venue.`);
      return;
    }

    setSaveError(null);
    setSaveSuccess(null);
    setDraftAccessibility((prev) => [
      ...prev,
      {
        accessibilityFeatureId: catalogItem.id,
        name: catalogItem.name,
        code: catalogItem.code,
        isActive: catalogItem.isActive,
        notes: newFeatureNotes.trim(),
      },
    ]);
    setSelectedFeatureId('');
    setNewFeatureNotes('');
  };

  const handleUpdateAccessibilityNotes = (featureId: string, notes: string) => {
    setSaveError(null);
    setSaveSuccess(null);
    setDraftAccessibility((prev) =>
      prev.map((row) =>
        row.accessibilityFeatureId === featureId ? { ...row, notes } : row
      )
    );
  };

  const handleRemoveAccessibilityRow = (featureId: string) => {
    setSaveError(null);
    setSaveSuccess(null);
    setDraftAccessibility((prev) => prev.filter((row) => row.accessibilityFeatureId !== featureId));
  };

  const handleSaveCapabilities = async (e: React.FormEvent) => {
    e.preventDefault();
    if (isSaving || !canManageVenue) return;

    const invalidQuantity = draftEquipment.find((row) => !Number.isInteger(row.quantity) || row.quantity <= 0);
    if (invalidQuantity) {
      setSaveError(`Quantity for "${invalidQuantity.name}" must be a positive integer.`);
      return;
    }

    setIsSaving(true);
    setSaveError(null);
    setSaveSuccess(null);

    try {
      const updatedVenue = await replaceVenueCapabilities(venue.id, {
        equipment: draftEquipment.map((row) => ({
          equipmentTypeId: row.equipmentTypeId,
          quantity: row.quantity,
          notes: row.notes.trim() || null,
        })),
        accessibilityFeatures: draftAccessibility.map((row) => ({
          accessibilityFeatureId: row.accessibilityFeatureId,
          notes: row.notes.trim() || null,
        })),
      });

      setDraftEquipment(toDraftEquipment(updatedVenue.equipment ?? []));
      setDraftAccessibility(toDraftAccessibility(updatedVenue.accessibilityFeatures ?? []));
      setSaveSuccess(`Capabilities for "${updatedVenue.name}" saved successfully.`);
      await Promise.all([onVenueUpdated(), reloadCapabilitiesAndCatalogs()]);
    } catch (err: unknown) {
      setSaveError(err instanceof Error ? err.message : 'Failed to save venue capabilities.');
    } finally {
      setIsSaving(false);
    }
  };

  return (
    <div className="space-y-6" data-testid="venue-capabilities-editor">
      {/* Venue Capability Assignment Editor */}
      <section className="bg-white p-5 rounded-lg border border-gray-200 shadow-sm space-y-4">
        <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-2 border-b border-gray-100 pb-3">
          <div>
            <h3 className="text-sm font-bold text-gray-900">
              Manage Venue Capabilities — {venue.name} ({venue.code})
            </h3>
            <p className="text-xs text-gray-500 mt-0.5">
              Assign structured equipment quantities and accessibility features to this venue.
            </p>
          </div>
          {!canManageVenue && (
            <span
              data-testid="capabilities-readonly-badge"
              className="inline-flex items-center gap-1 text-xs font-semibold px-2.5 py-1 rounded-full bg-amber-100 text-amber-800 self-start sm:self-auto"
            >
              <AlertTriangle className="h-3.5 w-3.5" />
              Read-Only (Not Assigned to This Venue)
            </span>
          )}
        </div>

        {loading ? (
          <div
            data-testid="capabilities-editor-loading"
            className="flex items-center justify-center p-8 text-xs text-gray-500 gap-2"
          >
            <RefreshCw className="h-4 w-4 animate-spin text-indigo-600" />
            Loading venue capabilities and catalogs...
          </div>
        ) : loadError ? (
          <div
            data-testid="capabilities-editor-error"
            role="alert"
            className="p-3 bg-red-50 border border-red-200 rounded-md text-xs text-red-700 flex items-center justify-between gap-2"
          >
            <div className="flex items-center gap-2">
              <AlertTriangle className="h-4 w-4 text-red-600 shrink-0" />
              <span>{loadError}</span>
            </div>
            <button
              type="button"
              onClick={() => void reloadCapabilitiesAndCatalogs()}
              className="px-2.5 py-1 text-xs font-semibold rounded bg-white border border-red-200 text-red-700 hover:bg-red-100"
            >
              Retry
            </button>
          </div>
        ) : !canManageVenue ? (
          <VenueCapabilitiesPanel
            venueName={venue.name}
            equipment={venue.equipment ?? []}
            accessibilityFeatures={venue.accessibilityFeatures ?? []}
          />
        ) : (
          <form onSubmit={handleSaveCapabilities} className="space-y-6 text-xs">
            {saveSuccess && (
              <div
                data-testid="capabilities-save-success"
                className="p-3 bg-emerald-50 border border-emerald-200 rounded-md text-xs text-emerald-800 flex items-center gap-2"
              >
                <CheckCircle2 className="h-4 w-4 text-emerald-600 shrink-0" />
                <span>{saveSuccess}</span>
              </div>
            )}

            {saveError && (
              <div
                data-testid="capabilities-save-error"
                role="alert"
                className="p-3 bg-red-50 border border-red-200 rounded-md text-xs text-red-700 flex items-center gap-2"
              >
                <AlertTriangle className="h-4 w-4 text-red-600 shrink-0" />
                <span>{saveError}</span>
              </div>
            )}

            <div className="grid grid-cols-1 lg:grid-cols-2 gap-6">
              {/* Equipment Assignments */}
              <div className="space-y-3 p-4 rounded-lg border border-gray-200 bg-gray-50/50">
                <div className="flex items-center justify-between">
                  <h4 className="text-xs font-bold text-gray-800 flex items-center gap-1.5">
                    <Wrench className="h-3.5 w-3.5 text-indigo-600" />
                    Equipment Inventory ({draftEquipment.length})
                  </h4>
                </div>

                {draftEquipment.length === 0 ? (
                  <p
                    data-testid="editor-equipment-empty"
                    className="p-3 rounded border border-dashed border-gray-300 bg-white text-gray-500 italic text-center"
                  >
                    No equipment assigned yet. Add equipment from the catalog below.
                  </p>
                ) : (
                  <ul className="space-y-2">
                    {draftEquipment.map((row) => (
                      <li
                        key={row.equipmentTypeId}
                        data-testid={`editor-equipment-row-${row.code}`}
                        className="p-3 rounded-md border border-gray-200 bg-white space-y-2"
                      >
                        <div className="flex items-center justify-between gap-2">
                          <div className="flex items-center gap-1.5 flex-wrap">
                            <span className="font-semibold text-gray-900">{row.name}</span>
                            <span className="font-mono text-[10px] px-1.5 py-0.5 rounded bg-gray-100 text-gray-600">
                              {row.code}
                            </span>
                            {!row.isActive && (
                              <span className="text-[10px] px-1.5 py-0.5 rounded bg-amber-100 text-amber-800 font-semibold">
                                Inactive — remove to save
                              </span>
                            )}
                          </div>
                          <button
                            type="button"
                            data-testid={`remove-equipment-${row.code}`}
                            onClick={() => handleRemoveEquipmentRow(row.equipmentTypeId)}
                            disabled={isSaving}
                            aria-label={`Remove ${row.name}`}
                            className="p-1 text-gray-400 hover:text-red-600 disabled:opacity-50"
                          >
                            <Trash2 className="h-4 w-4" />
                          </button>
                        </div>

                        <div className="grid grid-cols-1 sm:grid-cols-3 gap-2">
                          <div>
                            <label
                              htmlFor={`qty-${row.equipmentTypeId}`}
                              className="block text-[11px] font-medium text-gray-600 mb-0.5"
                            >
                              Quantity *
                            </label>
                            <input
                              id={`qty-${row.equipmentTypeId}`}
                              data-testid={`edit-equipment-qty-${row.code}`}
                              type="number"
                              min={1}
                              step={1}
                              value={row.quantity}
                              onChange={(e) =>
                                handleUpdateEquipmentQuantity(
                                  row.equipmentTypeId,
                                  parseInt(e.target.value, 10) || 0
                                )
                              }
                              disabled={isSaving}
                              className="w-full text-xs rounded border-gray-300 shadow-sm"
                              required
                            />
                          </div>
                          <div className="sm:col-span-2">
                            <label
                              htmlFor={`eq-notes-${row.equipmentTypeId}`}
                              className="block text-[11px] font-medium text-gray-600 mb-0.5"
                            >
                              Notes (Optional)
                            </label>
                            <input
                              id={`eq-notes-${row.equipmentTypeId}`}
                              type="text"
                              value={row.notes}
                              onChange={(e) =>
                                handleUpdateEquipmentNotes(row.equipmentTypeId, e.target.value)
                              }
                              placeholder="e.g. Ceiling mounted"
                              disabled={isSaving}
                              className="w-full text-xs rounded border-gray-300 shadow-sm"
                            />
                          </div>
                        </div>
                      </li>
                    ))}
                  </ul>
                )}

                {/* Add Equipment Controls */}
                <div className="pt-2 border-t border-gray-200 space-y-2">
                  <label htmlFor="add-equipment-select" className="block font-semibold text-gray-700">
                    Add Equipment from Catalog
                  </label>
                  <div className="grid grid-cols-1 sm:grid-cols-4 gap-2">
                    <select
                      id="add-equipment-select"
                      data-testid="add-equipment-select"
                      value={selectedEquipmentId}
                      onChange={(e) => setSelectedEquipmentId(e.target.value)}
                      disabled={isSaving || activeEquipmentOptions.length === 0}
                      className="sm:col-span-2 text-xs rounded-md border-gray-300 shadow-sm bg-white"
                    >
                      <option value="">
                        {activeEquipmentOptions.length === 0
                          ? 'No remaining active equipment types'
                          : 'Select equipment type...'}
                      </option>
                      {activeEquipmentOptions.map((item) => (
                        <option key={item.id} value={item.id}>
                          {item.name} ({item.code})
                        </option>
                      ))}
                    </select>
                    <input
                      aria-label="New equipment quantity"
                      data-testid="add-equipment-qty"
                      type="number"
                      min={1}
                      step={1}
                      value={newQuantity}
                      onChange={(e) => setNewQuantity(parseInt(e.target.value, 10) || 1)}
                      disabled={isSaving}
                      className="text-xs rounded-md border-gray-300 shadow-sm"
                    />
                    <button
                      type="button"
                      data-testid="add-equipment-btn"
                      onClick={handleAddEquipmentRow}
                      disabled={isSaving || !selectedEquipmentId}
                      className="inline-flex items-center justify-center gap-1 px-3 py-1.5 text-xs font-semibold rounded-md bg-indigo-50 text-indigo-700 border border-indigo-200 hover:bg-indigo-100 disabled:opacity-50"
                    >
                      <Plus className="h-3.5 w-3.5" />
                      Add
                    </button>
                  </div>
                  <input
                    aria-label="New equipment notes"
                    type="text"
                    value={newEquipmentNotes}
                    onChange={(e) => setNewEquipmentNotes(e.target.value)}
                    placeholder="Optional installation or usage notes..."
                    disabled={isSaving}
                    className="w-full text-xs rounded-md border-gray-300 shadow-sm"
                  />
                </div>
              </div>

              {/* Accessibility Feature Assignments */}
              <div className="space-y-3 p-4 rounded-lg border border-gray-200 bg-gray-50/50">
                <div className="flex items-center justify-between">
                  <h4 className="text-xs font-bold text-gray-800 flex items-center gap-1.5">
                    <Accessibility className="h-3.5 w-3.5 text-emerald-600" />
                    Accessibility Features ({draftAccessibility.length})
                  </h4>
                </div>

                {draftAccessibility.length === 0 ? (
                  <p
                    data-testid="editor-accessibility-empty"
                    className="p-3 rounded border border-dashed border-gray-300 bg-white text-gray-500 italic text-center"
                  >
                    No accessibility features assigned yet. Add features from the catalog below.
                  </p>
                ) : (
                  <ul className="space-y-2">
                    {draftAccessibility.map((row) => (
                      <li
                        key={row.accessibilityFeatureId}
                        data-testid={`editor-accessibility-row-${row.code}`}
                        className="p-3 rounded-md border border-emerald-200 bg-white space-y-2"
                      >
                        <div className="flex items-center justify-between gap-2">
                          <div className="flex items-center gap-1.5 flex-wrap">
                            <span className="font-semibold text-gray-900">{row.name}</span>
                            <span className="font-mono text-[10px] px-1.5 py-0.5 rounded bg-emerald-50 text-emerald-700 border border-emerald-200">
                              {row.code}
                            </span>
                            {!row.isActive && (
                              <span className="text-[10px] px-1.5 py-0.5 rounded bg-amber-100 text-amber-800 font-semibold">
                                Inactive — remove to save
                              </span>
                            )}
                          </div>
                          <button
                            type="button"
                            data-testid={`remove-accessibility-${row.code}`}
                            onClick={() => handleRemoveAccessibilityRow(row.accessibilityFeatureId)}
                            disabled={isSaving}
                            aria-label={`Remove ${row.name}`}
                            className="p-1 text-gray-400 hover:text-red-600 disabled:opacity-50"
                          >
                            <Trash2 className="h-4 w-4" />
                          </button>
                        </div>

                        <div>
                          <label
                            htmlFor={`acc-notes-${row.accessibilityFeatureId}`}
                            className="block text-[11px] font-medium text-gray-600 mb-0.5"
                          >
                            Notes (Optional)
                          </label>
                          <input
                            id={`acc-notes-${row.accessibilityFeatureId}`}
                            type="text"
                            value={row.notes}
                            onChange={(e) =>
                              handleUpdateAccessibilityNotes(row.accessibilityFeatureId, e.target.value)
                            }
                            placeholder="e.g. East entrance elevator"
                            disabled={isSaving}
                            className="w-full text-xs rounded border-gray-300 shadow-sm"
                          />
                        </div>
                      </li>
                    ))}
                  </ul>
                )}

                {/* Add Accessibility Controls */}
                <div className="pt-2 border-t border-gray-200 space-y-2">
                  <label htmlFor="add-accessibility-select" className="block font-semibold text-gray-700">
                    Add Accessibility Feature from Catalog
                  </label>
                  <div className="grid grid-cols-1 sm:grid-cols-4 gap-2">
                    <select
                      id="add-accessibility-select"
                      data-testid="add-accessibility-select"
                      value={selectedFeatureId}
                      onChange={(e) => setSelectedFeatureId(e.target.value)}
                      disabled={isSaving || activeAccessibilityOptions.length === 0}
                      className="sm:col-span-3 text-xs rounded-md border-gray-300 shadow-sm bg-white"
                    >
                      <option value="">
                        {activeAccessibilityOptions.length === 0
                          ? 'No remaining active accessibility features'
                          : 'Select accessibility feature...'}
                      </option>
                      {activeAccessibilityOptions.map((item) => (
                        <option key={item.id} value={item.id}>
                          {item.name} ({item.code})
                        </option>
                      ))}
                    </select>
                    <button
                      type="button"
                      data-testid="add-accessibility-btn"
                      onClick={handleAddAccessibilityRow}
                      disabled={isSaving || !selectedFeatureId}
                      className="inline-flex items-center justify-center gap-1 px-3 py-1.5 text-xs font-semibold rounded-md bg-emerald-50 text-emerald-700 border border-emerald-200 hover:bg-emerald-100 disabled:opacity-50"
                    >
                      <Plus className="h-3.5 w-3.5" />
                      Add
                    </button>
                  </div>
                  <input
                    aria-label="New accessibility feature notes"
                    type="text"
                    value={newFeatureNotes}
                    onChange={(e) => setNewFeatureNotes(e.target.value)}
                    placeholder="Optional entrance or compliance notes..."
                    disabled={isSaving}
                    className="w-full text-xs rounded-md border-gray-300 shadow-sm"
                  />
                </div>
              </div>
            </div>

            <div className="flex justify-end pt-2 border-t border-gray-100">
              <button
                type="submit"
                data-testid="save-venue-capabilities-btn"
                disabled={isSaving}
                className="inline-flex items-center gap-1.5 px-4 py-2 text-xs font-semibold rounded-md bg-indigo-600 text-white hover:bg-indigo-700 disabled:opacity-50 shadow-sm"
              >
                {isSaving ? (
                  <>
                    <RefreshCw className="h-3.5 w-3.5 animate-spin" />
                    Saving Capabilities...
                  </>
                ) : (
                  <>
                    <Save className="h-3.5 w-3.5" />
                    Save Venue Capabilities
                  </>
                )}
              </button>
            </div>
          </form>
        )}
      </section>

      {/* Global Catalog Management (UniversityAdmin with MFA only) */}
      {canManageCatalog && (
        <CapabilitiesCatalogSection
          equipmentCatalog={equipmentCatalog}
          accessibilityCatalog={accessibilityCatalog}
          loading={loading}
          onCatalogChanged={reloadCapabilitiesAndCatalogs}
        />
      )}
    </div>
  );
};
