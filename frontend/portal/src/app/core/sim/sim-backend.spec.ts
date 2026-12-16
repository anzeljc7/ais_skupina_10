import { TestBed } from '@angular/core/testing';
import { NEW_CUSTOMER, STRANKA1, provideFakeAuth } from '../../../testing/fake-auth';
import { HubEventName, Slot, Submission } from '../models';
import { SimBackend, documentCount, vehicleFromText } from './sim-backend';
import { SimHub } from './sim-hub';

const pdf = (name: string) => new File(['%PDF'], name, { type: 'application/pdf' });
const jpg = (name: string) => new File([new Uint8Array(20)], name, { type: 'image/jpeg' });
const PHOTOS: Slot[] = ['foto_spredaj', 'foto_zadaj', 'foto_levo', 'foto_desno', 'foto_stevec'];

const submission = (patch: Partial<Submission> = {}): Submission => ({
  idempotencyKey: crypto.randomUUID(),
  insuranceType: 'AO',
  deductible: null,
  text: 'Prosim za zavarovanje za mojo Toyoto Yaris, CE 12-ABC.',
  files: { prometno_dovoljenje: pdf('pd.pdf'), potrdilo_o_skodnem_dogajanju: pdf('potrdilo.pdf') },
  ...patch,
});

describe('SimBackend', () => {
  let sim: SimBackend;
  let events: string[];

  const setup = async (user = NEW_CUSTOMER) => {
    const { provider } = provideFakeAuth(user);
    TestBed.configureTestingModule({ providers: [provider] });
    sim = TestBed.inject(SimBackend);
    sim.stepMs = 100;
    sim.latencyMs = 0;
    const hub = TestBed.inject(SimHub);
    hub.connectMs = 0;
    events = [];
    const names: HubEventName[] = ['ApplicationUpdated', 'SupplementRequested', 'OfferReady', 'PolicyIssued', 'MessageReceived'];
    names.forEach((n) => hub.on(n, () => events.push(n)));
    const started = hub.start();
    await vi.advanceTimersByTimeAsync(1);
    await started;
  };

  const runProcess = () => vi.advanceTimersByTimeAsync(2000);

  beforeEach(() => {
    vi.useFakeTimers();
    localStorage.clear();
  });
  afterEach(() => vi.useRealTimers());

  it('seeds the sample data for stranka1 and nothing for a new customer', async () => {
    await setup(STRANKA1);
    expect((await sim.listApplications()).length).toBe(5);
    expect((await sim.listMessages()).length).toBe(4);
    TestBed.resetTestingModule();
    await setup(NEW_CUSTOMER);
    expect(await sim.listApplications()).toEqual([]);
  });

  it('a complete AO application gets an offer', async () => {
    await setup();
    const created = await sim.submit(submission());
    expect(created.status).toBe('ODDANA');
    expect(created.history[0].text).toBe('Vloga oddana (3 dokumenti)');
    await runProcess();
    const a = (await sim.getApplication(created.id))!;
    expect(a.status).toBe('PONUDBA');
    expect(a.vehicle).toEqual({ make: 'Toyota', model: 'Yaris', registration: 'CE 12-ABC' });
    expect(a.offer?.total).toBe('247.50');
    expect(events).toEqual(['ApplicationUpdated', 'ApplicationUpdated', 'ApplicationUpdated', 'OfferReady', 'MessageReceived']);
  });

  it('without the claims certificate it asks for a supplement, then makes an offer', async () => {
    await setup();
    const created = await sim.submit(submission({ files: { prometno_dovoljenje: pdf('pd.pdf') } }));
    await runProcess();
    let a = (await sim.getApplication(created.id))!;
    expect(a.status).toBe('CAKA_DOPOLNITEV');
    expect(a.supplement?.round).toBe(1);
    expect(a.supplement?.missing.map((m) => m.slot)).toEqual(['potrdilo_o_skodnem_dogajanju']);

    await sim.addSupplement(created.id, { idempotencyKey: 'k1', files: { potrdilo_o_skodnem_dogajanju: pdf('p.pdf') }, message: '' });
    await runProcess();
    a = (await sim.getApplication(created.id))!;
    expect(a.status).toBe('PONUDBA');
    expect(a.documents.filter((d) => d.round === 1).map((d) => d.kind)).toEqual(['potrdilo_o_skodnem_dogajanju']);
  });

  it('a message instead of the document is enough; the offer uses the starting premium class', async () => {
    await setup();
    const created = await sim.submit(submission({ files: { prometno_dovoljenje: pdf('pd.pdf') } }));
    await runProcess();
    await sim.addSupplement(created.id, { idempotencyKey: 'k2', files: {}, message: 'Vozilo zavarujem prvič.' });
    await runProcess();
    const a = (await sim.getApplication(created.id))!;
    expect(a.status).toBe('PONUDBA');
    expect(a.offer?.mtpl).toBe('389.70');
  });

  it('casco without photos asks for the missing photos', async () => {
    await setup();
    const created = await sim.submit(submission({ insuranceType: 'AO+KASKO', deductible: 1 }));
    await runProcess();
    const a = (await sim.getApplication(created.id))!;
    expect(a.supplement?.missing.map((m) => m.slot)).toEqual(PHOTOS);
  });

  it('casco with all photos: offer with the deductible and accepted offer gets a policy', async () => {
    await setup();
    const photos = Object.fromEntries(PHOTOS.map((s) => [s, jpg(`${s}.jpg`)]));
    const created = await sim.submit(submission({ insuranceType: 'AO+KASKO', deductible: 2, files: { ...submission().files, ...photos } }));
    await runProcess();
    let a = (await sim.getApplication(created.id))!;
    expect(a.offer?.total).toBe('808.90');
    await sim.acceptOffer(a.id, a.offer!.number);
    await vi.advanceTimersByTimeAsync(3000);
    a = (await sim.getApplication(created.id))!;
    expect(a.status).toBe('SKLENJENO');
    expect(a.policy?.number).toBe(a.reference.replace('VL', 'POL'));
  });

  it('the same Idempotency-Key returns the same application (V32)', async () => {
    await setup();
    const s = submission();
    const first = await sim.submit(s);
    const again = await sim.submit(s);
    expect(again.id).toBe(first.id);
    expect((await sim.listApplications()).length).toBe(1);
  });

  it('keeps uploaded documents for download', async () => {
    await setup();
    const created = await sim.submit(submission());
    const doc = created.documents.find((d) => d.kind === 'prometno_dovoljenje')!;
    const file = await sim.documentContent(created.id, doc.id);
    expect(file?.name).toBe('pd.pdf');
  });

  it('a dropped connection loses events, the stored state is still right', async () => {
    await setup();
    const created = await sim.submit(submission());
    void TestBed.inject(SimHub).simulateDrop(10_000);
    await runProcess();
    expect(events).toEqual([]);
    expect((await sim.getApplication(created.id))!.status).toBe('PONUDBA');
  });
});

describe('simulator helpers', () => {
  it('reads make, model and plate from the customer text', () => {
    expect(vehicleFromText('Zavarujte mi Renault Clio, LJ 11-TAA, prosim.')).toEqual({ make: 'Renault', model: 'Clio', registration: 'LJ 11-TAA' });
    expect(vehicleFromText('Prosim za ponudbo.').registration).toBe('LJ 77-DEM');
  });

  it('counts documents in Slovenian', () => {
    expect([1, 2, 3, 5].map(documentCount)).toEqual(['1 dokument', '2 dokumenta', '3 dokumenti', '5 dokumentov']);
  });
});
