import { Injectable, inject } from '@angular/core';
import { ApplicationsApi, OffersApi, PoliciesApi } from './api/apis';
import { saveFile } from './file-store';
import { ToastService } from './ui/toast.service';

/** download-document, download-offer, download-policy: fetch the file and save it. */
@Injectable({ providedIn: 'root' })
export class Downloads {
  private readonly applications = inject(ApplicationsApi);
  private readonly offers = inject(OffersApi);
  private readonly policies = inject(PoliciesApi);
  private readonly toast = inject(ToastService);

  document(applicationId: string, documentId: string): Promise<void> {
    return this.save(() => this.applications.documentContent(applicationId, documentId));
  }

  offer(applicationId: string): Promise<void> {
    return this.save(() => this.offers.document(applicationId));
  }

  policy(applicationId: string): Promise<void> {
    return this.save(() => this.policies.document(applicationId));
  }

  private async save(load: () => Promise<File | undefined>): Promise<void> {
    try {
      const file = await load();
      if (file) {
        saveFile(file);
        return;
      }
    } catch {
      // reported below
    }
    this.toast.show('Prenos ni uspel', 'Dokumenta trenutno ne moremo prenesti. Poskusite znova.', undefined, 'alert');
  }
}
