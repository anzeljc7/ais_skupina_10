// Customer-facing labels; the internal states come from Applications and the process (actions.md, section 4).
import { DocumentKind, PhotoView, Progress, Slot, Status } from './models';

export type Tone = 'info' | 'warn' | 'ok' | 'bad' | 'mute';

export const STATUS: Record<Status, { label: string; tone: Tone }> = {
  ODDANA: { label: 'Prejeto', tone: 'info' },
  V_OBRAVNAVI: { label: 'V obdelavi', tone: 'info' },
  CAKA_DOPOLNITEV: { label: 'Čaka na vas', tone: 'warn' },
  PONUDBA: { label: 'Ponudba pripravljena', tone: 'warn' },
  SPREJETA: { label: 'Izdajamo polico', tone: 'info' },
  SKLENJENO: { label: 'Zavarovano', tone: 'ok' },
  ZAVRNJENA: { label: 'Zavrnjeno', tone: 'bad' },
  ZAPRTA: { label: 'Zaprto', tone: 'mute' },
  POTEKLA: { label: 'Ponudba potekla', tone: 'mute' },
};

export const FINAL: readonly Status[] = ['SKLENJENO', 'ZAVRNJENA', 'ZAPRTA', 'POTEKLA'];

export const KIND: Record<DocumentKind, string> = {
  vloga: 'Vaše sporočilo',
  prometno_dovoljenje: 'Prometno dovoljenje',
  potrdilo_o_skodnem_dogajanju: 'Potrdilo o škodnem dogajanju',
  fotografija: 'Fotografija vozila',
  sporocilo: 'Sporočilo ob dopolnitvi',
  priloga: 'Priloga',
};

export const VIEW: Record<PhotoView, string> = {
  spredaj: 'spredaj',
  zadaj: 'zadaj',
  levo: 'levo',
  desno: 'desno',
  stevec: 'števec',
};

export type Need = 'req' | 'rec' | 'opt';

export interface SlotDef {
  slot: Slot;
  label: string;
  need?: Need;
  hint?: string;
}

/** Document slots of a submission (multipart part names of POST /api/v1/applications). */
export const DOCS = {
  prometno_dovoljenje: {
    slot: 'prometno_dovoljenje',
    label: 'Prometno dovoljenje',
    need: 'req',
    hint: 'Obe strani; PDF, sken ali fotografija',
  },
  potrdilo_o_skodnem_dogajanju: {
    slot: 'potrdilo_o_skodnem_dogajanju',
    label: 'Potrdilo o škodnem dogajanju',
    need: 'rec',
    hint: 'Dobite ga pri dosedanji zavarovalnici',
  },
  priloga: { slot: 'priloga', label: 'Druga priloga', need: 'opt', hint: 'Če želite priložiti še kaj' },
} as const satisfies Record<string, SlotDef>;

export const PHOTOS: readonly SlotDef[] = [
  { slot: 'foto_spredaj', label: 'Spredaj' },
  { slot: 'foto_zadaj', label: 'Zadaj' },
  { slot: 'foto_levo', label: 'Levo' },
  { slot: 'foto_desno', label: 'Desno' },
  { slot: 'foto_stevec', label: 'Števec km' },
];

export const isPhoto = (slot: Slot): boolean => slot.startsWith('foto_');

/** Label of any slot, as shown in the summary and in supplement requests. */
export const slotLabel = (slot: Slot): string =>
  isPhoto(slot)
    ? 'Fotografija ' + PHOTOS.find((p) => p.slot === slot)!.label.toLowerCase()
    : DOCS[slot as keyof typeof DOCS].label;

/** Processing steps the customer sees: [finished, in progress]. */
export const PROGRESS: Record<Progress | 'ponudba', [string, string]> = {
  spis: ['Vloga prejeta', 'Odpiramo vlogo'],
  podatki: ['Podatki iz dokumentov prebrani', 'Beremo podatke iz dokumentov'],
  registri: ['Vozilo in zavarovalna zgodovina preverjena', 'Preverjamo vozilo in zavarovalno zgodovino'],
  vozilo: ['Vozilo ocenjeno s fotografij', 'Ocenjujemo vozilo s fotografij'],
  pregled: ['Pregled končan', 'Pregleduje zavarovalni strokovnjak'],
  ponudba: ['Ponudba pripravljena', 'Pripravljamo ponudbo'],
};

/** History text of an ApplicationUpdated event per step. */
export const PROGRESS_EVENT: Record<Progress, string> = {
  spis: 'Obdelava se je začela',
  podatki: 'Podatki iz dokumentov prebrani',
  registri: 'Vozilo in zavarovalna zgodovina preverjena',
  vozilo: 'Vozilo ocenjeno s fotografij',
  pregled: 'Vlogo pregleduje zavarovalni strokovnjak',
};
