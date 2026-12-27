// How each server event (actions.md, section 5) changes the customer's applications on the client.
import { Application, HubEventName, HubEvents } from '../models';

type AppEvent = Exclude<HubEventName, 'MessageReceived'>;

const REDUCERS: { [K in AppEvent]: (a: Application, e: HubEvents[K]) => Application } = {
  ApplicationUpdated: (a, e) => ({
    ...a,
    status: e.status,
    progress: e.progress,
    vehicle: e.vehicle ?? a.vehicle,
    reviewed: a.reviewed || e.progress === 'pregled',
    history: [...a.history, { at: e.occurredAt, text: e.text, fresh: true }],
  }),
  SupplementRequested: (a, e) => ({
    ...a,
    status: 'CAKA_DOPOLNITEV',
    supplement: e.request,
    history: [...a.history, { at: e.occurredAt, text: 'Prosili smo vas za dopolnitev', fresh: true }],
  }),
  OfferReady: (a, e) => ({
    ...a,
    status: 'PONUDBA',
    offer: e.offer,
    supplement: undefined,
    history: [...a.history, { at: e.occurredAt, text: 'Ponudba pripravljena', fresh: true }],
  }),
  PolicyIssued: (a, e) => ({
    ...a,
    status: 'SKLENJENO',
    policy: e.policy,
    history: [...a.history, { at: e.occurredAt, text: 'Polica izdana', fresh: true }],
  }),
  ApplicationRejected: (a, e) => ({
    ...a,
    status: 'ZAVRNJENA',
    rejection: { reason: e.reason },
    supplement: undefined,
    history: [...a.history, { at: e.occurredAt, text: 'Vloga zavrnjena', fresh: true }],
  }),
  ApplicationClosed: (a, e) => ({
    ...a,
    status: 'ZAPRTA',
    supplement: undefined,
    history: [
      ...a.history,
      { at: e.occurredAt, text: 'Vloga zaprta, ker dopolnitve nismo prejeli v roku', fresh: true },
    ],
  }),
  OfferExpired: (a, e) => ({
    ...a,
    status: 'POTEKLA',
    history: [...a.history, { at: e.occurredAt, text: 'Ponudba je potekla', fresh: true }],
  }),
};

/**
 * An event can arrive after the REST answer that already contains it (Kafka is slower than a read). Applying it
 * again would repeat the history entry and set the status back, so it is recognised by its time and text.
 */
const alreadyApplied = (a: Application, updated: Application): boolean => {
  const entry = updated.history[updated.history.length - 1];
  return a.history.some((h) => h.text === entry.text && Date.parse(h.at) === Date.parse(entry.at));
};

/** Applies an application event once; events for unknown applications are ignored (the store reads those). */
export const applyEvent = <K extends AppEvent>(
  applications: Application[],
  name: K,
  event: HubEvents[K],
): Application[] =>
  applications.map((a) => {
    if (a.id !== event.applicationId) return a;
    const updated = REDUCERS[name](a, event);
    return alreadyApplied(a, updated) ? a : updated;
  });

export const APP_EVENTS = Object.keys(REDUCERS) as AppEvent[];
