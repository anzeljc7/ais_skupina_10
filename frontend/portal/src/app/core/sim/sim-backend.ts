// Backend in the browser for work on the portal without the services (environment.simulator). It keeps each
// customer's applications and messages in localStorage (files in IndexedDB), runs a scripted version of the
// underwriting process after a submission, and pushes the same events the real backend sends over SignalR.
// Nothing here decides anything for real: amounts and texts are fictional.
import { Injectable, inject } from '@angular/core';
import { AuthService } from '../auth/auth.service';
import { isCasco, progressOrder, vehicleName } from '../application';
import { fileStore, uuid } from '../file-store';
import { date, money } from '../format';
import { PHOTOS, PROGRESS_EVENT, isPhoto, slotLabel } from '../labels';
import {
  AppDocument,
  Application,
  Message,
  MessageKind,
  MissingDocument,
  Offer,
  Policy,
  Progress,
  Slot,
  Submission,
  SupplementSubmission,
  Vehicle,
} from '../models';
import { SEED_APPLICATIONS, SEED_MESSAGES } from './seed';
import { SimHub } from './sim-hub';

interface SimDb {
  applications: Application[];
  messages: Message[];
  /** Idempotency-Key -> application id (submissions and supplements). */
  idempotency: Record<string, string>;
  /** The customer's own text per application, used to "extract" the vehicle. */
  texts: Record<string, string>;
}

export class SimError extends Error {
  constructor(
    readonly status: number,
    readonly title: string,
  ) {
    super(title);
  }
}

const sleep = (ms: number) => new Promise<void>((r) => setTimeout(r, ms));
const now = () => new Date().toISOString();
const isoDate = (d: Date) => d.toISOString().slice(0, 10);
const addDays = (days: number) => new Date(Date.now() + days * 86400000);
const clone = <T>(v: T): T => structuredClone(v);
const cents = (v: string) => Math.round(Number(v) * 100);
const amount = (c: number) => (c / 100).toFixed(2);

/** "1 dokument", "2 dokumenta", "3 dokumenti", "5 dokumentov" */
export const documentCount = (n: number): string =>
  `${n} ${n % 100 === 1 ? 'dokument' : n % 100 === 2 ? 'dokumenta' : n % 100 === 3 || n % 100 === 4 ? 'dokumenti' : 'dokumentov'}`;

const MAKES = ['Škoda', 'Renault', 'Volkswagen', 'Toyota', 'Opel', 'Fiat', 'Peugeot', 'Citroën', 'Ford', 'Audi', 'BMW', 'Mercedes', 'Hyundai', 'Kia', 'Dacia', 'Mazda', 'Nissan', 'Seat', 'Suzuki', 'Volvo'];
const DEMO_VEHICLE: Vehicle = { make: 'Škoda', model: 'Fabia', registration: 'LJ 77-DEM' };

/** "Extraction" for the demo: make, model and plate from the customer's text, otherwise a sample vehicle. */
export const vehicleFromText = (text: string): Vehicle => {
  const plate = /\b([A-ZČŠŽ]{2})[ -]?(\d{2})-([A-Z0-9]{2,3})\b/i.exec(text);
  const lower = text.toLocaleLowerCase('sl-SI');
  const make = MAKES.find((m) => lower.includes(m.toLocaleLowerCase('sl-SI').slice(0, 4)));
  const model = make ? new RegExp(make.slice(0, 4) + '\\S*\\s+([\\p{L}\\d-]+)', 'iu').exec(text)?.[1] : undefined;
  if (!make && !plate) return { ...DEMO_VEHICLE };
  return {
    make: make ?? DEMO_VEHICLE.make,
    model: model ? model[0].toUpperCase() + model.slice(1) : '',
    registration: plate ? `${plate[1].toUpperCase()} ${plate[2]}-${plate[3].toUpperCase()}` : DEMO_VEHICLE.registration,
  };
};

const CASCO_BY_DEDUCTIBLE: Record<number, string> = { 0: '652.30', 1: '598.10', 2: '561.40' };

@Injectable({ providedIn: 'root' })
export class SimBackend {
  private readonly auth = inject(AuthService);
  readonly hub = inject(SimHub);

  /** Pause between process steps and before answers; tests set them to 0. */
  stepMs = 1400;
  latencyMs = 250;

  /** Running scripted process per application; a newer run or a manual event cancels the older one. */
  private readonly runs = new Map<string, symbol>();
  private resumed = false;

  // ---------- storage ----------------------------------------------------------------------------------------
  private get storageKey(): string {
    const user = this.auth.user();
    if (!user) throw new SimError(401, 'Not signed in');
    return `ais10.sim.${user.sub}`;
  }

  private load(): SimDb {
    const raw = localStorage.getItem(this.storageKey);
    if (raw) return JSON.parse(raw) as SimDb;
    const seeded = this.auth.user()?.username === 'stranka1';
    const db: SimDb = {
      applications: seeded ? clone(SEED_APPLICATIONS) : [],
      messages: seeded ? clone(SEED_MESSAGES) : [],
      idempotency: {},
      texts: {},
    };
    this.save(db);
    return db;
  }

  private save(db: SimDb): void {
    localStorage.setItem(this.storageKey, JSON.stringify(db));
  }

  private mutate<T>(fn: (db: SimDb) => T): T {
    const db = this.load();
    const result = fn(db);
    this.save(db);
    return result;
  }

  private find(db: SimDb, id: string): Application {
    const a = db.applications.find((x) => x.id === id);
    if (!a) throw new SimError(404, 'Application not found');
    return a;
  }

  private log(method: string, path: string, body?: unknown): void {
    console.info(`[api] ${method} ${path}`, body ?? '');
  }

  private delay(): Promise<void> {
    return this.latencyMs ? sleep(this.latencyMs) : Promise.resolve();
  }

  /** Demo: forgets the customer's data; the next read seeds it again. */
  reset(): void {
    this.runs.clear();
    localStorage.removeItem(this.storageKey);
  }

  // ---------- applications -----------------------------------------------------------------------------------
  async listApplications(): Promise<Application[]> {
    this.log('GET', '/api/v1/me/applications');
    await this.delay();
    const list = this.load().applications;
    if (!this.resumed) {
      this.resumed = true;
      this.resume(list);
    }
    return list;
  }

  async getApplication(id: string): Promise<Application | undefined> {
    this.log('GET', `/api/v1/me/applications/${id}`);
    await this.delay();
    return this.load().applications.find((a) => a.id === id);
  }

  async submit(s: Submission): Promise<Application> {
    const parts = ['vloga', ...Object.keys(s.files)];
    this.log('POST', '/api/v1/applications (multipart, Idempotency-Key, Bearer token)', {
      insuranceType: s.insuranceType,
      deductible: s.deductible,
      parts,
    });
    await this.delay();
    const existing = this.mutate((db) => db.idempotency[s.idempotencyKey]);
    if (existing) return this.find(this.load(), existing);

    const id = uuid();
    const documents = await this.storeDocuments(0, s.text, 'vloga', s.files);
    const application = this.mutate((db) => {
      const a: Application = {
        id,
        reference: `VL-2026-${String(160 + db.applications.length).padStart(4, '0')}`,
        createdAt: now(),
        insuranceType: s.insuranceType,
        deductible: s.insuranceType === 'AO' ? null : s.deductible,
        vehicle: { make: '', model: '', registration: '' },
        status: 'ODDANA',
        reviewed: false,
        documents,
        history: [{ at: now(), text: `Vloga oddana (${documentCount(documents.length)})` }],
      };
      db.applications.push(a);
      db.idempotency[s.idempotencyKey] = id;
      db.texts[id] = s.text;
      return a;
    });
    void this.runProcess(id, 'spis');
    return application;
  }

  async addSupplement(id: string, s: SupplementSubmission): Promise<Application> {
    this.log('POST', `/api/v1/applications/${id}/supplements (multipart, Idempotency-Key)`, {
      parts: [...Object.keys(s.files), ...(s.message.trim() ? ['sporocilo'] : [])],
    });
    await this.delay();
    const db = this.load();
    if (db.idempotency[s.idempotencyKey]) return this.find(db, id);
    const current = this.find(db, id);
    if (current.status !== 'CAKA_DOPOLNITEV' || !current.supplement) {
      throw new SimError(409, 'No supplement was requested');
    }
    const documents = await this.storeDocuments(current.supplement.round, s.message, 'sporocilo', s.files);
    const application = this.mutate((db) => {
      const a = this.find(db, id);
      a.documents.push(...documents);
      a.status = 'V_OBRAVNAVI';
      a.progress = 'spis';
      delete a.supplement;
      a.history.push({ at: now(), text: 'Dopolnitev poslana' });
      db.idempotency[s.idempotencyKey] = id;
      return a;
    });
    void this.runProcess(id, 'podatki');
    return application;
  }

  async documentContent(id: string, documentId: string): Promise<File | undefined> {
    this.log('GET', `/api/v1/applications/${id}/documents/${documentId}/content`);
    await this.delay();
    const doc = this.load().applications.find((a) => a.id === id)?.documents.find((d) => d.id === documentId);
    if (!doc) return undefined;
    return (
      (await fileStore.get(`sim:${documentId}`)) ??
      new File([`Vzorčni dokument ${doc.fileName}: v simulatorju vsebina ni shranjena.`], doc.fileName + '.txt', {
        type: 'text/plain',
      })
    );
  }

  private async storeDocuments(
    round: number,
    text: string,
    textSlot: 'vloga' | 'sporocilo',
    files: Partial<Record<Slot, File>>,
  ): Promise<AppDocument[]> {
    const documents: AppDocument[] = [];
    const add = async (kind: AppDocument['kind'], view: AppDocument['view'], file: File) => {
      const doc: AppDocument = { id: uuid(), round, kind, view, fileName: file.name, sizeBytes: file.size, mediaType: file.type };
      await fileStore.set(`sim:${doc.id}`, file);
      documents.push(doc);
    };
    if (text.trim()) await add(textSlot, undefined, new File([text], `${textSlot}.txt`, { type: 'text/plain' }));
    for (const [slot, file] of Object.entries(files) as [Slot, File][]) {
      if (isPhoto(slot)) await add('fotografija', slot.slice(5) as AppDocument['view'], file);
      else await add(slot as AppDocument['kind'], undefined, file);
    }
    return documents;
  }

  // ---------- offers and policies ----------------------------------------------------------------------------
  async acceptOffer(id: string, offerNumber: string): Promise<void> {
    this.log('POST', `/api/v1/me/applications/${id}/offer/acceptance`, { offerNumber, termsAccepted: true });
    await this.delay();
    this.mutate((db) => {
      const a = this.find(db, id);
      if (a.status !== 'PONUDBA' || a.offer?.number !== offerNumber) throw new SimError(409, 'Offer is not open');
      a.status = 'SPREJETA';
      a.history.push({ at: now(), text: 'Ponudba sprejeta' });
    });
    void this.later(id, 2500, () => this.policy(id));
  }

  async offerDocument(id: string): Promise<File> {
    this.log('GET', `/api/v1/me/applications/${id}/offer/document`);
    await this.delay();
    const a = this.find(this.load(), id);
    const o = a.offer;
    if (!o) throw new SimError(404, 'No offer');
    const lines = [
      `Zavarovalnica AIS – ponudba ${o.number}`,
      '',
      `Vozilo: ${vehicleName(a)} ${a.vehicle.registration}`,
      `Obvezno zavarovanje (AO): ${money(o.mtpl)}`,
      ...(Number(o.casco) > 0 ? [`Kasko (franšiza ${a.deductible} %): ${money(o.casco)}`] : []),
      `Letna premija: ${money(o.total)}`,
      `Ponudba velja do ${date(o.validUntil)}.`,
      '',
      o.justification,
      `Tarifa ${o.tariff}, pravila ${o.rulesVersion}.`,
      '',
      'Simulirana ponudba (študijski prototip); v aplikaciji bo to PDF storitve Offers.',
    ];
    return new File([lines.join('\n')], `ponudba-${o.number}.txt`, { type: 'text/plain' });
  }

  async policyDocument(id: string): Promise<File> {
    this.log('GET', `/api/v1/me/applications/${id}/policy/document`);
    await this.delay();
    const a = this.find(this.load(), id);
    const p = a.policy;
    if (!p || !a.offer) throw new SimError(404, 'No policy');
    const lines = [
      `Zavarovalnica AIS – polica ${p.number}`,
      '',
      `Vozilo: ${vehicleName(a)} ${a.vehicle.registration}`,
      `Zavarovanje velja od ${date(p.validFrom)} do ${date(p.validTo)}.`,
      `Letna premija: ${money(a.offer.total)}`,
      '',
      'Simulirana polica (študijski prototip); v aplikaciji bo to PDF storitve Policies.',
    ];
    return new File([lines.join('\n')], p.fileName.replace(/\.pdf$/, '.txt'), { type: 'text/plain' });
  }

  // ---------- messages ---------------------------------------------------------------------------------------
  async listMessages(): Promise<Message[]> {
    this.log('GET', '/api/v1/me/messages');
    await this.delay();
    return this.load().messages;
  }

  async setRead(id: string, read: boolean): Promise<void> {
    this.log(read ? 'POST' : 'DELETE', `/api/v1/me/messages/${id}/read`);
    this.mutate((db) => {
      const m = db.messages.find((x) => x.id === id);
      if (m) m.read = read;
    });
  }

  // ---------- the scripted process ---------------------------------------------------------------------------
  /** Continues processes that were running when the page was closed. */
  private resume(list: Application[]): void {
    for (const a of list) {
      if ((a.status === 'ODDANA' || a.status === 'V_OBRAVNAVI') && a.progress !== 'pregled') {
        const order = progressOrder(a);
        const next = a.progress ? order[order.indexOf(a.progress) + 1] : 'spis';
        void this.runProcess(a.id, next ?? 'ponudba');
      } else if (a.status === 'SPREJETA') {
        void this.later(a.id, this.stepMs, () => this.policy(a.id));
      }
    }
  }

  /** Steps of the process from `from`; after reading the documents it asks for what is missing, else makes an offer. */
  async runProcess(id: string, from: Progress | 'ponudba'): Promise<void> {
    const run = Symbol(id);
    this.runs.set(id, run);
    const a = this.find(this.load(), id);
    const order = progressOrder(a);
    const steps = from === 'ponudba' ? [] : order.slice(Math.max(0, order.indexOf(from)));
    for (const step of steps) {
      await sleep(this.stepMs);
      if (!this.active(id, run)) return;
      this.progress(id, step);
      if (step === 'podatki') {
        const missing = this.missingDocuments(this.find(this.load(), id));
        if (missing.length) {
          await sleep(this.stepMs / 2);
          if (this.active(id, run)) this.requestSupplement(id, missing);
          return;
        }
      }
    }
    await sleep(this.stepMs);
    if (this.active(id, run)) this.offer(id);
  }

  private active(id: string, run: symbol): boolean {
    if (this.runs.get(id) !== run || !this.auth.user()) return false;
    const a = this.load().applications.find((x) => x.id === id);
    return !!a && (a.status === 'ODDANA' || a.status === 'V_OBRAVNAVI') && a.progress !== 'pregled';
  }

  private async later(id: string, ms: number, action: () => void): Promise<void> {
    const run = Symbol(id);
    this.runs.set(id, run);
    await sleep(ms);
    if (this.runs.get(id) === run && this.auth.user()) action();
  }

  /** What the "agents" would ask for: the claims history certificate and, for casco, the 5 photos. */
  missingDocuments(a: Application): MissingDocument[] {
    const lastRound = Math.max(...a.documents.map((d) => d.round));
    const answeredWithMessage = lastRound > 0 && a.documents.some((d) => d.round === lastRound && d.kind === 'sporocilo');
    if (answeredWithMessage || lastRound >= 3) return [];
    const missing: MissingDocument[] = [];
    if (!a.documents.some((d) => d.kind === 'potrdilo_o_skodnem_dogajanju')) {
      missing.push({ slot: 'potrdilo_o_skodnem_dogajanju', label: slotLabel('potrdilo_o_skodnem_dogajanju'), reason: 'ni priloženo' });
    }
    if (isCasco(a)) {
      for (const p of PHOTOS) {
        if (!a.documents.some((d) => d.kind === 'fotografija' && d.view === p.slot.slice(5))) {
          missing.push({ slot: p.slot, label: slotLabel(p.slot), reason: 'ni priložena' });
        }
      }
    }
    return missing;
  }

  // ---------- server events (also raised by the demo panel) --------------------------------------------------
  progress(id: string, step: Progress): void {
    const { a, vehicle } = this.mutate((db) => {
      const a = this.find(db, id);
      a.status = 'V_OBRAVNAVI';
      a.progress = step;
      if (step === 'pregled') a.reviewed = true;
      const vehicle = step === 'podatki' && !a.vehicle.make ? vehicleFromText(db.texts[id] ?? '') : undefined;
      if (vehicle) a.vehicle = vehicle;
      a.history.push({ at: now(), text: PROGRESS_EVENT[step] });
      return { a, vehicle };
    });
    if (step === 'pregled') this.runs.delete(id);
    this.hub.emit('ApplicationUpdated', {
      applicationId: id,
      status: a.status,
      progress: step,
      text: PROGRESS_EVENT[step],
      vehicle,
      occurredAt: now(),
    });
  }

  requestSupplement(id: string, missing?: MissingDocument[]): void {
    this.runs.delete(id);
    const a = this.mutate((db) => {
      const a = this.find(db, id);
      const items = missing?.length
        ? missing
        : isCasco(a)
          ? [{ slot: 'foto_zadaj' as Slot, label: slotLabel('foto_zadaj'), reason: 'pretemna' }]
          : [{ slot: 'potrdilo_o_skodnem_dogajanju' as Slot, label: slotLabel('potrdilo_o_skodnem_dogajanju'), reason: 'ni priloženo' }];
      const photosOnly = items.every((m) => isPhoto(m.slot));
      a.status = 'CAKA_DOPOLNITEV';
      a.supplement = {
        round: Math.max(...a.documents.map((d) => d.round)) + 1,
        maxRounds: 3,
        deadline: addDays(7).toISOString(),
        message: items.some((m) => m.reason === 'pretemna')
          ? 'Fotografija zadnjega dela vozila je pretemna, zato na njej ne vidimo stanja vozila. Prosimo, pošljite novo fotografijo pri dnevni svetlobi.'
          : photosOnly
            ? 'Za kasko potrebujemo fotografije vozila z vseh strani in fotografijo števca kilometrov.'
            : 'Za izračun premije potrebujemo še potrdilo o škodnem dogajanju vaše dosedanje zavarovalnice. Brez njega bi veljal začetni premijski razred 14.',
        missing: items,
      };
      a.history.push({ at: now(), text: 'Prosili smo vas za dopolnitev' });
      return a;
    });
    const request = a.supplement!;
    this.hub.emit('SupplementRequested', { applicationId: id, request, occurredAt: now() });
    const what = request.missing.length === 1 ? request.missing[0].label.toLowerCase() : 'nekaj dokumentov';
    this.message(a, 'supplement', `Za ${vehicleName(a)} potrebujemo še ${what}`, `${request.message} Dopolnitev oddajte v portalu do ${date(request.deadline)}.`);
  }

  offer(id: string): void {
    this.runs.delete(id);
    const a = this.mutate((db) => {
      const a = this.find(db, id);
      const casco = isCasco(a);
      const noCertificate = !a.documents.some((d) => d.kind === 'potrdilo_o_skodnem_dogajanju');
      const mtpl = noCertificate ? '389.70' : '247.50';
      const cascoAmount = casco ? CASCO_BY_DEDUCTIBLE[a.deductible ?? 1] : '0.00';
      const offer: Offer = {
        number: a.reference.replace('VL', 'PON'),
        mtpl,
        casco: cascoAmount,
        total: amount(cents(mtpl) + cents(cascoAmount)),
        validUntil: isoDate(addDays(30)),
        tariff: 'tarifa-v1',
        rulesVersion: 'pravila-v1',
        considered: [
          noCertificate ? 'začetni premijski razred 14 (brez potrdila o škodnem dogajanju)' : 'premijski razred iz evidence škodnega dogajanja',
          'moč motorja iz registra vozil',
          ...(casco ? ['vrednost vozila po katalogu', `franšiza ${a.deductible} %`] : []),
        ],
        justification:
          (noCertificate
            ? 'Ker potrdila o škodnem dogajanju nismo prejeli, cena AO upošteva začetni premijski razred in moč motorja.'
            : 'Cena AO upošteva vaš premijski razred iz evidence škodnega dogajanja in moč motorja.') +
          (casco ? ' Kasko je izračunan za vrednost vozila po katalogu glede na starost, prevožene kilometre in stanje na fotografijah.' : ''),
      };
      a.status = 'PONUDBA';
      a.offer = offer;
      delete a.supplement;
      a.history.push({ at: now(), text: 'Ponudba pripravljena' });
      return a;
    });
    const offer = a.offer!;
    this.hub.emit('OfferReady', { applicationId: id, offer, occurredAt: now() });
    this.message(a, 'offer', `Ponudba za ${vehicleName(a)} je pripravljena`, `Pripravili smo ponudbo: ${money(offer.total)} na leto. Velja do ${date(offer.validUntil)}.`);
  }

  policy(id: string): void {
    this.runs.delete(id);
    const a = this.mutate((db) => {
      const a = this.find(db, id);
      const number = a.reference.replace('VL', 'POL');
      const policy: Policy = {
        number,
        validFrom: isoDate(addDays(1)),
        validTo: isoDate(addDays(365)),
        fileName: `polica-${number}.pdf`,
      };
      a.status = 'SKLENJENO';
      a.policy = policy;
      a.history.push({ at: now(), text: 'Polica izdana' });
      return a;
    });
    const policy = a.policy!;
    this.hub.emit('PolicyIssued', { applicationId: id, policy, occurredAt: now() });
    this.message(a, 'policy', `Polica za ${vehicleName(a)} je pripravljena`, `Zavarovanje velja od ${date(policy.validFrom)} do ${date(policy.validTo)}. Polico lahko prenesete v portalu.`);
  }

  reject(id: string): void {
    this.runs.delete(id);
    const reason =
      'Podatki o vozilu v vlogi se ne ujemajo z registrom vozil, zato vloge ne moremo obravnavati. Preverite podatke na prometnem dovoljenju in oddajte novo vlogo.';
    const a = this.mutate((db) => {
      const a = this.find(db, id);
      a.status = 'ZAVRNJENA';
      a.rejection = { reason };
      delete a.supplement;
      a.history.push({ at: now(), text: 'Vloga zavrnjena' });
      return a;
    });
    this.hub.emit('ApplicationRejected', { applicationId: id, reason, occurredAt: now() });
    this.message(a, 'rejection', `Vloge za ${vehicleName(a)} ne moremo obravnavati`, reason);
  }

  close(id: string): void {
    this.runs.delete(id);
    const a = this.mutate((db) => {
      const a = this.find(db, id);
      a.status = 'ZAPRTA';
      delete a.supplement;
      a.history.push({ at: now(), text: 'Vloga zaprta, ker dopolnitve nismo prejeli v roku' });
      return a;
    });
    this.hub.emit('ApplicationClosed', { applicationId: id, occurredAt: now() });
    this.message(a, 'closed', `Vloga za ${vehicleName(a)} je zaprta`, 'Dopolnitve v roku nismo prejeli, zato smo vlogo zaprli. Novo vlogo lahko oddate kadar koli.');
  }

  expire(id: string): void {
    this.runs.delete(id);
    const a = this.mutate((db) => {
      const a = this.find(db, id);
      a.status = 'POTEKLA';
      a.history.push({ at: now(), text: 'Ponudba je potekla' });
      return a;
    });
    this.hub.emit('OfferExpired', { applicationId: id, occurredAt: now() });
    this.message(a, 'expired', `Ponudba za ${vehicleName(a)} je potekla`, 'Ponudbe niste sprejeli v 30 dneh, zato je potekla. Za novo ponudbo oddajte novo vlogo.');
  }

  private message(a: Application, kind: MessageKind, subject: string, body: string): void {
    const m: Message = { id: uuid(), at: now(), applicationId: a.id, kind, read: false, subject, body };
    this.mutate((db) => db.messages.push(m));
    this.hub.emit('MessageReceived', m);
  }
}
