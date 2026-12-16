import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import {
  DraftService,
  WizardStep,
  canProceed,
  canSubmit,
  fileProblem,
  missingPhotos,
  submittedSlots,
} from '../../core/draft.service';
import { DOCS, PHOTOS, isPhoto, slotLabel } from '../../core/labels';
import { Deductible, InsuranceType, Slot } from '../../core/models';
import { ApplicationStore } from '../../core/store/application.store';
import { ToastService } from '../../core/ui/toast.service';
import { Dialog } from '../../shared/dialog';
import { Icon } from '../../shared/icons';
import { PhotoTile, UploadSlot } from '../../shared/ui';

const TEXT_EXAMPLES = ['Zavarovanje naj velja od 1. 1. 2027.', 'Prehajam od druge zavarovalnice.'];
const TITLES = ['Zavarovanje', 'Vaše vozilo', 'Dokumenti', 'Pregled in oddaja'];

/** "Zavarujte vozilo": 4 steps, open to guests; a guest signs in or registers when submitting. */
@Component({
  selector: 'app-new-application',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, Icon, UploadSlot, PhotoTile, Dialog],
  templateUrl: './wizard.html',
})
export class NewApplicationWizard {
  private readonly drafts = inject(DraftService);
  private readonly auth = inject(AuthService);
  private readonly store = inject(ApplicationStore);
  private readonly toast = inject(ToastService);
  private readonly router = inject(Router);

  protected readonly d = this.drafts.draft;
  protected readonly casco = this.drafts.casco;
  protected readonly signedIn = this.auth.signedIn;
  protected readonly authError = this.auth.error;
  protected readonly docs = DOCS;
  protected readonly photos = PHOTOS;
  protected readonly examples = TEXT_EXAMPLES;
  protected readonly title = computed(() => TITLES[this.d().step - 1]);

  protected readonly photosDone = computed(() => PHOTOS.filter((p) => this.d().files[p.slot]).length);
  protected readonly missingPhotos = computed(() => missingPhotos(this.d()));
  protected readonly canProceed = computed(() => canProceed(this.d()));
  protected readonly canSubmit = computed(() => canSubmit(this.d()));
  protected readonly summaryFiles = computed(() => submittedSlots(this.d()).map(slotLabel));

  protected readonly authPrompt = signal(false);
  protected readonly submitting = signal(false);

  protected setType(insuranceType: InsuranceType): void {
    this.drafts.update({ insuranceType });
  }

  protected setDeductible(deductible: Deductible): void {
    this.drafts.update({ deductible });
  }

  protected setText(text: string): void {
    this.drafts.update({ text });
  }

  protected addExample(example: string): void {
    this.drafts.update({ text: `${this.d().text.trim()} ${example}`.trim() });
  }

  protected async pick(slot: Slot, file: File): Promise<void> {
    const problem = fileProblem(file, isPhoto(slot));
    if (problem) {
      this.toast.show('Datoteke ne moremo sprejeti', `${file.name}: ${problem}`, undefined, 'alert');
      return;
    }
    await this.drafts.setFile(slot, file);
  }

  protected remove(slot: Slot): void {
    void this.drafts.removeFile(slot);
  }

  protected go(step: number): void {
    this.drafts.update({ step: step as WizardStep });
    window.scrollTo(0, 0);
  }

  protected cancel(): void {
    this.drafts.reset();
  }

  protected setTruthful(truthful: boolean): void {
    this.drafts.update({ truthful });
  }

  protected async submit(): Promise<void> {
    if (!this.canSubmit() || this.submitting()) return;
    if (!this.signedIn()) {
      this.authPrompt.set(true);
      return;
    }
    this.submitting.set(true);
    try {
      const application = await this.store.submit(await this.drafts.toSubmission());
      this.drafts.reset();
      await this.router.navigate(['/vloga', application.id], { queryParams: { oddana: 1 } });
    } catch {
      // same Idempotency-Key on the next try, so a retry never creates a second application
      this.toast.show('Vloge nismo mogli oddati', 'Preverite povezavo in poskusite znova.', undefined, 'alert');
    } finally {
      this.submitting.set(false);
    }
  }

  /** The draft (fields in sessionStorage, files in IndexedDB) waits through the Keycloak redirect. */
  protected registerAndSubmit(): void {
    void this.auth.register({ returnUrl: '/nova', submitDraft: true });
  }

  protected loginAndSubmit(): void {
    void this.auth.login({ returnUrl: '/nova', submitDraft: true });
  }
}
