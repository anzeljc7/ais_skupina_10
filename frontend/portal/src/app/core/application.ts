// What the customer sees of an application: name, coverage, the 4-step progress and the processing checklist.
import { PROGRESS } from './labels';
import { Application, Progress, Status } from './models';
import { date } from './format';

export const isCasco = (a: Pick<Application, 'insuranceType'>): boolean => a.insuranceType === 'AO+KASKO';

export const vehicleName = (a: Pick<Application, 'vehicle'>): string =>
  a.vehicle.make ? `${a.vehicle.make} ${a.vehicle.model}`.trim() : 'Vaše vozilo';

export const coverage = (a: Pick<Application, 'insuranceType' | 'deductible'>): string =>
  isCasco(a) ? `AO in kasko, franšiza ${a.deductible ?? 0} %` : 'Obvezno zavarovanje (AO)';

/** Processing steps of the process in order; photos are assessed only for casco. */
export const progressOrder = (a: Pick<Application, 'insuranceType'>): Progress[] => [
  'spis',
  'podatki',
  'registri',
  ...(isCasco(a) ? (['vozilo'] as const) : []),
];

export type StepState = 'done' | 'current' | 'wait' | 'stop' | 'todo';

export interface Step {
  label: string;
  state: StepState;
}

const STEP_LABELS = ['Oddano', 'Obdelava', 'Ponudba', 'Zavarovano'];
const STEP_AT: Record<Status, number> = {
  ODDANA: 1,
  V_OBRAVNAVI: 1,
  CAKA_DOPOLNITEV: 1,
  PONUDBA: 2,
  SPREJETA: 3,
  SKLENJENO: 4,
  ZAVRNJENA: 1,
  ZAPRTA: 1,
  POTEKLA: 2,
};
const STOP: Partial<Record<Status, string>> = { ZAVRNJENA: 'Zavrnjeno', ZAPRTA: 'Zaprto', POTEKLA: 'Potekla' };
const WAIT: Partial<Record<Status, string>> = { CAKA_DOPOLNITEV: 'Dopolnitev', PONUDBA: 'Ponudba' };

/** The 4 customer steps: Oddano -> Obdelava -> Ponudba -> Zavarovano. Orange (wait) means it is the customer's turn. */
export const progressSteps = (status: Status): Step[] => {
  const at = STEP_AT[status];
  return STEP_LABELS.map((label, i) => {
    if (i < at) return { label, state: 'done' };
    if (i > at) return { label, state: 'todo' };
    if (STOP[status]) return { label: STOP[status]!, state: 'stop' };
    if (WAIT[status]) return { label: WAIT[status]!, state: 'wait' };
    return { label, state: 'current' };
  });
};

export interface ChecklistItem {
  text: string;
  state: 'done' | 'now' | 'todo';
}

/** Processing checklist while the application is being processed. */
export const checklist = (a: Pick<Application, 'insuranceType' | 'reviewed' | 'progress'>): ChecklistItem[] => {
  const keys: (Progress | 'ponudba')[] = [...progressOrder(a), ...(a.reviewed ? (['pregled'] as const) : []), 'ponudba'];
  const done =
    a.progress === 'pregled' ? keys.indexOf('pregled') : a.progress ? keys.indexOf(a.progress) + 1 : 1;
  return keys.map((k, i) =>
    i < done
      ? { text: PROGRESS[k][0], state: 'done' }
      : { text: PROGRESS[k][1] + (i === done ? ' …' : ''), state: i === done ? 'now' : 'todo' },
  );
};

/** Short state of an application in a list row. */
export const rowText = (a: Application): string => {
  switch (a.status) {
    case 'ODDANA':
      return 'vlogo smo prejeli';
    case 'V_OBRAVNAVI':
      return a.progress === 'pregled' ? 'pregleduje jo zavarovalni strokovnjak' : 'pripravljamo ponudbo';
    case 'SPREJETA':
      return 'izdajamo polico';
    case 'ZAVRNJENA':
      return 'vloge ne moremo obravnavati';
    case 'ZAPRTA':
      return 'dopolnitve nismo prejeli v roku';
    case 'POTEKLA':
      return `ponudba je potekla ${a.offer ? date(a.offer.validUntil) : ''}`.trim();
    case 'CAKA_DOPOLNITEV':
      return 'potrebujemo dopolnitev';
    case 'PONUDBA':
      return 'ponudba je pripravljena';
    case 'SKLENJENO':
      return 'zavarovano';
  }
};

export const firstName = (name: string): string => name.split(' ')[0] ?? name;

export const initials = (name: string): string =>
  name
    .split(' ')
    .filter(Boolean)
    .map((p) => p[0])
    .join('')
    .slice(0, 2)
    .toUpperCase();
