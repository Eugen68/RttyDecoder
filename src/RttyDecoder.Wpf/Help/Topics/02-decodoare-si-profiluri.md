# Decodoare, modelul DeepRTTY si profiluri

Programul are cinci decodoare, alese din lista **Decodor**:

| Decodor | Cum lucreaza | Cand il folosesti |
|---|---|---|
| **Chebyshev** (implicit) | Filtre pe cele doua tonuri si decizie bit cu bit | Bun la flutter si fading rapid; rapid, fara intarziere |
| **Matched Filter** | Integreaza un bit intreg pe fiecare ton, cu normalizarea tonurilor | Cel mai bun clasic pe semnal slab si fading lent; slab la flutter rapid |
| **ML** | Citeste caracterul intreg, fara ceas de bit, si tine ritmul caracterelor prin fading | Fading si semnal slab, text aproape imediat; nu scrie nimic pe zgomot |
| **Vot** | ML, corectat acolo unde Chebyshev si Matched Filter citesc amandoua alt acelasi caracter | Cele mai putine erori dintre decodoarele fara intarziere |
| **DeepRTTY** | Model neural (ONNX) care citeste ferestre de audio | Cele mai putine erori pe semnal slab si QRN; textul vine cu intarziere |

## ML si Vot

Idee preluata din programul GTTY (cod scris de la zero, nu copiat):

- **ML** (maximum likelihood pe caracter) nu are ceas de bit. Pentru fiecare moment de start posibil citeste cele 7 celule ale caracterului (start, 5 biti, stop) din energia Mark / Space pe cate un bit si alege momentul cu cea mai buna potrivire. Dupa ce a prins semnalul, stie ca urmatorul caracter vine la o perioada de caracter (emitatorul e o masina) si il citeste acolo **chiar daca e slab**: in fading, decodoarele cu ceas de bit cauta din nou fiecare start si pierd mai mult decat a durat fading-ul.
- Caracterele citite nesigur in fading se tin deoparte: apar cand semnalul revine (pana la ~1,6 s), se arunca daca nu revine. Altfel textul apare imediat (~0,2 s dupa caracter).
- **Pe zgomot nu scrie nimic**: primul caracter trebuie sa fie curat si peste zgomot, iar urmatoarele doua sigure la locul prezis. De aceea nu are nevoie de SQL. Dupa o pauza de tastare (purtatoarea ramane pe Mark), urmatorul caracter apare direct.
- **Vot**: ruleaza in plus un Matched Filter. Textul e cel ML; unde Chebyshev si Matched Filter citesc **amandoua** acelasi alt caracter, cu stop valid, la acelasi moment, castiga ele. Costa putin procesor in plus.
- NB/DNR si latimea filtrului schimba doar SNR-ul si AFC-ul (si martorii votului). ATC, SNR-G, Volant si Sensibilitate se aplica doar martorilor clasici ai votului. AFC/PLL, NORM/REV si US-TTY se aplica.

Masurat (eroare pe toata transmisia, cu randurile pierdute in fading, ca la `bench_rtty.py` din GTTY; W6IWI 40 m: primele 14 minute):

| Decodor | W6IWI 40 m, slab cu fading adanc | W6IWI 20 m, fading | QRN 7086 (CER) | Zgomot |
|---|---:|---:|---:|---:|
| Chebyshev | 2,7% | 1,4% | 31,1% | 0 |
| Matched Filter | 4,7% | 1,2% | 39,4% | 0 |
| **ML** | 1,8% | 1,0% | 27,7% | 0 |
| **Vot** | 1,9% | 0,7% | 27,8% | 0 |
| DeepRTTY | 0,9% | 0,2% | 10,9% | 0 |
| GTTY, votul lui (pentru comparatie) | 2,0% | 0,8% | | |

Pe inregistrarile de concurs, diferenta fata de textul DeepRTTY scade de la 29-36% (Chebyshev) la 19-25% (ML si Vot).

## Modelul DeepRTTY

- Modelul (`model_rtty_2026-12.onnx`, din 12 decembrie 2026: 3,5 milioane de parametri, ferestre de 6 s) e **inclus in program**; nu se descarca nimic. Se incarca la prima alegere a decodorului DeepRTTY ("DeepRTTY: se incarca modelul...").
- Textul **gri** de sub terminal e provizoriu (se reface la fiecare secunda); se confirma (verde, in terminal) dupa cateva secunde. E normal: modelul are nevoie de semnal si **dupa** fiecare caracter.
- Langa decodor alegi cat de repede se confirma:

| Alegere | Confirmare (mediana) | Cand |
|---|---|---|
| **Turbo** | ~1,3 s | Pasul 0,5 s; textul gri se reface la fiecare 0,5 s. De ~4 ori mai mult procesor decat Rapid (pe un PC obisnuit, cateva procente) |
| **Rapid** (implicit) | ~3,5 s | Pasul ferestrelor 2 s |
| Normal | ~6,5 s | Pasul 4 s, ca in referinta autorului |

Cu modelul actual, precizia e practic aceeasi la toate trei (masurat pe W6IWI: 0,19% / 0,16% erori la Turbo / Rapid; pe QRN 11,5% / 10,9%, cu aceleasi mesaje intregi; pe inregistrarile de concurs textul Turbo coincide ~99% cu cel Rapid); Normal ramane pentru cine prefera textul mai rar actualizat. Setarea veche "Precis" trece pe Normal.

Schimbarea in timpul decodarii reporneste DeepRTTY (textul gri de atunci se pierde).
- **Acordul**: AFC/PLL si o corectie de acord de pana la 60 Hz (un click langa semnal) nu repornesc DeepRTTY - modelul tolereaza ~30 Hz dezacord (W6IWI: 0,16% erori acordat, 0,14% la 30 Hz, 0,66% la 45 Hz), deci textul gri nu se pierde (W6IWI cu o corectie de 25 Hz la fiecare 10 s: 0,16% erori, inainte 50%). Un salt mai mare (alt semnal, QSY) sau schimbarea NORM/REV il pornesc de la capat.
- Modelul primeste **audio-ul original**, prin propriul front-end. NB, DNR si latimea filtrului schimba doar masurarea SNR si urmarirea AFC/PLL, nu intrarea modelului.
- SQL, SNR-G, ATC, Volant si Sensibilitate nu modifica textul neural (DeepRTTY are filtrul lui de zgomot). NORM/REV si US-TTY se aplica.
- Sub terminal apare cat audio asteapta decodarea si cate recuperari dupa suprasarcina au fost (daca procesorul nu tine pasul pe live, decodorul renunta la audio-ul vechi si reia de la semnalul nou).
- Daca modelul nu se poate incarca, programul revine pe Chebyshev si spune de ce.

## Profiluri de receptie

Lista **Profil** pune dintr-o data reglajele potrivite unei situatii. Sunt puncte de pornire masurate pe inregistrari reale (W6IWI), nu o alegere automata:

| Profil | Decodor | Utilizare |
|---|---|---|
| Semnal bun · rapid | Matched Filter | Acord bun, fading lent, fara intarzierea modelului |
| Semnal slab · DeepRTTY | DeepRTTY | Cele mai putine erori pe QRN; confirmare dupa ~3,5 s (Rapid) |
| QRN / flutter · rapid | Chebyshev | Alternativa clasica rapida la flutter |

## In concurs

Masurat pe doua inregistrari reale de concurs (FTX-1, RTTY-L, mai multe statii simultan; in benchmark: `contest-1390`, `contest-1520`, `contest-2130`):

- **DeepRTTY** e recomandat: e decodorul cu cele mai putine erori masurate (pe inregistrarile cu text cunoscut, inclusiv QRN). Cu **Rapid** (implicit), textul se confirma dupa ~3,5 s.
- Daca vrei text **imediat**, **Vot** sau **ML**: diferenta fata de DeepRTTY 22% / 19% / 25% la cele trei perechi, fata de 29% / 33% / 36% la Chebyshev si 27% / 31% / 36% la Matched Filter. Pe zgomot nu scriu nimic, fara SQL.
- **ATC** nu e un castig general: la o pereche a ajutat putin (37% fata de 40% diferenta fata de DeepRTTY), la alta a stricat mult (38% fata de 25%). Porneste-l doar la fading selectiv vizibil.
- Statiile departate de centrul filtrului statiei (in RTTY-L, filtrul e in jurul 2125-2295 Hz) se decodeaza mai greu cu orice decodor: pentru ele, QSY (dublu click pe A-TUNE) le aduce in centru.

Toate profilurile pornesc cu SQL 35%, volant activ si pragurile implicite. Profilul **pastreaza** acordul (Mark), NORM/REV, AFC/PLL si ITA2/US-TTY. Daca modifici de mana un reglaj, profilul devine **Personalizat**.

NB si ATC nu sunt pornite de niciun profil: pe proba QRN masurata au iesit mai slab decat Chebyshev simplu. Le poti porni de mana pentru alt tip de interferenta.
