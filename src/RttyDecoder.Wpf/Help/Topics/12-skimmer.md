# Skimmer RTTY

**Skimmer > Deschide skimmer-ul RTTY** sau **Ctrl+Shift+K**. Skimmer-ul e o fereastra separata: decodorul principal lucreaza la fel cu ea sau fara ea. Receptorul SDR se deschide doar la **PORNESTE** si se elibereaza la **OPRESTE** sau la inchiderea ferestrei, deci alt program il poate folosi cat timp skimmer-ul e oprit.

## Ce face

Asculta toata banda IQ a receptorului SDR (48, 96 sau 192 kHz), gaseste fiecare semnal RTTY (doua tonuri la 170 Hz) si il decodeaza separat cu DeepRTTY. Lista arata pentru fiecare statie frecventa Mark-ului, indicativul, prefixul tarii (DL, I, G...), insigna **CQ** (cyan) daca cheama CQ, cat e peste zgomot si ultimul text.

- **Indicativul** e al statiei care cheama (cea care tine frecventa), dupa reguli fixe; indicativele celor care ii raspund nu ajung pe rand:
  - **CQ ... X** in aceeasi emisie (intre ele doar cuvinte fara cifre: TEST, DE, DX, numele concursului, sau 1-3 cuvinte scurte stricate de zgomot): X e statia. CQ-ul se recunoaste si stricat ("CQCT X", "CQ1I X", "Q TEST X"). Ajunge un singur CQ daca X e in MASTER.SCP; altfel e galben pana la al doilea CQ cu X. Un CQ la sfarsitul emisiei, dupa un indicativ ("TU X CQ"), nu ia indicativul de dupa el (acela e cel care raspunde);
  - **TU X CQ / TU X TEST** (si "TU DL1ABC X TEST", "QSL TU X TEST"): X apare **gri**, ca probabil, si asteapta un CQ; "CQ ... X" dupa el il face sigur direct;
  - **repetat doar pe randul ei**: fara CQ si fara TU, un indicativ dat de cel putin 3 ori in ultimul minut (nu dupa DE si nu urmat de raport, cum apare cel lucrat) si care **nu apare pe nicio alta frecventa** din banda e tot **gri**. Cei care raspund apar pe mai multe frecvente (cheama mai multe statii), deci nu trec; daca indicativul gri apare apoi si pe alt rand, randul ramane fara el;
  - alt CQ pe aceeasi frecventa ia locul indicativului; unul sigur se schimba doar cu unul sigur (in MASTER.SCP sau dat de doua ori), ca un CQ citit gresit o data sa nu mute randul. Cat timp statia de pe rand inca se aude acolo, si un indicativ din MASTER.SCP trebuie dat de doua ori ("CQ TEST X X", doua chemari, sau TU X CQ inainte): un "CQ" citit din zgomot inaintea celui care raspunde nu ia locul statiei. Daca statia de pe rand se aude acum pe alta frecventa din banda (a facut QSY), o singura chemare a celei noi ajunge. Daca indicativul de pe rand nu mai apare deloc ~25 s, statia a plecat: ultimul TU X / CQ X ii ia locul; dupa ~50 s fara el si fara altul, randul ramane fara indicativ (mai bine gol decat al altei statii);
  - emisiile se despart dupa randurile noi din macro-uri si dupa pauzele fara niciun caracter (~2 s); indicativul propriu nu apare niciodata.
- **Filtre** (bife sus): **doar CQ** = doar statiile care cheama CQ acum (in ultimul text); **doar noi** = fara dublurile din log-ul de concurs; **doar multiplicatori** = doar cele care aduc un multiplicator nou. Ultimele doua lucreaza cu fereastra Contest deschisa. Statia pe care esti acordat ramane mereu. Statiile ascunse nu apar nici in lista, nici cu eticheta pe banda; bara de jos arata cate sunt ("3 ascunse de filtre"). Spoturile pentru logger nu se filtreaza (logger-ul are filtrele lui).
- **Culori**: verde = indicativ cunoscut (MASTER.SCP / LoTW), galben = doar forma de indicativ, **gri** = doar din "TU X CQ / TEST", inca fara CQ (si eticheta de pe banda e gri). Cu fereastra Contest deschisa: roz = multiplicator nou, gri taiat = dublu.
- **Randul verde / galben**: decodorul principal e acum pe statia aceea (sub 15 Hz) sau aproape (sub 50 Hz). Frecventa ei (coloana kHz) e **galbena, ingrosata**: pe ea ai facut QSY. Randul de sub mouse e evidentiat discret.
- **In text**: rapoartele (599, 5NN, 579...) sunt galbene ingrosate, indicativul statiei verde, iar **indicativul propriu alb pe rosu** - te cheama cineva.
- **Sagetile 5NN**: sageata **rosie** in stanga randului = ultima statie din care s-a decodat un raport (5NN / 5x9), **portocalie** = penultima. Pe banda apar triunghiuri de aceeasi culoare, sus pe spectru, cu varful in jos si indicativul langa ele (1 = rosu, 2 = portocaliu). O statie care tocmai a dat 5NN e in QSO si in cateva secunde cheama din nou. Sageata dispare dupa 25 s fara un raport nou.
- **Setari > Ascunde textul decodat**: lista ramane doar cu frecventa, indicativul, tara, CQ si nivelul; textul se vede in continuare in tooltip-ul randului.
- **Tooltip** (mouse peste linia unei statii din banda): indicativul, tara, continentul, zonele CQ / ITU, frecventa, nivelul, ora UTC si textul complet.
- Un decodor nou primeste si ultimele 4 secunde de semnal, deci prinde de obicei si inceputul (CQ-ul cu indicativul).
- **Doar segmentele RTTY** (bifat implicit): statiile se cauta doar unde se lucreaza RTTY - 1.838-1.843, 3.570-3.600, 7.040-7.060 si 7.080-7.100, 10.140-10.150, 14.080-14.099, 18.100-18.109, 21.080-21.149, 24.920-24.929, 28.080-28.199 MHz (Mark-ul; cu extinderile din concursuri, fara balize). Pe banda, segmentele au o bara verde pe scara, restul e umbrit. Bifa sau debifa nu goleste lista: la bifare pleaca doar statiile din afara segmentelor, la debifare raman toate.
- **Segmente...** (langa bifa): segmentele se editeaza pe banda. Marginile apar ca linii verzi cu maner si frecventa lor (kHz, Mark-ul): **trage de o margine** spre stanga sau dreapta; **trage de bara verde de pe scara** ca sa muti tot segmentul (latimea ramane). Se rotunjesc la 100 Hz, au cel putin 0,5 kHz si nu trec peste segmentul vecin. Apoi **Salveaza** (raman si la urmatoarea pornire), **Renunta** (raman cele salvate) sau **Implicit** (segmentele de mai sus, apoi Salveaza). Pana la Salveaza se cauta cu segmentele vechi.
- **Doar RTTY**: o pereche de tonuri gasita in spectru apare in lista abia dupa ce canalul ei arata RTTY - un singur ton odata, schimbari dese in ritmul bitilor (45,45 Bd), fara pauze, iar tonurile se alterneaza (cand urca Mark-ul coboara Space-ul; QSB-ul, comun amandurora, nu conteaza). FT8/FT4, CW, purtatoarele sau doua semnale care se intampla sa fie la 170 Hz unul de altul nu apar - nici perechile false din benzile pline, cu tonul unei statii pe Mark si tonul alteia pe Space (pe 15 min de concurs, 20 m si 40 m: cu 45-60% mai putine randuri in lista, aceleasi indicative); frecventa lor e ignorata 90 s. Statiile pot sta si la 80-130 Hz una de alta, cu tonurile intercalate, ca in concursuri: se gasesc si se decodeaza separat (probe: 25 de statii in 3 kHz, 50 in 6 kHz). Nu se cauta statii cu un ton in ultimii 3% de la marginile benzii IQ (acolo taie filtrul receptorului) sau la mai putin de 12 Hz de centru (linia de continuu). Doar cand tonul uneia cade la mai putin de ~20 Hz de tonul alteia nu se mai pot desparti si ramane cea mai tare; o statie foarte slaba stransa intre doua tari se decodeaza cu greseli. In bara de jos, "in verificare" sunt perechile care inca se verifica (cateva secunde). O statie RTTY care tine doar purtatoarea pe Mark (fara text) apare cand incepe sa transmita.

- **Shift inversat**: o statie emisa pe banda laterala gresita (Mark sub Space) se gaseste la fel; la inceput fiecare statie se decodeaza pe ambele polaritati pana se vede care da text de concurs (cu incredere mare si cu indicative care nu sunt ale vecinelor), apoi ramane doar aceea. Cand polaritatea inversa castiga, textul ei il inlocuieste pe cel fara sens. Decodarea dubla dureaza doar cateva secunde pe statie.
- **Pauze intre transmisii**: cand o statie tace, canalul ei prinde tonurile vecinelor; textul din acele momente (perechea ei nu se vede in spectru mai mult de 3 s) nu se afiseaza. O statie confirmata din care nu iese niciun caracter in 20 s (de obicei o pereche facuta din tonurile a doua vecine) iese din lista.
- **Setari > Clear** sterge pe loc toate statiile din lista si de pe banda (si perechile in verificare); skimmer-ul le gaseste din nou pe cele care emit. In jurnal apare un rand CLEAR.
- **Statii in pauza**: o statie cu text care nu mai emite de ~15 s nu dispare: randul ei ramane in lista, estompat, cu textul de pana atunci, eticheta de pe banda devine gri, iar spectrul ei gri estompat; decodorul ei trece la alta statie. Daca emite din nou pe aceeasi frecventa, continua pe acelasi rand. Dupa 3 minute de tacere iese din lista. Bara de jos arata cate sunt in pauza ("44 statii RTTY (6 in pauza)"). Doua statii la ~170 Hz una de alta (cu un ton comun), fiecare cu indicativul ei, raman amandoua; o banda laterala, care repeta textul vecinei, se scoate in continuare.

## Banda

- Sus e **waterfall-ul**, cu etichetele statiilor deasupra lui, inclinate la 45 de grade (pornesc din linia statiei si urca spre dreapta; cand doua sunt prea aproape, apare cea care emite / mai puternica, cealalta ramane in lista); dedesubt e **linia spectrului** (cat de tare e fiecare semnal) si, la baza ei, cate o liniuta pentru fiecare statie decodata (in culoarea indicativului). Linia e spectrul real: fiecare statie RTTY apare ca doua varfuri, Mark-ul si Space-ul, la 170 Hz unul de altul (se vede shift-ul, dezacordul sau un ton slabit de QSB). CW, FT8 si celelalte semnale apar cum sunt. Scara se potriveste singura: zgomotul jos, cel mai tare semnal din vedere sus, si e comprimata spre varf, ca statiile slabe (6-15 dB) sa urce la o treime - jumatate din inaltime fara ca cele tari sa le striveasca. Sub fiecare statie spectrul are culoarea etichetei ei (verde = indicativ cunoscut, galben = nesigur, gri = inca fara indicativ; culorile de concurs pentru multiplicator nou si dupe); statiile in pauza sunt gri estompat, iar perechile inca in verificare (nu se stie inca daca sunt RTTY) sunt albastru deschis. Linia alba subtire de deasupra e **varful** (peak hold): ramane la cel mai tare nivel si coboara incet (4 dB/s), deci se vad si statiile care emit doar din cand in cand. Comutatorul **waterfall** din bara de sus il ascunde (impreuna cu etichetele): ramane doar spectrul, iar banda se strange; bifat din nou, revine la inaltimea de dinainte.
- **Linia galbena punctata** e VFO-A al statiei (cand e conectata). **Linia rosie punctata**, cu "TX", apare doar la split: frecventa de emisie (VFO-B). Se citeste la FTDX10 / FTX-1 direct (CAT), prin OmniRig si prin Hamlib.
- **Rotita** mouse-ului mareste / micsoreaza banda in jurul cursorului (pana la 1 kHz pe toata latimea). Nivelul semnalelor se masoara fata de zgomotul intregii benzi IQ, deci ramane acelasi si marit pe un segment aglomerat. Descarcarile (QRN) nu ridica zgomotul: un cadru al spectrului in care toata banda urca deodata (mediana liniilor de peste 4 ori cea obisnuita) nu intra in media din care se gasesc statiile, deci statiile slabe nu dispar la fiecare pocnitura. Daca zgomotul urca si ramane (castigul receptorului, banda care se deschide), dupa ~1,2 s se ia ca nivel nou.
- Cu banda marita, **cursorul la marginea din stanga sau din dreapta** devine un triunghi verde cu varful spre exterior si banda se deruleaza in acea parte (mai repede cu cat e mai aproape de margine).
- **Lista sta pe loc sub mouse**: cat timp mouse-ul e pe lista, statiile noi nu se adauga, cele plecate nu se scot si nimic nu se reordoneaza (textul se actualizeaza in continuare), ca randul pe care vrei sa dai click sa nu fuga. Derulezi tu, cu rotita. In bara de jos apare "lista tinuta pe loc (N schimbari in asteptare)"; cand muti mouse-ul de pe lista, ea se pune la zi. O statie a carei frecventa se misca putin nu-si mai schimba locul daca ramane intre aceleasi vecine.
- **Mouse-ul peste o statie din lista**: randul se evidentiaza si triunghiul verde de sub banda arata unde e; daca e in afara vederii, triunghiul sta la margine, cu varful spre ea. **Click** pe ea in lista deruleaza banda pana la ea. **Click pe un cuvant din textul ei** il preia in formularul Contest, ca la click in terminalul decodorului: un indicativ merge in campul Indicativ (si in clipboard), un numar, o zona, un nume sau o sectiune in campul potrivit, raportul (599 / 5NN) in RST. Fa intai QSY (dublu click), apoi click pe cuvinte: QSY-ul pe alta statie goleste formularul.

## QSY

**Dublu click** pe o statie din lista sau pe eticheta ei din banda: statia (FTDX10) se muta pe ea, iar decodorul principal ii preia perechea de tonuri.

- **RTTY-L / RTTY-U**: afisajul statiei ajunge exact pe Mark-ul corespondentului (2125 NORM / 2295 REV), deci emisia FSK pleaca pe frecventa lui.
- **USB / DATA-U / LSB / DATA-L** (AFSK): perechea lui ajunge pe perechea decodorului.
- QSY-ul trece prin aceeasi confirmare ca la A-TUNE: daca statia nu raporteaza frecventa noua, apare un avertisment.

La QSY, **indicativul statiei se copiaza in clipboard**, gata de lipit in log (o statie fara indicativ nu schimba clipboard-ul).

Click dreapta: QSY (exact ca dublu click, pe statia de sub mouse) sau Look-up QRZ.com.

## Pile Up (DX in split)

Un DX rar lucreaza split: emite pe frecventa lui si asculta mai sus ("UP 1-3", "UP 2"). Apelantul pe care il lucreaza raspunde cu **599** de pe frecventa lui, deci fiecare 599 de deasupra DX-ului arata unde asculta DX-ul in acel moment.

- **Pornire**: selecteaza DX-ul in lista (sau fa QSY pe el) si apasa **PILE UP**; ori click dreapta pe randul lui > **Pile Up: DX = statia aceasta**. Butonul devine portocaliu, cu indicativul DX-ului. Apasat din nou, se opreste (si la OPRESTE).
- **Cauta 599**: intai skimmer-ul decodeaza doar de la 0,2 kHz sub DX pana la 5 kHz deasupra lui; restul benzii e umbrit si nu se mai cauta (nici bifa "doar segmente RTTY" nu mai conteaza: apelantii trec des de capatul segmentului). In aceasta fereastra statiile apar si se decodeaza **imediat**, fara verificarea de cateva secunde, si primesc decodoare inaintea celorlalte - un 599 tine doar 2-3 secunde.
- **Fereastra se strange**: dupa **3 apelanti** cu 599, fereastra se strange in jurul ultimelor 599 (cel putin 1 kHz, cu 0,5 kHz margine), cu mai mult loc in directia in care se muta DX-ul. Fiecare 599 nou o muta sau o largeste. DX-ul insusi (±0,2 kHz) e mereu decodat.
- **Inapoi la 5 kHz**: daca trec **2 QSO-uri** ale DX-ului fara niciun 599 in fereastra (DX-ul a sarit in alta parte, sau s-a oprit), se cauta din nou pe toti cei 5 kHz. Cat inseamna 2 QSO-uri se vede din ritmul DX-ului (intervalul obisnuit dintre 599): de obicei 45-55 s, niciodata sub 30 s sau peste 60 s.
- **Cine a dat 599**: indicativul din jurnal si din tooltip e cel din textul venit odata cu raportul ("M0NIE M0NIE" ... "TU 599 033 033"), nu cel ramas pe rand: cand DX-ul asculta pe loc, toti apelantii lucrati vin pe aceeasi frecventa, deci pe acelasi rand din lista. Daca nu se vede niciun indicativ, apare "?".
- **Tiparul**: din ultimele 599 se vede cum se muta DX-ul: **fix** (asculta pe aceeasi frecventa), **urca** / **coboara** (cu un pas dupa fiecare QSO; la capat sare inapoi), **zigzag** sau **aleator**. Raportul recunoscut: 599 / 5x9, 5NN, TOO (FIGS pierdut: 5 = T, 9 = O) si 5995.
- **Pe banda**: DX-ul e o linie **cyan** cu "DX" (raportul lui "{C} 599" nu e al unui apelant: nu se numara si nu primeste sageata 5NN); fiecare 599 e un punct **rosu** sus pe spectru (cele vechi mai sterse, ultimul mai mare); unde va asculta probabil DX-ul la urmatorul QSO e o linie **verde punctata "urm?"**. Bara de pe scara arata fereastra decodata (plina cand e stransa). Sagetile 5NN raman ca de obicei.
- **Bara de jos**: "Pile Up 3Y0K: asculta ~14086.58 (+3.49 kHz) · urca 300 Hz · urmatorul ~14086.88 · fereastra 14085.6-14087.7".
- **Jurnalul** (Sursa > Salveaza jurnalul statiilor) are randuri PILEUP: pornirea, fiecare 599 numarat, strangerea si revenirea ferestrei, tiparul.
- **Unde sa chemi: VFO-B**. Langa PILE UP apare butonul **VFO-B → 14085.30**, cu frecventa recomandata (Mark-ul), marcata si pe banda cu un triunghi **galben "TX"**. La tiparul **fix**, recomandarea e putin alaturi (60 Hz) de frecventa ascultata, unde cheama toti ceilalti: filtrul DX-ului o prinde si acolo, mai curat. La **urca / coboara / zigzag** e unde va asculta DX-ul la urmatorul QSO ("urm?"); la **aleator**, unde a ascultat ultima oara. Apasat, butonul pune **VFO-B** al statiei acolo (Yaesu FTX-1 / FTDX10 direct prin CAT, alte statii prin OmniRig sau Hamlib), cu aceeasi legatura dintre afisaj si Mark ca la receptie, deci merge in orice mod. Receptia (VFO-A) ramane pe DX, iar **SPLIT**-ul il pornesti tu pe statie (mesajul de jos te anunta daca e oprit).
- **Te cheama pe tine?** In textul oricarei statii, indicativul tau e alb pe rosu; unul care **seamana** cu el (o litera schimbata, lipsa sau in plus: YO9UA, YO9VAE, O9VA in loc de YO9VA - DX-ul la limita te-a receptionat gresit, sau noi il decodam gresit) e negru pe **portocaliu**. Fiecare aparitie noua **clipeste de 3 ori**. Daca e cel asemanator, mai da-i indicativul de cateva ori; cand vine exact, dai raportul.

## Receptorul (SDRplay RSP1A pe iesirea RF a FTDX10)

In bara skimmer-ului raman **LNA − / +** si indicatorul **OVL** (suprasarcina). Restul e in **Setari > SDR...**, o fereastra care poate ramane deschisa cat reglezi (se aplica imediat):

- **SDR IQ (RF tap)**: SDRplay RSP direct, TRX-duo / HPSDR prin retea, cablu virtual / placa de sunet sau fisier WAV IQ (la fel ca meniul Sursa).
- **Banda IQ**: 48, 96 sau 192 kHz. **Seria receptorului**, daca sunt mai multe.
- **Receptorul dupa VFO**: receptorul se muta singur cand VFO-ul statiei iese din banda vazuta, cu VFO-ul la un sfert de banda sub centru (departe de linia de continuu din mijloc). Cat timp VFO-ul ramane in banda, lista nu se pierde.
- **Spectru inversat**: daca statiile apar oglindite (I si Q inversate pe drum).
- **Centru fara statie (kHz)**: centrul benzii IQ cand statia nu e conectata; la WAV frecventa la care a fost inregistrat, la cablu virtual LO-ul din programul SDR. Se poate scrie si direct in casuta **Centru kHz** de langa REC (Enter il aplica).
- **LNA (40m)** si **Atenuare IF (40m, dB)**: se tin minte **pe banda**. Cand statia (sau receptorul) trece pe alta banda, SDRplay-ul ia imediat LNA-ul si IF-ul tinute minte pentru ea; ce schimbi se pastreaza pentru banda de acum. O banda noua porneste de la valorile de atunci.
- **LNA automat**: la suprasarcini repetate LNA-ul urca singur o treapta si coboara dupa 5 minute de liniste.
- **Suprasarcina**: starea in direct (rosu = suprasarcina acum) - reglezi LNA-ul urmarind randul acesta.
- **AGC**: castig automat; oprit (implicit), atenuarea IF e fixa, mai bine pentru skimmer.
- **Corectie (ppm)** a ceasului receptorului si **notch broadcast** (filtrele AM/FM/DAB ale RSP1A).

Banda, seria si sursa se aplica la urmatoarea pornire; restul imediat. Programul **SDRplay API** (3.07 sau mai nou) trebuie instalat.

## Spoturi pentru logger (telnet)

In **Setari > Statia mea si loggere** (din skimmer: **Setari > Network...** deschide aceeasi fereastra) bifeaza **Spoturi telnet**: skimmer-ul porneste un server DX cluster pe **Portul** ales (implicit 7300). In logger (N1MM Logger+, DXLog, Win-Test, Log4OM) adauga un cluster Telnet pe **127.0.0.1** si acel port; la conectare se cere indicativul. Spoturile arata asa:

`DX de YO9VA-#:   14083.3  W1AW         RTTY 25 dB 45 BPS CQ           1349Z`

- frecventa e Mark-ul (ca afisajul statiei in RTTY-L), semnatura e indicativul tau cu **-#** (cum se recunosc skimmere-le);
- se spoteaza doar statiile decodate cu indicativ **sigur** (dupa regulile de mai sus: CQ cu indicativ din MASTER.SCP, CQ de doua ori, sau TU X CQ urmat de CQ X), o data la 10 minute pe aceeasi frecventa; cele gri sau galbene nu se spoteaza, iar cei care raspund niciodata;
- indicativele speciale cu mai multe cifre (DM800KM, OU25AEI, 4U30B) se recunosc doar daca sunt in MASTER.SCP sau LoTW;
- si doar cu indicativul auzit de curand (in ultimele ~150 de caractere, in ultimele 30 s): o statie care a plecat nu mai e spotata cu indicativul vechi, chiar daca frecventa ei mai pare ocupata;
- **Din retea**: si alte calculatoare (de ex. logger-ul pe alt PC); altfel doar acest calculator.

Serverul porneste si se opreste odata cu skimmer-ul.

## TRX-duo / Red Pitaya / HPSDR prin retea

**Sursa > TRX-duo / HPSDR (retea)** ia IQ-ul prin retea de la un TRX-duo (sau Red Pitaya) cu aplicatia **SDR receiver compatible with HPSDR**, ori de la alt receptor openHPSDR (Hermes, Angelia...). Doar receptie: programul nu aprinde niciodata MOX / PTT pe SDR.

- **Adresa receptorului** (Setari > SDR): butonul **Cauta** gaseste TRX-duo in retea si scrie adresa lui (cu mai multe receptoare arata un meniu). Gol = cautat in retea la pornire, pe fiecare placa de retea (si pe un cablu direct PC - TRX-duo). Cu adresa scrisa, daca TRX-duo nu raspunde, programul porneste singur aplicatia HPSDR din pagina lui web si asteapta pana la 15 s.
- **Protocolul HPSDR**: AUTO (cel in care raspunde receptorul), 1 (pana la 384 kHz) sau 2 (pana la 192 kHz). Pe TRX-duo alege si aplicatia pornita. Dupa o aplicatie de protocol 2, TRX-duo nu mai schimba aplicatia pana e oprit si pornit: programul ramane atunci pe 2 si spune.
- Receptorul e acordat de program, ca RSP-ul: **Receptorul dupa VFO** si **Banda IQ** merg la fel. LNA si atenuarea IF sunt doar ale SDRplay.
- Pachetele pierdute (reteaua, PC-ul) si convertorul saturat (semnal prea tare: pune un atenuator) se spun in linia de mesaje; la saturatie apare si **OVL**.
- Firewall-ul Windows trebuie sa lase programul sa primeasca UDP in reteaua locala (la prima pornire Windows intreaba).

## IQ din cablu virtual sau placa de sunet

**Sursa > Cablu virtual / placa de sunet** arata intrarile audio; alege-o pe cea pe care vine IQ-ul (de exemplu **CABLE Output** de la VB-Cable sau **Line 1** de la VAC), trimis de alt program SDR (SDRuno, HDSDR, SDR Console...) pe iesirea lui IQ.

- intrarea trebuie sa fie **stereo**: stanga = I, dreapta = Q (daca statiile apar oglindite, bifeaza **spectru inversat**);
- banda e rata intrarii din Windows (Sunet > Inregistrare > Proprietati > Avansat): 48, 96 sau 192 kHz - pune acolo aceeasi rata ca in programul SDR;
- **Setari > SDR > Centru**: frecventa centrala (LO) din programul SDR; se poate corecta si din mers, cand muti LO-ul acolo. Skimmer-ul nu poate muta el acel receptor, deci **dupa VFO** nu se aplica.

## Fara receptor: WAV IQ

**Sursa > Fisier WAV IQ** reda o inregistrare IQ stereo (I stanga, Q dreapta, 16 biti sau float) in timp real. Centrul se ia singur din fisier cand il are (inregistrarile skimmer-ului, HDSDR, SDRuno: chunk-ul "auxi" sau "_14080kHz" in nume); altfel scrie-l in **Setari > SDR**. Apoi **PORNESTE**.

## Inregistrare IQ

Butonul **● REC** (langa PORNESTE, sau **Sursa > Inregistreaza IQ**) salveaza IQ-ul receptorului, exact ce intra in skimmer, intr-un WAV stereo 16 biti. Pe buton apar durata si marimea; **■** opreste. OPRESTE skimmer-ul opreste si inregistrarea.

- **Unde**: Documente\RttyDecoder\IQ (**Sursa > Deschide folderul inregistrarilor**; alt folder din **Sursa > Alege folderul inregistrarilor**).
- **Numele**: IQ_20261214_101500Z_14080000Hz_96k.wav (ora UTC de start, centrul, banda). Centrul si ora sunt si in antet, ca la HDSDR / SDRuno, deci fisierul se deschide corect si in ele.
- **Marimea**: 96 kHz = ~23 MB pe minut (1,4 GB pe ora); 48 kHz jumatate (banda se alege in Setari > SDR). Sub 1 GB liber inregistrarea nu porneste, iar sub 0,5 GB se opreste singura.
- **Receptorul mutat dupa VFO**: incepe un fisier nou, cu centrul nou (un fisier are un singur centru).
- Discul scrie pe un fir separat, deci receptorul nu asteapta. Antetul se rescrie la 2 s: dupa o oprire brusca (pana de curent) fisierul se poate deschide, lipsesc cel mult ultimele secunde.

O inregistrare reala de pe RSP1A e cea mai buna proba pentru reglaje (pragul, marginea benzii, zgomotul): se reda de cate ori e nevoie, cu aceleasi statii.

## Decodorul ascultand prin SDR

In fereastra principala, la **Intrare**, alege **SDR: receptor din skimmer**: decodorul primeste audio ca de la un receptor, scos din IQ-ul RSP1A, in loc de audio-ul statiei. E un al doilea receptor SSB:

- **cu statia conectata prin CAT** urmeaza VFO-ul, pe frecventa si in modul statiei (RTTY-L / RTTY-U, LSB / USB, DATA), deci Mark-ul si Space-ul cad pe aceleasi tonuri ca de la statie; QSY, waterfall-ul si emisia merg ca pana acum;
- **fara statie** (de exemplu cu un fisier WAV IQ) urmeaza statia aleasa in skimmer: dublu clic pe ea (in lista sau pe banda) si receptorul SDR se muta acolo, in LSB, cu Mark-ul pe 2125 Hz si Space-ul pe 2295 Hz; pana la primul QSY decodorul primeste liniste;
- trebuie pornit skimmer-ul (el aduce IQ-ul);
- butonul **Monitor** (dupa Reglaje) il face sa se auda;
- banda audio e ~150-3050 Hz; **AGC SDR** (langa Monitor) alege castigul:
  - *Rapid* (implicit): imun la impulsuri; o pocnitura (QRN) nu-l face sa taca, un semnal puternic nou ajunge la nivel in ~0,2 s, iar dupa el castigul urca inapoi in ~1,5 s;
  - *Lent*: la fel, dar de ~5 ori mai incet; nivelul variaza mai putin intre statii;
  - *Oprit*: castig fix, dupa zgomotul de fond din ultimele ~10 s; statiile se aud cu nivelurile lor din banda, cele tari trec printr-un limitator;
- **doar statia** (langa AGC SDR) ingusteaza receptorul la ~500 Hz in jurul Mark/Space-ului pe care e acordat decodorul (centrul se muta cu el, si la AFC): o statie vecina la 300 Hz si mai departe scade cu peste 30 dB inainte de AGC si de decodor, deci nu mai trage castigul in jos si nu mai intra in fereastra DeepRTTY. Waterfall-ul arata atunci doar fereastra aceasta; pentru cautat statii lasa-l debifat sau foloseste skimmer-ul;
- pauzele dintre emisii (CQ, raspuns, schimb) sunt liniste si in receptor, si la decodor: intr-un program SDR care asculta toata banda le acopera celelalte statii, in receptorul de 3 kHz nu;
- tooltip-ul butonului Monitor numara golurile de redare, momentele fara frecventa si iesirile frecventei din banda IQ;
- cu IQ-ul de pe un cablu virtual / placa de sunet, linia de stare a skimmer-ului spune cand din cablu vine liniste exacta in mijlocul semnalului (sursa sau cablul a sarit date) sau cand lipsesc date;
- o **cadere a audio-ului SDR** (iesirea scade cu peste 12 dB, desi semnalul din banda nu a scazut la fel - deci nu e o pauza intre emisii) apare pe linia de stare, cu ora, durata si cauza: receptorul fara frecventa, frecventa in afara IQ-ului, IQ-ul de la skimmer a cazut, sau AGC-ul;
- IQ-ul de la SDRplay e preluat de un fir separat, cu prioritate peste normal, care tine pana la 2 s in asteptare: o clipa in care programul e ocupat (procesorul, memoria) intarzie sunetul, nu il intrerupe. Daca receptorul / USB-ul pierde totusi date, linia de stare a skimmer-ului spune "SDRplay: ~N ms lipsa de la sursa"; "ms pierdute - prelucrarea nu tine pasul" inseamna ca programul a ramas in urma cu peste 2 s;
- cu **Urmareste VFO-ul** din Setari > SDR receptorul se muta singur cand VFO-ul iese din banda IQ;
- in timpul emisiei decodorul sta, ca la audio-ul statiei.

## Jurnalul statiilor

La fiecare PORNESTE skimmer-ul scrie un fisier text in *Documente\RttyDecoder\Jurnal* (Sursa > Deschide folderul jurnalelor; alt folder din Sursa > Alege folderul jurnalelor; se opreste din Sursa > Salveaza jurnalul statiilor). Numele: `Skimmer_<data>_<ora>Z.txt`.

Fiecare rand: ora UTC, timpul IQ de la pornire (la un WAV, pozitia in fisier), evenimentul, numarul statiei, Mark-ul in kHz, semnalul in dB, indicativul si detaliile:

- **GASITA** - o pereche Mark/Space noua; **CONFIRMATA** - verificarea a gasit RTTY; **RESPINSA** - altceva (FT8, CW, purtatoare);
- **INDICATIV** - indicativul recunoscut (si cel de dinainte, daca s-a schimbat);
- **PAUZA**, **REVINE**, **SCOASA** - cu motivul (tacuta 15 s, perechea luata de alta statie, banda laterala a unei vecine, in pauza peste 3 minute...) si ultimul text decodat;
- **DECODOARE** - procesorul nu tine pasul si se decodeaza mai putine statii (sau din nou mai multe);
- **START**, **STOP**, **CENTRU** (receptorul mutat), **RIG** (frecventa statiei, split, emisie), **QSY**, **IQ** (inregistrarea);
- **STARE** - un rezumat in fiecare minut: statii, decodoare, procesorul, indicativele active;
- **FINAL** - la oprire (OPRESTE sau sfarsitul fisierului WAV, cand skimmer-ul se opreste singur), toate statiile din lista, cu tot textul.

Jurnalul ajuta la proba pe un WAV: arata ce statie a lipsit, cand a aparut, si de ce a iesit din lista.

## Procesorul

Fiecare statie decodata foloseste DeepRTTY (acelasi model ca decodorul, o singura copie in memorie). **Decodoare** limiteaza cate statii se decodeaza simultan (cele mai puternice); **Prag dB** cat de mult peste zgomot trebuie sa fie un semnal ca sa fie gasit (implicit 6; la 8 statiile slabe dintr-o banda plina se pierd). **Pas** alege cat de des decodeaza DeepRTTY celelalte statii, toate deodata, in paralel pe toate nucleele (si o statie aparuta mai tarziu e pusa pe acelasi ceas):

- *Rapid* (implicit): o data la 2 s, textul confirmat apare la ~3,5 s dupa ce a fost transmis;
- *Normal*: o data la 4 s, ~6,5 s; tine de doua ori mai multe statii pe acelasi procesor. Alege-l cand bara de jos (CPU / Skimmer) trece de ~80% pe Rapid.

Statia pe care ai facut QSY (kHz galben) si statiile din fereastra **Pile Up** se decodeaza mereu pe **Turbo** (o data la 0,5 s, text confirmat in ~1,3 s), ca in decodorul principal. Cand treci pe alta statie, cea veche revine la pas fara sa piarda sau sa dubleze text. Intre doua decodari, coada textului apare **gri** (provizorie, din ultima fereastra, fara calcul in plus) si se inlocuieste cu textul confirmat; un cuvant gri se poate lua si el cu click in Contest.

 Daca procesorul nu tine pasul (intarzierea nu scade sub 1,5 s nici intre doua decodari), skimmer-ul renunta singur la decodarea celor mai slabe statii, ca celelalte sa ramana corecte; bara de jos arata "max N: procesorul nu tine pasul". Cand procesorul isi revine, statiile se adauga inapoi treptat. IQ-ul se arunca doar daca intarzierea trece totusi de 5 s ("s IQ pierdut"). Skimmer-ul lucreaza sub prioritatea normala si lasa liber un nucleu: receptorul SDR al decodorului, decodorul, Monitor-ul si ferestrele au intaietate, deci cand procesorul nu ajunge intarzie skimmer-ul, nu sunetul. Pe un procesor cu 4 nuclee si multe statii pune **Pas** pe *Normal* (sau scade **Decodoare**); "max N: procesorul nu tine pasul" in bara de jos e semnul.

In bara de jos, la dreapta, langa numarul de statii: **CPU** e procesorul folosit de tot programul (fereastra, waterfall, skimmer), din toate nucleele; **skimmer N% din timp real** e cat din fiecare secunda de IQ ia procesarea si decodarea statiilor (media pe ~8 s). Sub 100% skimmer-ul tine pasul; peste 80% textul devine portocaliu: esti aproape de limita, scade **Decodoare** sau inchide alte programe grele.
