import { TestBed } from '@angular/core/testing';
import { ApplicationsApi, MessagesApi, OffersApi } from '../api/apis';
import { Application, Message } from '../models';
import { SEED_APPLICATIONS, SEED_MESSAGES } from '../sim/seed';
import { ApplicationStore } from './application.store';
import { applyEvent } from './events';

const OCTAVIA = SEED_APPLICATIONS[0].id; // PONUDBA
const CLIO = SEED_APPLICATIONS[1].id; // CAKA_DOPOLNITEV
const GOLF = SEED_APPLICATIONS[2].id; // V_OBRAVNAVI, pregled
const at = '2026-12-14T10:00:00Z';
const find = (list: Application[], id: string) => list.find((a) => a.id === id)!;

describe('applyEvent', () => {
  const apps = structuredClone(SEED_APPLICATIONS);

  it('ApplicationUpdated sets status, progress, vehicle and history', () => {
    const list = applyEvent(apps, 'ApplicationUpdated', {
      applicationId: GOLF,
      status: 'V_OBRAVNAVI',
      progress: 'registri',
      text: 'Vozilo in zavarovalna zgodovina preverjena',
      vehicle: { make: 'VW', model: 'Golf', registration: 'KR 27-JKL' },
      occurredAt: at,
    });
    const golf = find(list, GOLF);
    expect(golf.progress).toBe('registri');
    expect(golf.vehicle.make).toBe('VW');
    expect(golf.history.at(-1)).toEqual({ at, text: 'Vozilo in zavarovalna zgodovina preverjena', fresh: true });
    expect(find(list, OCTAVIA)).toBe(find(apps, OCTAVIA));
  });

  it('SupplementRequested waits for the customer', () => {
    const request = { round: 1, maxRounds: 3, deadline: at, message: 'm', missing: [] };
    const golf = find(applyEvent(apps, 'SupplementRequested', { applicationId: GOLF, request, occurredAt: at }), GOLF);
    expect(golf.status).toBe('CAKA_DOPOLNITEV');
    expect(golf.supplement).toEqual(request);
  });

  it('OfferReady replaces the supplement with the offer', () => {
    const offer = { ...SEED_APPLICATIONS[0].offer! };
    const clio = find(applyEvent(apps, 'OfferReady', { applicationId: CLIO, offer, occurredAt: at }), CLIO);
    expect(clio.status).toBe('PONUDBA');
    expect(clio.offer).toEqual(offer);
    expect(clio.supplement).toBeUndefined();
  });

  it('final events end the application', () => {
    const policy = { number: 'POL-1', validFrom: '2026-12-15', validTo: '2027-12-14', fileName: 'p.pdf' };
    expect(find(applyEvent(apps, 'PolicyIssued', { applicationId: OCTAVIA, policy, occurredAt: at }), OCTAVIA).status).toBe('SKLENJENO');
    expect(find(applyEvent(apps, 'ApplicationRejected', { applicationId: GOLF, reason: 'r', occurredAt: at }), GOLF).rejection).toEqual({ reason: 'r' });
    expect(find(applyEvent(apps, 'ApplicationClosed', { applicationId: CLIO, occurredAt: at }), CLIO).status).toBe('ZAPRTA');
    expect(find(applyEvent(apps, 'OfferExpired', { applicationId: OCTAVIA, occurredAt: at }), OCTAVIA).status).toBe('POTEKLA');
  });

  it('applies an event once, even if a REST answer already contained it', () => {
    const offered = applyEvent(apps, 'OfferExpired', { applicationId: OCTAVIA, occurredAt: '2026-12-14T09:00:00Z' });
    // the same moment as the database and the event write it
    const again = applyEvent(offered, 'OfferExpired', { applicationId: OCTAVIA, occurredAt: '2026-12-14T09:00:00.000+00:00' });
    expect(find(again, OCTAVIA)).toBe(find(offered, OCTAVIA));
  });

  it('ignores events of unknown applications', () => {
    expect(applyEvent(apps, 'OfferExpired', { applicationId: 'other', occurredAt: at })).toEqual(apps);
  });
});

describe('ApplicationStore', () => {
  let resolveList: ((a: Application[]) => void) | undefined;
  let store: ApplicationStore;
  const applications = {
    list: vi.fn(() => (resolveList ? new Promise<Application[]>((r) => (resolveList = r)) : Promise.resolve(structuredClone(SEED_APPLICATIONS)))),
  };
  const get = vi.fn(async (id: string) => structuredClone(SEED_APPLICATIONS.find((a) => a.id === id)));
  const accept = vi.fn(async () => undefined);
  const messages = { list: vi.fn(async () => structuredClone(SEED_MESSAGES) as Message[]), markRead: vi.fn(async () => undefined), markUnread: vi.fn(async () => undefined) };

  beforeEach(() => {
    resolveList = undefined;
    vi.clearAllMocks();
    TestBed.configureTestingModule({
      providers: [
        { provide: ApplicationsApi, useValue: { ...applications, get } },
        { provide: MessagesApi, useValue: messages },
        { provide: OffersApi, useValue: { accept } },
      ],
    });
    store = TestBed.inject(ApplicationStore);
  });

  it('groups applications for the overview', async () => {
    await store.reload();
    expect(store.todo().map((a) => a.status)).toEqual(['CAKA_DOPOLNITEV', 'PONUDBA']);
    expect(store.insured().map((a) => a.vehicle.model)).toEqual(['Yaris']);
    expect(store.ongoing().map((a) => a.vehicle.model)).toEqual(['Golf']);
    expect(store.closed().map((a) => a.vehicle.model)).toEqual(['Corsa']);
    expect(store.unreadCount()).toBe(2);
  });

  it('marks messages read and unread', async () => {
    await store.reload();
    await store.setRead('m1', true);
    expect(store.unreadCount()).toBe(1);
    expect(messages.markRead).toHaveBeenCalledWith('m1');
    await store.setRead('m3', false);
    expect(store.unreadCount()).toBe(2);
  });

  it('adds a live message once', async () => {
    await store.reload();
    const m: Message = { id: 'm9', at, applicationId: CLIO, kind: 'offer', read: false, subject: 's', body: 'b' };
    store.apply('MessageReceived', m);
    store.apply('MessageReceived', m);
    expect(store.messages().length).toBe(SEED_MESSAGES.length + 1);
  });

  it('accepting an offer waits for the policy', async () => {
    await store.reload();
    await store.acceptOffer(OCTAVIA);
    expect(store.application(OCTAVIA)?.status).toBe('SPREJETA');
  });

  it('a reload that overlaps a live event reads again instead of overwriting it', async () => {
    resolveList = () => undefined;
    const reloading = store.reload();
    store.apply('OfferExpired', { applicationId: OCTAVIA, occurredAt: at });
    const stale = structuredClone(SEED_APPLICATIONS);
    resolveList(stale); // first answer is older than the event
    resolveList = undefined;
    await reloading;
    expect(applications.list).toHaveBeenCalledTimes(2);
  });

  it('reports a failed load and recovers', async () => {
    applications.list.mockRejectedValueOnce(new Error('503'));
    await store.reload();
    expect([store.failed(), store.loaded()]).toEqual([true, false]);
    await store.reload();
    expect([store.failed(), store.loaded()]).toEqual([false, true]);
  });

  it('drops an answer that comes after sign-out', async () => {
    resolveList = () => undefined;
    const reloading = store.reload();
    store.clear();
    resolveList(structuredClone(SEED_APPLICATIONS));
    await reloading;
    expect(store.applications()).toEqual([]);
    expect(store.loaded()).toBe(false);
  });

  it('reads an application it does not know when an event names it', async () => {
    store.apply('OfferExpired', { applicationId: OCTAVIA, occurredAt: at });
    await vi.waitFor(() => expect(store.application(OCTAVIA)).toBeDefined());
    expect(get).toHaveBeenCalledWith(OCTAVIA);
  });

  it('a refused acceptance reads the real state again', async () => {
    await store.reload();
    accept.mockRejectedValueOnce(new Error('409'));
    await expect(store.acceptOffer(OCTAVIA)).rejects.toThrow('409');
    expect(store.application(OCTAVIA)?.status).toBe('PONUDBA');
    expect(applications.list).toHaveBeenCalledTimes(2);
  });

  it('a message that could not be marked read stays unread', async () => {
    await store.reload();
    messages.markRead.mockRejectedValueOnce(new Error('503'));
    await store.setRead('m1', true);
    expect(store.unreadCount()).toBe(2);
  });
});
