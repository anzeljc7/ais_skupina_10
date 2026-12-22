# Tarifa v1 in vrednotenje vozila

Pravila iz [tariff.py](../../test-cases/calculator/underwriting/tariff.py) in [registries.py](../../test-cases/calculator/underwriting/registries.py) za ročni izračun. Uporabi datum oddaje vloge in dopolnjena leta. Voznik, ki je mlajši od 24 let ali ima izpit manj kot tri leta, ima faktor 1,30. Sicer je faktor 1.

## AO

Osnova × faktor premijskega razreda × faktor voznika.

| Moč | ≤ 55 kW | ≤ 75 kW | ≤ 100 kW | ≤ 130 kW | Nad 130 kW |
|---|---:|---:|---:|---:|---:|
| Osnova v EUR | 220 | 270 | 330 | 410 | 520 |

Uporabi prvi ustrezni stolpec, moč in prvo registracijo iz registra ter razred iz evidence škod ali dokumentirani popravek tehnika. Če razreda ni, velja razred 14.

| Razred | 1–3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 | 11 | 12 | 13 | 14 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Faktor v % | 45 | 50 | 55 | 60 | 65 | 70 | 75 | 80 | 85 | 90 | 95 | 100 |

| Razred | 15 | 16 | 17 | 18 | 19 | 20 |
|---|---:|---:|---:|---:|---:|---:|
| Faktor v % | 115 | 130 | 150 | 170 | 185 | 200 |

## Vrednost vozila pri kasku

Cena novega vozila iz kataloga × faktor starosti × faktor kilometrov × faktor stanja. Zaokroži na 100 €, polovico navzgor.

| Polna leta | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| Faktor | 0,85 | 0,75 | 0,66 | 0,58 | 0,51 | 0,45 | 0,40 | 0,35 | 0,31 | 0,27 | 0,24 |

Za vsako dodatno leto odštej 0,02 do najmanj 0,10. Razmerje kilometrov je odčitek števca deljen s 15.000 in nato s številom polnih let (najmanj 1).

| Razmerje | ≤ 0,7 | ≤ 1,3 | ≤ 1,8 | Nad 1,8 |
|---|---:|---:|---:|---:|
| Faktor | 1,04 | 1,00 | 0,94 | 0,88 |

Faktor stanja je 1,03 za odlično, 1 za dobro in 0,92 za slabše stanje.

## Kasko in ponudba

Potrjena vrednost vozila × stopnja glede na starost × faktor franšize × faktor voznika.

| Polna leta | 0–2 | 3–5 | 6–10 | Nad 10 |
|---|---:|---:|---:|---:|
| Stopnja | 2,8 % | 3,4 % | 4,2 % | 5,2 % |

Franšizi 0 % pripada faktor 1,15, franšizi 1 % faktor 1, franšizi 2 % faktor 0,90. Brez kaska vpiši 0. AO in kasko vsak zase enkrat zaokroži na cent, polovico navzgor, nato seštej.
