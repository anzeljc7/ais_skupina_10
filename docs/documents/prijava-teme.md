# Prijava teme projekta

**Številka skupine:** 10

**Tip projekta:** A

## Tema

Digitalna transformacija sklepanja avtomobilskega zavarovanja (AO in kasko) z agentno podporo

## Opis problema

Sklepanje AO in kaska zahteva pregled dokumentov (prometno dovoljenje, potrdilo o bonusu), preverjanje podatkov o vozniku in vozilu, oceno vrednosti in stanja vozila (pri kasku pregled fotografij), izračun premije ter pripravo ponudbe. Kadar podatki manjkajo ali se ne ujemajo, je potrebna dodatna komunikacija s stranko. Ročna obravnava podaljša pripravo ponudbe, povečuje možnost napak in neenotnih odločitev ter otežuje sledljivost.

## Predviden pristop

Proces od prejema vloge do priprave ponudbe bomo izvedli z agentno podporo. Pot obravnave bosta določala model procesa in deterministična odločitvena pravila, premijo pa bo izračunala deterministična komponenta za izračun premije.

Agenti bodo prevzeli izbrane naloge:

- ekstrakcijo podatkov iz dokumentov in odkrivanje manjkajočih podatkov,
- preverjanje podatkov o vozilu, bonusu in škodah ter zaznavanje neskladij,
- analizo fotografij vozila in oceno njegove vrednosti (pri kasku),
- komunikacijo s stranko ter pripravo osnutka ponudbe z utemeljitvijo.

Agenti ne bodo smeli samostojno skleniti zavarovanja, zavrniti stranke ali spreminjati premije. Neskladne, tvegane in nezanesljive primere bo pregledal zavarovalni tehnik. Zavarovalne sisteme in registre (register vozil, podatki o bonusu in škodah) bomo simulirali.

Delovanje prototipa bomo preverili na testnih vlogah z vnaprej določenimi pričakovanimi rezultati. Merili bomo pravilnost ekstrakcije, zaznavanja poškodb in neskladij, ocene vrednosti vozila, usmerjanja primerov in izračunane premije.

## Skica arhitekture

```mermaid
flowchart TD
    S[Stranka: vloga, dokumenti, fotografije] --> A1
    A1 --> S
    subgraph P[Proces z agentno podporo]
        A1[Agent za komunikacijo s stranko] --> A2[Agent za preverjanje podatkov]
        A2 --> A3[Agent za oceno vozila]
        A3 --> A2
        A2 --> D{Odločitvena pravila}
        D -- brez zastavic --> T[Izračun premije]
        D -- tvegano / nezanesljivo --> H[Zavarovalni tehnik]
        H -- potrdi --> T
        T --> A1
    end
    A1 & A2 & A3 <--> M[(MCP-orodja: simulirani registri, police, škode)]
    A1 --> O[Ponudba stranki]

    classDef agent fill:#EEEDFE,stroke:#534AB7,color:#3C3489
    classDef pravila fill:#E6F1FB,stroke:#185FA5,color:#0C447C
    classDef izracun fill:#E1F5EE,stroke:#0F6E56,color:#085041
    classDef clovek fill:#FAEEDA,stroke:#854F0B,color:#633806
    classDef ponudba fill:#EAF3DE,stroke:#3B6D11,color:#27500A

    class A1,A2,A3 agent
    class D pravila
    class T izracun
    class H clovek
    class O ponudba
```