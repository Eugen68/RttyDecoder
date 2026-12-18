# Modul Contest

**Contest > Deschide fereastra de concurs**, sau **Ctrl+Shift+C**, deschide o fereastra separata,
nemodala. Decodorul ramane disponibil. O singura fereastra Contest este deschisa la un moment
dat; repetarea comenzii o aduce in fata. Inchiderea ei salveaza formularul si nu opreste receptia.

Fereastra Contest este **independentă**: se minimizează singură, iar minimizarea decodorului
nu o ascunde (la fel și Skimmer). Opțiunea **Deasupra decodorului** este bifată implicit: când
decodorul vine în față, Contest este adusă peste el (fără să-i ia focusul). Debifați-o pentru a
permite ferestrei Contest să rămână în spate. **Ctrl+Shift+C** readuce
Contest în față. Alegerea se păstrează dacă închideți și redeschideți Contest cât timp
aplicația rămâne pornită. **Poziția și mărimea** ferestrei Contest se salvează în `settings.json`
și se refac la următoarea deschidere. Deasupra jurnalului sunt ceasurile **UTC** și **LOCAL**.

Cât timp fereastra Contest este deschisă, butoanele **F1–F7 ale decodorului** arată macro-urile
concursului (Run sau S&P, după bifă) și trimit prin concurs, exact ca în fereastra Contest
(serialul se fixează la F2). F8 rămâne al decodorului. La închiderea ferestrei Contest,
macro-urile decodorului revin la conținutul lor; ele nu sunt modificate nici în `settings.json`.

Biblioteca [HamContest](https://github.com/Eugen68/HamContest) este un submodul (ramura
`concursuri-simple`, versiunea 0.2: concursuri incluse, fara import UDC si fara punctaj). Clonati cu submodule:

```sh
git clone --recurse-submodules https://github.com/Eugen68/RttyDecoder.git
```

Meniul **Ajutor** al ferestrei Contest: **Ajutor** deschide fereastra de ajutor a aplicatiei la
subiectele de concurs (pe scurt, concursuri si sesiuni, logare si jurnal, macro-uri/seriale/emisie,
export); **Despre** arata versiunea aplicatiei, build-ul si biblioteca HamContest.

## Concursurile

Concursul se alege din lista: OK DX RTTY, SARTG New Year RTTY, ARRL RTTY Roundup, BARTG RTTY Sprint,
XE RTTY (FMRE), CQ WW WPX RTTY, NAQP RTTY, YB DX RTTY, BARTG HF RTTY. Pentru fiecare, programul stie
schimbul (si variantele lui: la Roundup W/VE dau statul, DX numarul), dublele, multiplicatorii pentru
culori si coloanele Cabrillo. Nu se calculeaza punctajul. Verificati regulamentul curent inainte de concurs.

**Fișiere → Concurs al meu...** descrie un concurs care lipseste: nume, nume Cabrillo, schimb fix trimis,
serial, campurile primite (RST, numar, nume, un camp in plus), duble pe banda sau o data in concurs,
tari DXCC colorate. Se salveaza ca JSON in `Contests\MyContests` si apare in lista.

| Continut | Folder implicit |
| --- | --- |
| Concursuri proprii `.json` | `%APPDATA%\YO9VA\RttyDecoder\Contests\MyContests` |
| Macro-uri F1-F7 pe concurs | `%APPDATA%\YO9VA\RttyDecoder\Contests\Macros` |
| Jurnale `.contest.json` | `%APPDATA%\YO9VA\RttyDecoder\Contests\Sessions` |

Sesiunea contine definitia concursului cu care a inceput; schimbarea ulterioara a unui concurs propriu
nu o modifica. Sesiunile vechi facute cu UDC nu se mai deschid (fisierul ramane neatins).
Schimbul fix trimis se completeaza din **Setari → Statia mea si loggere** (`{CQZ}`, `{NAME}`...;
zona CQ si din cty.dat).

## Introducere si logare

- Click pe un indicativ in terminal sau lista statiilor il trimite si formularului Contest,
  daca fereastra este vizibila si nu exista un QSO fixat/corectie in lucru.
- **Click pe un numar sau un cuvant** din terminal (care nu e indicativ) il preia in formular:
  `599`/`5NN` = RST primit; un numar = **Nr. primit** (daca concursul are seriale si campul e gol),
  altfel **Schimb primit**; un cuvant (sectiune, nume, zona) = **Schimb primit**. Cuvintele uzuale
  (DE, TU, K, CQ, TEST, 73...) sunt ignorate, la fel ora si textul trimis. Sub mouse, cuvintele care se
  pot prelua se evidentiaza (fundal si subliniere) si cursorul devine mana, ca la indicative. Preluarea
  nu transmite nimic. Limita: un serial chiar egal cu 599 se introduce de mana.
- Cat e deschisa fereastra Contest, **indicativele din terminal si din lista statiilor sunt colorate**
  dupa starea lor in sesiune, pe banda curenta: **gri taiat = dublu**, **roz = multiplicator nou**,
  culorile obisnuite = QSO valid. Tooltip-ul o spune si in cuvinte. Calculul e facut de HamContest
  (`ContestRules.CreatePreview`), fara schimbul primit: **dublu** = indicativ lucrat deja pe banda
  (sau o data in concurs, dupa regulament); multiplicatorii care vin din indicativ (tara DXCC, prefix WPX,
  zona CQ din cty.dat) se vad inainte de QSO, cei care vin din schimb (stat, district) abia la logare.
  Culorile se refac la fiecare QSO si la schimbarea benzii (prin CAT).
- **CAT** preia frecventa RF afisata de statie, in kHz. La pierderea conexiunii, logarea cere
  debifarea CAT si completarea manuala. Nu se foloseste frecventa audio Mark/Space.
- Formularul arata doar campurile cerute de la statia din formular, cu eticheta lor (Zona CQ,
  Stat/prov., Ora...). La WPX, pentru portabile prefixul se introduce explicit; prefixul simplu se
  calculeaza pentru indicative fara bara.
- **Verifica** si mesajul de sub formular indica erorile, dublele si multiplicatorii noi.
- **Enter** in formular, cu **ESM** bifat (implicit), trimite mesajul potrivit starii:

  | Mod | Starea | Enter |
  | --- | --- | --- |
  | Run | fara indicativ | CQ (F1) |
  | Run | indicativ, fara schimb primit | raportul (F2, fixeaza serialul; repetat = acelasi serial) |
  | Run | schimbul primit completat | logheaza QSO-ul, apoi TU (F4) |
  | S&P | fara schimb primit | indicativul tau (F1) |
  | S&P | schimbul primit completat | schimbul tau (F2) |
  | S&P | schimbul trimis | logheaza QSO-ul (fara emisie) |

  Dupa raport cursorul trece la numarul/schimbul primit, dupa logare la indicativ. Cu ESM debifat,
  Enter doar logheaza.
- **Logheaza QSO** salveaza QSO-ul. Un dupe ramane
  in jurnal, cu zero puncte; nu este sters automat. Ora UTC poate ramane goala pentru momentul
  curent sau poate fi introdusa ca `yyyy-MM-dd HH:mm:ss`.
- **Click dreapta pe un QSO** din jurnal: **Look-up QRZ.com** (pagina indicativului in browser),
  **Corecteaza selectat...** (QSO-ul trece in formular, apoi **Salveaza corectia**; serialul deja
  transmis nu poate fi schimbat) si **Sterge selectat...** (cere confirmare; scorul si dublele se
  recalculeaza).

O corectie nesalvata nu inlocuieste QSO-ul original. Salvarea jurnalului foloseste mai intai o
copie a sesiunii: daca scrierea esueaza, randurile si contorul activ nu sunt avansate. La o
eroare de salvare, mesajul ramane vizibil; inchiderea ferestrei/aplicatiei este oprita pentru
a permite remedierea erorii.

## Seriale si emisie

**Fixeaza QSO / serial** rezerva numarul si salveaza rezervarea asociata indicativului.
F2 face acelasi lucru inainte de a trimite raportul. Repetarea foloseste acelasi numar,
inclusiv dupa redeschiderea sesiunii. Indicativul si schimbul transmis sunt blocate pana la
logare sau anulare. **Anuleaza** nu recicleaza un serial care ar fi putut fi transmis.

In fereastra Contest:

| Tasta | Actiune |
| --- | --- |
| F1 | CQ TEST cu indicativul sesiunii |
| F2 | Raport si schimb repetat, cu serialul fixat |
| F3 | AGN AGN PSE |
| F4 | TU cu indicativul sesiunii |
| Esc | STOP TX prin emitatorul existent |

Debifati **S&P** pentru Run. Bifati **S&P** pentru Search & Pounce, unde F1 trimite
indicativul propriu, F2 trimite schimbul si F4 confirma cu TU. In S&P, F1 (indicativul propriu)
se poate repeta si dupa ce QSO-ul a fost fixat cu F2; in Run, F1 (CQ) cere logarea sau anularea
QSO-ului curent. Fiecare set poate fi editat
separat prin click dreapta pe butoanele F1–F4. Tineti cursorul peste buton pentru previzualizare.
Serialul din previzualizare este estimat pana la rezervare.

La alegerea unui concurs sau redeschiderea unei sesiuni, se incarca macro-urile concursului din
`Contests\Macros` (de exemplu `CQ-WPX-RTTY.macros.json`). Daca fisierul lipseste, se creeaza automat
cu seturile generice Run si S&P. Un fisier invalid este pastrat si eroarea este afisata.
In F2, `{EXCHANGE}` este serialul (la BARTG HF si ora UTC) plus schimbul fix.

Emisia foloseste configuratia FSK/CAT a aplicatiei, numai cu statia conectata in RTTY-L/U.
Optiunea QSY automat inainte de raspuns se aplica **numai in S&P** (statia merge pe frecventa
corespondentului calculata de A-TUNE). In Run statia ramane pe frecventa ta: altfel, la fiecare
A-TUNE pe un corespondent care raspunde alaturi, frecventa de Run ar aluneca. Logarea, schimbarea sesiunii si
anularea sunt blocate inclusiv in scurta asteptare pentru QSY. Mesajele Contest nu sunt puse
in coada peste o emisie activa; asteptati sfarsitul sau apasati STOP. Macro-urile normale ale
ferestrei principale nu sunt rescrise. TU nu logheaza automat un QSO.

## Export

**Unelte → Export ADIF** deschide salvarea unui `.adi`, cu o locatie sugerata in Documente; nu scrie
langa executabil. ADI 3.1.8 contine UTC, frecventa MHz, banda, RTTY, RST, seriale, schimburile
transmis/primit, nume, locator, comentariu si indicativul propriu. Include si QSO-urile duble.
Campurile ADI sunt ASCII imprimabil: caracterele internationale sunt refuzate explicit,
fara transliterare/pierdere silentioasa. Jurnalul JSON pastreaza integral textul original UTF-8.

**Unelte → Export Cabrillo** scrie randurile QSO cu coloanele concursului, fara `CLAIMED-SCORE`
(punctajul il face organizatorul). In **Antete Cabrillo** completati
categoria reala, cate o linie `CHEIE: valoare`. Exemplu de sintaxa, de adaptat categoriei proprii:

```text
CATEGORY-OPERATOR: SINGLE-OP
CATEGORY-BAND: ALL
CATEGORY-POWER: LOW
CATEGORY-ASSISTED: NON-ASSISTED
CATEGORY-TRANSMITTER: ONE
OPERATORS: YO9VA
```

Modul este RTTY; antetele cerute suplimentar de organizator (nume, adresa, club etc.) trebuie
adaugate de operator. Nu se inventeaza o categorie si nu se trunchiaza un schimb. Exportul nu
inseamna verificarea tuturor regulilor organizatorului.

## Date de tara

HamCallsign rezolva tara DXCC, continentul si zona CQ din cty.dat. QSO-urile retin identitatile
rezolvate la logare. Nu exista sincronizare multioperator.

CI verifica serialul salvat inainte de TX, repetare/restart, erori de scriere fara TX, editare,
duble, concursuri proprii, ADIF/Cabrillo si ferestre reale WPF. Un test al executabilului
publicat deschide fereastra din aplicatia parinte, o inchide/redeschide si produce capturi PNG,
folosind un profil temporar si o gazda care nu poate actiona CAT/PTT.
