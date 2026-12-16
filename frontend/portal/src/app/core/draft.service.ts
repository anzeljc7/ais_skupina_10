import { Injectable, computed, effect, signal } from '@angular/core';
import { fileStore, uuid } from './file-store';
import { PHOTOS } from './labels';
import { Deductible, InsuranceType, Slot, Submission } from './models';

export type WizardStep = 1 | 2 | 3 | 4;

export interface FileMeta {
  name: string;
  size: number;
  type: string;
}

export interface Draft {
  step: WizardStep;
  insuranceType: InsuranceType;
  deductible: Deductible;
  text: string;
  files: Partial<Record<Slot, FileMeta>>;
  truthful: boolean;
  /** One key per draft, so a repeated click or retry does not create a duplicate (test case V32). */
  idempotencyKey: string;
}

const STORAGE_KEY = 'ais10.draft';
const FILE_PREFIX = 'draft:';

export const newDraft = (): Draft => ({
  step: 1,
  insuranceType: 'AO',
  deductible: 1,
  text: '',
  files: {},
  truthful: false,
  idempotencyKey: uuid(),
});

// ---------- wizard rules (pure, tested) ----------
export const isCascoDraft = (d: Draft): boolean => d.insuranceType === 'AO+KASKO';

/** Photos still missing for casco (0 for AO). */
export const missingPhotos = (d: Draft): number =>
  isCascoDraft(d) ? PHOTOS.filter((p) => !d.files[p.slot]).length : 0;

/** "Naprej": step 2 needs the customer's text, step 3 the registration certificate. */
export const canProceed = (d: Draft): boolean =>
  !(d.step === 2 && !d.text.trim()) && !(d.step === 3 && !d.files.prometno_dovoljenje);

/** "Oddaj vlogo": text, registration certificate and the confirmation that the data is true. */
export const canSubmit = (d: Draft): boolean => !!d.text.trim() && !!d.files.prometno_dovoljenje && d.truthful;

/** Slots sent with the submission: photos only for casco. */
export const submittedSlots = (d: Draft): Slot[] =>
  (Object.keys(d.files) as Slot[]).filter((s) => isCascoDraft(d) || !s.startsWith('foto_'));

/**
 * The wizard draft of "Zavarujte vozilo". It survives a page reload and the Keycloak redirect of a guest who
 * signs in to submit: fields in sessionStorage, files in IndexedDB.
 */
@Injectable({ providedIn: 'root' })
export class DraftService {
  readonly draft = signal<Draft>(this.restore());
  readonly casco = computed(() => isCascoDraft(this.draft()));
  private readonly files = new Map<Slot, File>();

  constructor() {
    effect(() => sessionStorage.setItem(STORAGE_KEY, JSON.stringify(this.draft())));
  }

  update(patch: Partial<Draft>): void {
    this.draft.update((d) => ({ ...d, ...patch }));
  }

  async setFile(slot: Slot, file: File): Promise<void> {
    this.files.set(slot, file);
    this.draft.update((d) => ({ ...d, files: { ...d.files, [slot]: { name: file.name, size: file.size, type: file.type } } }));
    await fileStore.set(FILE_PREFIX + slot, file);
  }

  async removeFile(slot: Slot): Promise<void> {
    this.files.delete(slot);
    this.draft.update((d) => {
      const files = { ...d.files };
      delete files[slot];
      return { ...d, files };
    });
    await fileStore.delete(FILE_PREFIX + slot);
  }

  /** The submission for ApplicationsApi.submit; files come from memory or, after a redirect, from IndexedDB. */
  async toSubmission(): Promise<Submission> {
    const d = this.draft();
    const files: Partial<Record<Slot, File>> = {};
    for (const slot of submittedSlots(d)) {
      const file = this.files.get(slot) ?? (await fileStore.get(FILE_PREFIX + slot));
      if (file) files[slot] = file;
    }
    return {
      idempotencyKey: d.idempotencyKey,
      insuranceType: d.insuranceType,
      deductible: isCascoDraft(d) ? d.deductible : null,
      text: d.text,
      files,
    };
  }

  reset(): void {
    this.files.clear();
    this.draft.set(newDraft());
    void fileStore.deletePrefix(FILE_PREFIX);
  }

  private restore(): Draft {
    try {
      const raw = sessionStorage.getItem(STORAGE_KEY);
      return raw ? { ...newDraft(), ...(JSON.parse(raw) as Partial<Draft>) } : newDraft();
    } catch {
      return newDraft();
    }
  }
}

const ACCEPTED_TYPES = ['application/pdf', 'image/jpeg', 'image/png'];
export const MAX_FILE_BYTES = 10 * 1024 * 1024;

/** Why Applications would refuse the file (same limits as DocumentSlots), or null if it is fine. */
export const fileProblem = (file: File, photo = false): string | null => {
  const types = photo ? ACCEPTED_TYPES.slice(1) : ACCEPTED_TYPES;
  if (!types.includes(file.type)) return photo ? 'Fotografija mora biti JPG ali PNG.' : 'Sprejmemo PDF, JPG ali PNG.';
  if (file.size === 0) return 'Datoteka je prazna.';
  if (file.size > MAX_FILE_BYTES) return 'Datoteka je večja od 10 MB.';
  return null;
};
