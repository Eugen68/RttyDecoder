# Fisiere si foldere

Programul nu scrie nimic langa executabil. Datele stau in doua foldere din profilul tau Windows.

## Date de indicative - `%LOCALAPPDATA%\YO9VA\RttyDecoder`

De obicei `C:\Users\<nume>\AppData\Local\YO9VA\RttyDecoder`. Se deschide din **Indicative > Deschide folderul cu date**.

| Fisier | Ce contine | Actualizare automata |
|---|---|---|
| `cty.dat` | Tari, continente, zone CQ/ITU dupa prefix (AD1C, country-files.com) | Daca are peste 7 zile |
| `MASTER.SCP` | Indicative active (Super Check Partial) | Daca are peste 7 zile |
| `lotw-user-activity.csv` | Utilizatorii LoTW activi (~6 MB) | Zilnic, doar daca s-a schimbat |

- **La pornire** se citesc fisierele din acest folder.
- **Daca lipsesc sau sunt stricate** (de exemplu cty.dat cu prea putine tari), se folosesc copiile incluse in program (biblioteca HamCallsign).
- **Actualizarea** se face in fundal, dupa pornire; un fisier se inlocuieste doar daca descarcarea e valida. Fara internet nu se intampla nimic.
- **Indicative > Actualizeaza datele acum** verifica imediat si foloseste fisierele noi fara repornire; **Indicative > Starea datelor** arata cate indicative si de cand e fiecare fisier.
- Fereastra **Contest** foloseste acelasi `cty.dat` (si intrarile marcate cu `*` pentru concursurile WAE).
- O versiune anume de cty.dat (de exemplu pentru un concurs) se copiaza peste cea din folder. Atentie: daca e mai veche de 7 zile, actualizarea automata o inlocuieste la urmatoarea pornire.

## Setari si concurs - `%APPDATA%\YO9VA\RttyDecoder`

De obicei `C:\Users\<nume>\AppData\Roaming\YO9VA\RttyDecoder`. Se deschide din **Setari > Deschide folderul setarilor**.

| Fisier / folder | Ce contine |
|---|---|
| `settings.json` | Toate setarile: audio, decodor, waterfall, statie, transmisie, macro-uri, pozitia ferestrei principale si a ferestrei Contest; parolele QRZ/HamQTH criptate |
| `settings.bak.json` | Copia de siguranta: setarile de la pornirea anterioara. Daca `settings.json` nu se poate citi, programul porneste cu ea si spune asta |
| `settings.corupt_*.json` | Un `settings.json` care nu s-a putut citi, pastrat ca sa nu se piarda |
| `Erori\` | Cate un fisier `eroare_*.txt` pentru fiecare eroare neasteptata (de trimis daca ceva nu merge) |
| `Contests\MyContests\` | Concursurile proprii `.json` (Fisiere > Concurs al meu) |
| `Contests\Macros\` | Macro-urile F1-F7 ale fiecarui concurs `.macros.json` |
| `Contests\Sessions\` | Jurnalele de concurs `.contest.json` |

Setarile se scriu intai intr-un fisier temporar, apoi il inlocuiesc pe cel vechi: o pana de curent in timpul salvarii nu le strica.

Folderele de concurs se deschid si din meniul **Contest**. Exporturile ADIF/Cabrillo se salveaza unde alegi (implicit sugerat `Documente\RttyDecoder\Logs`).

## Mutarea pe alt calculator

Copiaza folderul `%APPDATA%\YO9VA\RttyDecoder` (setari, concursuri, jurnale). Parolele QRZ/HamQTH nu se pot citi pe alt calculator (sunt criptate pentru contul Windows) - se reintroduc. Folderul din `%LOCALAPPDATA%` nu trebuie copiat: se reface singur.
