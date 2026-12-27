import { HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { NEW_CUSTOMER, provideFakeAuth } from '../../../testing/fake-auth';
import { Customer } from '../models';
import { SEED_APPLICATIONS, SEED_MESSAGES } from '../sim/seed';
import { authInterceptor } from './auth.interceptor';
import { HttpApplicationsApi, HttpMessagesApi, HttpOffersApi, HttpPoliciesApi, fileNameOf } from './http-apis';

const URL = '/api/v1/me/applications';
const pdf = (name: string) => new File(['%PDF'], name, { type: 'application/pdf' });

describe('HTTP data services', () => {
  let backend: HttpTestingController;

  const setup = (user: Customer | null = NEW_CUSTOMER) => {
    TestBed.configureTestingModule({
      providers: [provideFakeAuth(user).provider, provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()],
    });
    backend = TestBed.inject(HttpTestingController);
  };

  /** The request leaves after the token is there (a promise). */
  const expectOne = async (method: string, url: string): Promise<TestRequest> => {
    await new Promise((r) => setTimeout(r));
    return backend.expectOne({ method, url });
  };

  afterEach(() => backend.verify());

  it('reads the applications with the customer token', async () => {
    setup();
    const result = TestBed.inject(HttpApplicationsApi).list();
    const request = await expectOne('GET', URL);
    expect(request.request.headers.get('Authorization')).toBe('Bearer token');
    request.flush({ items: SEED_APPLICATIONS });
    expect(await result).toEqual(SEED_APPLICATIONS);
  });

  it('sends no Authorization header without a token', async () => {
    setup(null);
    const result = TestBed.inject(HttpMessagesApi).list();
    const request = await expectOne('GET', '/api/v1/me/messages');
    expect(request.request.headers.has('Authorization')).toBe(false);
    request.flush({ items: SEED_MESSAGES });
    expect(await result).toEqual(SEED_MESSAGES);
  });

  it('submits the cover, the text and the files by slot with the Idempotency-Key', async () => {
    setup();
    const result = TestBed.inject(HttpApplicationsApi).submit({
      idempotencyKey: 'key-1',
      insuranceType: 'AO+KASKO',
      deductible: 0,
      text: 'Golf',
      files: { prometno_dovoljenje: pdf('pd.pdf'), foto_spredaj: new File(['x'], 's.png', { type: 'image/png' }) },
    });
    const request = await expectOne('POST', URL);
    expect(request.request.headers.get('Idempotency-Key')).toBe('key-1');
    const form = request.request.body as FormData;
    expect([...form.keys()]).toEqual(['insuranceType', 'deductible', 'vloga', 'prometno_dovoljenje', 'foto_spredaj']);
    expect(form.get('insuranceType')).toBe('AO+KASKO');
    expect(form.get('deductible')).toBe('0');
    expect((form.get('prometno_dovoljenje') as File).name).toBe('pd.pdf');
    request.flush(SEED_APPLICATIONS[0]);
    expect(await result).toEqual(SEED_APPLICATIONS[0]);
  });

  it('leaves out the deductible for AO and an empty supplement message', async () => {
    setup();
    const api = TestBed.inject(HttpApplicationsApi);
    void api.submit({ idempotencyKey: 'k', insuranceType: 'AO', deductible: null, text: 'Golf', files: {} });
    const submission = await expectOne('POST', URL);
    expect((submission.request.body as FormData).has('deductible')).toBe(false);
    submission.flush(SEED_APPLICATIONS[0]);

    void api.addSupplement('a1', { idempotencyKey: 'k2', message: ' ', files: { potrdilo_o_skodnem_dogajanju: pdf('p.pdf') } });
    const supplement = await expectOne('POST', `${URL}/a1/supplements`);
    expect([...(supplement.request.body as FormData).keys()]).toEqual(['potrdilo_o_skodnem_dogajanju']);
    supplement.flush(SEED_APPLICATIONS[0]);
  });

  it('an application that is not found is undefined, other errors are thrown', async () => {
    setup();
    const api = TestBed.inject(HttpApplicationsApi);
    const missing = api.get('x');
    (await expectOne('GET', `${URL}/x`)).flush(null, { status: 404, statusText: 'Not Found' });
    expect(await missing).toBeUndefined();

    const failed = api.get('x').catch((e: unknown) => e);
    (await expectOne('GET', `${URL}/x`)).flush(null, { status: 503, statusText: 'Service Unavailable' });
    expect(await failed).toBeInstanceOf(HttpErrorResponse);
  });

  it('accepts the offer and downloads the PDFs under the name from the server', async () => {
    setup();
    const accepted = TestBed.inject(HttpOffersApi).accept('a1', 'PON-1');
    const acceptance = await expectOne('POST', `${URL}/a1/offer/acceptance`);
    expect(acceptance.request.body).toEqual({ offerNumber: 'PON-1', termsAccepted: true });
    acceptance.flush(null, { status: 204, statusText: 'No Content' });
    await accepted;

    const policy = TestBed.inject(HttpPoliciesApi).document('a1');
    (await expectOne('GET', `${URL}/a1/policy/document`)).flush(new Blob(['%PDF'], { type: 'application/pdf' }), {
      headers: { 'Content-Disposition': 'attachment; filename=polica-POL-1.pdf' },
    });
    const file = await policy;
    expect([file.name, file.type]).toEqual(['polica-POL-1.pdf', 'application/pdf']);
  });

  it('marks messages read and unread', async () => {
    setup();
    const api = TestBed.inject(HttpMessagesApi);
    void api.markRead('m1');
    (await expectOne('POST', '/api/v1/me/messages/m1/read')).flush(null);
    void api.markUnread('m1');
    (await expectOne('DELETE', '/api/v1/me/messages/m1/read')).flush(null);
  });
});

describe('fileNameOf', () => {
  it('prefers the UTF-8 name, then the plain one, then the fallback', () => {
    expect(fileNameOf(`attachment; filename="_koda.pdf"; filename*=UTF-8''%C5%A0koda.pdf`, 'f')).toBe('Škoda.pdf');
    expect(fileNameOf('attachment; filename="a; b.pdf"', 'f')).toBe('a; b.pdf');
    expect(fileNameOf(`attachment; filename=a.pdf; filename*=UTF-8''%`, 'f')).toBe('a.pdf');
    expect(fileNameOf(null, 'f')).toBe('f');
  });
});
