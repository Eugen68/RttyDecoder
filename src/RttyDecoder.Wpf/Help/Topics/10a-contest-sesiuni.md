# Contest: concursuri si sesiuni

## Concursurile din lista

| Concurs | Schimb | Duble / multiplicatori |
|---|---|---|
| OK DX RTTY | RST + zona CQ (OK/OM: districtul) | pe banda; DXCC si districte pe banda |
| SARTG New Year RTTY | RST + numar + nume + HNY; doar 80 m si 40 m | pe banda; DXCC pe banda |
| ARRL RTTY Roundup | DX: RST + numar; W/VE: RST + stat/provincie | pe banda; state, provincii, DXCC o data |
| BARTG RTTY Sprint | doar numarul | pe banda; DXCC pe banda |
| XE RTTY (FMRE) | DX: RST + numar; XE: RST + statul | pe banda; state XE si DXCC pe banda |
| CQ WW WPX RTTY | RST + numar | pe banda; prefixe WPX o data |
| NAQP RTTY | trimiti numele; NA dau nume + stat/provincie/tara | pe banda; multiplicatori NA pe banda |
| YB DX RTTY | RST + numar | pe banda; DXCC pe banda |
| BARTG HF RTTY | RST + numar + ora UTC (HHMM) | pe banda; DXCC pe banda |

- Sub lista apare regula pe scurt a concursului ales. **Verifica regulamentul curent** inainte de concurs.
- Nu se calculeaza punctajul: scorul il face organizatorul din fisierul Cabrillo. Jurnalul arata QSO-urile, dublele si multiplicatorii noi.
- Formularul arata doar campurile cerute de la statia din formular: la Roundup, pentru W1AW apare **Stat/prov.**, pentru DL1ABC **Nr.**

## Concurs al meu

Un concurs care nu e in lista: **Fisiere > Concurs al meu...** (doar fara sesiune deschisa).

- Numele concursului, numele Cabrillo (randul `CONTEST:`), schimbul fix transmis (poate folosi `{CQZ}` `{ITUZ}` `{NAME}` `{QTH}` `{GRID}` `{JUD}`), serial da/nu.
- Ce primesti: RST, numar, nume si un camp in plus cu numele lui (Judet, Zona...).
- Duble pe banda sau o data in tot concursul; tarile DXCC noi colorate, daca vrei.
- Se salveaza ca fisier JSON in **Setari > Folder concursuri proprii** si apare in lista ca „al meu". Cu el ales in lista, **Concurs al meu...** il modifica.

## Fisierele concursului

| Continut | Folder |
|---|---|
| Concursurile proprii `.json` | `%APPDATA%\YO9VA\RttyDecoder\Contests\MyContests` |
| Macro-urile F1-F7, pe concurs (`.macros.json`) | `%APPDATA%\YO9VA\RttyDecoder\Contests\Macros` |
| Jurnalele `.contest.json` | `%APPDATA%\YO9VA\RttyDecoder\Contests\Sessions` |
| Exporturi (locatie sugerata) | `Documente\RttyDecoder\Logs` |

## Pornirea unei sesiuni

1. Alege **concursul**, **indicativul propriu** si **primul serial**.
2. Verifica **Schimb fix**: completat din Setari > Statia mea (zona CQ si din cty.dat). Concursurile fara schimb fix (doar RST + numar) nu il arata.
3. **Incepe sesiunea**.

## Redeschiderea

- **Fisiere > Deschide sesiune...** sau **Reia ultima sesiune**: jurnalul salvat, cu rezervarea in curs.
- **Fisiere > Nou...** pastreaza jurnalul curent si revine la alegerea concursului. Mai multe sesiuni sunt fisiere independente.
- Sesiunea pastreaza regulile cu care a inceput: schimbarea unui concurs propriu nu schimba o sesiune inceputa.
- Sesiunile facute cu definitii **UDC** (versiunea veche) nu se mai deschid; fisierul lor ramane neatins.
