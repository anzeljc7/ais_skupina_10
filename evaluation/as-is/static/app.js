"use strict";
const $ = s => document.querySelector(s);
const root = $("#root"), dialog = $("#dialog"), tools = $("#tools");
const esc = x => String(x ?? "").replace(/[&<>"']/g, c => ({"&":"&amp;","<":"&lt;",">":"&gt;",'"':"&quot;","'":"&#39;"}[c]));
const paths = {
  book:'M12 6Q7 3 2 5v15q5-2 10 1 5-3 10-1V5q-5-2-10 1v15',
  arrow:'M4 12h16m-6-6 6 6-6 6',
  file:'M14 2H5v20h14V7l-5-5v6h5M8 12h8m-8 4h6',
  car:'m3 11 3-6h12l3 6v8h-3v-2H6v2H3zm0 0h18M6 14h2m8 0h2',
  mail:'M3 5h18v14H3zM3 6l9 7 9-7M15 16h6m-3-3v6',
  check:'m12 2 9 4v6q0 6-9 10-9-4-9-10V6zM8 12l3 3 5-6',
  pause:'M8 5v14m8-14v14', close:'M6 6l12 12M6 18 18 6',
  open:'M14 4h6v6m0-6L9 15M10 5H4v15h15v-6',
  clock:'M12 7v5l4 2M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0'
};
const icon = (id,size=18) => `<svg width="${size}" height="${size}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="${paths[id]}"/></svg>`;
const btn = (act,label,cls="") => `<button type="button" class="${cls}" data-act="${act}">${label}</button>`;
const stages = {review:"Pregled",entry:"Prepis",registry:"Registri",technician:"Tehnik",premium:"Premija",offer:"Ponudba"};
const outcomes = {PONUDBA:"Ponudba",PONUDBA_BREZ_KASKA:"Samo AO",ZAVRNJENA_NEVELJAVNA:"Zavrnitev",CAKA_DOPOLNITEV:"Čaka na dopolnitev",ZAPRTA_NEPOPOLNA:"Zaprta vloga"};
const labels = {notes:"Opombe ob pregledu",duplicate:"Obe sporočili predstavljata isto vlogo?",name:"Ime in priimek",birth:"Datum rojstva",license:"Datum izpita",registration:"Registrska oznaka",vin:"VIN",make:"Znamka",model:"Model",first:"Prva registracija",power:"Moč (kW)",km:"Navedeni kilometri",insurance:"Vrsta zavarovanja",deductible:"Franšiza (%)",class:"Razred na potrdilu",claims:"Škode v petih letih",checks:"Primerjava z registroma",risk:"Tveganje ali neskladje?",issues:"Razlogi za pregled",photoPlate:"Oznaka na fotografiji",photoKm:"Odčitek števca (km)",condition:"Stanje",damage:"Poškodbe in manjkajoči pogledi",value:"Ocena vrednosti (€)",decision:"Odločitev tehnika",opinion:"Utemeljitev in morebitni popravki",work:"Osnova, faktorji in postopek",ao:"AO (€)",casco:"Kasko (€)",recipient:"Prejemnik",car:"Vozilo in registrska oznaka",coverage:"Kritje v ponudbi",offerAo:"AO v ponudbi (€)",offerCasco:"Kasko v ponudbi (€)",total:"Letna premija skupaj (€)",message:"Besedilo ponudbe",reason:"Kaj naj stranka dopolni?",agent:"Zastopnik",technician:"Tehnik"};
const kinds = {"AO":"AO","AO+KASKO":"AO + kasko"};
let run=null, homeData, docIndex=0, offset=0, timer, saveTimer, dirty=false, busy=false, queue=Promise.resolve();
$("#help").innerHTML=icon("book")+"Protokol";
const duration = sec => [Math.floor(sec/3600), Math.floor(sec%3600/60),Math.floor(sec%60)].map(n=>String(n).padStart(2,"0")).join(":");
const fmt = n => Number(n).toLocaleString("sl-SI",{maximumFractionDigits:2});
const tag = text => `<span class="tag">${text}</span>`;
function error(e) {
  const box=$("#toast");
  (dialog.open ? dialog : document.body).append(box);
  box.hidden=false; box.textContent=e.message || String(e);
  clearTimeout(timer); timer=setTimeout(()=>box.hidden=true,5500);
}
async function api(path, data={}) {
  const response=await fetch("/api/"+path,{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify(data)});
  const body=await response.json();
  if (!response.ok) throw Error(body.error);
  return body;
}
function modal(title,html) {
  document.body.append($("#toast"));
  dialog.innerHTML=`<div class="spread"><h2>${title}</h2><button class="plain" data-act="cancel" aria-label="Zapri">${icon("close")}</button></div>${html}`;
  dialog.showModal();
}
dialog.addEventListener("close",()=>document.body.append($("#toast")));
function confirmBox(title, intro, action, label) {
  modal(title,`${intro}<div class="actions">${btn("cancel","Prekliči")}${btn(action,label,"primary")}</div>`);
}
function help() {
  modal("Protokol obravnave",`<p>Vaje so ločene od končne meritve. Pri meritvi obdelaj vsako vlogo enkrat in brez vpogleda v rešitve.</p>
  <ol><li>Ob začetku zaženi uro. Preglej sporočila, prometno dovoljenje, potrdilo o škodah in pri kasku pet fotografij.</li>
  <li>Za manjkajoče ali neberljive podatke zahtevaj dopolnitev. Simuliran odgovor je takojšen. Če odgovora ni, se primer zaključi z ustreznim izidom.</li>
  <li>Prepiši podatke, kot so navedeni v dokumentih. Iz registra jih ne popravljaj v prepisu. Zapiši odstopanja posebej.</li>
  <li>Primerjaj vozilo, lastništvo, razred in škode. Vsak kasko in tvegan primer predaj drugemu članu.</li>
  <li>Tehnik pregleda dokaze, oceni vozilo in utemelji odločitev. Zastopnik po vrnitvi uporabi potrjene podatke.</li>
  <li>Izračunaj premijo po tarifi in ročno izpolni ponudbo. Po zaključku vnosov ni mogoče popravljati.</li></ol>
  <div class="warn">Ob odmoru klikni Premor. Zapiranje zavihka ure ne ustavi. Predaje in čas med vlogami se ne štejejo.</div>`);
}
function field(key,type="text",wide=false,placeholder="") {
  const v=run?.fields?.[key]??"";
  const attrs=`name="${key}" maxlength="3000" placeholder="${esc(placeholder)}"`;
  let input;
  if (typeof type==="object") input=`<select name="${key}"><option value="">Izberi …</option>${Object.entries(type).map(([k,t])=>`<option value="${esc(k)}" ${v===k?"selected":""}>${esc(t)}</option>`).join("")}</select>`;
  else if(type==="area") input=`<textarea ${attrs}>${esc(v)}</textarea>`;
  else input=`<input ${attrs} type="${type==="money"?"text":type}" ${type==="money"?'inputmode="decimal"':""} value="${esc(v)}">`;
  return `<label class="${wide?"wide":""}">${labels[key]}${input}</label>`;
}
const grid = (...parts)=>`<div class="grid">${parts.join("")}</div>`;
function table(rows) {
  return `<table>${rows.map(([k,v])=>`<tr><th>${esc(k)}</th><td>${esc(v)}</td></tr>`).join("")}</table>`;
}
const details = (label,html,open=false)=>`<details ${open?"open":""}><summary>${label}</summary>${html}</details>`;
const titles=[["V01","file","Osnovni primer","Pregled in prepis za AO"],["V04","car","AO in kasko","Fotografije in ocena vozila"],["V09","mail","Dopolnitev","Naknadni odgovor stranke"],["V15","check","Neskladje","Preverjanje in predaja"]];
async function home() {
  const data=await api("home");
  const active=data.runs.find(x=>x.status==="active");
  if(active) return render(await api("load",{key:active.key}));
  run=null; homeData=data; tools.innerHTML=""; root.className="";
  const study=data.runs.find(x=>x.key==="study");
  const history=data.runs.filter(x=>x.key!=="study");
  root.innerHTML=`<section class="hero"><div><div class="kicker">AS-IS &nbsp; / &nbsp; Avtomobilska zavarovanja</div>
    <h1>${study?.finished?"Meritev je zaključena":"Ročna obravnava vlog"}</h1>
    <p>${study?`Zaključenih vlog v končni meritvi: ${study.done} od 12.`:"V paru obdelajta 12 naključno razvrščenih vlog. Ura meri aktivni čas zastopnika in tehnika."}</p>
    ${btn(study?"load:study":"new:study",(study?(study.finished?"Odpri rezultate":"Nadaljuj meritev"):"Pripravi končno meritev")+icon("arrow"))}</div></section>
    <div class="section spread"><div><h2>Vaje</h2><p>Preizkusi postopek na razvojnih vlogah. Časi vaj ne štejejo v meritev.</p></div>
    ${btn("all","Vseh 12 vaj "+icon("arrow"))}</div>
    <div class="cards">${titles.map(([code,symbol,title,sub])=>`<button class="card" data-act="new:${code}">
      <div class="spread"><span class="tile">${icon(symbol,23)}</span>${tag(code)}</div>
      <div><h3>${title}</h3><p>${sub}</p></div><div class="spread go">Odpri vajo ${icon("arrow")}</div></button>`).join("")}</div>
    <section class="section"><h2>Zgodovina vaj</h2>${history.length?history.map(x=>`<div class="item spread"><div><strong>${x.practice} · ${esc(x.agent)}</strong><small>${new Date(x.created).toLocaleString("sl-SI")}</small></div>
    ${btn("load:"+x.key,x.finished?"Rezultati":"Nadaljuj")}</div>`).join(""):'<p>Tu se bodo prikazale začete in zaključene vaje.</p>'}</section>`;
}
function setup(code) {
  const formal=code==="study";
  confirmBox(formal?"Končna meritev":"Vaja "+code,`<p>Vnesi različni oznaki članov skupine, na primer začetnici. Oba uporabljata isti računalnik.</p>
  ${grid(field("agent"),field("technician"))}
  <div class="${formal?"warn":"note"}">${formal?"Izbor 12 vlog je enkraten. Po potrditvi ga ne moreš ponoviti. Ura začne teči šele ob odprtju prve vloge.":"Vajo lahko ponoviš. Ura začne teči ob odprtju vloge."}</div>`,"create:"+code,formal?"Potrdi izbor":"Pripravi vajo");
}
function tick() {
  const clock=$("#clock");
  if(clock && run) clock.textContent=duration((run.elapsed+Math.max(0,Date.now()+offset-run.start))/1000);
}
setInterval(tick,500);
function render(data) {
  run=data; offset=data.serverTime-Date.now(); dirty=false;
  root.className=""; tools.innerHTML="";
  if (data.finished) return report();
  const badge=data.formal?`Meritev · Vloga ${data.done+1} od 12`:"Vaja "+data.practice;
  const person=data.stage==="technician"?"Tehnik · "+data.technician:"Zastopnik · "+data.agent;
  if(data.status!=="active") {
    const hand=data.status==="handoff", paused=data.status==="paused";
    root.innerHTML=`<section class="panel center"><div class="kicker">${badge}</div>
    <h1>${hand?"Predaja primera":paused?"Meritev je ustavljena":data.done?"Naslednja vloga":"Vse je pripravljeno"}</h1>
    <p>${esc(person)} · ${stages[data.stage]||"Pregled"}</p>
    <div class="note">${hand?"Predaj računalnik naslednjemu izvajalcu. ":""}${data.status?"Aktivni čas do zdaj: "+duration(data.elapsed/1000)+". ":""}Ura miruje do odprtja vloge.</div>
    <div class="actions">${btn("home","Na začetno stran")}${btn(data.status?"resume":"start",(hand?"Prevzemi primer":paused?"Nadaljuj delo":"Začni obravnavo")+" "+icon("arrow"),"primary")}</div></section>`;
    return;
  }
  tools.innerHTML=`<small class="saved" id="saved">Shranjeno</small><span id="clock"></span>${btn("pause",icon("pause")+"Premor")}`;
  tick(); root.className="workspace";
  const s=data.stage;
  const date=new Date(data.date+"T12:00:00").toLocaleDateString("sl-SI");
  root.innerHTML=`<div class="spread"><h2>${badge}</h2><div class="row">${tag(esc(person))}<small>Oddano ${date} · Stranka ${esc(data.customer)}</small></div></div>
    <div class="steps">${Object.entries(stages).map(([key,title],i)=>`<span class="${key===s?"active":""}">${i+1} &nbsp;${title}</span>`).join("")}</div>
    <div class="split"><section class="panel docs"><div class="spread"><h3>Prejete priloge</h3><a class="btn plain" id="external" target="_blank" rel="noopener">${icon("open",16)} Odpri posebej</a></div>
    <div class="files">${data.docs.map((d,i)=>btn("doc:"+i,esc(docLabel(d)))).join("")}</div>
    <div class="preview"></div></section>
    <section class="panel" id="work">${stageContent(s)}</section></div>`;
  showDoc(Math.min(docIndex,data.docs.length-1));
}
function docLabel(d) {
  let name=d.name.split(".")[0].replace(/^potrdilo_o_skodnem_dogajanju/,"Potrdilo o škodah").replace("prometno_dovoljenje","Prometno").replace("foto_","").replace("stevec","števec").replace("sporocilo","Odgovor").replaceAll("_"," ");
  return (d.batch==="Oddaja"?"":d.batch+" · ")+name[0].toUpperCase()+name.slice(1);
}
async function showDoc(i) {
  docIndex=i;
  const el=$(".preview"), url=`/doc/${run.key}/${run.done}-${i}`;
  const doc=run.docs[i];
  $("#external").href=url;
  document.querySelectorAll(".files button").forEach((b,j)=>b.classList.toggle("active",i===j));
  el.scrollTop=0; el.scrollLeft=0;
  if(doc.name.endsWith(".txt")){
    el.innerHTML="<pre>Odpiram …</pre>";
    const text=await (await fetch(url)).text();
    if(docIndex===i && el.querySelector("pre")) el.querySelector("pre").textContent=text;
  } else if(doc.name.endsWith(".pdf")) el.innerHTML=`<iframe title="${esc(doc.name)}" src="${url}#view=FitH&toolbar=1"></iframe>`;
  else el.innerHTML=`<img src="${url}" alt="${esc(docLabel(doc))}" data-act="zoom" title="Klikni za povečavo">`;
}

function search(kind,title,hint){
  return details(title,`<div class="lookup"><input id="${kind}" aria-label="${title}" placeholder="${hint}">${btn("lookup:"+kind,"Poišči")}</div><div id="${kind}Result"></div>`,run.stage==="registry"||kind==="catalog");
}
async function lookup(kind){
  const res=await api("lookup",{key:run.key,kind,query:$("#"+kind).value});
  const names={vin:"VIN",make:"Znamka",model:"Model",first_registration:"Prva registracija",power_kw:"Moč (kW)",owner:"Lastnik",user:"Uporabnik",premium_class:"Premijski razred",claims:"Datumi škod"};
  $("#"+kind+"Result").innerHTML=Object.entries(res).map(([k,v])=>typeof v==="number"?`<p>${esc(k)} · ${fmt(v)} €</p>`:
    `<p>${esc(k)}</p>`+table(Object.entries(v).map(([a,b])=>[names[a]||a,Array.isArray(b)?b.join(", ")||"Brez škod":b]))).join("")||"<p>Ni zadetkov.</p>";
}
function calculator(){
  return `<div class="calc"><div class="row"><input aria-label="Računski izraz" id="expression" placeholder="npr. 120 × 0,85 + 10">${btn("calc","Izračunaj")}</div><output id="answer"></output></div>`;
}
function calculate(){
  const raw=$("#expression").value.replaceAll(",",".").replace(/[x×]/gi,"*").replaceAll("÷","/").replace(/\s/g,"");
  const groups=raw.match(/[+-]?[^+-]+/g)||[];
  if(!groups.length||groups.join("")!==raw) throw Error("Uporabi števila in znake + − * / brez oklepajev.");
  let sum=0;
  for(const g of groups){
    if(!/^[+-]?\d+(\.\d+)?([*/]\d+(\.\d+)?)*$/.test(g)) throw Error("Preveri izraz. Uporabi + - * / brez oklepajev.");
    const parts=g.split(/([*/])/);
    let value=Number(parts[0]);
    for(let i=1;i<parts.length;i+=2) value=parts[i]==="*"?value*Number(parts[i+1]):value/Number(parts[i+1]);
    sum+=value;
  }
  if(!Number.isFinite(sum)) throw Error("Neveljaven izračun.");
  $("#answer").textContent="= "+sum.toLocaleString("sl-SI",{maximumFractionDigits:8});
}
function tariff(){
  return details("Tarifa v1 · letna premija",`<p>Starost v dopolnjenih letih na dan oddaje. Voznik, mlajši od 24 let ali z izpitom manj kot 3 leta, ima faktor 1,30. Sicer je faktor 1.</p>
    <p><b>AO</b> = osnova × faktor razreda × faktor voznika.</p>
    ${table([["Moč do (kW)","55 / 75 / 100 / 130 / nad 130"],["Osnova (€)","220 / 270 / 330 / 410 / 520"],["Razredi 1–3","45 %"],["Razredi 4–14","50 % do 100 %, korak 5 odstotnih točk"],["Razredi 15–20","115 / 130 / 150 / 170 / 185 / 200 %"]])}
    <p>Razred iz evidence ali popravek tehnika. Brez zapisa velja 14. razred. Moč in datum prve registracije vzemi iz registra.</p>
    <p><b>Kasko</b> = vrednost × stopnja × faktor franšize × faktor voznika.</p>
    ${table([["Starost (leta)","0–2 / 3–5 / 6–10 / nad 10"],["Stopnja","2,8 / 3,4 / 4,2 / 5,2 %"],["Franšiza 0 / 1 / 2 %","1,15 / 1 / 0,90"]])}
    <p>Vsak del zaokroži na cent, polovico navzgor. Za ponudbo brez kaska vpiši 0.</p>`,true);
}
function stageContent(s){
  const f=run.fields, isTech=s==="technician";
  const request=run.requests.length<3 && ["review","entry","registry","technician"].includes(s);
  const logs=run.requests.length?details("Zahteve za dopolnitev ("+run.requests.length+"/3)",run.requests.map((r,i)=>`<p>${i+1}. ${esc(r.reason)}</p>`).join("")):"";
  const regs=search("vehicle","Register vozil","Registrska oznaka ali VIN")+search("claims","Evidenca škod","Šifra stranke");
  const summary=details("Podatki iz prepisa",table(Object.entries(f).filter(([k,v])=>v && !["work","ao","casco","offerAo","offerCasco","total","message","recipient","car","coverage"].includes(k)).map(([k,v])=>[labels[k],v])));
  let body="",actions="";
  if(s==="review"){
    body=`<h2>Preglej vlogo</h2><p>Preberi sporočilo in preveri priloge. Pri kasku preveri sprednji, zadnji, levi in desni pogled ter števec.</p>
      ${run.requests.length?'<div class="note">Prispela je dopolnitev. Preveri nove priloge.</div>':""}
      ${grid(field("notes","area",true,"Kaj manjka ali zahteva dodatno preverjanje?"),run.docs.some(d=>d.batch==="Drugo sporočilo")?field("duplicate",{da:"Da",ne:"Ne"},true):"")}`;
    actions=btn("next","Prepiši podatke "+icon("arrow"),"primary");
  } else if(s==="entry"){
    body=`<h2>Prepiši podatke</h2><p>Uporabi samo dokumente stranke. Če podatek manjka, pusti polje prazno in po potrebi zahtevaj dopolnitev.</p>
    ${grid(field("name","text",true),field("birth","date"),field("license","date"),field("registration"),field("vin"),field("make"),field("model"),field("first","date"),field("power","number"),field("km","number"),field("insurance",kinds),field("deductible",{"0":"0 %","1":"1 %","2":"2 %"}),field("class","number"),field("claims","number"))}`;
    actions=btn("back","Nazaj")+btn("next","Preveri registre "+icon("arrow"),"primary");
  } else if(s==="registry"){
    body=`<h2>Primerjaj podatke</h2>${summary}${regs}
    ${details("Kaj preveriti?", "<p>Preveri VIN, lastništvo ali uporabo, moč, prvo registracijo, potrdilo in škode. Upoštevaj tudi tri ali več škod v treh letih, tuje potrdilo in manjkajoč zapis. Kasko in tvegane primere predaj tehniku.</p>")}
    ${grid(field("checks","area",true,"Zapiši tudi razred iz evidence in podatke za izračun."),field("risk",{da:"Da",ne:"Ne"}),field("issues"))}`;
    actions=btn("back","Nazaj")+btn("handoff","Predaj tehniku","primary")+(f.insurance==="AO"?btn("next","Na izračun"):"");
  } else if(isTech){
    body=`<h2>Tehnični pregled</h2>${summary}<div class="note">${esc(f.checks)}\n${esc(f.issues)}</div>
    ${regs}${search("catalog","Katalog novih vozil","Znamka ali model")}
    ${details("Ocena vrednosti in tveganja",`<p>Cena novega vozila × starost × kilometri × stanje. Zaokroži na 100 €, polovico navzgor.</p>
    ${table([["0–5 polnih let","0,85 / 0,75 / 0,66 / 0,58 / 0,51 / 0,45"],["6–10 let","0,40 / 0,35 / 0,31 / 0,27 / 0,24"],["Nad 10 let","Za vsako nadaljnje leto −0,02 do najmanj 0,10"],["Kilometri","Števec / (15.000 × število let, vsaj 1 leto)"],["Do 0,7 / 1,3 / 1,8 / več","1,04 / 1 / 0,94 / 0,88"],["Odlično / dobro / slabše","1,03 / 1 / 0,92"]])}
    <p>Preveri ujemanje oznake, odstopanje km nad 10 %, poškodbe, manjkajoče poglede, starost nad 10 let in vrednost nad 40.000 €.</p>`)}
    ${calculator()}${grid(field("photoPlate"),field("photoKm","number"),field("condition",{odlicno:"Odlično",dobro:"Dobro",slabse:"Slabše"}),field("value","money"),field("damage","area",true),field("decision",{potrdi:"Potrdi",brez_kaska:"Samo AO",zavrni_neveljavno:"Zavrni neveljavno vlogo"},true),field("opinion","area",true))}`;
    actions=btn("decision","Potrdi odločitev","primary");
  } else if(s==="premium"){
    body=`<h2>Izračunaj premijo</h2>${summary}${f.decision?`<div class="note">Tehnik · ${f.decision==="brez_kaska"?"samo AO":"potrjeno"}${f.value?" · "+esc(f.value)+" €":""}\n${esc(f.opinion)}</div>`:""}${regs}${tariff()}${calculator()}
    ${grid(field("work","area",true),field("ao","money"),field("casco","money"))}`;
    actions=btn("back","Nazaj")+btn("next","Pripravi ponudbo "+icon("arrow"),"primary");
  } else {
    body=`<h2>Pripravi ponudbo</h2>${summary}<div class="note">Tvoj izračun · AO ${esc(f.ao)} € · Kasko ${esc(f.casco)} €</div>
    ${calculator()}${grid(field("recipient","text",true),field("car","text",true),field("coverage",kinds),field("total","money"),field("offerAo","money"),field("offerCasco","money"),field("message","area",true))}`;
    actions=btn("back","Nazaj")+btn("finishCheck","Zaključi obravnavo","primary");
  }
  return body+logs+`<div class="actions">${actions}</div>`+(request?'<hr>'+btn("ask","Zahtevaj dopolnitev","plain"):"");
}
function report(){
  const rows=run.rows, times=rows.map(r=>r.activeSeconds).sort((a,b)=>a-b);
  const med=(times[Math.floor((times.length-1)/2)]+times[Math.floor(times.length/2)])/2;
  const offers=rows.filter(r=>r.correctPremium!==null);
  root.innerHTML=`<section class="panel"><div class="kicker">${run.formal?"Končna meritev":"Vaja "+run.practice}</div>
    <h1>Rezultati obravnave</h1><p>${esc(run.agent)} · ${esc(run.technician)} · Časi brez premorov in čakanja</p>
    <div class="note">Mediana dela: <b>${fmt(med/60)} min</b> · Ujemanje izidov: <b>${rows.filter(r=>r.correctOutcome).length}/${rows.length}</b> · Premije: <b>${offers.length?offers.filter(r=>r.correctPremium).length+"/"+offers.length:"brez ponudb"}</b></div>
    <div class="scroll"><table><thead><tr>${["Vloga","Zastopnik","Tehnik","Skupaj","Zahteve","Izid","Premija","Referenca"].map(x=>"<th>"+x+"</th>").join("")}</tr></thead>
    <tbody>${rows.map(r=>`<tr><td>${r.case}</td><td>${fmt(r.agentSeconds)} s</td><td>${fmt(r.technician)} s</td><td>${fmt(r.activeSeconds)} s</td><td>${r.requests}</td><td>${outcomes[r.outcome]}</td><td>${r.total||"–"}</td><td>${outcomes[r.expectedOutcome]} · ${r.expectedTotal||"–"}</td></tr>`).join("")}</tbody></table></div>
    ${rows.map(r=>details(r.case+" · Časi in prepis",table(Object.keys(stages).map(k=>[stages[k],fmt(r[k])+" s"]))+
    `<p>Prepis: ${r.correctFields}/${r.fields}. Razlike: ${r.errors?r.errors.split(", ").map(k=>labels[k]).join(", "):"–"}.</p>`)).join("")}
    <div class="actions">${["report.md","metrics.csv","record.json"].map(file=>`<a class="btn" href="/export/${run.key}/${file}" download>${file}</a>`).join("")}${btn("home","Na začetno stran","primary")}</div></section>`;
}

function collect(){
  return Object.fromEntries([...document.querySelectorAll("#work [name]")].map(el=>[el.name,el.value]));
}
function act(action, extra={}){
  clearTimeout(saveTimer);
  const fields=collect();
  const key=run.key;
  const job=queue.then(async()=>{
    if(run?.key!==key) return;
    const updated=await api("action",{key,revision:run.revision,action,fields,...extra});
    if(action==="save"){
      run.revision=updated.revision;
      if(JSON.stringify(collect())===JSON.stringify(fields)){
        dirty=false;
        if($("#saved")) $("#saved").textContent="Shranjeno";
      }
    } else {
      dialog.close();
      if(action==="request") docIndex=run.docs.length;
      else if(action==="start") docIndex=0;
      render(updated);
      window.scrollTo(0,0);
    }
  });
  queue=job.catch(()=>{});
  return job;
}
root.addEventListener("input",e=>{
  if(!e.target.name || busy) return;
  dirty=true;
  $("#saved").textContent="Shranjujem …";
  clearTimeout(saveTimer);
  saveTimer=setTimeout(()=>act("save").catch(e=>{
    if($("#saved")) $("#saved").textContent="Ni shranjeno";
    error(e);
  }),400);
});
window.addEventListener("beforeunload",e=>{
  if(dirty||run?.status==="active"){e.preventDefault();e.returnValue="";}
});
document.addEventListener("keydown",e=>{
  if(e.key==="Enter" && ["vehicle","claims","catalog","expression"].includes(e.target.id)){
    e.preventDefault();
    e.target.nextElementSibling.click();
  }
});
async function dispatch(a,arg,el){
  if(a==="cancel") return dialog.close();
  if(a==="help") return help();
  if(a==="home"){
    if(run?.status==="active") await act("pause");
    return home();
  }
  if(a==="all") return modal("Razvojne vloge",grid(...homeData.practice.map(c=>btn("new:"+c,"Vaja "+c))));
  if(a==="new") return setup(arg);
  if(a==="create"){
    const data=await api("new",{formal:arg==="study",practice:arg,agent:dialog.querySelector("[name=agent]").value,technician:dialog.querySelector("[name=technician]").value});
    dialog.close(); docIndex=0; return render(data);
  }
  if(a==="load"){docIndex=0; window.scrollTo(0,0); return render(await api("load",{key:arg}));}
  if(a==="doc") return showDoc(Number(arg));
  if(a==="zoom") return el.classList.toggle("zoom");
  if(a==="lookup") return lookup(arg);
  if(a==="calc") return calculate();
  if(a==="ask") return confirmBox("Zahtevaj dopolnitev",grid(field("reason","area",true))+
    '<p>Če ni pripravljenega odgovora, bo obravnava zaključena. Zahteve ne moreš razveljaviti.</p>',"request","Pošlji zahtevo");
  if(a==="request") return act("request",{reason:dialog.querySelector("textarea").value});
  if(a==="decision") return confirmBox("Potrdi odločitev","<p>Potrditev preda primer zastopniku. Zavrnitev zaključi obravnavo.</p>","decide","Potrdi");
  if(a==="finishCheck") return confirmBox("Zaključi obravnavo","<p>Po zaključku ponudbe ne moreš več popraviti. Ponudba ostane v lokalni evidenci.</p>","finish","Zaključi");
  return act(a);
}
document.addEventListener("click",async e=>{
  const el=e.target.closest("[data-act]");
  if(!el||busy) return;
  const [a,arg]=el.dataset.act.split(":");
  busy=true;
  try {await dispatch(a,arg,el);}
  catch(e){error(e);}
  finally{busy=false;}
});
home().catch(error);
