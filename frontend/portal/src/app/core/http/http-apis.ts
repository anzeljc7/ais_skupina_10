// The portal's data services over HTTP. Relative paths: the dev server passes /api/v1/me to the gateway
// (proxy.conf.json), which routes them to Applications, Offers, Policies and Notifications (services/README.md).
import { HttpClient, HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ApplicationsApi, MessagesApi, OffersApi, PoliciesApi } from '../api/apis';
import { Application, Message, Slot, Submission, SupplementSubmission } from '../models';

const APPLICATIONS = '/api/v1/me/applications';
const MESSAGES = '/api/v1/me/messages';

interface Items<T> {
  items: T[];
}

/** File name of a Content-Disposition header; filename* (RFC 5987, UTF-8) wins over filename. */
export const fileNameOf = (disposition: string | null, fallback: string): string => {
  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(disposition ?? '')?.[1];
  if (encoded) {
    try {
      return decodeURIComponent(encoded.trim());
    } catch {
      // malformed encoding: use the plain name
    }
  }
  const plain = /filename="([^"]+)"|filename=([^;]+)/i.exec(disposition ?? '');
  return (plain?.[1] ?? plain?.[2])?.trim() || fallback;
};

const toFile = (response: HttpResponse<Blob>, fallback: string): File => {
  const blob = response.body ?? new Blob();
  return new File([blob], fileNameOf(response.headers.get('Content-Disposition'), fallback), { type: blob.type });
};

const appendFiles = (form: FormData, files: Partial<Record<Slot, File>>): void => {
  for (const [slot, file] of Object.entries(files)) form.append(slot, file, file.name);
};

/** undefined for 404: it does not exist or belongs to another customer. */
const orUndefined = async <T>(request: Promise<T>): Promise<T | undefined> => {
  try {
    return await request;
  } catch (e) {
    if (e instanceof HttpErrorResponse && e.status === 404) return undefined;
    throw e;
  }
};

const download = async (http: HttpClient, url: string, fallback: string): Promise<File> =>
  toFile(await firstValueFrom(http.get(url, { responseType: 'blob', observe: 'response' })), fallback);

@Injectable({ providedIn: 'root' })
export class HttpApplicationsApi extends ApplicationsApi {
  private readonly http = inject(HttpClient);

  async list(): Promise<Application[]> {
    return (await firstValueFrom(this.http.get<Items<Application>>(APPLICATIONS))).items;
  }

  get(id: string): Promise<Application | undefined> {
    return orUndefined(firstValueFrom(this.http.get<Application>(`${APPLICATIONS}/${id}`)));
  }

  submit(s: Submission): Promise<Application> {
    const form = new FormData();
    form.append('insuranceType', s.insuranceType);
    if (s.deductible !== null) form.append('deductible', String(s.deductible));
    if (s.text.trim()) form.append('vloga', s.text);
    appendFiles(form, s.files);
    return this.post(APPLICATIONS, form, s.idempotencyKey);
  }

  addSupplement(id: string, s: SupplementSubmission): Promise<Application> {
    const form = new FormData();
    if (s.message.trim()) form.append('sporocilo', s.message);
    appendFiles(form, s.files);
    return this.post(`${APPLICATIONS}/${id}/supplements`, form, s.idempotencyKey);
  }

  documentContent(id: string, documentId: string): Promise<File | undefined> {
    return orUndefined(download(this.http, `${APPLICATIONS}/${id}/documents/${documentId}/content`, 'dokument'));
  }

  private post(url: string, form: FormData, idempotencyKey: string): Promise<Application> {
    return firstValueFrom(this.http.post<Application>(url, form, { headers: { 'Idempotency-Key': idempotencyKey } }));
  }
}

@Injectable({ providedIn: 'root' })
export class HttpOffersApi extends OffersApi {
  private readonly http = inject(HttpClient);

  async accept(applicationId: string, offerNumber: string): Promise<void> {
    // the dialog enables the button only after the customer agreed to the terms
    await firstValueFrom(
      this.http.post<void>(`${APPLICATIONS}/${applicationId}/offer/acceptance`, { offerNumber, termsAccepted: true }),
    );
  }

  document(applicationId: string): Promise<File> {
    return download(this.http, `${APPLICATIONS}/${applicationId}/offer/document`, 'ponudba.pdf');
  }
}

@Injectable({ providedIn: 'root' })
export class HttpPoliciesApi extends PoliciesApi {
  private readonly http = inject(HttpClient);

  document(applicationId: string): Promise<File> {
    return download(this.http, `${APPLICATIONS}/${applicationId}/policy/document`, 'polica.pdf');
  }
}

@Injectable({ providedIn: 'root' })
export class HttpMessagesApi extends MessagesApi {
  private readonly http = inject(HttpClient);

  async list(): Promise<Message[]> {
    return (await firstValueFrom(this.http.get<Items<Message>>(MESSAGES))).items;
  }

  async markRead(id: string): Promise<void> {
    await firstValueFrom(this.http.post<void>(`${MESSAGES}/${id}/read`, null));
  }

  async markUnread(id: string): Promise<void> {
    await firstValueFrom(this.http.delete<void>(`${MESSAGES}/${id}/read`));
  }
}
