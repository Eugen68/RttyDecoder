# Decodoare, modelul DeepRTTY si profiluri

Programul are trei decodoare, alese din lista **Decodor**:

| Decodor | Cum lucreaza | Cand il folosesti |
|---|---|---|
| **Chebyshev** (implicit) | Filtre pe cele doua tonuri si decizie bit cu bit | Bun la flutter si fading rapid; rapid, fara intarziere |
| **Matched Filter** | Integreaza un bit intreg pe fiecare ton, cu normalizarea tonurilor | Cel mai bun clasic pe semnal slab si fading lent; slab la flutter rapid |
| **DeepRTTY** | Model neural (ONNX) care citeste ferestre de audio | Cele mai putine erori pe semnal slab si QRN; textul vine cu intarziere |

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
- Daca vrei text **imediat**, **Chebyshev** si **Matched Filter** sunt foarte apropiate pe aceste inregistrari (MF cu 1-2% mai aproape de DeepRTTY). Cu SQL pornit, textul fals din zgomot ramane mic la amandoua.
- **ATC** nu e un castig general: la o pereche a ajutat putin (37% fata de 40% diferenta fata de DeepRTTY), la alta a stricat mult (38% fata de 25%). Porneste-l doar la fading selectiv vizibil.
- Statiile departate de centrul filtrului statiei (in RTTY-L, filtrul e in jurul 2125-2295 Hz) se decodeaza mai greu cu orice decodor: pentru ele, QSY (dublu click pe A-TUNE) le aduce in centru.

Toate profilurile pornesc cu SQL 35%, volant activ si pragurile implicite. Profilul **pastreaza** acordul (Mark), NORM/REV, AFC/PLL si ITA2/US-TTY. Daca modifici de mana un reglaj, profilul devine **Personalizat**.

NB si ATC nu sunt pornite de niciun profil: pe proba QRN masurata au iesit mai slab decat Chebyshev simplu. Le poti porni de mana pentru alt tip de interferenta.
