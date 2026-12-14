import { checklist, coverage, progressSteps, rowText, vehicleName } from './application';
import { daysText, money, size } from './format';
import { Application } from './models';
import { SEED_APPLICATIONS } from './sim/seed';

const app = (patch: Partial<Application>): Application => ({ ...SEED_APPLICATIONS[0], ...patch });

describe('progressSteps', () => {
  it('shows a new application in processing', () => {
    expect(progressSteps('V_OBRAVNAVI').map((s) => s.state)).toEqual(['done', 'current', 'todo', 'todo']);
  });

  it('marks the customer turn orange: supplement in step 2, offer in step 3', () => {
    expect(progressSteps('CAKA_DOPOLNITEV')[1]).toEqual({ label: 'Dopolnitev', state: 'wait' });
    expect(progressSteps('PONUDBA')[2]).toEqual({ label: 'Ponudba', state: 'wait' });
  });

  it('stops a rejected, closed or expired application', () => {
    expect(progressSteps('ZAVRNJENA')[1]).toEqual({ label: 'Zavrnjeno', state: 'stop' });
    expect(progressSteps('ZAPRTA')[1]).toEqual({ label: 'Zaprto', state: 'stop' });
    expect(progressSteps('POTEKLA')[2]).toEqual({ label: 'Potekla', state: 'stop' });
  });

  it('completes all four steps when insured', () => {
    expect(progressSteps('SKLENJENO').every((s) => s.state === 'done')).toBe(true);
  });
});

describe('checklist', () => {
  it('has no photo step for AO', () => {
    const items = checklist({ insuranceType: 'AO', reviewed: false, progress: 'podatki' });
    expect(items.map((i) => i.state)).toEqual(['done', 'done', 'now', 'todo']);
    expect(items[2].text).toBe('Preverjamo vozilo in zavarovalno zgodovino …');
  });

  it('shows the technician review in progress for casco', () => {
    const items = checklist({ insuranceType: 'AO+KASKO', reviewed: true, progress: 'pregled' });
    expect(items.map((i) => i.state)).toEqual(['done', 'done', 'done', 'done', 'now', 'todo']);
    expect(items[4].text).toContain('Pregleduje zavarovalni strokovnjak');
  });

  it('starts with the application received', () => {
    expect(checklist({ insuranceType: 'AO', reviewed: false })[0].state).toBe('done');
  });
});

describe('customer texts', () => {
  it('names the vehicle once it is known', () => {
    expect(vehicleName(app({}))).toBe('Škoda Octavia');
    expect(vehicleName(app({ vehicle: { make: '', model: '', registration: '' } }))).toBe('Vaše vozilo');
  });

  it('describes the coverage', () => {
    expect(coverage(app({ insuranceType: 'AO+KASKO', deductible: 2 }))).toBe('AO in kasko, franšiza 2 %');
    expect(coverage(app({ insuranceType: 'AO', deductible: null }))).toBe('Obvezno zavarovanje (AO)');
  });

  it('describes a row by state', () => {
    expect(rowText(app({ status: 'V_OBRAVNAVI', progress: 'pregled' }))).toBe('pregleduje jo zavarovalni strokovnjak');
    expect(rowText(app({ status: 'ZAPRTA' }))).toBe('dopolnitve nismo prejeli v roku');
  });
});

describe('format', () => {
  it('formats amounts as Slovenian euros', () => {
    expect(money('857.90').replace(/\s/g, ' ')).toBe('857,90 €');
    expect(money('1234.5').replace(/\s/g, ' ')).toMatch(/^1\.?234,50 €$/);
  });

  it('counts days left in Slovenian', () => {
    const now = new Date('2026-12-14T10:00:00');
    expect(daysText('2026-12-14T18:00:00', now)).toBe('še 1 dan');
    expect(daysText('2026-12-13T18:00:00', now)).toBe('še danes');
    expect(daysText('2026-12-16T09:00:00', now)).toBe('še 2 dneva');
    expect(daysText('2026-12-17T09:00:00', now)).toBe('še 3 dnevi');
    expect(daysText('2026-12-21T09:00:00', now)).toBe('še 7 dni');
  });

  it('shows file sizes', () => {
    expect(size(44429)).toBe('43 KB');
    expect(size(3 * 1048576)).toBe('3.0 MB');
  });
});
