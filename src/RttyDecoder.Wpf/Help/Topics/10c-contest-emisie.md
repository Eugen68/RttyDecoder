# Contest: macro-uri, seriale si emisie

## Tastele F1-F7

**S&P** debifat = **Run**; bifat = **Search & Pounce**. Fiecare mod are setul lui de macro-uri:

| Tasta | Run | S&P |
|---|---|---|
| F1 | CQ TEST | Indicativul tau (se poate repeta oricand) |
| F2 | Raportul si schimbul, cu serialul fixat | Schimbul tau |
| F3 | AGN AGN PSE | AGN AGN PSE |
| F4 | TU | TU |
| F5 | NR? NR? | NR? NR? |
| F6 | CALL? CALL? | CALL? CALL? |
| F7 | QRZ? DE indicativul tau | TU 73 GL |

F5-F7 sunt mesaje libere: click dreapta pe buton = editare (variabilele `{MYCALL}`, `{CALL}`, `{RST}`). Fisierele de macro-uri mai vechi (doar F1-F4) primesc automat F5-F7 implicite.
| Esc | STOP emisie | STOP emisie |

- **Mouse-ul deasupra** unui buton F arata textul care pleaca (serialul e estimat pana la fixare).
- **Click dreapta** pe un buton F = editare, separat pentru Run si S&P.
- Macro-urile se salveaza pe concurs (`Contests\Macros\<concurs>.macros.json`); daca lipsesc, se creeaza cu seturile implicite.
- **In decodor**: cat timp fereastra Contest e deschisa, butoanele F1-F7 ale decodorului arata aceleasi macro-uri (Run sau S&P) si trimit prin concurs, cu serialul fixat la F2. Se editeaza doar din fereastra Contest. F8 ramane al decodorului. La inchiderea ferestrei Contest, macro-urile decodorului revin neschimbate.
- Variabile: `{MYCALL}` indicativul sesiunii, `{CALL}` indicativul corespondentului, `{RST}` raportul trimis, `{EXCHANGE}` serialul (la BARTG HF si ora UTC) plus schimbul fix.

## Enter (ESM)

Cu bifa **ESM** (implicit), Enter in formular trimite mesajul potrivit starii:

| Mod | Starea | Enter |
|---|---|---|
| Run | fara indicativ | CQ (F1) |
| Run | indicativ, fara schimb primit | Raportul (F2); repetat = acelasi serial |
| Run | schimbul primit completat | Logheaza, apoi TU (F4) |
| S&P | fara schimb primit | Indicativul tau (F1) |
| S&P | schimbul primit completat | Schimbul tau (F2) |
| S&P | schimbul trimis | Logheaza (fara emisie) |

Cursorul trece singur la campul urmator. Cu ESM debifat, Enter doar logheaza. TU apasat separat nu logheaza.

## Serialele

- **F2** (sau **Fixeaza QSO / serial**) rezerva numarul si il **salveaza pe disc inainte de emisie**. Repetarea foloseste acelasi numar, chiar si dupa repornirea aplicatiei.
- Indicativul si schimbul transmis raman blocate pana la logare sau **Anuleaza**.
- Un serial anulat sau sters nu se refoloseste (poate fi fost deja transmis).

## Emisia

- Foloseste configuratia de emisie a aplicatiei: **FSK** cu statia conectata in **RTTY-L sau RTTY-U**, sau **AFSK** cu statia in **DATA-U / USB** (tonurile pe perechea decodorului).
- **QSY automat** (daca e bifat in Setari transmisie) se face **doar in S&P**: statia merge pe frecventa calculata de A-TUNE. In Run statia ramane pe frecventa ta.
- Mesajele Contest nu se pun in coada peste o emisie activa: asteapta sfarsitul sau apasa STOP.
- Macro-urile F1-F8 ale ferestrei principale nu sunt atinse.
