// Data access of the portal. Components and the store depend only on these abstract classes; app.config.ts
// decides the implementation. Today all are simulated in the browser (core/sim); each one is replaced by an
// HTTP implementation when its service exists (planned calls in frontend/mock/actions.md, section 3).
import { Signal } from '@angular/core';
import { Application, HubEventName, HubEvents, Message, Submission, SupplementSubmission } from '../models';

/** Applications: GET /api/v1/me/applications(/{id}), POST /api/v1/applications(/{id}/supplements), document content. */
export abstract class ApplicationsApi {
  abstract list(): Promise<Application[]>;
  abstract get(id: string): Promise<Application | undefined>;
  /** Multipart with an Idempotency-Key: the same key returns the same application. */
  abstract submit(submission: Submission): Promise<Application>;
  abstract addSupplement(id: string, supplement: SupplementSubmission): Promise<Application>;
  abstract documentContent(id: string, documentId: string): Promise<File | undefined>;
}

/** Offers: POST /api/v1/me/applications/{id}/offer/acceptance, GET .../offer/document. */
export abstract class OffersApi {
  abstract accept(applicationId: string, offerNumber: string): Promise<void>;
  abstract document(applicationId: string): Promise<File>;
}

/** Policies: GET /api/v1/me/applications/{id}/policy/document. */
export abstract class PoliciesApi {
  abstract document(applicationId: string): Promise<File>;
}

/** Notifications: GET /api/v1/me/messages, POST|DELETE /api/v1/me/messages/{id}/read. */
export abstract class MessagesApi {
  abstract list(): Promise<Message[]>;
  abstract markRead(id: string): Promise<void>;
  abstract markUnread(id: string): Promise<void>;
}

export type HubState = 'Disconnected' | 'Connecting' | 'Connected' | 'Reconnecting';

/** SignalR hub /hubs/customer: server to client only, one connection per signed-in customer. */
export abstract class CustomerHub {
  abstract readonly state: Signal<HubState>;
  abstract on<K extends HubEventName>(name: K, handler: (event: HubEvents[K]) => void): void;
  abstract onReconnected(handler: () => void): void;
  abstract start(): Promise<void>;
  abstract stop(): Promise<void>;
}
