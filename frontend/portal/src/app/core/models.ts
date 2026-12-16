// Shapes of the customer portal data. They follow the REST contracts and SignalR events in
// frontend/mock/actions.md; domain values (statuses, document kinds, slots) stay Slovenian.

export type Status =
  | 'ODDANA'
  | 'V_OBRAVNAVI'
  | 'CAKA_DOPOLNITEV'
  | 'PONUDBA'
  | 'SPREJETA'
  | 'SKLENJENO'
  | 'ZAVRNJENA'
  | 'ZAPRTA'
  | 'POTEKLA';

export type InsuranceType = 'AO' | 'AO+KASKO';
export type Deductible = 0 | 1 | 2;

/** Last finished processing step; 'pregled' means a technician review is in progress. */
export type Progress = 'spis' | 'podatki' | 'registri' | 'vozilo' | 'pregled';

export type DocumentKind =
  | 'vloga'
  | 'prometno_dovoljenje'
  | 'potrdilo_o_skodnem_dogajanju'
  | 'fotografija'
  | 'sporocilo'
  | 'priloga';

export type PhotoView = 'spredaj' | 'zadaj' | 'levo' | 'desno' | 'stevec';

/** Multipart part names of POST /api/v1/applications that carry files. */
export type Slot =
  | 'prometno_dovoljenje'
  | 'potrdilo_o_skodnem_dogajanju'
  | 'foto_spredaj'
  | 'foto_zadaj'
  | 'foto_levo'
  | 'foto_desno'
  | 'foto_stevec'
  | 'priloga';

export interface Vehicle {
  make: string;
  model: string;
  registration: string;
}

export interface AppDocument {
  id: string;
  /** 0 for the submission, n for the n-th supplement. */
  round: number;
  kind: DocumentKind;
  view?: PhotoView;
  fileName: string;
  sizeBytes: number;
  mediaType?: string;
}

export interface HistoryEntry {
  at: string;
  text: string;
  /** Client only: added by a live event, highlighted once. */
  fresh?: boolean;
}

export interface MissingDocument {
  slot: Slot;
  label: string;
  reason: string;
}

export interface SupplementRequest {
  round: number;
  maxRounds: number;
  deadline: string;
  message: string;
  missing: MissingDocument[];
}

/** Amounts are strings with two decimals, as in the Premium API. */
export interface Offer {
  number: string;
  mtpl: string;
  casco: string;
  total: string;
  validUntil: string;
  tariff: string;
  rulesVersion: string;
  considered: string[];
  justification: string;
}

export interface Policy {
  number: string;
  validFrom: string;
  validTo: string;
  fileName: string;
}

export interface Application {
  id: string;
  reference: string;
  createdAt: string;
  insuranceType: InsuranceType;
  deductible: Deductible | null;
  vehicle: Vehicle;
  status: Status;
  progress?: Progress;
  /** A technician reviewed (or is reviewing) the application. */
  reviewed: boolean;
  documents: AppDocument[];
  history: HistoryEntry[];
  supplement?: SupplementRequest;
  offer?: Offer;
  policy?: Policy;
  rejection?: { reason: string };
}

export type MessageKind = 'supplement' | 'offer' | 'policy' | 'rejection' | 'closed' | 'expired';

export interface Message {
  id: string;
  at: string;
  applicationId: string;
  kind: MessageKind;
  read: boolean;
  subject: string;
  body: string;
}

export interface Customer {
  sub: string;
  username: string;
  name: string;
  email: string;
}

/** Server to client events on /hubs/customer (actions.md, section 5). */
export interface HubEvents {
  ApplicationUpdated: {
    applicationId: string;
    status: Status;
    progress: Progress;
    text: string;
    vehicle?: Vehicle;
    occurredAt: string;
  };
  SupplementRequested: { applicationId: string; request: SupplementRequest; occurredAt: string };
  OfferReady: { applicationId: string; offer: Offer; occurredAt: string };
  PolicyIssued: { applicationId: string; policy: Policy; occurredAt: string };
  ApplicationRejected: { applicationId: string; reason: string; occurredAt: string };
  ApplicationClosed: { applicationId: string; occurredAt: string };
  OfferExpired: { applicationId: string; occurredAt: string };
  MessageReceived: Message;
}

export type HubEventName = keyof HubEvents;

/** A new application: the customer's text (part `vloga`) and files by slot. */
export interface Submission {
  idempotencyKey: string;
  insuranceType: InsuranceType;
  deductible: Deductible | null;
  text: string;
  files: Partial<Record<Slot, File>>;
}

/** A supplement: files for the requested slots and/or a message (part `sporocilo`). */
export interface SupplementSubmission {
  idempotencyKey: string;
  files: Partial<Record<Slot, File>>;
  message: string;
}
