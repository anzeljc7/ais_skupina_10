# ais_skupina_10

Digitalna transformacija sklepanja avtomobilskega zavarovanja (AO in kasko) z agentno podporo. Projekt skupine 10 pri predmetu AIS.

| Mapa | Vsebina |
| --- | --- |
| `docs/` | prijava teme, modela BPMN AS-IS in TO-BE |
| `test-cases/` | kalkulator pričakovanih rezultatov (Python, paket `underwriting`), testna zbirka 36 vlog, podatki simuliranih registrov, dokazi |
| `test-documents/` | dokumenti strank za 36 vlog (`development/` in `held-out/`) |
| `services/` | mikrostoritve .NET: `Registries.Api` (simulirani registri in preverba podatkov) in `Premium.Api` (izračun premije); glej [services/README.md](services/README.md) |

## Hitri zagon

```bash
# kalkulator in referenca za storitve
cd test-cases/calculator && python -m pytest -q && cd ../..

# mikrostoritve: testi in vsebniki
dotnet test services/Insurance.slnx
docker compose up --build -d      # Registries :8081, Premium :8082
```

CI (`.github/workflows/ci.yml`) ob vsakem pushu požene pytest, preveri, da je referenca za storitve aktualna, požene `dotnet test` in zgradi sliki Docker.

Imena v kodi, datotekah in ključih JSON so v angleščini. Vrednosti (npr. `PONUDBA`, `SAMODEJNO`, `potrdi`) in besedila dokumentov ostanejo slovenski.
