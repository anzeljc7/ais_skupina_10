import { TestBed } from '@angular/core/testing';
import { Draft, DraftService, canProceed, canSubmit, fileProblem, missingPhotos, newDraft, submittedSlots } from './draft.service';

const file = (name: string, type: string, bytes = 10) => new File([new Uint8Array(bytes)], name, { type });
const meta = { name: 'x.pdf', size: 10, type: 'application/pdf' };
const draft = (patch: Partial<Draft>): Draft => ({ ...newDraft(), ...patch });

describe('wizard rules', () => {
  it('step 2 needs the customer text, step 3 the registration certificate', () => {
    expect(canProceed(draft({ step: 1 }))).toBe(true);
    expect(canProceed(draft({ step: 2, text: '  ' }))).toBe(false);
    expect(canProceed(draft({ step: 2, text: 'Golf' }))).toBe(true);
    expect(canProceed(draft({ step: 3 }))).toBe(false);
    expect(canProceed(draft({ step: 3, files: { prometno_dovoljenje: meta } }))).toBe(true);
  });

  it('submission needs text, certificate and the confirmation', () => {
    const ready = draft({ text: 'Golf', files: { prometno_dovoljenje: meta }, truthful: true });
    expect(canSubmit(ready)).toBe(true);
    expect(canSubmit({ ...ready, truthful: false })).toBe(false);
    expect(canSubmit({ ...ready, files: {} })).toBe(false);
  });

  it('counts missing photos only for casco', () => {
    expect(missingPhotos(draft({ insuranceType: 'AO' }))).toBe(0);
    expect(missingPhotos(draft({ insuranceType: 'AO+KASKO', files: { foto_spredaj: meta } }))).toBe(4);
  });

  it('sends photos only for casco', () => {
    const files = { prometno_dovoljenje: meta, foto_spredaj: meta };
    expect(submittedSlots(draft({ insuranceType: 'AO', files }))).toEqual(['prometno_dovoljenje']);
    expect(submittedSlots(draft({ insuranceType: 'AO+KASKO', files }))).toEqual(['prometno_dovoljenje', 'foto_spredaj']);
  });

  it('refuses files Applications would refuse', () => {
    expect(fileProblem(file('a.pdf', 'application/pdf'))).toBeNull();
    expect(fileProblem(file('a.docx', 'application/msword'))).toContain('PDF, JPG ali PNG');
    expect(fileProblem(file('a.pdf', 'application/pdf'), true)).toContain('JPG ali PNG');
    expect(fileProblem(file('a.png', 'image/png', 0))).toContain('prazna');
    expect(fileProblem(file('a.png', 'image/png', 10 * 1024 * 1024 + 1))).toContain('10 MB');
  });
});

describe('DraftService', () => {
  beforeEach(() => sessionStorage.clear());

  it('keeps the draft and its idempotency key across a reload', async () => {
    const first = TestBed.inject(DraftService);
    first.update({ step: 4, text: 'Prosim za zavarovanje.', insuranceType: 'AO' });
    await first.setFile('prometno_dovoljenje', file('pd.pdf', 'application/pdf'));
    TestBed.tick();
    const key = first.draft().idempotencyKey;

    TestBed.resetTestingModule();
    const second = TestBed.inject(DraftService); // as after the Keycloak redirect
    expect(second.draft().step).toBe(4);
    expect(second.draft().idempotencyKey).toBe(key);
    const submission = await second.toSubmission();
    expect(submission.text).toBe('Prosim za zavarovanje.');
    expect(submission.deductible).toBeNull();
    expect(submission.files.prometno_dovoljenje?.name).toBe('pd.pdf');
  });

  it('reset starts a new draft with a new key', () => {
    const service = TestBed.inject(DraftService);
    const key = service.draft().idempotencyKey;
    service.update({ text: 'x' });
    service.reset();
    expect(service.draft().text).toBe('');
    expect(service.draft().idempotencyKey).not.toBe(key);
  });
});
