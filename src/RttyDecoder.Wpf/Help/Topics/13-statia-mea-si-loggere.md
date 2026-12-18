# Statia mea si loggere

**Setari > Statia mea si loggere...** (din skimmer, **Setari > Network...** deschide aceeasi fereastra). **Salveaza** aplica imediat; **Anuleaza** nu schimba nimic.

## Statia mea

| Camp | In macro-uri | In QSO-urile trimise logger-ului (ADIF) |
|---|---|---|
| Indicativ | `{MYCALL}` | STATION_CALLSIGN |
| Grid (locator: KN35 sau KN35DQ) | `{GRID}` | MY_GRIDSQUARE |
| Nume operator | `{NAME}` | MY_NAME |
| QTH | `{QTH}` | MY_CITY |
| Zona CQ (1-40, Romania 20) | `{CQZ}` | MY_CQ_ZONE |
| Zona ITU (1-90, Romania 28) | `{ITUZ}` | MY_ITU_ZONE |
| Judet (BC, IS, B...) | `{JUD}` | MY_CNTY |

- Indicativul e acelasi cu cel din casuta **Indicativul meu** din lista statiilor: schimbat intr-un loc, se schimba si in celalalt.
- Variabilele merg in macro-urile F1-F8 ale decodorului si in cele ale ferestrei de concurs (de exemplu `{CALL} 599 {CQZ}` la CQ WW RTTY, `{CALL} 599 {JUD}` la concursurile YO). Daca un camp folosit nu e completat, macro-ul nu pleaca si mesajul spune ce lipseste.
- In ADIF diacriticele se scriu fara semne (Bacău → Bacau): ADI accepta doar ASCII.

## Programele de log

**Log4OM** si **N1MM Logger+** sunt pornite amandoua din fabricatie: rulezi pe care vrei (log zilnic sau concurs) fara sa mai treci prin setari. Cel care nu ruleaza nu deranjeaza: mesajele UDP catre un program oprit se pierd fara eroare. Bifa din titlul fiecaruia il opreste de tot, daca nu-l folosesti niciodata.

### Log4OM

- **QSO-urile logate**: fiecare QSO nou logat in fereastra de concurs pleaca prin UDP la Log4OM (corecturile nu, ca sa nu apara de doua ori). Formatul:
  - **WSJT-X (JT_MESSAGE)**: mesajul "Logged ADIF" al protocolului WSJT-X, ca de la JTDX. In Log4OM: *Settings > Program Configuration > Software Integration > Connections*, o conexiune **UDP inbound** de tip **JT_MESSAGE** pe portul ales (implicit **2237**).
  - **ADIF (ADIF_MESSAGE)**: textul ADIF; in Log4OM o conexiune de tip **ADIF_MESSAGE** pe portul ales.
- **Indicativul in Log4OM**: click pe un indicativ in RttyDecoder (terminal sau lista) si el apare in fereastra de intrare a Log4OM, cu nume, QTH si "lucrat inainte". Log4OM: **Remote Control** activ (implicit portul **2241**). Daca ai scris tu un indicativ acolo, Log4OM il pastreaza.
- **Adresa**: 127.0.0.1 cand Log4OM e pe acelasi calculator, altfel IP-ul calculatorului cu Log4OM.

### N1MM Logger+

In pregatire: RttyDecoder va lucra ca motor RTTY in fereastra **Digital Interface** a N1MM (ca fldigi, prin XML-RPC pe portul **7362**), iar N1MM va comanda statia. Deocamdata nu se trimite nimic pe acest port.

#### Emulatorul CAT (FTDX10)

N1MM vrea portul COM al statiei numai pentru el. Ca sa nu-l luam unul altuia, RttyDecoder ramane singurul legat la statia reala (oricare ar fi: FTDX10, FTX-1, IC-7300, direct, prin OmniRig sau Hamlib) si ii arata lui N1MM un **FTDX10** pe un port virtual:

1. Instalezi o data **com0com** si faci o pereche de porturi, de exemplu **COM20 <-> COM21**.
2. In RttyDecoder: bifezi **Emulator CAT FTDX10 pe portul** si alegi capatul nostru (**COM21**).
3. In N1MM, *Configurer > Hardware*: pe celalalt capat (**COM20**) Radio **FTDX10**, 38400 baud, 8N1.

Ce face:
- citirile lui N1MM (frecventa, VFO-B, modul, emisia, split-ul) primesc raspuns din ce stie deja RttyDecoder, fara sa ajunga la statie;
- comenzile lui N1MM (QSY, modul, VFO-B, PTT) pleaca la statia reala prin RttyDecoder;
- volumul, microfonul si VOX-ul (pe care N1MM le citeste mereu) primesc raspuns din ce a pus N1MM, fara sa ajunga la statie;
- split-ul cerut de N1MM nu se aplica inca; citirile necunoscute primesc "?;", ca de la statie, iar setarile necunoscute nu primesc nimic (un raspuns in plus ar decala toate raspunsurile urmatoare);
- cu statia deconectata, emulatorul tace (N1MM vede o statie oprita);
- fiecare comanda primita si raspunsul se scriu in **Jurnal\Cat_*.txt** (citirile repetate doar cand se schimba raspunsul; cele necunoscute cu "!" in fata). Trimite fisierul daca ceva nu merge: arata exact ce a cerut N1MM.

## Spoturi din skimmer pentru logger

Serverul telnet (format DX cluster) al skimmer-ului: **Spoturi telnet** (porneste si se opreste odata cu skimmer-ul), **Portul** (implicit 7300), **Din retea** (si loggerele de pe alte calculatoare). Semnatura spoturilor e indicativul tau cu **-#**. In logger (N1MM Logger+, DXLog, Win-Test, Log4OM) adauga un cluster Telnet pe 127.0.0.1 si acel port. Detalii in subiectul **Skimmer**.
