# Ročna obravnava vlog AS-IS

Lokalno orodje za primerjavo po [razdelkih 2.1, 5.3 in 5.4](../../docs/documents/konkretizacija.md). Zastopnik in tehnik delata izmenično na enem računalniku. Čas merimo do izpolnjene ponudbe ali drugega izida. Sprejema ponudbe in izdaje police ne vključimo, zato v TO-BE uporabimo enako končno točko.

## Zagon

Na Windows dvoklikni `start.cmd`. Skripta uporabi Python iz domače namestitve Miniconde ali ukaz `python`. Alternativno iz korena projekta zaženi

```powershell
python evaluation/as-is/app.py --open
```

Zadošča Python 3.10 ali novejši in brskalnik s podporo PDF. Strežnik posluša na [127.0.0.1:8765](http://127.0.0.1:8765/). Za druga vrata dodaj `--port 8770`. Konzola naj ostane odprta do konca dela. Ustavi jo s Ctrl+C. Odvisnosti, Docker in prijava niso potrebni.

## Najprej vaja

1. Odpri V01 za celoten potek AO. Vnesi dve različni oznaki izvajalcev, npr. AB in CD. Začni obravnavo šele, ko si pripravljen.
2. V04 je primer kaska s predajo drugemu članu, V09 vključuje dopolnitev, V15 pa neskladje. Pod **Vseh 12 vaj** so tudi druge razvojne vloge. Vaje lahko ponavljaš.
3. Pred merjenjem skupaj preberita [protokol](protocol.md) in [tarifo](tariff.md). Izvajalca med meritvijo ne odpirata referenčnih podatkov, imenikov z vlogami ali lokalnih zapisov meritev.
4. Izberi **Pripravi končno meritev** in **Potrdi izbor**. S tem nastane ena serija 12 naključno razvrščenih zadržanih vlog, po dve iz vsake skupine. Aplikacija ohrani izbor in po ponovnem zagonu nadaljuje isto serijo. Vsako vlogo zaključiš enkrat.
5. Uporabljaj eno okno aplikacije. Podatki se samodejno shranijo po kratkem premoru med tipkanjem in ob prehodih. Klik na logotip med delom ustavi uro in odpre začetno stran. **Pred odhodom klikni Premor**. Zaprtje zavihka, spanje računalnika ali zaustavitev strežnika ne ustavijo aktivnega intervala. Če pride do prekinitve, jo dokumentiraj in ohrani izvirni zapis.

## Rezultati

Mapa `results/` je izvzeta iz Gita. Po meritvi naredi varnostno kopijo mape `results/study/`. Vaje so v ločenih mapah `results/practice-…/`. Poročilo je v brskalniku na voljo šele po zaključku celotne serije. Imena datotek so tudi povezave za prenos.

| Datoteka | Vsebina |
|---|---|
| `record.json` | Vrstni red `order` za ponovitev TO-BE, oznaki članov, ročni obrazci, odločitve, zahteve in intervali dela. Časovni žigi so milisekunde od 1. 1. 1970 UTC. |
| `metrics.csv` | Vrstica na vlogo. Ločilo je podpičje, decimalno ločilo pika ali pri ročnem znesku vneseno ločilo. Časa začetka in zaključka sta v UTC. Trajanja so v sekundah. |
| `report.md` | Mediana, čas po korakih, dopolnitve, izidi, pravilnost prepisa in premije. |

Strežnik prebere iz zbirke datum oddaje in šifro pošiljatelja za iskanje po registrih. Odgovorov za ocenjevanje med obravnavo ne pošilja brskalniku. Do skritih odgovorov lahko član z dostopom do repozitorija še vedno dostopa neposredno. Orodje je namenjeno nadzorovani izvedbi v paru s sintetičnimi dokumenti.

## Primerjava s TO-BE

Po prvem zagonu sistema za iste vloge pripravi JSON objekt s šiframi vlog in skupnimi aktivnimi sekundami tehnika. Primer oblike je `{"V02": 0, "V05": 34.8}`. V datoteki morajo biti vse in samo izbrane vloge. Pri vlogi brez dela človeka uporabi 0. Čas izvajanja modela in čakanje na odprtje naloge izpusti.

```powershell
cd evaluation/as-is
python evaluate.py results/study/record.json --to-be results/to-be.json
```

Ukaz osveži CSV in poročilo, izvorne meritve ostanejo enake. Uporaba brez `--to-be` znova ustvari poročilo samo za AS-IS. Prihranek je 100 × (mediana AS-IS − mediana TO-BE) / mediana AS-IS. Prag za časovni del cilja C1 je 60 %. Delež avtomatskih ponudb se preverja posebej v TO-BE.

## Preverjanje orodja

Iz korena zaženi `python -m unittest discover -s evaluation/as-is -v`. Test serije ustvari začasne nadomestne dokumente. Noben test ne spreminja dejanskih vlog ali meritev. Za preizkušanje vmesnika uporabi vaje.
