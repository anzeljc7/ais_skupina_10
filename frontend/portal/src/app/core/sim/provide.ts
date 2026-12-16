import { Injectable, Provider, inject } from '@angular/core';
import { ApplicationsApi, CustomerHub, MessagesApi, OffersApi, PoliciesApi } from '../api/apis';
import { Application, Message, Submission, SupplementSubmission } from '../models';
import { SimBackend } from './sim-backend';
import { SimHub } from './sim-hub';

@Injectable({ providedIn: 'root' })
export class SimApplicationsApi extends ApplicationsApi {
  private readonly sim = inject(SimBackend);
  list(): Promise<Application[]> {
    return this.sim.listApplications();
  }
  get(id: string): Promise<Application | undefined> {
    return this.sim.getApplication(id);
  }
  submit(submission: Submission): Promise<Application> {
    return this.sim.submit(submission);
  }
  addSupplement(id: string, supplement: SupplementSubmission): Promise<Application> {
    return this.sim.addSupplement(id, supplement);
  }
  documentContent(id: string, documentId: string): Promise<File | undefined> {
    return this.sim.documentContent(id, documentId);
  }
}

@Injectable({ providedIn: 'root' })
export class SimOffersApi extends OffersApi {
  private readonly sim = inject(SimBackend);
  accept(applicationId: string, offerNumber: string): Promise<void> {
    return this.sim.acceptOffer(applicationId, offerNumber);
  }
  document(applicationId: string): Promise<File> {
    return this.sim.offerDocument(applicationId);
  }
}

@Injectable({ providedIn: 'root' })
export class SimPoliciesApi extends PoliciesApi {
  private readonly sim = inject(SimBackend);
  document(applicationId: string): Promise<File> {
    return this.sim.policyDocument(applicationId);
  }
}

@Injectable({ providedIn: 'root' })
export class SimMessagesApi extends MessagesApi {
  private readonly sim = inject(SimBackend);
  list(): Promise<Message[]> {
    return this.sim.listMessages();
  }
  markRead(id: string): Promise<void> {
    return this.sim.setRead(id, true);
  }
  markUnread(id: string): Promise<void> {
    return this.sim.setRead(id, false);
  }
}

/**
 * All data services simulated in the browser. When a real service exists, provide its HTTP implementation
 * instead of the simulated one here, e.g. `{ provide: ApplicationsApi, useClass: HttpApplicationsApi }`.
 */
export const provideSimulatedBackend = (): Provider[] => [
  { provide: ApplicationsApi, useExisting: SimApplicationsApi },
  { provide: OffersApi, useExisting: SimOffersApi },
  { provide: PoliciesApi, useExisting: SimPoliciesApi },
  { provide: MessagesApi, useExisting: SimMessagesApi },
  { provide: CustomerHub, useExisting: SimHub },
];
