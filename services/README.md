# Mikrostoritve zavarovalnice (.NET)

Dve storitvi, ki sta v dokumentu [»Konkretizacija problema, ciljev in tehničnih zahtev«](../docs/documents/konkretizacija.md) (razdelek 6.1) navedeni kot izvedeni:

| Storitev | Vloga v procesu TO-BE | Podatki | Port (Compose) |
| --- | --- | --- | --- |
| `Registries.Api` | simulirani registri (register vozil, evidenca škodnega dogajanja, katalog vrednosti) in **korak 4: preverba podatkov** | JSON v `src/Registries.Api/Data/`, samo branje, brez baze | 8081 |
| `Premium.Api` | **korak 8: izračun premije** po tarifi `tarifa-v1` | brez stanja, brez baze | 8082 |

Imena v kodi, poti API in polja JSON so v angleščini. Vrednosti šifrantov (`dobro`, `odlicno`, `slabse`, `tarifa-v1`) ostanejo slovenske, kot v modelu procesa in tabelah DMN.

## Zagon

```bash
# testi (iz mape services/)
dotnet test Insurance.slnx

# vsebniki (iz korena repozitorija)
docker compose up --build -d --wait
docker compose ps        # oba vsebnika »healthy«
```

## API

Interaktivna dokumentacija (Scalar) je na korenu storitve: <http://localhost:8081> (Registries) in <http://localhost:8082> (Premium); `/` preusmeri na `/scalar/v1`. Tam so vsi endpointi s shemami zahtevkov in odzivov, primeri klicev (npr. `curl`) in gumb za poskusni klic. Dokument OpenAPI, iz katerega se stran zgradi: `GET /openapi/v1.json`. Zdravje: `GET /health/live`, `GET /health/ready`. Napake so v obliki ProblemDetails (RFC 9457); validacijske napake (400) naštejejo vsa napačna polja.

### Registries (`http://localhost:8081`)

| Metoda | Pot | Opis |
| --- | --- | --- |
| GET | `/api/v1/vehicles/{registration}` | vozilo po registrski oznaki (velikost črk in presledki na robu niso pomembni); 404, če ga ni |
| GET | `/api/v1/vehicles?vin=…` | vozila z danim VIN (druga poizvedba, ko se oznaka ne ujema) |
| GET | `/api/v1/customers/{customerId}/claims-history?asOf=yyyy-MM-dd` | premijski razred in število škod v zadnjih 3 in 5 letih |
| POST | `/api/v1/value-estimates` | tržna vrednost po katalogu, zaokrožena na 100 EUR, z razčlenitvijo |
| POST | `/api/v1/verifications` | primerja izluščeno vlogo z registri: **dejstva** za tabelo DMN »Zastavice« in **neskladja z dokazi** za tehnika |

Preverba ne določa zastavic ali poti; to naredita tabeli DMN. Koda je v mapi `Verification/` in je odvisna le od `IRegistryRepository`, zato jo lahko pozneje brez sprememb premaknemo v ločeno storitev.

```bash
curl -s -X POST localhost:8081/api/v1/verifications -H 'Content-Type: application/json' -d '{
  "applicationDate": "2026-11-16",
  "customer": { "id": "S-1001" },
  "vehicle": { "registration": "LJ 11-TAA", "vin": "SIM00000000000009", "powerKw": 55, "firstRegistration": "2019-06-10" },
  "certificate": { "premiumClass": 8, "claims5Years": 0, "foreign": false }
}'
# -> "vinMatch": false, "mismatches": [{ "field": "vin", "applicationValue": "SIM00000000000009", "registerValue": "SIM00000000000001", ... }]
```

**Simulacija nedosegljivega registra (vloga V30):** oznake v nastavitvi `Simulation:UnavailableRegistrations` vrnejo 503. V `docker-compose.yml` je nastavljena oznaka `LJ 40-TBD`.

### Premium (`http://localhost:8082`)

`POST /api/v1/premiums/calculate`

```json
{
  "calculationDate": "2026-11-16",
  "driver": { "birthDate": "1988-11-02", "licenseDate": "2007-01-15" },
  "vehicle": { "powerKw": 110, "firstRegistration": "2023-03-14" },
  "premiumClass": 5,
  "casco": { "sumInsured": 18600, "deductible": 1 }
}
```

Odziv: `{ "mtpl": "225.50", "casco": "632.40", "total": "857.90", "breakdown": { … }, "tariff": "tarifa-v1" }`.

- Zneski so nizi z dvema decimalkama, da se pri prenosu ne izgubi natančnost. Računamo z `decimal` in zaokrožimo vsak del enkrat, na cent (polovica navzgor).
- Mladega voznika (mlajši od 24 let ali izpit manj kot 3 leta) in starost vozila storitev izračuna sama iz datumov, zato ju odjemalec ne more podtakniti.
- `premiumClass` je neobvezen; brez njega velja začetni razred 14. `casco` izpustimo pri ponudbi samo za AO.

## Testi

| Projekt | Kaj preverja |
| --- | --- |
| `Premium.Tests` | 25 ročno izračunanih premij, meje lestvic, zaokroževanje, neveljavni vhodi, API (200/400, OpenAPI, zdravje) in **premije vseh 32 ponudb testne zbirke na cent** proti kalkulatorju |
| `Registries.Tests` | ročno izračunane vrednosti in okna škod, vsaka vrsta neskladja posebej, API (200/400/404/503), **35 škodnih dogajanj, 34 preverb in 14 ocen vrednosti** proti kalkulatorju ter enakost kopije podatkov z `test-cases/data` |

Referenčni primeri so v `test-cases/data/service_reference.json`. Izvozi jih kalkulator v Pythonu (`python test-cases/calculator/export_reference.py`), test pytest pa preveri, da je datoteka aktualna. Zahtevki se v testih pošljejo točno tako, kot so izvoženi, zato je preverjena tudi pogodba REST.

Če spremenite podatke registrov v `test-cases/data`, jih ponovno kopirajte v `src/Registries.Api/Data/`; test `DataConsistencyTests` sicer pade.
