# ELSPro Sound Studio

Windows-Werkzeug (C#, .NET 8, WPF), das aus WAV-Dateien ein fertiges Sirenen-Sound-Pack für
pm_elspro baut: AWC-Container, `.dat54.rel`, `.nametable`,
`fxmanifest.lua` und `elspro_sounds.lua` – als eigenständige FiveM-Resource.

Die Formate AWC und dat54.rel sind **eigene Implementierungen**. Es wurde kein CodeWalker-Code kopiert,
eingebunden oder nachgeschrieben (CodeWalker hat keine Lizenz, die das erlauben würde). Grundlage waren
öffentliche Formatbeschreibungen, die Analyse der Referenzdateien aus
[NL-serversirens](https://github.com/Lap76/NL-serversirens) im Hex-Editor und Roundtrip-Tests.
CodeWalker dient höchstens lokal als Prüfwerkzeug (siehe [TESTPLAN.md](TESTPLAN.md)).

Lizenz: MIT, siehe [LICENSE](LICENSE).

## Projekte

| Projekt | Inhalt |
| --- | --- |
| `src/ElsPro.Audio.Formats` | Joaat, AWC Reader/Writer, REL (dat54) Reader/Writer, Nametable. Keine Abhängigkeiten. |
| `src/ElsPro.Audio.Build` | Projektmodell (`pack.elsproj`), WAV-Umwandlung, Loop-Prüfung, Pack-Builder |
| `src/ElsPro.SoundStudio` | WPF-Oberfläche (`net8.0-windows`) |
| `src/ElsPro.SoundStudio.Cli` | Kommandozeile `soundstudio` |
| `tests/ElsPro.Audio.Formats.Tests` | Roundtrip-Tests gegen die Referenzdateien |
| `tests/ElsPro.Audio.Build.Tests` | Build-Tests mit erzeugten Test-WAVs, Strukturvergleich mit der Referenz |

### NuGet-Pakete

- **NAudio.Core** (MIT, Teil von NAudio) in `ElsPro.Audio.Build`: WAV lesen, Mono-Mix, Resampling.
  Es wird nur das plattformneutrale Kernpaket statt des Metapakets `NAudio` verwendet, damit Builder und
  CLI als `net8.0` (ohne Windows-Abhängigkeit) laufen.
- **NAudio.WinMM** (MIT, Teil von NAudio) in der WPF-App: Wiedergabe der Vorschau (`WaveOutEvent`).
- **xUnit**, **xunit.runner.visualstudio**, **Microsoft.NET.Test.Sdk**: Tests.

Weitere Pakete werden nicht verwendet (JSON über `System.Text.Json` aus dem .NET-SDK).

## Bauen und testen

```powershell
dotnet build ElsPro.SoundStudio.sln
powershell -ExecutionPolicy Bypass -File tests/fetch-fixtures.ps1   # Referenzdateien laden (einmalig)
dotnet test ElsPro.SoundStudio.sln
```

`tests/fetch-fixtures.ps1` lädt aus NL-serversirens (fester Commit) nur die 34 `.awc`, die `.dat54.rel`,
die `.nametable`, `fxmanifest.lua` und `LICENSE` nach `tests/fixtures/nl-serversirens/`. Der Ordner ist in
`.gitignore` – fremde Sounds kommen nie ins Repo. Fehlen die Dateien, werden die betroffenen Tests mit
einem Hinweis übersprungen.

WPF-App starten: `dotnet run --project src/ElsPro.SoundStudio` (optional mit Pfad zu einer `.elsproj`).

Darstellung: Oben rechts zwischen **System** (folgt der Windows-Einstellung „App-Modus“, auch bei Änderungen
während die App läuft), **Hell** und **Dunkel** wählen. Die Wahl wird in
`%APPDATA%\ElsPro.SoundStudio\settings.json` gespeichert.

Beim ersten Start bietet die App eine kurze Einführung an (überspringbar). Über das **?** oben rechts lässt
sie sich jederzeit erneut starten.

Fertige Builds (eigenständige `.exe`, kein .NET nötig) gibt es unter
[Releases](https://github.com/sansegundo/pm_elspro_soundstudio/releases).

## CLI

```text
soundstudio build <pack.elsproj> [-o <ausgabeordner>]
soundstudio info  <datei.awc | datei.dat54.rel>
```

- `build` baut die Resource nach `<ausgabeordner>/<pack>/` (Standard: `build/` neben der Projektdatei).
  Rückgabewerte: `0` ok, `1` Aufruffehler, `2` Build-/Projektfehler (Liste auf stderr). Warnungen
  (Loop klickt, Übersteuerung, Container-Aufteilung) stehen im Log.
- `info` zeigt den Inhalt einer AWC- oder REL-Datei (bei REL mit Namen aus der danebenliegenden `.nametable`).

Aufruf aus dem Repo: `dotnet run --project src/ElsPro.SoundStudio.Cli -- build pfad/pack.elsproj`.

## Ergebnis eines Builds

```
<pack>/
├─ dlc_<pack>/<gruppe>.awc               ein AWC pro Gruppe (bei Bedarf <gruppe>_2.awc, …)
├─ data/<pack>_sounds.dat54.rel
├─ data/<pack>_sounds.dat54.nametable
├─ elspro_sounds.lua                     Liste aller Töne für pm_elspro
└─ fxmanifest.lua
```

Namen pro Ton (Präfix `p`, Gruppe `g`, Ton-ID `id`):

| Was | Name |
| --- | --- |
| Bank (`RequestScriptAudioBank`) | `DLC_<PACK>\<G>` (Großbuchstaben, z. B. `DLC_PM_ELSPRO_SOUNDS_DE\POLIZEI`) |
| SoundSet | `p_g_soundset` |
| ScriptName (`PlaySoundFromEntity`) | `p_g_id` |
| DirectionalSound / SimpleSound | `p_g_id_d` / `p_g_id_s` |
| Wave im AWC | `id` |

> **Hinweis Präfix:** Ohne `prefix` wird der Präfix aus dem Pack-Namen abgeleitet (`pm_` und `_sounds`
> entfallen). Dadurch ergeben verschiedene Packs denselben Präfix, z. B. `pm_elspro_sounds_de` und
> `elspro_sounds_de` → beide `elspro_de`. Werden solche Packs gleichzeitig geladen, kollidieren SoundSets und
> ScriptNames. Für jedes Pack, das neben anderen läuft, einen eindeutigen `prefix` setzen. Der Builder gibt
> den verwendeten Präfix im Log aus.

Container-Namen (`<gruppe>`, `<gruppe>_2`, …) müssen über alle Gruppen eindeutig sein. Eine Gruppe
`polizei_2` neben einer aufgeteilten Gruppe `polizei` bricht den Build mit einer Fehlermeldung ab.

## Projektdatei `pack.elsproj`

JSON, Pfade relativ zur Projektdatei (mit `/`):

```json
{
  "formatVersion": 1,
  "pack": "pm_elspro_sounds_de",
  "prefix": "elspro_de",
  "sampleRate": 44100,
  "maxContainerBytes": 1572864,
  "category": "vehicles_sirens",
  "groups": [
    {
      "id": "polizei",
      "label": "Polizei",
      "sounds": [
        {
          "id": "de_city",
          "label": "Martinshorn Stadt",
          "file": "wav/martinshorn_stadt.wav",
          "kind": "siren",
          "loop": true,
          "volumeDb": -3,
          "range": 300
        }
      ]
    }
  ]
}
```

| Feld | Bedeutung |
| --- | --- |
| `formatVersion` | Version der Projektdatei, aktuell `1` |
| `pack` | Resource-Name, `[a-z0-9_]` |
| `prefix` | Präfix für SoundSet/ScriptNames; fehlt er, wird er aus `pack` abgeleitet (`pm_elspro_sounds_de` → `elspro_de`) |
| `sampleRate` | Einheitliche Ziel-Samplerate aller Waves (8000–48000) |
| `maxContainerBytes` | Obergrenze pro AWC; größere Gruppen werden auf mehrere AWCs/Banks verteilt (Standard 1,5 MiB, siehe offene Punkte) |
| `category` | Audio-Kategorie aller Sounds (wie Referenz: `vehicles_sirens`) |
| `groups[].id` / `label` | Gruppe = AWC-Container = Bank |
| `sounds[].id` | Ton-ID, `[a-z0-9_]`, eindeutig im Pack (Schlüssel in `elspro_sounds.lua`) |
| `sounds[].label` | Anzeigename |
| `sounds[].file` | WAV-Datei (PCM 8/16/24/32 Bit oder Float, beliebige Kanäle/Samplerate) |
| `sounds[].kind` | `siren`, `horn`, `rumbler`, `other` |
| `sounds[].loop` | Schleife (`true`) oder einmalig |
| `sounds[].loopCrossfadeMs` | Optional, Standard `0`. Loop-Überblendung in ms (0–2000), nur bei Schleifen: Das Ende wird beim Build phasenrichtig (Schnitt bis 25 ms verschoben) in den Anfang überblendet, damit der Übergang nicht klickt. Die WAV bleibt unverändert, der Ton wird um etwa diese Länge kürzer. In der App setzt „Beheben“ in der Spalte „Loop-Prüfung“ 30 ms (erneuter Klick verdoppelt) |
| `sounds[].volumeDb` | Lautstärke in dB (−60…+12); wird beim Build auf die Samples angewendet. Negative Werte = mehr Headroom |
| `sounds[].range` | Reichweite: Wert des Distanz-Skalierungsfelds im SimpleSound in 1/100 (Referenz: 300). Bedeutung im Spiel noch zu bestätigen |

## Formatnotizen

Alle Werte Little Endian. Namen werden mit Jenkins' One-at-a-time-Hash („joaat“) über den
kleingeschriebenen Namen gehasht.

### AWC (Audio Wave Container, nicht gestreamt)

- Kopf: Kennung `ADAT`, Version (u16, 1), Flags (u16, in der Referenz `0xFF01`; Bit 0 = Tabelle der
  Chunk-Startindizes vorhanden), Anzahl Streams (u32), Größe des Kopfbereichs (u32).
- Danach je Stream ein u16 Startindex (bei Bit 0), je Stream ein u32 (untere 29 Bit = Wave-ID =
  joaat(Wave-Name) & 0x1FFFFFFF, obere 3 Bit = Anzahl Chunks), dann je Chunk ein u64:
  Bit 0–27 Offset, Bit 28–55 Größe, Bit 56–63 Typ (= unterstes Byte von joaat des Chunk-Namens:
  `data` 0x55, `format` 0xFA, `peak` 0x36).
- Streams sind nach Wave-ID sortiert, Chunks je Stream nach Typ.
- Anordnung der Nutzdaten: erst alle `format`-Chunks, dann alle übrigen (Peak) dicht hintereinander,
  dann alle `data`-Chunks, jeweils auf 16 Byte ausgerichtet (mit Nullen aufgefüllt). Kein Padding am Ende.
- `format` (24 Byte): Samples (u32), Loop-Punkt (i32, −1 = keine Schleife, 0 = Schleife ab Anfang),
  Samplerate (u16), Headroom (i16, 1/100 dB; Referenz −200), Loop-Anfang/-Ende, Play-Ende (je u16),
  Play-Anfang (u8), Codec (u8, 0 = PCM 16 Bit), Peak des ersten Blocks (u16), reserviert (u16).
- `peak`: weitere Peak-Werte (u16) je voller Block von 4096 Samples, Wert = 2·max|Sample|, begrenzt
  auf 65535. Fehlt, wenn es nur einen Block gibt. Die Referenzwerte stammen offenbar teilweise aus
  anderem Ausgangsmaterial; unsere Berechnung trifft 211 von 214 Blockanzahlen und ~96 % der Werte
  exakt (Test `OwnPeakCalculation_MatchesReferenceClosely`).
- `data`: 16-Bit-PCM mono.

### REL (`.dat54.rel`)

- u32 Dateityp (54), u32 Länge des Datenblocks, Datenblock: u32 Version (Referenz 7126027), danach
  die Einträge lückenlos hintereinander; jeder beginnt mit einem Typ-Byte.
- Namenstabelle der Wave-Container: u32 Gesamtlänge, u32 Anzahl, u32-Offsets, NUL-terminierte Namen
  (`DLC_<WAVEPACK>\<AWC>` in Großbuchstaben) – das sind die Bank-Namen.
- Index: u32 Anzahl, je Eintrag (u32 Name-Hash, u32 Offset im Datenblock, u32 Länge), sortiert nach
  (unterstes Byte des Hashes, Hash).
- Zwei Offset-Tabellen (je u32 Anzahl + u32-Dateioffsets, aufsteigend): Felder, die auf andere Einträge
  verweisen, und Felder, die einen Wave-Container-Hash (joaat(`dlc_x/awc`)) enthalten.
- Typen, die wir verstehen:
  - `0x20` SoundSet: u32 Flags (`0xAAAAAAAA`), u32 Anzahl, Paare (ScriptName-Hash, Sound-Hash),
    nach ScriptName-Hash sortiert.
  - `0x14` DirectionalSound: Sound-Kopf, Kind-Sound-Hash, 5 Floats (innerer/äußerer Winkel,
    Dämpfung hinten in dB, Gier-/Nickwinkel; Referenz 20/65/−3/0/0).
  - `0x0C` SimpleSound: Sound-Kopf, Container-Hash, Wave-Hash, Wave-Slot (u8).
  - Sound-Kopf: u32 Bitmaske, danach für jedes gesetzte Bit ein Wert. Größen sind nur für die in der
    Referenz vorkommenden Bits bekannt (2, 4, 13, 14, 21, 27: je 2 Byte; 15 = Kategorie-Hash, 4 Byte).
    Bit 2 = Lautstärke, Bit 21 vermutlich Skalierung der Distanzkurve (Referenz 300).
  - Alles andere wird als Rohdaten mit seinen Verweis-Offsets durchgereicht.

### Nametable (`.dat54.nametable`)

NUL-terminierte Namen aller Einträge in Index-Reihenfolge. Nur für Werkzeuge; das Spiel arbeitet mit Hashes.

## Bekannte Auffälligkeiten der Referenz (NL-serversirens)

- Die `.nametable` enthält einen Eintrag, bei dem zwei Namen ohne NUL zusammengeklebt sind
  (`…sanfire_new_siren_edward_soiss_ssa_vehaud_sams_new_siren_adam_d`).
- Das SoundSet `oiss_ssa_vehaud_etc_soundset` verweist auf `oiss_ssa_vehaud_etc_horn_d`, das es nicht gibt.
- Die Peak-Werte lassen sich nicht exakt aus den gespeicherten Samples nachrechnen (siehe oben).

Unser Reader/Writer gibt diese Dateien trotzdem byte-identisch wieder; unser Builder erzeugt diese Fehler nicht.

## Offene Punkte

- **Obergrenze pro AWC (Wave-Slot-Größe)**: unbekannt. Standard ist konservativ 1,5 MiB
  (größtes funktionierendes AWC der Referenz: ~1,54 MiB). Ermittlung siehe [TESTPLAN.md](TESTPLAN.md).
- **Reichweite**: Zuordnung zum Header-Feld (Bit 21 im SimpleSound) ist eine Annahme und muss im Spiel
  bestätigt werden.
- **Im Spiel getestet**: noch nicht (siehe TESTPLAN.md).
- Lizenzlage der NL-serversirens-Sounds: das Repo trägt eine Apache-2.0-Lizenz; ob sie die Audio-Inhalte
  abdeckt, ist ungeklärt. Die Dateien werden nur lokal als Testdaten verwendet.
