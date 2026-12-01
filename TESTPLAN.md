# Testplan (manuelle Tests)

Automatisch geprüft (`dotnet test`): AWC-, REL- und Nametable-Roundtrip gegen NL-serversirens, Neuaufbau
aus typisierten Daten, kompletter Build per CLI mit erzeugten WAVs inkl. Rücklesen und Prüfung der `elspro_sounds.lua`.
**Nicht automatisch geprüft** sind die Oberfläche und das Verhalten im Spiel – dafür dieser Plan.

## 1. WPF-Oberfläche

Vorbereitung: einige WAVs bereitlegen (mono und stereo, 44,1/48 kHz, 16/24 Bit, eine absichtlich schlecht
geschnittene Schleife, eine Datei mit „horn“ im Namen).

| # | Schritt | Erwartung |
| --- | --- | --- |
| 1.1 | App zum ersten Mal starten (ohne `%APPDATA%\ElsPro.SoundStudio\settings.json`) | Einführung wird angeboten; „Einführung starten“ führt durch 8 Schritte mit hervorgehobenem Bereich, Esc/„Beenden“ bricht ab; beim nächsten Start erscheint sie nicht mehr |
| 1.1a | ? oben rechts | Einführung startet bei Schritt 1 |
| 1.1b | Fenster „ELSPro Sound Studio – Unbenannt“ | Gruppe „Polizei“ vorhanden |
| 1.2 | „Neu“ (Strg+N), Resource-Name `pm_elspro_sounds_test` eintragen | Titel zeigt `*`, Kopfzeile „● Ungespeichert“ |
| 1.3 | Gruppe + → ID `feuerwehr`, Name „Feuerwehr“ | Liste zeigt „Feuerwehr“ mit „feuerwehr · 0 Töne“ |
| 1.3a | Gruppe ohne Töne entfernen (keine Gruppe mehr ausgewählt), ID `Feuer Wehr!` und Name „Feuerwehr Nord“ eintippen, + oder Enter | Neue Gruppe „Feuerwehr Nord“ mit ID `feuer_wehr`, Hinweis zur angepassten ID im Protokoll |
| 1.4 | WAVs aus dem Explorer auf die Tabelle ziehen (auch einen Ordner) | Je WAV eine Zeile, ID aus Dateiname (klein, `_`), doppelte IDs bekommen `_2`; Nicht-WAVs werden im Log übersprungen |
| 1.5 | Spalte „Loop-Prüfung“ beobachten | Nach kurzer Zeit grüne Pill „Sauber“ bzw. orange „Klickt“ bei der schlecht geschnittenen Schleife; ausführlicher Text im Tooltip |
| 1.5a | Bei der Zeile mit oranger Pill „Klickt“ auf „Beheben“ klicken (bzw. „Alle beheben“) | Spalte „Überbl. (ms)“ zeigt 30, Prüfung läuft neu, Pill wird grün „Sauber · 30 ms“; Vorschau ohne Klick am Übergang; Kopfzeile zeigt „● Ungespeichert“ |
| 1.6 | Schleife bei einem Ton abwählen | Graue Pill „Keine Schleife“ |
| 1.7 | Ton auswählen, ▶ Vorschau (oder Doppelklick) | Ton spielt mono in Ziel-Samplerate; bei Schleife endlos, Übergang hörbar; ■ Stopp beendet |
| 1.8 | Lautstärke −12 eintragen, Vorschau | Deutlich leiser; Loop-Prüfung läuft neu |
| 1.9 | ID ungültig ändern (z. B. `Mein Ton`), Build | Build bricht mit Fehlerliste im Log ab, keine Dateien halb geschrieben |
| 1.10 | Speichern unter … (`test.elsproj`), App schließen, wieder öffnen | Alle Gruppen, Töne und Einstellungen wieder da; WAV-Pfade relativ in der Datei |
| 1.11 | Build ohne Ausgabeordner | Resource in `build/pm_elspro_sounds_test/` neben der Projektdatei, Log mit AWC-Größen und Warnungen |
| 1.12 | „max. AWC (KiB)“ auf 200 setzen, Build | Große Gruppen werden auf `<gruppe>_2.awc` usw. aufgeteilt; Warnung, falls ein Ton allein zu groß ist |
| 1.13 | Ungespeicherte Änderung, Fenster schließen | Nachfrage Speichern/Verwerfen/Abbrechen |
| 1.14 | Darstellung oben rechts auf „Dunkel“, dann „Hell“, dann „System“ stellen | Fenster inkl. Titelleiste wechselt sofort; „System“ entspricht der Windows-Einstellung; nach Neustart bleibt die Wahl erhalten |
| 1.15 | Bei „System“ in Windows den App-Modus umstellen (Einstellungen → Personalisierung → Farben) | App wechselt ohne Neustart mit |

## 2. Pack im Spiel testen

Voraussetzung: lokaler FiveM-Server (aktueller Artefakt-Build), GTA V mit FiveM-Client.

1. Pack bauen (CLI oder GUI), Ordner `<pack>/` nach `resources/` kopieren, in `server.cfg` `ensure <pack>`.
2. Server starten; Konsole darf keine Fehler zu `data_file` / Audio zeigen.
3. Testskript (eigene Test-Resource, Client) – Werte aus der erzeugten `elspro_sounds.lua`:

   ```lua
   RegisterCommand('sndtest', function(_, args)
     local bank, set, name = args[1], args[2], args[3]   -- z. B. DLC_PM_ELSPRO_SOUNDS_TEST\POLIZEI ...
     local t = GetGameTimer()
     while not RequestScriptAudioBank(bank, false) do
       Wait(0)
       if GetGameTimer() - t > 5000 then print('Bank lädt nicht: ' .. bank) return end
     end
     local veh = GetVehiclePedIsIn(PlayerPedId(), false)
     local id = GetSoundId()
     PlaySoundFromEntity(id, name, veh ~= 0 and veh or PlayerPedId(), set, false, 0)
     print('spielt', id, HasSoundFinished(id))
     SetTimeout(8000, function() StopSound(id) ReleaseSoundId(id) end)
   end)
   ```

4. Prüfen und protokollieren:
   - [ ] Bank lädt (`RequestScriptAudioBank` wird `true`)
   - [ ] Jeder Ton spielt, Schleifen laufen bis `StopSound` ohne Klicken am Übergang
   - [ ] Einmal-Töne (Loop aus) enden von selbst
   - [ ] Richtwirkung: vor/hinter dem Fahrzeug hörbar unterschiedlich (DirectionalSound 20°/65°/−3 dB)
   - [ ] Reichweite: Entfernung, ab der der Ton unhörbar wird, mit `range` 300 und z. B. 600 vergleichen
         (bestätigt oder widerlegt die Annahme zu Header-Bit 21)
   - [ ] Lautstärke im Verhältnis zu NL-serversirens bzw. Originalsirenen
   - [ ] Zwei Packs gleichzeitig (`ensure` beide) – keine Konflikte
   - [ ] pm_elspro erkennt das Pack (`elspro_sound_pack 'yes'`) und listet alle Töne

### Prüfung mit CodeWalker (nur lokal als Werkzeug)

CodeWalker wird **nicht** mitgeliefert und ist nicht Teil des Builds; es dient nur zur Gegenprobe:

1. Erzeugte `.dat54.rel` in CodeWalker (RPF-Explorer, Ordner-Modus) öffnen und als XML exportieren.
   Erwartung: SoundSet mit allen ScriptNames, je ein DirectionalSound `…_d` und SimpleSound `…_s`,
   ContainerName `dlc_<pack>/<gruppe>`, FileName = Ton-ID, Namen werden aus der `.nametable` aufgelöst.
2. Erzeugte `.awc` öffnen: alle Waves abspielbar, Samplerate/Länge stimmen, Loop gesetzt wie eingestellt.
3. Optional: CodeWalker-XML zurück in `.rel` importieren und mit `soundstudio info` vergleichen.

## 3. Containergröße ermitteln (offener Punkt)

Ziel: größte AWC-Datei, die das Spiel als Script-Bank lädt und vollständig abspielt.

1. Ein Projekt mit einer Gruppe anlegen; WAV mit einem langen, gut erkennbaren Signal (z. B. Sinus-Sweep
   mit Ansage am Ende) in mehreren Längen erzeugen, sodass AWCs von ca. 1,5 / 2 / 3 / 4 / 6 / 8 MiB entstehen
   (bei 44,1 kHz mono 16 Bit ≈ 86 KiB pro Sekunde). `maxContainerBytes` jeweils groß genug setzen.
2. Je Größe ein eigenes Pack bauen und im Spiel wie in Abschnitt 2 testen.
3. Protokollieren: lädt die Bank? Spielt der Ton bis zum Ende? Fehlermeldungen in der F8-Konsole/Logs?
4. Grenze eingrenzen (Halbierungssuche zwischen letzter funktionierender und erster fehlerhafter Größe).
5. Ergebnis mit Sicherheitsabstand als neuen Standard für `PackProject.DefaultMaxContainerBytes`
   übernehmen und den offenen Punkt in der README schließen.
