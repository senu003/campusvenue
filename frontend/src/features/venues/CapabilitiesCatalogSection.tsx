import React, { useState } from 'react';
import {
  Accessibility,
  AlertTriangle,
  CheckCircle2,
  Edit2,
  Plus,
  RefreshCw,
  Trash2,
  Wrench,
} from 'lucide-react';
import type { AccessibilityFeatureDto, EquipmentTypeDto } from './types';
import {
  createAccessibilityFeature,
  createEquipmentType,
  deleteAccessibilityFeature,
  deleteEquipmentType,
  updateAccessibilityFeature,
  updateEquipmentType,
} from './api';

interface CapabilitiesCatalogSectionProps {
  equipmentCatalog: EquipmentTypeDto[];
  accessibilityCatalog: AccessibilityFeatureDto[];
  loading: boolean;
  onCatalogChanged: () => Promise<void>;
}

type CatalogKind = 'equipment' | 'accessibility';

interface CatalogItemView {
  id: string;
  name: string;
  code: string;
  description: string | null;
  isActive: boolean;
  assignedVenueCount: number;
}

export const CapabilitiesCatalogSection: React.FC<CapabilitiesCatalogSectionProps> = ({
  equipmentCatalog,
  accessibilityCatalog,
  loading,
  onCatalogChanged,
}) => {
  const [activeKind, setActiveKind] = useState<CatalogKind>('equipment');
  const [nameInput, setNameInput] = useState('');
  const [codeInput, setCodeInput] = useState('');
  const [descriptionInput, setDescriptionInput] = useState('');
  const [editingItem, setEditingItem] = useState<CatalogItemView | null>(null);
  const [isActiveInput, setIsActiveInput] = useState(true);
  const [submitting, setSubmitting] = useState(false);
  const [busyItemId, setBusyItemId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [success, setSuccess] = useState<string | null>(null);

  const items: CatalogItemView[] =
    activeKind === 'equipment' ? equipmentCatalog : accessibilityCatalog;

  const label = activeKind === 'equipment' ? 'Equipment Type' : 'Accessibility Feature';

  const resetForm = () => {
    setEditingItem(null);
    setNameInput('');
    setCodeInput('');
    setDescriptionInput('');
    setIsActiveInput(true);
  };

  const handleKindSwitch = (kind: CatalogKind) => {
    setActiveKind(kind);
    resetForm();
    setError(null);
    setSuccess(null);
  };

  const handleStartEdit = (item: CatalogItemView) => {
    setEditingItem(item);
    setNameInput(item.name);
    setCodeInput(item.code);
    setDescriptionInput(item.description ?? '');
    setIsActiveInput(item.isActive);
    setError(null);
    setSuccess(null);
  };

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (submitting || !nameInput.trim() || !codeInput.trim()) return;

    setSubmitting(true);
    setError(null);
    setSuccess(null);

    try {
      const basePayload = {
        name: nameInput.trim(),
        code: codeInput.trim(),
        description: descriptionInput.trim() || null,
      };

      if (editingItem) {
        if (activeKind === 'equipment') {
          await updateEquipmentType(editingItem.id, { ...basePayload, isActive: isActiveInput });
        } else {
          await updateAccessibilityFeature(editingItem.id, { ...basePayload, isActive: isActiveInput });
        }
        setSuccess(`${label} "${basePayload.name}" updated.`);
      } else {
        if (activeKind === 'equipment') {
          await createEquipmentType(basePayload);
        } else {
          await createAccessibilityFeature(basePayload);
        }
        setSuccess(`${label} "${basePayload.name}" created.`);
      }

      resetForm();
      await onCatalogChanged();
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : `Failed to save ${label.toLowerCase()}.`);
    } finally {
      setSubmitting(false);
    }
  };

  const handleToggleActive = async (item: CatalogItemView) => {
    if (busyItemId) return;
    setBusyItemId(item.id);
    setError(null);
    setSuccess(null);

    try {
      const payload = {
        name: item.name,
        code: item.code,
        description: item.description,
        isActive: !item.isActive,
      };

      if (activeKind === 'equipment') {
        await updateEquipmentType(item.id, payload);
      } else {
        await updateAccessibilityFeature(item.id, payload);
      }

      setSuccess(`${label} "${item.name}" ${item.isActive ? 'deactivated' : 'reactivated'}.`);
      await onCatalogChanged();
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : `Failed to update status for ${item.name}.`);
    } finally {
      setBusyItemId(null);
    }
  };

  const handleDelete = async (item: CatalogItemView) => {
    if (busyItemId) return;
    setBusyItemId(item.id);
    setError(null);
    setSuccess(null);

    try {
      if (activeKind === 'equipment') {
        await deleteEquipmentType(item.id);
      } else {
        await deleteAccessibilityFeature(item.id);
      }

      if (editingItem?.id === item.id) {
        resetForm();
      }
      setSuccess(`${label} "${item.name}" deleted.`);
      await onCatalogChanged();
    } catch (err: unknown) {
      setError(err instanceof Error ? err.message : `Failed to delete ${item.name}.`);
    } finally {
      setBusyItemId(null);
    }
  };

  return (
    <section
      aria-label="Global Capabilities Catalog"
      data-testid="capabilities-catalog-section"
      className="bg-white p-5 rounded-lg border border-gray-200 shadow-sm space-y-4"
    >
      <div className="flex flex-col sm:flex-row sm:items-center justify-between gap-3 border-b border-gray-100 pb-3">
        <div>
          <h3 className="text-sm font-bold text-gray-900">Global Capability Catalogs</h3>
          <p className="text-xs text-gray-500 mt-0.5">
            University Administrators (with MFA) define standardized equipment types and accessibility features.
          </p>
        </div>

        <div className="flex rounded-md border border-gray-200 p-0.5 bg-gray-50 text-xs self-start sm:self-auto">
          <button
            type="button"
            data-testid="catalog-kind-equipment"
            onClick={() => handleKindSwitch('equipment')}
            className={`px-3 py-1 font-medium rounded flex items-center gap-1.5 ${
              activeKind === 'equipment'
                ? 'bg-white text-indigo-700 shadow-sm'
                : 'text-gray-600 hover:text-gray-900'
            }`}
          >
            <Wrench className="h-3.5 w-3.5" />
            Equipment ({equipmentCatalog.length})
          </button>
          <button
            type="button"
            data-testid="catalog-kind-accessibility"
            onClick={() => handleKindSwitch('accessibility')}
            className={`px-3 py-1 font-medium rounded flex items-center gap-1.5 ${
              activeKind === 'accessibility'
                ? 'bg-white text-indigo-700 shadow-sm'
                : 'text-gray-600 hover:text-gray-900'
            }`}
          >
            <Accessibility className="h-3.5 w-3.5" />
            Accessibility ({accessibilityCatalog.length})
          </button>
        </div>
      </div>

      {success && (
        <div
          data-testid="catalog-success-banner"
          className="p-3 bg-emerald-50 border border-emerald-200 rounded-md text-xs text-emerald-800 flex items-center gap-2"
        >
          <CheckCircle2 className="h-4 w-4 text-emerald-600 shrink-0" />
          <span>{success}</span>
        </div>
      )}

      {error && (
        <div
          data-testid="catalog-error-banner"
          role="alert"
          className="p-3 bg-red-50 border border-red-200 rounded-md text-xs text-red-700 flex items-center gap-2"
        >
          <AlertTriangle className="h-4 w-4 text-red-600 shrink-0" />
          <span>{error}</span>
        </div>
      )}

      {/* Create / Edit Catalog Form */}
      <form onSubmit={handleSubmit} className="p-4 rounded-md bg-gray-50 border border-gray-200 space-y-3 text-xs">
        <div className="flex items-center justify-between">
          <h4 className="font-semibold text-gray-800 flex items-center gap-1.5">
            {editingItem ? <Edit2 className="h-3.5 w-3.5 text-indigo-600" /> : <Plus className="h-3.5 w-3.5 text-indigo-600" />}
            {editingItem ? `Edit ${label}` : `Add ${label}`}
          </h4>
          {editingItem && (
            <button
              type="button"
              onClick={resetForm}
              className="text-xs text-gray-500 hover:text-gray-800 underline"
            >
              Cancel Edit
            </button>
          )}
        </div>

        <div className="grid grid-cols-1 sm:grid-cols-3 gap-3">
          <div>
            <label htmlFor="catalog-item-name" className="block font-medium text-gray-700 mb-1">
              Name *
            </label>
            <input
              id="catalog-item-name"
              data-testid="catalog-item-name"
              type="text"
              value={nameInput}
              onChange={(e) => setNameInput(e.target.value)}
              placeholder={activeKind === 'equipment' ? 'e.g. 4K Laser Projector' : 'e.g. Wheelchair Step-Free Access'}
              disabled={submitting}
              className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500"
              required
            />
          </div>

          <div>
            <label htmlFor="catalog-item-code" className="block font-medium text-gray-700 mb-1">
              Code *
            </label>
            <input
              id="catalog-item-code"
              data-testid="catalog-item-code"
              type="text"
              value={codeInput}
              onChange={(e) => setCodeInput(e.target.value)}
              placeholder={activeKind === 'equipment' ? 'e.g. PROJ-4K' : 'e.g. ACC-STEPFREE'}
              disabled={submitting}
              className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500 uppercase font-mono"
              required
            />
          </div>

          <div>
            <label htmlFor="catalog-item-description" className="block font-medium text-gray-700 mb-1">
              Description (Optional)
            </label>
            <input
              id="catalog-item-description"
              data-testid="catalog-item-description"
              type="text"
              value={descriptionInput}
              onChange={(e) => setDescriptionInput(e.target.value)}
              placeholder="Optional technical or facility notes..."
              disabled={submitting}
              className="w-full text-xs rounded-md border-gray-300 shadow-sm focus:border-indigo-500 focus:ring-indigo-500"
            />
          </div>
        </div>

        <div className="flex flex-wrap items-center justify-between gap-3 pt-1">
          {editingItem ? (
            <label className="inline-flex items-center gap-2 text-gray-700 font-medium">
              <input
                type="checkbox"
                checked={isActiveInput}
                onChange={(e) => setIsActiveInput(e.target.checked)}
                disabled={submitting}
                className="rounded border-gray-300 text-indigo-600 focus:ring-indigo-500"
              />
              Active for new venue assignments
            </label>
          ) : (
            <span className="text-[11px] text-gray-500">Codes are automatically normalized to uppercase.</span>
          )}

          <button
            type="submit"
            data-testid="catalog-submit-btn"
            disabled={submitting || !nameInput.trim() || !codeInput.trim()}
            className="inline-flex items-center gap-1.5 px-4 py-1.5 text-xs font-semibold rounded-md bg-indigo-600 text-white hover:bg-indigo-700 disabled:opacity-50"
          >
            {submitting && <RefreshCw className="h-3.5 w-3.5 animate-spin" />}
            {submitting ? 'Saving...' : editingItem ? `Update ${label}` : `Create ${label}`}
          </button>
        </div>
      </form>

      {/* Catalog Table */}
      {loading ? (
        <div className="flex items-center justify-center p-6 text-xs text-gray-500 gap-2">
          <RefreshCw className="h-4 w-4 animate-spin text-indigo-600" />
          Loading catalog items...
        </div>
      ) : items.length === 0 ? (
        <div className="text-center p-6 text-xs text-gray-500 italic bg-gray-50 rounded border border-gray-100">
          No {activeKind === 'equipment' ? 'equipment types' : 'accessibility features'} registered yet.
        </div>
      ) : (
        <div className="overflow-x-auto border border-gray-200 rounded-lg">
          <table className="min-w-full divide-y divide-gray-200 text-xs">
            <thead className="bg-gray-50">
              <tr>
                <th className="px-4 py-2 text-left font-semibold text-gray-700">Name</th>
                <th className="px-4 py-2 text-left font-semibold text-gray-700">Code</th>
                <th className="px-4 py-2 text-left font-semibold text-gray-700">Status</th>
                <th className="px-4 py-2 text-left font-semibold text-gray-700">Venues</th>
                <th className="px-4 py-2 text-right font-semibold text-gray-700">Actions</th>
              </tr>
            </thead>
            <tbody className="divide-y divide-gray-100 bg-white">
              {items.map((item) => (
                <tr key={item.id} data-testid={`catalog-row-${item.code}`} className="hover:bg-gray-50">
                  <td className="px-4 py-2">
                    <div className="font-medium text-gray-900">{item.name}</div>
                    {item.description && (
                      <div className="text-[11px] text-gray-500">{item.description}</div>
                    )}
                  </td>
                  <td className="px-4 py-2 font-mono text-gray-600">{item.code}</td>
                  <td className="px-4 py-2">
                    <span
                      className={`inline-flex px-2 py-0.5 rounded-full text-[10px] font-semibold ${
                        item.isActive
                          ? 'bg-emerald-100 text-emerald-800'
                          : 'bg-gray-200 text-gray-700'
                      }`}
                    >
                      {item.isActive ? 'Active' : 'Inactive'}
                    </span>
                  </td>
                  <td className="px-4 py-2 text-gray-600">{item.assignedVenueCount}</td>
                  <td className="px-4 py-2 text-right space-x-1.5 whitespace-nowrap">
                    <button
                      type="button"
                      onClick={() => handleStartEdit(item)}
                      disabled={busyItemId === item.id}
                      className="inline-flex items-center gap-1 px-2 py-1 text-[11px] font-semibold rounded text-indigo-700 bg-indigo-50 hover:bg-indigo-100 disabled:opacity-50"
                    >
                      <Edit2 className="h-3 w-3" />
                      Edit
                    </button>
                    <button
                      type="button"
                      data-testid={`catalog-toggle-${item.code}`}
                      onClick={() => handleToggleActive(item)}
                      disabled={busyItemId === item.id}
                      className="inline-flex items-center px-2 py-1 text-[11px] font-semibold rounded text-amber-800 bg-amber-50 hover:bg-amber-100 disabled:opacity-50"
                    >
                      {item.isActive ? 'Deactivate' : 'Activate'}
                    </button>
                    <button
                      type="button"
                      data-testid={`catalog-delete-${item.code}`}
                      onClick={() => handleDelete(item)}
                      disabled={busyItemId === item.id}
                      title={item.assignedVenueCount > 0 ? 'In-use items cannot be deleted; deactivate instead' : 'Delete catalog item'}
                      className="inline-flex items-center gap-1 px-2 py-1 text-[11px] font-semibold rounded text-red-700 bg-red-50 hover:bg-red-100 disabled:opacity-50"
                    >
                      <Trash2 className="h-3 w-3" />
                      Delete
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  );
};
