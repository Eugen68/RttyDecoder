# Contest: logare si jurnal

## Formularul

- **Indicativ**: click pe un indicativ in terminal sau in lista statiilor (cu fereastra Contest deschisa), sau scris de mana.
- **QSY din skimmer** (dublu click pe o statie): formularul trece pe statia noua - campurile corespondentului de dinainte se sterg (RST-ul ramane) si se scrie indicativul nou. Un indicativ **lucrat deja** pe banda apare **gri si taiat**, ca in decodor.
- **Frecventa RF** in kHz: cu **CAT** bifat e frecventa **semnalului** - Mark-ul pe RF, ca in lista statiilor (rotunjita la 10 Hz). In RTTY-L / RTTY-U e aceeasi cu VFO-ul dupa QSY; in **AFSK** (DATA-U / USB) VFO-ul e cu tonul audio (~1,5-2 kHz) mai jos, iar in jurnal intra frecventa reala a semnalului. Fara statie, debifeaza CAT si scrie frecventa.
- **RST primit**, **Nr. primit**, **Schimb primit**, plus campurile suplimentare (nume, diverse, sectiune, locator, prefix WPX, comentariu). Se vad **doar campurile cerute de concurs** de la statia din formular (de exemplu la Roundup: stat pentru W/VE, numar pentru DX); eticheta spune ce se asteapta (Zona CQ, Stat/prov., Ora). Fara indicativ se vad toate campurile concursului. Un camp care are deja ceva (de exemplu la corectarea unui QSO) se vede oricum.
- **Ora UTC**: goala = **momentul logarii** (ca in N1MM), nu cel in care s-a trimis raportul si s-a fixat serialul - cat e goala, in camp se vede **ora UTC curenta in gri**; altfel `yyyy-MM-dd HH:mm:ss`.
- Mesajul de sub formular (si **Verifica**) arata erorile, dublele si multiplicatorii noi.
- **Sterge campurile (Alt+W)** goleste indicativul si tot ce ai primit de la corespondent (Nr., schimb, nume, locator, comentariu, ora). **RST-ul ramane**, la fel frecventa. Un QSO fixat se elibereaza, ca la **Anuleaza**; serialul lui nu se refoloseste.

## Preluarea din terminal

Click pe un cuvant din textul decodat (care nu e indicativ):

| Ce dai click | Unde ajunge |
|---|---|
| Un RST `5x9` (`599`, `579`, `589`...) sau `5NN` | RST primit (`5NN` devine `599`) |
| Un numar | Nr. primit (daca are seriale si campul e gol), altfel ca un cuvant |
| Un locator (`KN25`, `JO62QM`) | Locator, daca concursul il cere |
| Un cuvant (sectiune, nume, zona) | **primul camp gol** cerut de concurs, in ordinea din regulament (de exemplu Nume, apoi Loc la NAQP). Daca toate sunt pline, inlocuieste primul. |

Cuvintele uzuale (DE, TU, K, CQ, TEST, NR, 73...) sunt ignorate, la fel ora si textul trimis de tine. Sub mouse, cuvintele care se pot prelua se evidentiaza si cursorul devine mana. Preluarea nu transmite nimic. Cu ESM, dupa raport cursorul merge tot in primul camp gol cerut de concurs. Un serial chiar egal cu 599 se scrie de mana.

## Logarea

- **Enter** cu **ESM** bifat: vezi subiectul despre macro-uri si emisie. Fara ESM, Enter doar logheaza.
- **Logheaza QSO** salveaza QSO-ul. Un **dublu** ramane in jurnal, marcat; nu e sters automat.
- Salvarea e sigura: intai se scrie o copie, iar daca scrierea esueaza nimic nu avanseaza. La o eroare de salvare mesajul ramane vizibil, iar inchiderea ferestrei si a aplicatiei e oprita, ca sa nu pierzi QSO-uri.

## Jurnalul

Click dreapta pe un QSO:

| Comanda | Ce face |
|---|---|
| Look-up QRZ.com | Pagina indicativului pe QRZ.com, in browser |
| Corecteaza selectat... | QSO-ul trece in formular; dupa modificari, **Salveaza corectia**. Serialul deja transmis nu se schimba. O corectie nesalvata nu inlocuieste QSO-ul original. |
| Sterge selectat... | Cere confirmare; dublele si multiplicatorii se recalculeaza. |

Dublele apar in jurnal cu galben. Sus: ceasurile **UTC** si **LOCAL**; dedesubt, totalul: QSO-uri, duble, multiplicatori (fara punctaj).
