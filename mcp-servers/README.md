# Strežniki MCP

Orodja za agente po protokolu MCP (Streamable HTTP, Python, `mcp==2.3.0`). Vsak strežnik pripada enemu kontekstu, teče v svojem vsebniku in kliče samo svojo storitev .NET. Ista instanca streže vsem agentom; žeton v zahtevku določi, kaj agent sme. Načrt in stanje: [nacrt-mcp.md](../docs/documents/nacrt-mcp.md).

| Strežnik | Naslov | Orodje | Potrebna vloga | Agent |
| --- | --- | --- | --- | --- |
| `mcp-registries` | gostitelj `http://localhost:8084/mcp`, omrežje Docker `http://mcp-registries:8080/mcp` | `oceni_vrednost` | `value:read` | `agent-assessment` |
| `mcp-applications` | gostitelj `http://localhost:8085/mcp`, omrežje Docker `http://mcp-applications:8080/mcp` | `preberi_vlogo` | `documents:read` | `agent-intake` |
| | | `zapisi_izluscene_podatke` | `extraction:write` | `agent-intake` |
| | | `preberi_podatke` | `extraction:read` | `agent-assessment`, `agent-justification` |
| | | `preberi_fotografije` | `photos:read` | `agent-assessment` |
| | | `zapisi_oceno_vozila` | `assessment:write` | `agent-assessment` |

| Mapa | Vsebina |
| --- | --- |
| `common/keycloak_auth.py` | preverjanje žetonov, skupno vsem strežnikom |
| `registries/` | strežnik `mcp-registries` in odjemalec REST za `Registries.Api` |
| `applications/` | strežnik `mcp-applications`: orodja (`server.py`), oblika zapisov (`records.py`), branje dokumentov (`document_content.py`), odjemalec REST za `Applications.Api` |
| `tests/` | testi brez vsebnikov in testi v tekočem okolju (`test_stack*.py`) |

## Orodje `oceni_vrednost`

Vhod: `registration`, `km`, `condition` (`odlicno`, `dobro`, `slabse`), `asOf` (datum vloge, `yyyy-MM-dd`). Znamko, model in prvo registracijo vzame iz registra vozil, nato vrednost izračuna storitev Registries. Izhod: `value` (EUR, zaokroženo na 100) in razčlenitev (`newPrice`, `vehicleAge`, `ageFactor`, `kmFactor`, `conditionFactor`). Lastnika, uporabnika in VIN orodje ne vrne.

Pričakovane napake (`isError`) vsebujejo kodo; SDK pred sporočilo doda ime orodja (`Error executing tool oceni_vrednost: VEHICLE_NOT_FOUND: …`):

| Koda | Pomen |
| --- | --- |
| `VEHICLE_NOT_FOUND` | vozila s to oznako ni v registru |
| `MODEL_NOT_IN_CATALOG` | modela ni v katalogu vrednosti |
| `REGISTRY_UNAVAILABLE` | register ni dosegljiv (tudi simulirana napaka za `LJ 40-TBD`) |

## Orodja `mcp-applications`

Vsa orodja zahtevajo `applicationId`. Določi ga **koda agenta** iz naloge Camunde, nikoli model: žeton omeji orodja, ne pa vloge, do katere agent dostopa.

- **`preberi_vlogo`**: prvi blok našteje oddane in manjkajoče poglede fotografij, nato za vsak dokument sledita glava JSON (`documentId`, `kind`, `round`) in vsebina. Fotografij vozila ne vrne.
- **`preberi_fotografije`**: vse fotografije z glavo (`documentId`, `view`, `round`). Isti pogled se lahko ponovi, če ga je stranka poslala znova.
- **`zapisi_izluscene_podatke`**, **`zapisi_oceno_vozila`**: nova različica zapisa; enaka vsebina ne spremeni ničesar (`changed: false`). Neznana polja so zavrnjena. Avtor v dnevniku dogodkov je agent iz žetona.
- **`preberi_podatke`**: zadnja različica izluščenih podatkov.

**Vsebina dokumentov.** Stran PDF z besedilom se vrne kot besedilo, stran brez njega kot slika; prikaže se največ 10 strani. Slike z daljšo stranico nad 2000 px ali nad 3 MB se pomanjšajo. Poškodovana datoteka dobi v glavi `unreadable: true`, ostali dokumenti se vseeno preberejo. Ime datoteke in `externalReference` (pri testnih vlogah oznaka primera) se agentom ne razkrijeta.

| Koda napake | Pomen |
| --- | --- |
| `FORBIDDEN` | agent nima vloge za to orodje |
| `APPLICATION_NOT_FOUND`, `RECORD_NOT_FOUND`, `DOCUMENT_NOT_FOUND` | vloge, zapisa ali dokumenta ni |
| `INVALID_DATA` | Applications je zapis zavrnila; sporočilo našteje polja |
| `APPLICATIONS_UNAVAILABLE` | storitev ni dosegljiva |

## Žetoni

Ob vsakem zahtevku se preverijo podpis, izdajatelj, veljavnost in občinstvo (`aud` vsebuje ime strežnika), sicer 401. Vloge so v `resource_access.<strežnik>.roles`. Pri `mcp-registries` je brez vloge odgovor 403, pri `mcp-applications`, kjer ima vsako orodje svojo vlogo, pa napaka orodja `FORBIDDEN`. Vloge določa realm ([infra/README.md](../infra/README.md#pravice-agentov-na-strežnikih-mcp)).

Strežnik ne objavlja metapodatkov OAuth (Protected Resource Metadata), ker bi vloge ponudil kot obsege, ki jih Keycloak ne pozna. Agenti naslov za žetone poznajo iz nastavitev.

`GET /health/live` ne zahteva žetona in pove samo, da strežnik teče.

## Testi

```bash
python -m venv .venv
.venv/Scripts/python -m pip install -r mcp-servers/requirements-dev.txt     # Linux: .venv/bin/python
.venv/Scripts/python -m pytest -q mcp-servers/tests                         # brez vsebnikov
.venv/Scripts/python -m pytest -q -m stack mcp-servers/tests                # tekoče okolje: pravi žetoni in registri
```
