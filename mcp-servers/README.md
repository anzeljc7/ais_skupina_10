# Strežniki MCP

Orodja za agente po protokolu MCP (Streamable HTTP, Python, `mcp==2.3.0`). Vsak strežnik pripada enemu kontekstu, teče v svojem vsebniku in kliče samo svojo storitev .NET. Ista instanca streže vsem agentom; žeton v zahtevku določi, kaj agent sme. Načrt in stanje: [nacrt-mcp.md](../docs/documents/nacrt-mcp.md).

| Strežnik | Naslov | Orodje | Potrebna vloga | Agent |
| --- | --- | --- | --- | --- |
| `mcp-registries` | gostitelj `http://localhost:8084/mcp`, omrežje Docker `http://mcp-registries:8080/mcp` | `oceni_vrednost` | `value:read` | `agent-assessment` |

| Mapa | Vsebina |
| --- | --- |
| `common/keycloak_auth.py` | preverjanje žetonov, skupno vsem strežnikom |
| `registries/` | strežnik `mcp-registries` in odjemalec REST za `Registries.Api` |
| `tests/` | testi brez vsebnikov in testi v tekočem okolju (`test_stack.py`) |

## Orodje `oceni_vrednost`

Vhod: `registration`, `km`, `condition` (`odlicno`, `dobro`, `slabse`), `asOf` (datum vloge, `yyyy-MM-dd`). Znamko, model in prvo registracijo vzame iz registra vozil, nato vrednost izračuna storitev Registries. Izhod: `value` (EUR, zaokroženo na 100) in razčlenitev (`newPrice`, `vehicleAge`, `ageFactor`, `kmFactor`, `conditionFactor`). Lastnika, uporabnika in VIN orodje ne vrne.

Pričakovane napake (`isError`) vsebujejo kodo; SDK pred sporočilo doda ime orodja (`Error executing tool oceni_vrednost: VEHICLE_NOT_FOUND: …`):

| Koda | Pomen |
| --- | --- |
| `VEHICLE_NOT_FOUND` | vozila s to oznako ni v registru |
| `MODEL_NOT_IN_CATALOG` | modela ni v katalogu vrednosti |
| `REGISTRY_UNAVAILABLE` | register ni dosegljiv (tudi simulirana napaka za `LJ 40-TBD`) |

## Žetoni

Ob vsakem zahtevku se preverijo podpis, izdajatelj, veljavnost in občinstvo (`aud` vsebuje ime strežnika), sicer 401. Brez potrebne vloge v `resource_access.<strežnik>.roles` je odgovor 403. Vloge določa realm ([infra/README.md](../infra/README.md#pravice-agentov-na-strežnikih-mcp)).

Strežnik ne objavlja metapodatkov OAuth (Protected Resource Metadata), ker bi vloge ponudil kot obsege, ki jih Keycloak ne pozna. Agenti naslov za žetone poznajo iz nastavitev.

`GET /health/live` ne zahteva žetona in pove samo, da strežnik teče.

## Testi

```bash
python -m venv .venv
.venv/Scripts/python -m pip install -r mcp-servers/requirements-dev.txt     # Linux: .venv/bin/python
.venv/Scripts/python -m pytest -q mcp-servers/tests                         # brez vsebnikov
.venv/Scripts/python -m pytest -q -m stack mcp-servers/tests                # tekoče okolje: pravi žetoni in registri
```
