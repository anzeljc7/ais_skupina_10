# Mock portala za stranko

Klikabilen prototip vmesnika za stranko. Aplikacija v Angularju, narejena po njem, je v [`../portal`](../portal); mock ostaja kot referenca za videz in akcije. Navaden HTML, CSS in JavaScript, brez knjižnic in brez povezave z zaledjem: podatki so vzorčni, klici API se samo izpišejo v konzolo brskalnika (`[api] POST /api/v1/applications …`).

| Datoteka | Vsebina |
| --- | --- |
| `index.html` | ogrodje strani (glava, vsebina, noga, obvestila, okno, demo orodja) |
| `styles.css` | videz; barve in mere na vrhu postanejo tema v Angularju |
| `app.js` | zasloni, usmerjanje (`#/`, `#/vloga/:id`, `#/nova`, `#/sporocila`) in akcije (`data-action`) |
| `realtime.js` | nadomestek povezave SignalR z enakim vmesnikom (`on`, `start`, `stop`, stanja povezave) |
| `mock-data.js` | vzorčna stranka, 5 vlog v različnih stanjih in sporočila |
| [`actions.md`](actions.md) | načela oblikovanja, vse akcije, klici API, dogodki SignalR in predlog strukture v Angularju |

## Zagon

Odpri `index.html` v brskalniku (dvoklik), ali ga postrezi lokalno:

```powershell
python -m http.server 5175 --bind 127.0.0.1 --directory frontend/mock
```

in odpri <http://localhost:5175>. V Claude Code je ista nastavitev v `.claude/launch.json` (`frontend-mock`). Po spremembi datotek osveži s Ctrl+F5, sicer brskalnik lahko uporabi staro kopijo.

## Kaj preizkusiti

1. **Gost**: na začetni strani »Zavaruj vozilo« → izpolni čarovnik brez prijave → »Oddaj vlogo« odpre okno za prijavo ali registracijo → »Ustvari račun in oddaj vlogo« (nova stranka brez vlog) ali »Imam račun« (stranka1).
2. **Prijava** → pregled: »Čaka na vas«, moja zavarovanja, v obdelavi, zaključene vloge.
3. **Škoda Octavia**: »Poglej ponudbo« → »Kako smo izračunali ceno« → »Sprejmi ponudbo« (strinjanje s pogoji) → po nekaj sekundah polica.
4. **Renault Clio**: »Dopolni vlogo« → naloži potrdilo ali »Tega dokumenta nimam« in sporočilo → »Pošlji dopolnitev« → obdelava se nadaljuje do ponudbe.
5. **Zavaruj vozilo** → AO in kasko → sporočilo → »Demo: dodaj vzorčne datoteke« → pregled in oddaja; stran vloge se nato sama posodablja do ponudbe.
6. **Volkswagen Golf**: vlogo pregleduje strokovnjak (kontrolni seznam obdelave).
7. **Sporočila**: neprebrana sporočila, gumb za akcijo glede na vrsto sporočila.
8. **Demo** (spodaj desno): ročno sproži dogodke strežnika ali prekinitev povezave.
9. Zoži okno ali uporabi mobilni pogled: vse deluje v enem stolpcu.

Stanje se ob osvežitvi strani ponastavi.
