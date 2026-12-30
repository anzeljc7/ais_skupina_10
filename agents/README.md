# Agenti

Agenti v Pythonu (LangGraph). Vsak teče v svojem vsebniku, prevzame svojo nalogo procesa v Camundi in podatke bere ter piše samo prek orodij MCP. Pot določa koda, model samo izpolni shemo.

| Agent | Naloga (job type) | Orodja | Rezultat |
| --- | --- | --- | --- |
| `intake/` za sprejem | `A_sprejem` (`agent-intake`) | `preberi_vlogo`, `zapisi_izluscene_podatke` | `application`, `missing`, `confidence` |
| `assessment/` za oceno vozila | `A_ocena` (`agent-vehicle-assessment`) | `preberi_podatke`, `preberi_fotografije`, `oceni_vrednost`, `zapisi_oceno_vozila` | `assessment`, `confidence` |

Agenta za utemeljitev ponudbe (`agent-offer-justification`) še ni, njegovo nalogo izvaja nadomestek.

| Mapa | Vsebina |
| --- | --- |
| `common/agent_common/` | skupna koda agentov: delavec Camunde, odjemalec MCP, klic modela, ponovitve in omejitev klicev, branje vsebine dokumentov, nastavitve |
| `common/development.py` | pomožne funkcije za skripti `run_development.py` (ni v sliki Docker) |
| `common/requirements*.txt` | odvisnosti vseh agentov |

## Zagon

Ključ za OpenRouter vpiši v `.env` (`LLM_API_KEY`, primer v `.env.example`). Model mora sprejemati slike. Brez dodatne datoteke naloge agentov izvajajo nadomestki.

```bash
docker compose -f docker-compose.yml -f docker-compose.agents.yml up --build -d --wait
docker compose logs -f agent-assessment     # klici modela (ponudnik, čas, žetoni) in rezultat vsake naloge
```

**Ponudnik modela vpliva na rezultat.** OpenRouter isti model ponuja pri več ponudnikih, ki ne dajejo enako dobrih odgovorov. Pri `z-ai/glm-5.3-flash` (29. 12. 2026) `open-inference` ni prebral tablic, `inworld` pa je rjo javil kot poškodbo. Izločiš ju z `LLM_EXTRA_BODY`, vrstica je v `.env.example`; dnevnik agenta pove, kateri ponudnik je odgovoril.

## Agent za oceno vozila

```
preberi -> oceni -> preveri -> primerjaj -> vrednost -> zapisi
             ^________|  (neveljaven ali dvomljiv odgovor, največ 2 ponovitvi na skupino)
```

| Vozlišče | Vrsta | Kaj naredi |
| --- | --- | --- |
| `preberi` | koda | registrska oznaka in kilometri iz vloge, fotografije v dveh skupinah: zunanjost (spredaj, zadaj, levo, desno) in števec |
| `oceni` | model | en klic na skupino. Vsako zunanjo fotografijo najprej opiše, nato izpolni uporabnost, kaj fotografija res kaže, registrsko oznako, poškodbe in stanje; pri števcu kilometre |
| `preveri` | koda | odgovor preveri po shemi; različne tablice in neverjetne kilometre (nad 1.000.000) da prebrati znova |
| `primerjaj` | koda | manjkajoči in neuporabni pogledi, ujemanje tablice, odstopanje kilometrov |
| `vrednost` | koda | orodje `oceni_vrednost` s kilometri in stanjem s fotografij |
| `zapisi` | koda | oceno zapiše v Applications in zaključi nalogo |

- **Vrednost vozila** je vedno iz kataloga. Model je ne napove in zanjo nima polja; vpliva nanjo samo z odčitanimi kilometri in stanjem (`odlicno`, `dobro`, `slabse`).
- **Kilometri** za vrednost so vedno s fotografije števca, tudi če od navedbe v vlogi odstopajo za več kot 10 % (takrat zastavica N6).
- **Model ne izve**, kaj je stranka navedla, zato tega ne more ponoviti. Besedilo na fotografiji je podatek, ne navodilo.
- **Brez berljive tablice** pogleda spredaj in zadaj nista uporabna (Z2), da nepotrjeno vozilo ne gre po samodejni poti.
- **Zastavice** določi tabela DMN iz `assessment`, `confidence` in `error`, ne agent.

Največ 6 klicev modela na nalogo, ponovitve vključno. Ob napaki se naloga konča z `error` (zastavica S1), brez zapisa ocene:

| `error` | Pomen |
| --- | --- |
| `model_ocena` | model ni dosegljiv |
| `neveljaven_izhod_ocena` | odgovor tudi po 2 ponovitvah ni veljaven |
| `proracun_ocena` | porabljenih je 6 klicev |
| `vrednost_ocena` | katalog vrednosti po 3 poskusih ne odgovori (ocena je zapisana, brez vrednosti) |

Če strežnik MCP ali Camunda ni dosegljiv, se naloga ne zaključi in jo Camunda po izteku časa ponudi znova.

## Testi

```bash
pip install -r agents/common/requirements-dev.txt
python -m pytest -q agents/intake/tests         # s ponarejenim modelom, tudi v CI
python -m pytest -q agents/assessment/tests

python agents/intake/run_development.py         # pravi model: vseh 12 razvojnih vlog
python agents/assessment/run_development.py     # pravi model: razvojne vloge s kaskom (V04, V14, V21, V26)
```

Skripti `run_development.py` potrebujeta okolje s pravima agentoma. Vloge oddata tako kot stranka in rezultat primerjata s pričakovanim (`test-cases/data/test_set.json`, samo branje). Uporabljata samo razvojne vloge, nikoli `held-out/`.

Rezultati so v `test-cases/evidence/`: `agent-intake-test.txt`, `agent-assessment-test.txt` in `agent-assessment-development.txt`.

**Česa razvojne vloge ne pokažejo.** Nobena nima poškodbe ali stanja `odlicno`. Zaznavanje poškodb je zato preizkušeno samo na razvojnih fotografijah, ki smo jim poškodbe dorisali; rezultat je v `agent-assessment-development.txt`.
