# Skimmer RTTY

**Skimmer > Deschide skimmer-ul RTTY** sau **Ctrl+Shift+K**. Skimmer-ul e o fereastra separata: decodorul principal lucreaza la fel cu ea sau fara ea. Receptorul SDR se deschide doar la **PORNESTE** si se elibereaza la **OPRESTE** sau la inchiderea ferestrei, deci alt program il poate folosi cat timp skimmer-ul e oprit.

## Ce face

Asculta toata banda IQ a receptorului SDR (48, 96 sau 192 kHz), gaseste fiecare semnal RTTY (doua tonuri la 170 Hz) si il decodeaza separat cu DeepRTTY. Lista arata pentru fiecare statie frecventa Mark-ului, indicativul, daca cheama CQ, cat e peste zgomot, ora UTC, tara si ultimul text.

- **Indicativul** se ia din textul statiei: cel dupa DE, dupa CQ / TEST sau repetat ("W1AW W1AW"). Un indicativ urmat de raport (599) e al corespondentului si nu se ia. Indicativul propriu nu apare niciodata.
- **Culori**: verde = indicativ cunoscut (MASTER.SCP / LoTW), galben = doar forma de indicativ. Cu fereastra Contest deschisa: roz = multiplicator nou, gri taiat = dublu.
- **Randul verde / galben**: decodorul principal e acum pe statia aceea (sub 15 Hz) sau aproape (sub 50 Hz).
- Un decodor nou primeste si ultimele 4 secunde de semnal, deci prinde de obicei si inceputul (CQ-ul cu indicativul).

## QSY

**Dublu click** pe o statie din lista sau pe eticheta ei din banda: statia (FTDX10) se muta pe ea, iar decodorul principal ii preia perechea de tonuri.

- **RTTY-L / RTTY-U**: afisajul statiei ajunge exact pe Mark-ul corespondentului (2125 NORM / 2295 REV), deci emisia FSK pleaca pe frecventa lui.
- **USB / DATA-U / LSB / DATA-L** (AFSK): perechea lui ajunge pe perechea decodorului.
- QSY-ul trece prin aceeasi confirmare ca la A-TUNE: daca statia nu raporteaza frecventa noua, apare un avertisment.

Click dreapta: QSY, Look-up QRZ.com, copiaza indicativul sau textul.

## Receptorul (SDRplay RSP1A pe iesirea RF a FTDX10)

- **dupa VFO**: receptorul se muta singur cand VFO-ul statiei iese din banda vazuta, cu VFO-ul la un sfert de banda sub centru (departe de linia de continuu din mijloc). Cat timp VFO-ul ramane in banda, lista nu se pierde.
- **LNA − / +**: atenuarea de intrare. Cu **auto**, la suprasarcini repetate (indicatorul **OVL**) LNA-ul urca singur o treapta si coboara dupa 5 minute de liniste.
- **AGC / IF**: atenuarea IF (20-59 dB) cand AGC e oprit.
- **SDRplay**: corectia ceasului (ppm), notch AM/FM, seria receptorului daca sunt mai multe.
- **spectru inversat**: daca statiile apar oglindite (I si Q inversate pe drum).
- **Centru kHz**: centrul benzii fara statie conectata, sau frecventa la care a fost inregistrat un WAV IQ.

Banda, seria si sursa se aplica la urmatoarea pornire; restul imediat. Programul **SDRplay API** (3.07 sau mai nou) trebuie instalat.

## Fara receptor: WAV IQ

**Sursa > Fisier WAV IQ** reda o inregistrare IQ stereo (I stanga, Q dreapta, 16 biti sau float) in timp real. Scrie centrul la care a fost inregistrata, apoi **PORNESTE**.

## Procesorul

Fiecare statie decodata foloseste DeepRTTY (acelasi model ca decodorul, o singura copie in memorie). **Decodoare** limiteaza cate statii se decodeaza simultan (cele mai puternice); **Prag dB** cat de mult peste zgomot trebuie sa fie un semnal ca sa fie gasit. Daca procesorul nu tine pasul, bara de jos arata intarzierea si blocurile pierdute.
