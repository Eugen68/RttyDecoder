# Componente terte

## DeepRTTY (modelul neural)
`src/RttyDecoder.Core/Models/model_rtty_2026-12.onnx` si algoritmul de decodare in flux
(`DeepRtty/*`) provin din [e04/DeepRTTY](https://github.com/e04/DeepRTTY), licenta MIT.

## HamSdr (src/HamSdr)
Partea SDRplay (sursa IQ de la RSP, legatura cu SDRplay API, serviciul SDRplay, LNA automat, decimatorul si
regula centrului fata de VFO) e preluata din [CWKey-YO9VA](https://github.com/Eugen68/CWKey-for-Yaesu-FTDX-10),
unde a fost scrisa de Eugen Trifu, YO9VA, si relicentiata de autor sub MIT. Restul CWKey (GPL v3) nu e folosit.
SDRplay API (`sdrplay_api.dll`) nu e inclus: se instaleaza separat de la sdrplay.com.

## ONNX Runtime
[microsoft/onnxruntime](https://github.com/microsoft/onnxruntime), licenta MIT. Pachetul NuGet
`Microsoft.ML.OnnxRuntime`.

## NAudio
[naudio/NAudio](https://github.com/naudio/NAudio), licenta MIT. Pachetele `NAudio.Core` si
`NAudio.Wasapi`.

## Microsoft Visual C++ Redistributable
Arhiva pentru Windows include `msvcp140*.dll` si `vcruntime140*.dll` (necesare ONNX Runtime),
redistribuite conform licentei Microsoft Visual C++ Redistributable.

## ATC
Varianta "optimal ATC" a lui Kok Chen, W7AY, asa cum e descrisa si folosita in fldigi.

## HamCallsign, cty.dat, MASTER.SCP
Recunoasterea indicativelor: [Eugen68/HamCallsign](https://github.com/Eugen68/HamCallsign), licenta MIT
(submodulul `external/HamCallsign`). Include lista de tari `cty.dat` a lui Jim Reisert, AD1C
([country-files.com](https://www.country-files.com/)) si baza `MASTER.SCP`
([supercheckpartial.com](https://www.supercheckpartial.com/)), distribuite liber pentru programe
de radioamatori.
