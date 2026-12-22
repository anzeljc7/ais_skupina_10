import { Injectable, computed, inject, signal } from '@angular/core';
import { ApplicationsApi, MessagesApi, OffersApi } from '../api/apis';
import { Application, HubEventName, HubEvents, Message, Status, Submission, SupplementSubmission } from '../models';
import { applyEvent } from './events';

const newestFirst = (x: Application, y: Application) => y.createdAt.localeCompare(x.createdAt);

/** The signed-in customer's applications and messages; changed by REST answers and live events. */
@Injectable({ providedIn: 'root' })
export class ApplicationStore {
  private readonly applicationsApi = inject(ApplicationsApi);
  private readonly offersApi = inject(OffersApi);
  private readonly messagesApi = inject(MessagesApi);

  readonly applications = signal<Application[]>([]);
  readonly messages = signal<Message[]>([]);
  readonly loaded = signal(false);
  /** The last reload failed; what is shown may be missing or old. */
  readonly failed = signal(false);

  private readonly by = (statuses: Status[]) =>
    computed(() => this.applications().filter((a) => statuses.includes(a.status)).sort(newestFirst));

  /** "Čaka na vas": supplements first, then offers. */
  readonly todo = computed(() => [...this.supplements(), ...this.offers()]);
  private readonly supplements = this.by(['CAKA_DOPOLNITEV']);
  private readonly offers = this.by(['PONUDBA']);
  readonly insured = this.by(['SKLENJENO']);
  readonly ongoing = this.by(['ODDANA', 'V_OBRAVNAVI', 'SPREJETA']);
  readonly closed = this.by(['ZAVRNJENA', 'ZAPRTA', 'POTEKLA']);

  readonly sortedMessages = computed(() => [...this.messages()].sort((x, y) => y.at.localeCompare(x.at)));
  readonly unreadCount = computed(() => this.messages().filter((m) => !m.read).length);

  application(id: string): Application | undefined {
    return this.applications().find((a) => a.id === id);
  }

  /** Counts local changes; a reload that overlapped one reads again, so it never overwrites newer data. */
  private changes = 0;
  /** Changes on sign-out, so an answer that comes later is not shown to the next customer. */
  private session = 0;

  /** Reads everything again; a failure is reported in `failed`, not thrown. */
  async reload(): Promise<void> {
    const { changes, session } = this;
    try {
      const [applications, messages] = await Promise.all([this.applicationsApi.list(), this.messagesApi.list()]);
      if (this.session !== session) return;
      if (this.changes !== changes) return this.reload();
      this.applications.set(applications);
      this.messages.set(messages);
      this.loaded.set(true);
      this.failed.set(false);
    } catch {
      if (this.session === session) this.failed.set(true);
    }
  }

  /** Reads one application again, for what an event does not carry. */
  private async refresh(id: string): Promise<void> {
    const { changes, session } = this;
    const a = await this.applicationsApi.get(id).catch(() => undefined);
    if (!a || this.session !== session) return;
    if (this.changes !== changes) return this.refresh(id);
    this.upsert(a);
  }

  clear(): void {
    this.session++;
    this.failed.set(false);
    this.applications.set([]);
    this.messages.set([]);
    this.loaded.set(false);
  }

  // ---------- live events ----------
  apply<K extends HubEventName>(name: K, event: HubEvents[K]): void {
    this.changes++;
    if (name === 'MessageReceived') {
      const m = event as Message;
      this.messages.update((list) => (list.some((x) => x.id === m.id) ? list : [m, ...list]));
      return;
    }
    this.applications.update((list) =>
      applyEvent(list, name as Exclude<HubEventName, 'MessageReceived'>, event as never),
    );
    // an application from another tab, or an offer for a vehicle not named yet (OfferReady does not carry it)
    const { applicationId } = event as { applicationId: string };
    const a = this.application(applicationId);
    if (!a || (name === 'OfferReady' && !a.vehicle.make)) void this.refresh(applicationId);
  }

  // ---------- customer actions ----------
  async submit(submission: Submission): Promise<Application> {
    const created = await this.applicationsApi.submit(submission);
    this.upsert(created);
    return created;
  }

  async sendSupplement(id: string, supplement: SupplementSubmission): Promise<Application> {
    const updated = await this.orReload(this.applicationsApi.addSupplement(id, supplement));
    this.upsert(updated);
    return updated;
  }

  async acceptOffer(id: string): Promise<void> {
    const a = this.application(id);
    if (!a?.offer) return;
    await this.orReload(this.offersApi.accept(id, a.offer.number));
    this.changes++;
    this.applications.update((list) =>
      list.map((x) =>
        x.id === id && x.status === 'PONUDBA' // the policy may be faster than this answer
          ? { ...x, status: 'SPREJETA', history: [...x.history, { at: new Date().toISOString(), text: 'Ponudba sprejeta', fresh: true }] }
          : x,
      ),
    );
  }

  async setRead(id: string, read: boolean): Promise<void> {
    const m = this.messages().find((x) => x.id === id);
    if (!m || m.read === read) return;
    this.changes++;
    this.messages.update((list) => list.map((x) => (x.id === id ? { ...x, read } : x)));
    try {
      await (read ? this.messagesApi.markRead(id) : this.messagesApi.markUnread(id));
    } catch {
      this.changes++;
      this.messages.update((list) => list.map((x) => (x.id === id ? { ...x, read: !read } : x)));
    }
  }

  /** A refused action often means the application moved on (deadline passed, offer expired): show its real state. */
  private async orReload<T>(action: Promise<T>): Promise<T> {
    try {
      return await action;
    } catch (e) {
      void this.reload();
      throw e;
    }
  }

  private upsert(a: Application): void {
    this.changes++;
    this.applications.update((list) =>
      list.some((x) => x.id === a.id) ? list.map((x) => (x.id === a.id ? a : x)) : [...list, a],
    );
  }
}
