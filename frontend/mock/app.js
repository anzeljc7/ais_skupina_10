// Clickable mock of the customer portal (later Angular). Every element that does something carries
// data-action="<id>"; the ids match the catalogue in actions.md. API calls are only logged to the console
// (api.call), live updates come from the fake SignalR connection in realtime.js.
(() => {
  'use strict';

  // ---------- icons (outline, 24x24) -----------------------------------------------------------------------------
  const ICON = {
    shield: '<path d="M12 3l7 3v5c0 5-3.5 8.5-7 10-3.5-1.5-7-5-7-10V6z"/><path d="M9 12l2 2 4-4"/>',
    file: '<path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8z"/><path d="M14 3v5h5M9 13h6M9 17h4"/>',
    camera: '<path d="M4 8h3l2-3h6l2 3h3a1 1 0 0 1 1 1v9a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z"/><circle cx="12" cy="13" r="3.5"/>',
    check: '<path d="M5 12l5 5L20 7"/>',
    clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/>',
    download: '<path d="M12 4v11M7 10l5 5 5-5M5 20h14"/>',
    upload: '<path d="M12 16V5M7 10l5-5 5 5M5 20h14"/>',
    chevron: '<path d="M9 6l6 6-6 6"/>',
    back: '<path d="M15 6l-6 6 6 6"/>',
    alert: '<circle cx="12" cy="12" r="9"/><path d="M12 8v5M12 16v.01"/>',
    x: '<path d="M6 6l12 12M18 6L6 18"/>',
    plus: '<path d="M12 5v14M5 12h14"/>',
    lock: '<rect x="5" y="11" width="14" height="10" rx="2"/><path d="M8 11V7a4 4 0 0 1 8 0v4"/>',
    mail: '<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3 7l9 6 9-6"/>',
    bell: '<path d="M6 17v-6a6 6 0 0 1 12 0v6l1.5 2h-15z"/><path d="M10 21h4"/>',
    bolt: '<path d="M13 3L5 14h6l-1 7 8-11h-6z"/>',
  };
  const icon = name => `<svg class="ic" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${ICON[name]}</svg>`;

  // ---------- reference data -------------------------------------------------------------------------------------
  // customer-facing labels; the internal states come from Applications and the process (actions.md, section 3)
  const STATUS = {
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
  const FINAL = ['SKLENJENO', 'ZAVRNJENA', 'ZAPRTA', 'POTEKLA'];
  const KIND = {
    vloga: 'Vaše sporočilo', prometno_dovoljenje: 'Prometno dovoljenje', potrdilo_o_skodnem_dogajanju: 'Potrdilo o škodnem dogajanju',
    fotografija: 'Fotografija vozila', sporocilo: 'Sporočilo ob dopolnitvi', priloga: 'Priloga',
  };
  const VIEW = { spredaj: 'spredaj', zadaj: 'zadaj', levo: 'levo', desno: 'desno', stevec: 'števec' };
  // document slots of a submission (multipart part names of POST /api/v1/applications)
  const DOCS = {
    prometno_dovoljenje: { slot: 'prometno_dovoljenje', label: 'Prometno dovoljenje', need: 'req', hint: 'Obe strani; PDF, sken ali fotografija' },
    potrdilo_o_skodnem_dogajanju: { slot: 'potrdilo_o_skodnem_dogajanju', label: 'Potrdilo o škodnem dogajanju', need: 'rec', hint: 'Dobite ga pri dosedanji zavarovalnici' },
    priloga: { slot: 'priloga', label: 'Druga priloga', need: 'opt', hint: 'Če želite priložiti še kaj' },
  };
  const PHOTOS = [
    { slot: 'foto_spredaj', label: 'Spredaj' }, { slot: 'foto_zadaj', label: 'Zadaj' }, { slot: 'foto_levo', label: 'Levo' },
    { slot: 'foto_desno', label: 'Desno' }, { slot: 'foto_stevec', label: 'Števec km' },
  ];
  // processing steps the customer sees: [finished, in progress]; progress = last finished step ('pregled' = in progress)
  const PROGRESS = {
    spis: ['Vloga prejeta', 'Odpiramo vlogo'],
    podatki: ['Podatki iz dokumentov prebrani', 'Beremo podatke iz dokumentov'],
    registri: ['Vozilo in zavarovalna zgodovina preverjena', 'Preverjamo vozilo in zavarovalno zgodovino'],
    vozilo: ['Vozilo ocenjeno s fotografij', 'Ocenjujemo vozilo s fotografij'],
    pregled: ['Pregled končan', 'Pregleduje zavarovalni strokovnjak'],
    ponudba: ['Ponudba pripravljena', 'Pripravljamo ponudbo'],
  };
  const PROGRESS_EVENT = {
    spis: 'Obdelava se je začela', podatki: 'Podatki iz dokumentov prebrani', registri: 'Vozilo in zavarovalna zgodovina preverjena',
    vozilo: 'Vozilo ocenjeno s fotografij', pregled: 'Vlogo pregleduje zavarovalni strokovnjak',
  };

  // ---------- state --------------------------------------------------------------------------------------------
  let state;
  const newDraft = () => ({ step: 1, insuranceType: 'AO', deductible: 1, text: '', files: {}, truthful: false });
  const resetState = () => {
    state = {
      loggedIn: false,
      customer: structuredClone(MOCK_DATA.customer),
      applications: structuredClone(MOCK_DATA.applications),
      messages: structuredClone(MOCK_DATA.messages),
      draft: newDraft(),
      supplementDraft: {},
      open: {},
    };
  };

  // ---------- helpers ------------------------------------------------------------------------------------------
  const $ = sel => document.querySelector(sel);
  const esc = v => String(v ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
  const money = v => Number(v).toLocaleString('sl-SI', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + ' €';
  const date = v => new Date(v).toLocaleDateString('sl-SI', { day: 'numeric', month: 'numeric', year: 'numeric' });
  const dateLong = v => new Date(v).toLocaleDateString('sl-SI', { weekday: 'long', day: 'numeric', month: 'long' });
  const dateTime = v => new Date(v).toLocaleString('sl-SI', { day: 'numeric', month: 'numeric', year: 'numeric', hour: '2-digit', minute: '2-digit' });
  const size = b => b > 1024 * 1024 ? (b / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(b / 1024)) + ' KB';
  const now = () => new Date().toISOString();
  const uuid = () => crypto.randomUUID ? crypto.randomUUID() : String(Math.random()).slice(2);
  const app = id => state.applications.find(a => a.id === id);
  const daysLeft = iso => Math.max(0, Math.ceil((new Date(iso) - new Date()) / 86400000));
  const daysText = iso => { const n = daysLeft(iso); return n === 0 ? 'še danes' : n === 1 ? 'še 1 dan' : `še ${n} dni`; };
  const casco = a => a.insuranceType === 'AO+KASKO';
  const vehicleName = a => a.vehicle.make ? `${a.vehicle.make} ${a.vehicle.model}` : 'Vaše vozilo';
  const plate = a => a.vehicle.registration ? `<span class="plate">${esc(a.vehicle.registration)}</span>` : '';
  const coverage = a => casco(a) ? `AO in kasko, franšiza ${a.deductible} %` : 'Obvezno zavarovanje (AO)';
  const pill = a => `<span class="pill ${STATUS[a.status].tone}">${STATUS[a.status].label}</span>`;
  const firstName = () => state.customer.name.split(' ')[0];

  // The REST calls the Angular services will make; here they are only logged.
  const api = { call: (method, path, body) => console.info(`[api] ${method} ${path}`, body ?? '') };

  const toast = (title, text, href, ic = 'bell') => {
    const el = document.createElement('div');
    el.className = 'toast';
    el.innerHTML = `<span class="t-icon">${icon(ic)}</span><div><b>${esc(title)}</b><span class="muted small">${esc(text)}</span>${href ? `<br><a href="${href}">Odpri</a>` : ''}</div>`;
    $('#toasts').appendChild(el);
    setTimeout(() => el.remove(), 6000);
  };

  const modal = html => { $('#modal').innerHTML = `<div class="modal" role="dialog" aria-modal="true">${html}</div>`; $('#modal').hidden = false; };
  const closeModal = () => { $('#modal').hidden = true; $('#modal').innerHTML = ''; };

  const addHistory = (a, text, at = now()) => { a.history.push({ at, text, fresh: true }); };

  // ---------- real-time (SignalR) ------------------------------------------------------------------------------
  const hub = new FakeHubConnection('/hubs/customer');
  hub.onstatechange(s => {
    $('#live-dot').className = s === 'Connected' ? 'on' : s === 'Reconnecting' ? 're' : '';
    $('#reconnect').hidden = s !== 'Reconnecting';
    if (s === 'Connected' && hub.wasReconnecting) {
      api.call('GET', '/api/v1/me/applications');
      api.call('GET', '/api/v1/me/messages');
      toast('Povezava vzpostavljena', 'Podatki so osveženi.');
    }
    hub.wasReconnecting = s === 'Reconnecting';
    if (!$('#sim').hidden) renderSimulator();
  });

  const onServerEvent = (name, handler) => hub.on(name, e => {
    const a = e.applicationId && app(e.applicationId);
    if (e.applicationId && !a) return;
    handler(a, e);
    render();
  });

  onServerEvent('ApplicationUpdated', (a, e) => {
    a.status = e.status; a.progress = e.progress;
    if (e.vehicle) a.vehicle = e.vehicle;
    if (e.progress === 'pregled') a.reviewed = true;
    addHistory(a, e.text, e.occurredAt);
  });
  onServerEvent('SupplementRequested', (a, e) => {
    a.status = 'CAKA_DOPOLNITEV'; a.supplement = e.request;
    addHistory(a, 'Prosili smo vas za dopolnitev', e.occurredAt);
    toast('Potrebujemo dopolnitev', `${vehicleName(a)}: ${e.request.missing.map(m => m.label.toLowerCase()).join(', ')}.`, `#/vloga/${a.id}`, 'file');
  });
  onServerEvent('OfferReady', (a, e) => {
    a.status = 'PONUDBA'; a.offer = e.offer; delete a.supplement; a.justSubmitted = false;
    addHistory(a, 'Ponudba pripravljena', e.occurredAt);
    toast('Ponudba je pripravljena', `${vehicleName(a)}: ${money(e.offer.total)} na leto.`, `#/vloga/${a.id}`, 'shield');
  });
  onServerEvent('PolicyIssued', (a, e) => {
    a.status = 'SKLENJENO'; a.policy = e.policy;
    addHistory(a, 'Polica izdana', e.occurredAt);
    toast('Vozilo je zavarovano', `Polica ${e.policy.number} je pripravljena.`, `#/vloga/${a.id}`, 'check');
  });
  onServerEvent('ApplicationRejected', (a, e) => {
    a.status = 'ZAVRNJENA'; a.rejection = { reason: e.reason }; delete a.supplement;
    addHistory(a, 'Vloga zavrnjena', e.occurredAt);
    toast('Vloge ne moremo obravnavati', vehicleName(a), `#/vloga/${a.id}`, 'alert');
  });
  onServerEvent('ApplicationClosed', (a, e) => {
    a.status = 'ZAPRTA'; delete a.supplement;
    addHistory(a, 'Vloga zaprta, ker dopolnitve nismo prejeli v roku', e.occurredAt);
  });
  onServerEvent('OfferExpired', (a, e) => {
    a.status = 'POTEKLA';
    addHistory(a, 'Ponudba je potekla', e.occurredAt);
  });
  onServerEvent('MessageReceived', (_, m) => { state.messages.unshift(m); });

  // what the backend would push; used by the demo tools and by the scripted demo after a submission
  const DEMO_VEHICLE = { make: 'Škoda', model: 'Fabia', registration: 'LJ 77-DEM' };
  const server = {
    progress(a, key) {
      const vehicle = key === 'podatki' && !a.vehicle.make ? DEMO_VEHICLE : undefined;
      hub.emit('ApplicationUpdated', { applicationId: a.id, status: 'V_OBRAVNAVI', progress: key, text: PROGRESS_EVENT[key], vehicle, occurredAt: now() });
    },
    supplement(a) {
      const request = {
        round: (a.supplement?.round || 0) + 1, maxRounds: 3, deadline: new Date(Date.now() + 7 * 86400000).toISOString(),
        message: casco(a)
          ? 'Fotografija zadnjega dela vozila je pretemna, zato na njej ne vidimo stanja vozila. Prosimo, pošljite novo fotografijo pri dnevni svetlobi.'
          : 'Za izračun premije potrebujemo še potrdilo o škodnem dogajanju vaše dosedanje zavarovalnice.',
        missing: casco(a)
          ? [{ slot: 'foto_zadaj', label: 'Fotografija zadaj', reason: 'pretemna' }]
          : [{ slot: 'potrdilo_o_skodnem_dogajanju', label: 'Potrdilo o škodnem dogajanju', reason: 'ni priloženo' }],
      };
      if (hub.emit('SupplementRequested', { applicationId: a.id, request, occurredAt: now() })) {
        message(a, 'supplement', `Za ${vehicleName(a)} potrebujemo še ${request.missing[0].label.toLowerCase()}`, request.message);
      }
    },
    offer(a) {
      const offer = {
        number: a.reference.replace('VL', 'PON'), mtpl: '247.50', casco: casco(a) ? '598.10' : '0.00', total: casco(a) ? '845.60' : '247.50',
        validUntil: new Date(Date.now() + 30 * 86400000).toISOString().slice(0, 10), tariff: 'tarifa-v1', rulesVersion: 'pravila-v1',
        considered: ['premijski razred iz evidence škodnega dogajanja', 'moč motorja iz registra vozil'].concat(casco(a) ? ['vrednost vozila po katalogu', `franšiza ${a.deductible} %`] : []),
        justification: 'Cena AO upošteva vaš premijski razred iz evidence škodnega dogajanja in moč motorja.' + (casco(a) ? ' Kasko je izračunan za vrednost vozila po katalogu glede na starost, prevožene kilometre in stanje na fotografijah.' : ''),
      };
      if (hub.emit('OfferReady', { applicationId: a.id, offer, occurredAt: now() })) {
        message(a, 'offer', `Ponudba za ${vehicleName(a)} je pripravljena`, `Pripravili smo ponudbo: ${money(offer.total)} na leto. Velja do ${date(offer.validUntil)}.`);
      }
    },
    policy(a) {
      const policy = { number: a.reference.replace('VL', 'POL'), validFrom: new Date(Date.now() + 86400000).toISOString().slice(0, 10), validTo: new Date(Date.now() + 366 * 86400000).toISOString().slice(0, 10) };
      policy.fileName = `polica-${policy.number}.pdf`;
      if (hub.emit('PolicyIssued', { applicationId: a.id, policy, occurredAt: now() })) {
        message(a, 'policy', `Polica za ${vehicleName(a)} je pripravljena`, `Zavarovanje velja od ${date(policy.validFrom)} do ${date(policy.validTo)}. Polico lahko prenesete v portalu.`);
      }
    },
    reject(a) {
      const reason = 'Podatki o vozilu v vlogi se ne ujemajo z registrom vozil, zato vloge ne moremo obravnavati. Preverite podatke na prometnem dovoljenju in oddajte novo vlogo.';
      if (hub.emit('ApplicationRejected', { applicationId: a.id, reason, occurredAt: now() })) {
        message(a, 'rejection', `Vloge za ${vehicleName(a)} ne moremo obravnavati`, reason);
      }
    },
    close(a) { hub.emit('ApplicationClosed', { applicationId: a.id, occurredAt: now() }); },
    expire(a) { hub.emit('OfferExpired', { applicationId: a.id, occurredAt: now() }); },
  };
  const message = (a, kind, subject, body) =>
    hub.emit('MessageReceived', { id: uuid(), at: now(), applicationId: a.id, kind, read: false, subject, body });

  const progressOrder = a => ['spis', 'podatki', 'registri', ...(casco(a) ? ['vozilo'] : [])];
  // scripted demo of the process after a submission or a supplement
  const runProcess = (a, from = 'spis') => {
    const plan = progressOrder(a).slice(Math.max(0, progressOrder(a).indexOf(from)));
    plan.forEach((key, i) => setTimeout(() => server.progress(a, key), 1400 * (i + 1)));
    setTimeout(() => server.offer(a), 1400 * (plan.length + 1) + 600);
  };

  // ---------- shared pieces ------------------------------------------------------------------------------------
  const progressBar = a => {
    const at = { ODDANA: 1, V_OBRAVNAVI: 1, CAKA_DOPOLNITEV: 1, PONUDBA: 2, SPREJETA: 3, SKLENJENO: 4, ZAVRNJENA: 1, ZAPRTA: 1, POTEKLA: 2 }[a.status];
    const stop = { ZAVRNJENA: 'Zavrnjeno', ZAPRTA: 'Zaprto', POTEKLA: 'Potekla' }[a.status];
    const wait = { CAKA_DOPOLNITEV: 'Dopolnitev', PONUDBA: 'Ponudba' }[a.status];
    return `<div class="progress" aria-label="Potek vloge">${['Oddano', 'Obdelava', 'Ponudba', 'Zavarovano'].map((label, i) => {
      if (i < at) return `<div class="st done"><span class="dot">${icon('check')}</span>${label}</div>`;
      if (i > at) return `<div class="st"><span class="dot"></span>${label}</div>`;
      if (stop) return `<div class="st stop"><span class="dot">${icon('x')}</span>${stop}</div>`;
      if (wait) return `<div class="st wait"><span class="dot"><b>!</b></span>${wait}</div>`;
      return `<div class="st current"><span class="dot"></span>${label}</div>`;
    }).join('')}</div>`;
  };

  const checklist = a => {
    const keys = [...progressOrder(a), ...(a.reviewed ? ['pregled'] : []), 'ponudba'];
    const done = a.progress === 'pregled' ? keys.indexOf('pregled') : a.progress ? keys.indexOf(a.progress) + 1 : 1;
    return `<ul class="checklist">${keys.map((k, i) => i < done
      ? `<li class="done"><span class="mark">${icon('check')}</span>${PROGRESS[k][0]}</li>`
      : `<li class="${i === done ? 'now' : ''}"><span class="mark"></span>${PROGRESS[k][1]}${i === done ? ' …' : ''}</li>`).join('')}</ul>`;
  };

  const dropBox = (def, file, scope, appId) => {
    const idAttr = appId ? `data-id="${appId}"` : '';
    const tag = { req: '<span class="tag req">obvezno</span>', rec: '<span class="tag rec">priporočeno</span>' }[def.need] || '';
    return `<div class="drop ${file ? 'filled' : ''}" data-drop="${scope}" data-slot="${def.slot}" ${idAttr}>
      <span class="drop-icon">${icon(file ? 'check' : def.slot.startsWith('foto') ? 'camera' : 'file')}</span>
      <div class="grow"><b>${esc(def.label)}</b>${tag}<div class="${file ? 'file' : 'hint'}">${file ? `${esc(file.name)} · ${size(file.size)}` : esc(def.hint || 'PDF, JPG ali PNG')}</div></div>
      ${file ? `<button class="btn small" data-action="remove-document" data-scope="${scope}" data-slot="${def.slot}" ${idAttr}>Odstrani</button>`
        : `<label class="btn small file-btn">${icon('upload')}Naloži<input type="file" accept=".pdf,.jpg,.jpeg,.png" data-action="upload-document" data-scope="${scope}" data-slot="${def.slot}" ${idAttr}></label>`}
    </div>`;
  };

  const photoTile = (p, file) => file
    ? `<div class="photo filled" data-drop="draft" data-slot="${p.slot}">${icon('check')}<span>${p.label}</span>
        <button class="x" data-action="remove-document" data-scope="draft" data-slot="${p.slot}" aria-label="Odstrani fotografijo ${p.label}">${icon('x')}</button></div>`
    : `<label class="photo" data-drop="draft" data-slot="${p.slot}">${icon('camera')}<span>${p.label}</span>
        <input type="file" accept="image/*" capture="environment" data-action="upload-document" data-scope="draft" data-slot="${p.slot}" aria-label="Fotografija ${p.label}"></label>`;

  const details = (key, action, title, body) =>
    `<details class="more" data-key="${key}" ${state.open[key] ? 'open' : ''}><summary data-action="${action}">${icon('chevron')}${title}</summary>${body}</details>`;

  const rowText = a => ({
    ODDANA: 'vlogo smo prejeli',
    V_OBRAVNAVI: a.progress === 'pregled' ? 'pregleduje jo zavarovalni strokovnjak' : 'pripravljamo ponudbo',
    SPREJETA: 'izdajamo polico',
    ZAVRNJENA: 'vloge ne moremo obravnavati',
    ZAPRTA: 'dopolnitve nismo prejeli v roku',
    POTEKLA: `ponudba je potekla ${a.offer ? date(a.offer.validUntil) : ''}`,
    CAKA_DOPOLNITEV: 'potrebujemo dopolnitev',
    PONUDBA: 'ponudba je pripravljena',
    SKLENJENO: 'zavarovano',
  }[a.status]);

  const row = a => `<a class="row" href="#/vloga/${a.id}" data-action="open-application">
      <div><div class="vehicle"><b>${esc(vehicleName(a))}</b>${plate(a)}</div>
        <div class="sub">${coverage(a)} · ${rowText(a)}</div></div>
      ${pill(a)}${icon('chevron')}</a>`;

  const todoCard = a => a.status === 'PONUDBA'
    ? `<article class="card todo-card">
        <div class="todo-head"><span class="todo-icon">${icon('shield')}</span><div><h3>Ponudba je pripravljena</h3><div class="vehicle"><span>${esc(vehicleName(a))}</span>${plate(a)}</div></div></div>
        <div><span class="price-inline">${money(a.offer.total)} <small>na leto</small></span>
          <div class="muted small">${coverage(a)} · velja ${daysText(a.offer.validUntil)}</div></div>
        <a class="btn primary" href="#/vloga/${a.id}" data-action="open-application">Poglej ponudbo${icon('chevron')}</a>
      </article>`
    : `<article class="card todo-card warn">
        <div class="todo-head"><span class="todo-icon">${icon('file')}</span><div><h3>Potrebujemo še ${a.supplement.missing.length === 1 ? 'en dokument' : 'nekaj dokumentov'}</h3><div class="vehicle"><span>${esc(vehicleName(a))}</span>${plate(a)}</div></div></div>
        <div><b>${a.supplement.missing.map(m => esc(m.label)).join(', ')}</b>
          <div class="muted small">Rok: ${dateLong(a.supplement.deadline)} (${daysText(a.supplement.deadline)})</div></div>
        <a class="btn primary" href="#/vloga/${a.id}" data-action="open-application">Dopolni vlogo${icon('chevron')}</a>
      </article>`;

  const policyCard = a => `<article class="card policy-card">
      <div class="top"><div><div class="vehicle"><b>${esc(vehicleName(a))}</b>${plate(a)}</div><div class="muted small">${coverage(a)}</div></div>
        <span class="pill ok">${icon('check')}Zavarovano</span></div>
      <dl class="facts"><dt>Velja</dt><dd>${date(a.policy.validFrom)} – ${date(a.policy.validTo)}</dd>
        <dt>Polica</dt><dd>${esc(a.policy.number)}</dd><dt>Premija</dt><dd>${money(a.offer.total)} na leto</dd></dl>
      <div class="actions"><button class="btn small" data-action="download-policy" data-id="${a.id}">${icon('download')}Prenesi polico</button>
        <a class="btn link" href="#/vloga/${a.id}" data-action="open-application">Podrobnosti</a></div>
    </article>`;

  const supplementReady = a => {
    const draft = state.supplementDraft[a.id];
    return a.supplement.missing.every(m => draft.files[m.slot]) || Boolean(draft.noDoc && draft.text.trim());
  };

  const offerCard = (a, open) => {
    const o = a.offer;
    return `<section class="card main-card">
        <div class="offer-top"><div><div class="muted small">Ponudba ${esc(o.number)}</div><div class="price-big">${money(o.total)} <small>na leto</small></div></div>
          ${open ? `<span class="pill warn">${icon('clock')}Velja ${daysText(o.validUntil)}, do ${date(o.validUntil)}</span>` : `<span class="pill mute">Potekla ${date(o.validUntil)}</span>`}</div>
        <div class="cover">
          <div class="cover-row">${icon('check')}<div><b>Obvezno avtomobilsko zavarovanje (AO)</b><span class="muted small">Krije škodo, ki jo z vozilom povzročite drugim.</span></div><span class="amt">${money(o.mtpl)}</span></div>
          ${Number(o.casco) > 0 ? `<div class="cover-row">${icon('check')}<div><b>Kasko</b><span class="muted small">Krije škodo na vašem vozilu. Franšiza ${a.deductible} %.</span></div><span class="amt">${money(o.casco)}</span></div>` : ''}
        </div>
        ${open ? `<div class="actions"><button class="btn primary big" data-action="accept-offer" data-id="${a.id}">Sprejmi ponudbo</button>
            <button class="btn" data-action="download-offer" data-id="${a.id}">${icon('download')}Ponudba v PDF</button></div>`
          : `<div class="notice info">${icon('alert')}<div>Ponudba je potekla, ker je niste sprejeli v 30 dneh. Za novo ponudbo oddajte novo vlogo.</div></div>
            <a class="btn primary" href="#/nova" data-action="nav-new-application">Zavaruj vozilo</a>`}
        <div style="margin-top:20px">${details(`explain-${a.id}`, 'show-price-explanation', 'Kako smo izračunali ceno', `<div class="explain">
            <p style="margin:0">${esc(o.justification)}</p>
            <ul>${o.considered.map(c => `<li>${esc(c)}</li>`).join('')}</ul>
            <p class="meta">Tarifa ${esc(o.tariff)}, pravila ${esc(o.rulesVersion)}. Podatke iz vaših dokumentov smo preverili v evidencah.</p></div>`)}</div>
      </section>`;
  };

  const mainCard = a => {
    if (a.status === 'CAKA_DOPOLNITEV') {
      const s = a.supplement;
      const draft = state.supplementDraft[a.id] ||= { files: {}, text: '', noDoc: false };
      return `<section class="card main-card" id="supplement">
          <h2>Potrebujemo še ${s.missing.length === 1 ? 'en dokument' : 'nekaj dokumentov'}</h2>
          <p class="lead2">Brez tega ne moremo pripraviti ponudbe. Rok: ${dateLong(s.deadline)} (${daysText(s.deadline)}).</p>
          <blockquote class="quote"><small>Sporočilo zavarovalnice</small>${esc(s.message)}</blockquote>
          <div class="uploads">${s.missing.map(m => dropBox({ slot: m.slot, label: m.label, need: 'req', hint: DOCS[m.slot]?.hint || 'Fotografija pri dnevni svetlobi' }, draft.files[m.slot], 'supplement', a.id)).join('')}</div>
          ${draft.noDoc ? `<label class="field" style="margin-top:16px"><span>Napišite nam, zakaj dokumenta nimate</span>
              <textarea data-action="enter-supplement-message" data-id="${a.id}" placeholder="Npr. Vozilo zavarujem prvič, zato potrdila nimam.">${esc(draft.text)}</textarea></label>`
            : `<p style="margin:14px 0 0"><button class="btn link" data-action="toggle-supplement-message" data-id="${a.id}">Tega dokumenta nimam</button></p>`}
          <div class="actions" style="margin-top:22px"><button class="btn primary big" data-action="send-supplement" data-id="${a.id}" ${supplementReady(a) ? '' : 'disabled'}>Pošlji dopolnitev</button></div>
          <p class="small muted" style="margin:14px 0 0">To je ${s.round}. od največ ${s.maxRounds} dopolnitev. Če v roku ne odgovorite, vlogo zapremo.</p>
        </section>`;
    }
    if (a.status === 'PONUDBA') return offerCard(a, true);
    if (a.status === 'POTEKLA') return offerCard(a, false);
    if (a.status === 'SPREJETA') return `<section class="card main-card"><h2>Hvala, ponudbo ste sprejeli</h2>
        <p class="lead2">Izdajamo vašo polico. Ko bo pripravljena, jo najdete tukaj in v Sporočilih.</p>
        <ul class="checklist"><li class="done"><span class="mark">${icon('check')}</span>Ponudba sprejeta</li><li class="now"><span class="mark"></span>Izdajamo polico …</li></ul></section>`;
    if (a.status === 'SKLENJENO') return `<section class="card main-card">
        <div class="notice ok">${icon('shield')}<div><b>Vaše vozilo je zavarovano.</b> Polica velja od ${date(a.policy.validFrom)} do ${date(a.policy.validTo)}.</div></div>
        <dl class="facts" style="margin-bottom:22px"><dt>Polica</dt><dd>${esc(a.policy.number)}</dd><dt>Zavarovanje</dt><dd>${coverage(a)}</dd>
          <dt>Velja</dt><dd>${date(a.policy.validFrom)} – ${date(a.policy.validTo)}</dd><dt>Letna premija</dt><dd>${money(a.offer.total)}</dd></dl>
        <div class="actions"><button class="btn primary big" data-action="download-policy" data-id="${a.id}">${icon('download')}Prenesi polico (PDF)</button>
          <button class="btn" data-action="download-offer" data-id="${a.id}">Ponudba v PDF</button></div>
        <p class="small muted" style="margin:16px 0 0">Plačilo premije ni del prototipa.</p></section>`;
    if (a.status === 'ZAVRNJENA') return `<section class="card main-card"><h2>Vloge ne moremo obravnavati</h2>
        <div class="notice bad">${icon('alert')}<div>${esc(a.rejection.reason)}</div></div>
        <a class="btn primary" href="#/nova" data-action="nav-new-application">Oddaj novo vlogo</a></section>`;
    if (a.status === 'ZAPRTA') return `<section class="card main-card"><h2>Vloga je zaprta</h2>
        <p class="lead2">Dopolnitve v roku nismo prejeli, zato smo vlogo zaprli. Novo vlogo lahko oddate kadar koli.</p>
        <a class="btn primary" href="#/nova" data-action="nav-new-application">Oddaj novo vlogo</a></section>`;
    const review = a.progress === 'pregled';
    return `<section class="card main-card"><h2>${review ? 'Vlogo pregleduje naš strokovnjak' : 'Pripravljamo vašo ponudbo'}</h2>
        <p class="lead2">${review ? 'Nekatere podatke preverimo ročno. Ko bo pregled končan, vas obvestimo v Sporočilih.'
          : 'Večino vlog obdelamo v nekaj minutah. Stran lahko zaprete, o ponudbi vas obvestimo v Sporočilih.'}</p>
        ${checklist(a)}</section>`;
  };

  // ---------- views --------------------------------------------------------------------------------------------
  const views = {
    login() {
      return `<div class="container"><section class="login">
        <div>
          <h1>Zavarujte avto, ne da bi kaj prepisovali</h1>
          <p class="lead">Oddajte vlogo z dokumenti in fotografijami. Ponudbo in polico dobite tukaj, brez obiska poslovalnice.</p>
          <div class="actions" style="margin-bottom:32px">
            <a class="btn primary big" href="#/nova" data-action="nav-new-application">${icon('plus')}Zavaruj vozilo</a>
            <span class="muted small">Brez prijave; račun ustvarite ob oddaji.</span>
          </div>
          <ul class="benefits">
            <li><span class="ic-wrap">${icon('file')}</span><div><b>Podatke preberemo sami</b><span class="muted">Iz prometnega dovoljenja in potrdila o škodnem dogajanju.</span></div></li>
            <li><span class="ic-wrap">${icon('bolt')}</span><div><b>Hitro do ponudbe</b><span class="muted">Večino vlog obdelamo samodejno, zahtevnejše pregleda naš strokovnjak.</span></div></li>
            <li><span class="ic-wrap">${icon('shield')}</span><div><b>Vse na enem mestu</b><span class="muted">Ponudbe, police in sporočila zavarovalnice.</span></div></li>
          </ul>
        </div>
        <div class="card">
          <h2>Že imate račun?</h2>
          <p class="muted">Prijavite se v Moj AIS za pregled vlog, ponudb in polic.</p>
          <button class="btn big" style="width:100%" data-action="login">Prijava</button>
          <p class="small muted" style="margin:14px 0 0;text-align:center">Nimate računa? <button class="btn link" data-action="register">Ustvarite ga</button></p>
          <div class="secure">${icon('lock')}Varna prijava. Podatki se prenašajo šifrirano.</div>
          <div class="devnote"><b>Prototip:</b> prijava prek Keycloak (realm <code>ais10</code>, odjemalec <code>customer-portal</code>, PKCE). V mocku »Prijava« prijavi testno stranko <b>stranka1</b>, »Ustvarite ga« novo stranko brez vlog.</div>
        </div>
      </section></div>`;
    },

    overview() {
      const by = statuses => state.applications.filter(a => statuses.includes(a.status)).sort((x, y) => y.createdAt.localeCompare(x.createdAt));
      const todo = [...by(['CAKA_DOPOLNITEV']), ...by(['PONUDBA'])];
      const insured = by(['SKLENJENO']);
      const ongoing = by(['ODDANA', 'V_OBRAVNAVI', 'SPREJETA']);
      const closed = by(['ZAVRNJENA', 'ZAPRTA', 'POTEKLA']);
      return `<div class="container">
        <div class="hello"><div><h1>Pozdravljeni, ${esc(firstName())}</h1>
          <p class="muted" style="margin:6px 0 0">${todo.length ? (todo.length === 1 ? 'Ena zadeva čaka na vaš odziv.' : `Zadeve, ki čakajo na vaš odziv: ${todo.length}.`) : 'Trenutno od vas ne potrebujemo ničesar.'}</p></div>
          <a class="btn primary big" href="#/nova" data-action="nav-new-application">${icon('plus')}Zavaruj vozilo</a></div>
        ${todo.length ? `<section class="section"><h2>Čaka na vas</h2><div class="todo">${todo.map(todoCard).join('')}</div></section>` : ''}
        <section class="section"><h2>Moja zavarovanja</h2>
          ${insured.length ? `<div class="policies">${insured.map(policyCard).join('')}</div>`
            : `<div class="card empty">Še nimate sklenjenega zavarovanja. <a href="#/nova" data-action="nav-new-application">Zavarujte vozilo</a></div>`}</section>
        ${ongoing.length ? `<section class="section"><h2>V obdelavi</h2><div class="rows">${ongoing.map(row).join('')}</div></section>` : ''}
        ${closed.length ? `<section class="section">${details('closed', 'show-closed-applications', `Zaključene vloge (${closed.length})`, `<div class="rows">${closed.map(row).join('')}</div>`)}</section>` : ''}
      </div>`;
    },

    application(id) {
      const a = app(id);
      if (!a) return `<div class="container narrow"><div class="card empty">Vloge ni. <a href="#/">Nazaj na pregled</a></div></div>`;
      a.history.forEach(h => setTimeout(() => { delete h.fresh; }, 1800));
      const docs = [...a.documents].sort((x, y) => x.round - y.round);
      return `<div class="container narrow">
        <a class="back" href="#/" data-action="nav-home">${icon('back')}Pregled</a>
        <div class="detail-head"><div><h1>${esc(vehicleName(a))}</h1><div class="vehicle">${plate(a)}<span class="muted">${coverage(a)}</span></div></div>${pill(a)}</div>
        ${progressBar(a)}
        ${a.justSubmitted ? `<div class="notice ok">${icon('check')}<div><b>Hvala, vlogo smo prejeli.</b> Obdelava se je že začela. Stran lahko zaprete; ko bo ponudba pripravljena, vas obvestimo v Sporočilih.</div></div>` : ''}
        ${mainCard(a)}
        <section class="card" style="margin-top:16px">
          ${details(`docs-${a.id}`, 'show-documents', `Oddani dokumenti (${docs.length})`, `<ul class="doc-list">${docs.map(d => `<li>${icon(d.kind === 'fotografija' ? 'camera' : 'file')}
              <div class="grow">${esc(KIND[d.kind])}${d.view ? ' · ' + VIEW[d.view] : ''}<small>${esc(d.fileName)} · ${size(d.sizeBytes)}${d.round ? ' · dopolnitev' : ''}</small></div>
              <button class="btn small" data-action="download-document" data-id="${a.id}" data-doc="${d.id}" aria-label="Prenesi ${esc(d.fileName)}">${icon('download')}</button></li>`).join('')}</ul>`)}
          ${details(`hist-${a.id}`, 'show-history', 'Zgodovina vloge', `<ol class="timeline">${[...a.history].reverse().map(h => `<li class="${h.fresh ? 'fresh' : ''}"><time>${dateTime(h.at)}</time><span>${esc(h.text)}</span></li>`).join('')}</ol>`)}
          <div class="meta-line">Številka vloge ${esc(a.reference)} · oddana ${dateTime(a.createdAt)}</div>
        </section>
      </div>`;
    },

    newApplication() {
      const d = state.draft;
      const isCasco = d.insuranceType === 'AO+KASKO';
      const titles = ['Zavarovanje', 'Vaše vozilo', 'Dokumenti', 'Pregled in oddaja'];
      const photosDone = PHOTOS.filter(p => d.files[p.slot]).length;
      const option = (name, value, on, title, text, bullets) => `<label class="option ${on ? 'on' : ''}">
          <input type="radio" name="${name}" value="${value}" data-action="${name === 'type' ? 'choose-insurance-type' : 'choose-deductible'}" ${on ? 'checked' : ''}>
          <span class="radio"></span><b>${title}</b><span class="muted small">${text}</span>
          ${bullets ? `<ul>${bullets.map(b => `<li>${icon('check')}${b}</li>`).join('')}</ul>` : ''}</label>`;
      let body;
      if (d.step === 1) body = `<h2>Kakšno zavarovanje želite?</h2><p class="muted">Izbiro lahko pred oddajo še spremenite.</p>
          <div class="options">
            ${option('type', 'AO', !isCasco, 'Obvezno zavarovanje (AO)', 'Krije škodo, ki jo z vozilom povzročite drugim.', ['Zakonsko obvezno za vsako vozilo', 'Fotografije vozila niso potrebne'])}
            ${option('type', 'AO+KASKO', isCasco, 'AO in kasko', 'Krije tudi škodo na vašem vozilu.', ['Priporočljivo za novejša vozila', 'Potrebnih je 5 fotografij vozila'])}
          </div>
          ${isCasco ? `<div style="margin-top:26px"><h3>Franšiza pri kasku</h3>
            <p class="muted small" style="margin:4px 0 12px">Franšiza je del škode, ki ga krijete sami. Višja franšiza pomeni nižjo premijo.</p>
            <div class="segmented">${[0, 1, 2].map(v => option('ded', v, d.deductible === v, `${v} %`, ['brez franšize', 'priporočeno', 'najnižja premija'][v])).join('')}</div></div>` : ''}`;
      else if (d.step === 2) body = `<h2>Povejte nam o vozilu</h2>
          <p class="muted">S svojimi besedami napišite, za katero vozilo želite zavarovanje in od kdaj. Ostale podatke preberemo iz dokumentov.</p>
          <label class="field"><span>Vaše sporočilo</span>
            <textarea data-action="enter-application-text" placeholder="Npr. Prosim za zavarovanje za mojo Škodo Fabio, LJ 77-DEM, od 1. 1. 2027.">${esc(d.text)}</textarea></label>
          <div class="examples"><span class="muted small" style="align-self:center">Dodaj:</span>
            ${['Zavarovanje naj velja od 1. 1. 2027.', 'Prehajam od druge zavarovalnice.'].map(t => `<button data-action="add-text-example" data-text="${t}">${t}</button>`).join('')}</div>`;
      else if (d.step === 3) body = `<h2>Dokumenti${isCasco ? ' in fotografije' : ''}</h2>
          <p class="muted">Fotografirate lahko kar s telefonom. Sprejmemo PDF, JPG ali PNG do 10 MB.</p>
          <div class="group-title first"><h3>Dokumenti</h3></div>
          <div class="uploads">${dropBox(DOCS.prometno_dovoljenje, d.files.prometno_dovoljenje, 'draft')}${dropBox(DOCS.potrdilo_o_skodnem_dogajanju, d.files.potrdilo_o_skodnem_dogajanju, 'draft')}</div>
          ${isCasco ? `<div class="group-title"><h3>Fotografije vozila</h3><span class="muted small">${photosDone} od 5</span></div>
            <p class="muted small" style="margin-top:-4px">Celotno vozilo naj bo v kadru, pri dnevni svetlobi. Na fotografiji števca naj bo vidno stanje kilometrov.</p>
            <div class="photos">${PHOTOS.map(p => photoTile(p, d.files[p.slot])).join('')}</div>` : ''}
          <div class="group-title"><h3>Druga priloga <span class="tag opt">neobvezno</span></h3></div>
          <div class="uploads">${dropBox(DOCS.priloga, d.files.priloga, 'draft')}</div>
          <div style="margin-top:18px"><button class="demo-chip" data-action="fill-sample-documents">Demo: dodaj vzorčne datoteke</button></div>`;
      else {
        const files = [DOCS.prometno_dovoljenje, DOCS.potrdilo_o_skodnem_dogajanju, ...PHOTOS.map(p => ({ ...p, label: 'Fotografija ' + p.label.toLowerCase() })), DOCS.priloga].filter(f => d.files[f.slot]);
        const missingPhotos = isCasco ? 5 - photosDone : 0;
        body = `<h2>Preverite in oddajte</h2><p class="muted">${state.loggedIn ? 'O vsakem koraku obdelave vas obvestimo v portalu.'
          : 'Ob oddaji se prijavite ali ustvarite račun, da boste lahko spremljali vlogo in prejeli ponudbo.'}</p>
          <dl class="summary">
            <div class="block"><dt>Zavarovanje</dt><dd>${isCasco ? `AO in kasko, franšiza ${d.deductible} %` : 'Obvezno zavarovanje (AO)'}</dd><button class="btn link" data-action="wizard-edit-step" data-step="1">Uredi</button></div>
            <div class="block"><dt>Vaše sporočilo</dt><dd>${esc(d.text)}</dd><button class="btn link" data-action="wizard-edit-step" data-step="2">Uredi</button></div>
            <div class="block"><dt>Dokumenti</dt><dd><div class="files">${files.map(f => `<span>${esc(f.label)}</span>`).join('')}</div></dd><button class="btn link" data-action="wizard-edit-step" data-step="3">Uredi</button></div>
          </dl>
          ${!d.files.potrdilo_o_skodnem_dogajanju ? `<div class="notice warn">${icon('alert')}<div>Potrdila o škodnem dogajanju niste dodali. Vlogo lahko oddate tudi brez njega, vendar vas bomo zanj prosili pozneje.</div></div>` : ''}
          ${missingPhotos ? `<div class="notice warn">${icon('alert')}<div>Manjka še ${missingPhotos} od 5 fotografij vozila. Za kasko jih potrebujemo, zato vas bomo zanje prosili pozneje.</div></div>` : ''}
          <label class="confirm"><input type="checkbox" data-action="confirm-truthful" ${d.truthful ? 'checked' : ''}><span>Potrjujem, da so podatki resnični in da sem lastnik ali vpisani uporabnik vozila.</span></label>`;
      }
      const nextDisabled = (d.step === 2 && !d.text.trim()) || (d.step === 3 && !d.files.prometno_dovoljenje);
      const nav = `<div class="wiz-nav">
          ${d.step > 1 ? `<button class="btn" data-action="wizard-back">${icon('back')}Nazaj</button>` : '<span></span>'}
          ${d.step < 4 ? `<button class="btn primary" data-action="wizard-next" ${nextDisabled ? 'disabled' : ''}>Naprej${icon('chevron')}</button>`
            : `<button class="btn primary big" data-action="submit-application" ${d.truthful ? '' : 'disabled'}>Oddaj vlogo</button>`}</div>`;
      return `<div class="container">
        <a class="back" href="#/" data-action="cancel-new-application">${icon('back')}Prekliči</a>
        <h1 style="margin-bottom:22px">Zavarujte vozilo</h1>
        <div class="wizard">
          <div>
            <div class="wiz-progress"><span class="label">Korak ${d.step} od 4 · ${titles[d.step - 1]}</span><div class="bar"><i style="width:${d.step * 25}%"></i></div></div>
            <section class="card">${body}${nav}</section>
          </div>
          <aside class="card aside"><h3>Kaj potrebujete</h3><ul>
            <li>${icon('file')}<span><b>Prometno dovoljenje</b><br><span class="muted small">PDF, sken ali fotografija</span></span></li>
            <li>${icon('file')}<span><b>Potrdilo o škodnem dogajanju</b><br><span class="muted small">dobite ga pri dosedanji zavarovalnici</span></span></li>
            ${isCasco ? `<li>${icon('camera')}<span><b>5 fotografij vozila</b><br><span class="muted small">spredaj, zadaj, levo, desno in števec</span></span></li>` : ''}
          </ul><p class="note">Podatkov o vozilu in vozniku vam ni treba prepisovati, preberemo jih iz dokumentov.</p>
          ${state.loggedIn ? '' : `<p class="note" style="margin-top:12px">Prijava za izpolnjevanje ni potrebna. Račun ustvarite ob oddaji; vloga ostane izpolnjena.</p>`}</aside>
        </div>
      </div>`;
    },

    inbox(id) {
      const msgs = [...state.messages].sort((x, y) => y.at.localeCompare(x.at));
      const sel = msgs.find(m => m.id === id) || null;
      if (sel && !sel.read) { sel.read = true; api.call('POST', `/api/v1/me/messages/${sel.id}/read`); }
      const a = sel && app(sel.applicationId);
      const kindIcon = { offer: 'shield', supplement: 'file', policy: 'check', rejection: 'alert' };
      const cta = sel && a ? (a.status === 'CAKA_DOPOLNITEV' && sel.kind === 'supplement' ? 'Dopolni vlogo'
        : a.status === 'PONUDBA' && sel.kind === 'offer' ? 'Poglej ponudbo'
        : sel.kind === 'policy' ? 'Odpri polico' : 'Odpri vlogo') : null;
      return `<div class="container">
        <div class="page-head"><div><h1>Sporočila</h1><p>Obvestila o vaših vlogah in zavarovanjih.</p></div></div>
        <div class="inbox">
          <div class="rows"><ul class="msg-list">${msgs.map(m => `<li><a href="#/sporocila/${m.id}" data-action="open-message" class="${m.read ? '' : 'unread'} ${sel?.id === m.id ? 'sel' : ''}">
              <span class="msg-icon ${m.kind}">${icon(kindIcon[m.kind] || 'mail')}</span>
              <span><div class="subj">${esc(m.subject)}</div><time>${dateTime(m.at)}</time></span></a></li>`).join('') || '<li class="empty">Ni sporočil.</li>'}</ul></div>
          <section class="card reader">${sel ? `<span class="msg-icon ${sel.kind}">${icon(kindIcon[sel.kind] || 'mail')}</span>
              <h2>${esc(sel.subject)}</h2><p class="muted small">${dateTime(sel.at)}${a ? ' · ' + esc(vehicleName(a)) : ''}</p>
              <p class="body">${esc(sel.body)}</p>
              <div class="actions"><a class="btn primary" href="#/vloga/${sel.applicationId}" data-action="open-application">${cta}${icon('chevron')}</a>
                <button class="btn link" data-action="mark-message-unread" data-id="${sel.id}">Označi kot neprebrano</button></div>`
            : `<div class="empty">${icon('mail')}<p style="margin-top:8px">Izberite sporočilo.</p></div>`}</section>
        </div>
      </div>`;
    },
  };

  // ---------- demo tools (mock only) ---------------------------------------------------------------------------
  const renderSimulator = () => {
    const open = state.applications.filter(a => !FINAL.includes(a.status));
    const b = (event, a, label) => `<button data-action="sim" data-event="${event}" data-id="${a.id}">${label}</button>`;
    $('#sim').innerHTML = `<p><b style="color:#fff">Demo orodja (samo mock)</b><br>Gumbi sprožijo dogodke, ki jih bo strežnik pošiljal prek SignalR (<code>/hubs/customer</code>).
        Povezava: <code>${hub.state}</code></p>
      ${open.map(a => `<h4>${esc(vehicleName(a))} · ${STATUS[a.status].label}</h4><div class="row2">
        ${['ODDANA', 'V_OBRAVNAVI'].includes(a.status) && a.progress !== 'pregled' ? b('progress', a, 'ApplicationUpdated (naslednji korak)') + b('review', a, '→ pregled pri tehniku') : ''}
        ${['ODDANA', 'V_OBRAVNAVI', 'CAKA_DOPOLNITEV'].includes(a.status) ? b('supplement', a, 'SupplementRequested') + b('offer', a, 'OfferReady') + b('reject', a, 'ApplicationRejected') : ''}
        ${a.status === 'CAKA_DOPOLNITEV' ? b('close', a, 'ApplicationClosed (7 dni)') : ''}
        ${a.status === 'PONUDBA' ? b('expire', a, 'OfferExpired (30 dni)') : ''}
        ${a.status === 'SPREJETA' ? b('policy', a, 'PolicyIssued') : ''}
      </div>`).join('') || '<p>Ni odprtih vlog.</p>'}
      <h4>Povezava in podatki</h4><div class="row2"><button data-action="sim-drop">Prekini povezavo za 3 s</button><button data-action="sim-reset">Ponastavi demo</button></div>`;
  };

  // ---------- render + routing ---------------------------------------------------------------------------------
  const route = () => {
    const [, page = '', id] = location.hash.split('/');
    return { page, id };
  };

  const updateBadge = () => {
    const n = state.messages.filter(m => !m.read).length;
    $('#unread').hidden = !n;
    $('#unread').textContent = n;
  };

  const render = () => {
    const { page, id } = route();
    document.querySelectorAll('[data-auth]').forEach(el => { el.hidden = (el.dataset.auth === 'user') !== state.loggedIn; });
    $('#sim-toggle').hidden = !state.loggedIn;
    // guests see the landing page and may fill in the wizard; everything else needs an account (authGuard)
    if (!state.loggedIn) { $('#sim').hidden = true; $('#view').innerHTML = page === 'nova' ? views.newApplication() : views.login(); return; }
    $('#user-name').textContent = state.customer.name;
    $('#menu-name').textContent = state.customer.name;
    $('#menu-email').textContent = state.customer.email;
    $('#avatar').textContent = state.customer.name.split(' ').map(p => p[0]).join('');
    const nav = page === 'sporocila' ? 'sporocila' : page === 'nova' ? 'nova' : 'pregled';
    document.querySelectorAll('[data-nav]').forEach(a => a.classList.toggle('active', a.dataset.nav === nav));
    // the overview has its own big call to action, the wizard is the action itself
    $('#header-cta').hidden = ['', 'pregled', 'nova'].includes(page);
    $('#view').innerHTML = page === 'vloga' ? views.application(id)
      : page === 'nova' ? views.newApplication()
      : page === 'sporocila' ? views.inbox(id)
      : views.overview();
    updateBadge();
    if (!$('#sim').hidden) renderSimulator();
  };

  // ---------- actions ------------------------------------------------------------------------------------------
  const readFile = (scope, slot, appId, file) => {
    if (!file) return;
    const target = scope === 'draft' ? state.draft.files : state.supplementDraft[appId].files;
    target[slot] = { name: file.name, size: file.size, type: file.type };
    render();
  };

  const docFromSlot = (slot, f, round) => ({
    id: uuid(), round, kind: slot.startsWith('foto') ? 'fotografija' : slot, view: slot.startsWith('foto') ? slot.slice(5) : undefined, fileName: f.name, sizeBytes: f.size,
  });

  // Keycloak sign-in or registration (authorization code + PKCE). The wizard draft survives the redirect:
  // in Angular it is kept in sessionStorage, the files in IndexedDB. In the mock 'register' signs in a new customer without applications.
  const signIn = mode => {
    api.call('GET', mode === 'register'
      ? 'keycloak: /realms/ais10/protocol/openid-connect/registrations?client_id=customer-portal&code_challenge_method=S256'
      : 'keycloak: /realms/ais10/protocol/openid-connect/auth?client_id=customer-portal&code_challenge_method=S256');
    if (mode === 'register') {
      state.customer = { id: 'S-2002', name: 'Nina Novak', email: 'nina.novak@ais10.test' };
      state.applications = [];
      state.messages = [];
    }
    state.loggedIn = true;
    hub.start().then(() => api.call('WS', '/hubs/customer (access_token)'));
    api.call('GET', '/api/v1/me/applications');
    api.call('GET', '/api/v1/me/messages');
  };

  const submitDraft = () => {
    const d = state.draft;
    const id = uuid();
    const reference = `VL-2026-${String(160 + state.applications.length).padStart(4, '0')}`;
    api.call('POST', '/api/v1/applications (multipart, Idempotency-Key, Bearer token)', { insuranceType: d.insuranceType, deductible: d.deductible, parts: ['vloga', ...Object.keys(d.files)] });
    const files = Object.entries(d.files);
    const a = {
      id, reference, createdAt: now(), insuranceType: d.insuranceType, deductible: d.insuranceType === 'AO' ? null : d.deductible,
      vehicle: { make: '', model: '', registration: '' }, status: 'ODDANA', reviewed: false, justSubmitted: true,
      documents: [{ id: uuid(), round: 0, kind: 'vloga', fileName: 'vloga.txt', sizeBytes: d.text.length }].concat(files.map(([slot, f]) => docFromSlot(slot, f, 0))),
      history: [{ at: now(), text: `Vloga oddana (${files.length + 1} dokumentov)` }],
    };
    state.applications.push(a);
    state.draft = newDraft();
    location.hash = `#/vloga/${id}`;
    runProcess(a);
  };

  const actions = {
    login() {
      signIn('login');
      if (route().page !== 'nova') location.hash = '#/';   // a guest in the wizard keeps the draft and stays there
      render();
    },
    register() {
      signIn('register');
      if (route().page !== 'nova') location.hash = '#/';
      render();
      toast('Račun je ustvarjen', `Dobrodošli, ${firstName()}.`, null, 'check');
    },
    logout() {
      hub.stop();
      state.loggedIn = false;
      state.draft = newDraft();
      $('#user-menu').hidden = true;
      $('#toasts').innerHTML = '';
      location.hash = '#/';
      render();
    },
    'toggle-user-menu'() { $('#user-menu').hidden = !$('#user-menu').hidden; },
    'choose-insurance-type'(el) { state.draft.insuranceType = el.value; render(); },
    'choose-deductible'(el) { state.draft.deductible = Number(el.value); render(); },
    'add-text-example'(el) { state.draft.text = (state.draft.text.trim() + ' ' + el.dataset.text).trim(); render(); },
    'wizard-next'() { state.draft.step++; render(); window.scrollTo(0, 0); },
    'wizard-back'() { state.draft.step--; render(); window.scrollTo(0, 0); },
    'wizard-edit-step'(el) { state.draft.step = Number(el.dataset.step); render(); window.scrollTo(0, 0); },
    'cancel-new-application'() { state.draft = newDraft(); },
    'confirm-truthful'(el) { state.draft.truthful = el.checked; render(); },
    'fill-sample-documents'() {
      const sample = { prometno_dovoljenje: ['prometno_dovoljenje.pdf', 44429], potrdilo_o_skodnem_dogajanju: ['potrdilo_o_skodnem_dogajanju.pdf', 44469],
        foto_spredaj: ['foto_spredaj.jpg', 112808], foto_zadaj: ['foto_zadaj.jpg', 103944], foto_levo: ['foto_levo.jpg', 121113], foto_desno: ['foto_desno.jpg', 124697], foto_stevec: ['foto_stevec.jpg', 82360] };
      Object.entries(sample).forEach(([slot, [name, size]]) => {
        if (!slot.startsWith('foto') || state.draft.insuranceType === 'AO+KASKO') state.draft.files[slot] = { name, size };
      });
      render();
    },
    'remove-document'(el) {
      const target = el.dataset.scope === 'draft' ? state.draft.files : state.supplementDraft[el.dataset.id].files;
      delete target[el.dataset.slot];
      render();
    },
    'submit-application'() {
      if (state.loggedIn) { submitDraft(); return; }
      modal(`<h2>Za oddajo se prijavite ali ustvarite račun</h2>
        <p class="muted">Vloga ostane izpolnjena. Z računom spremljate obdelavo, odgovorite na morebitno dopolnitev ter prejmete ponudbo in polico.</p>
        <div style="display:grid;gap:10px;margin:20px 0 6px">
          <button class="btn primary big" data-action="register-and-submit">Ustvari račun in oddaj vlogo</button>
          <button class="btn big" data-action="login-and-submit">Imam račun, prijava in oddaja</button>
        </div>
        <p class="small muted" style="margin:10px 0 0">Za račun potrebujete e-pošto in geslo. Podatkov o vozilu ne vpisujete znova.</p>
        <div class="devnote"><b>Prototip:</b> oba gumba vodita na Keycloak (registracija ali prijava) in nazaj; osnutek se med preusmeritvijo hrani v brskalniku. V mocku »Ustvari račun« prijavi novo stranko brez vlog, »Prijava« testno stranko stranka1.</div>
        <div class="actions" style="justify-content:flex-end;margin-top:16px"><button class="btn" data-action="cancel-auth-submit">Nazaj na vlogo</button></div>`);
    },
    'register-and-submit'() {
      closeModal();
      signIn('register');
      submitDraft();
      toast('Račun je ustvarjen', `Dobrodošli, ${firstName()}. Vlogo smo prejeli.`, null, 'check');
    },
    'login-and-submit'() {
      closeModal();
      signIn('login');
      submitDraft();
    },
    'cancel-auth-submit'() { closeModal(); },
    'toggle-supplement-message'(el) { state.supplementDraft[el.dataset.id].noDoc = true; render(); $('[data-action="enter-supplement-message"]')?.focus(); },
    'send-supplement'(el) {
      const a = app(el.dataset.id);
      const draft = state.supplementDraft[a.id];
      api.call('POST', `/api/v1/applications/${a.id}/supplements (multipart, Idempotency-Key)`, { parts: Object.keys(draft.files).concat(draft.text ? ['sporocilo'] : []) });
      const round = a.supplement.round;
      Object.entries(draft.files).forEach(([slot, f]) => a.documents.push(docFromSlot(slot, f, round)));
      if (draft.text) a.documents.push({ id: uuid(), round, kind: 'sporocilo', fileName: 'sporocilo.txt', sizeBytes: draft.text.length });
      a.status = 'V_OBRAVNAVI'; a.progress = 'spis';
      addHistory(a, 'Dopolnitev poslana');
      delete state.supplementDraft[a.id];
      toast('Dopolnitev prejeta', 'Hvala. Vlogo nadaljujemo.', null, 'check');
      render();
      window.scrollTo(0, 0);
      runProcess(a, 'podatki');
    },
    'accept-offer'(el) {
      const a = app(el.dataset.id);
      modal(`<h2>Sprejem ponudbe</h2>
        <div class="vehicle"><b>${esc(vehicleName(a))}</b>${plate(a)}</div><p class="muted small" style="margin:4px 0 0">${coverage(a)} · ponudba ${esc(a.offer.number)}</p>
        <div class="total"><span>Letna premija</span><b>${money(a.offer.total)}</b></div>
        <label class="confirm"><input type="checkbox" data-action="agree-terms"><span>Strinjam se z <button class="btn link" data-action="open-terms">zavarovalnimi pogoji</button>.</span></label>
        <p class="small muted" style="margin:14px 0 20px">Po sprejemu izdamo polico in jo pošljemo v Sporočila. Plačilo premije ni del prototipa.</p>
        <div class="actions" style="justify-content:flex-end"><button class="btn" data-action="cancel-accept-offer">Prekliči</button>
        <button class="btn primary" data-action="confirm-accept-offer" data-id="${a.id}" disabled>Sprejmem ponudbo</button></div>`);
    },
    'agree-terms'(el) { $('[data-action="confirm-accept-offer"]').disabled = !el.checked; },
    'open-terms'() { toast('Zavarovalni pogoji', 'V mocku dokumenta ni; v aplikaciji se odpre PDF pogojev.'); },
    'cancel-accept-offer'() { closeModal(); },
    'confirm-accept-offer'(el) {
      const a = app(el.dataset.id);
      api.call('POST', `/api/v1/me/applications/${a.id}/offer/acceptance`, { offerNumber: a.offer.number, termsAccepted: true });
      closeModal();
      a.status = 'SPREJETA';
      addHistory(a, 'Ponudba sprejeta');
      render();
      window.scrollTo(0, 0);
      setTimeout(() => server.policy(a), 2500);
    },
    'download-document'(el) { api.call('GET', `/api/v1/applications/${el.dataset.id}/documents/${el.dataset.doc}/content`); toast('Prenos', 'Dokument se prenaša (v mocku ni datoteke).', null, 'download'); },
    'download-offer'(el) { api.call('GET', `/api/v1/me/applications/${el.dataset.id}/offer/document`); toast('Prenos', 'Ponudba v PDF (v mocku ni datoteke).', null, 'download'); },
    'download-policy'(el) { api.call('GET', `/api/v1/me/applications/${el.dataset.id}/policy/document`); toast('Prenos', 'Polica v PDF (v mocku ni datoteke).', null, 'download'); },
    'mark-message-unread'(el) {
      const m = state.messages.find(x => x.id === el.dataset.id);
      m.read = false;
      api.call('DELETE', `/api/v1/me/messages/${m.id}/read`);
      location.hash = '#/sporocila';
    },
    'toggle-simulator'() { $('#sim').hidden = !$('#sim').hidden; if (!$('#sim').hidden) renderSimulator(); },
    sim(el) {
      const a = app(el.dataset.id);
      const order = progressOrder(a);
      const next = !a.progress || a.status === 'ODDANA' ? 'spis' : order[Math.min(order.indexOf(a.progress) + 1, order.length - 1)];
      ({
        progress: () => server.progress(a, next), review: () => server.progress(a, 'pregled'),
        supplement: () => server.supplement(a), offer: () => server.offer(a), reject: () => server.reject(a),
        close: () => server.close(a), expire: () => server.expire(a), policy: () => server.policy(a),
      })[el.dataset.event]();
      if (hub.state !== 'Connected') toast('Simulacija', 'Povezava je prekinjena, dogodek se ni prenesel.');
    },
    'sim-drop'() { hub.simulateDrop(3000); },
    'sim-reset'() { const logged = state.loggedIn; resetState(); state.loggedIn = logged; location.hash = '#/'; render(); },
  };

  document.addEventListener('click', e => {
    if (e.target === $('#modal')) { closeModal(); return; }
    if (!$('#user-menu').hidden && !e.target.closest('.user')) $('#user-menu').hidden = true;
    const el = e.target.closest('[data-action]');
    if (!el || el.matches('input, select, textarea')) return;
    const handler = actions[el.dataset.action];
    if (handler) { if (el.tagName === 'BUTTON') e.preventDefault(); handler(el); }
  });
  document.addEventListener('change', e => {
    const el = e.target.closest('[data-action]');
    if (!el) return;
    if (el.dataset.action === 'upload-document') readFile(el.dataset.scope, el.dataset.slot, el.dataset.id, el.files[0]);
    else if (actions[el.dataset.action]) actions[el.dataset.action](el);
  });
  document.addEventListener('input', e => {
    const el = e.target;
    if (el.dataset.action === 'enter-application-text') {
      state.draft.text = el.value;
      const next = $('[data-action="wizard-next"]');
      if (next) next.disabled = !el.value.trim();
    } else if (el.dataset.action === 'enter-supplement-message') {
      state.supplementDraft[el.dataset.id].text = el.value;
      const send = $('[data-action="send-supplement"]');
      if (send) send.disabled = !supplementReady(app(el.dataset.id));
    }
  });
  document.addEventListener('keydown', e => { if (e.key === 'Escape' && !$('#modal').hidden) closeModal(); });
  // remember which <details> are open across re-renders
  document.addEventListener('toggle', e => { if (e.target.dataset?.key) state.open[e.target.dataset.key] = e.target.open; }, true);
  // drag and drop onto a document slot or photo tile
  document.addEventListener('dragover', e => { const s = e.target.closest('[data-drop]'); if (s) { e.preventDefault(); s.classList.add('drag'); } });
  document.addEventListener('dragleave', e => { const s = e.target.closest('[data-drop]'); if (s) s.classList.remove('drag'); });
  document.addEventListener('drop', e => {
    const s = e.target.closest('[data-drop]');
    if (!s) return;
    e.preventDefault();
    readFile(s.dataset.drop, s.dataset.slot, s.dataset.id, e.dataTransfer.files[0]);
  });
  window.addEventListener('hashchange', () => { render(); window.scrollTo(0, 0); });

  $('#brand-mark').innerHTML = icon('shield');
  resetState();
  render();
})();
