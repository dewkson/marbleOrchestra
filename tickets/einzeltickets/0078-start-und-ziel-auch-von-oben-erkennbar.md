---
id: 0078
title: Start und Ziel auch von oben erkennbar
type: Feature
priority: Medium
status: Done
area: Gameplay
created: 2026-12-07
---

# 0078 - Start und Ziel auch von oben erkennbar

## Beschreibung

Start und Ziel müssen deutlicher zu erkennen sein. Dafür kannst du die 3D
Ansicht beim Start und Ziel Feld so anpassen, dass auch von Oben erkennbar
ist was Start und was Ziel ist.

Gewählt: Start als Röhre/Silo mit sichtbarer Murmel, Ziel als Golfloch mit
Karo-Fahne. Die Text-Labels sollen nicht bleiben, wenn es optisch
überzeugend dargestellt ist.

## Details

- Betroffene Systeme:
  - `Assets/Scripts/Grid/TunnelPortalDecoration.cs` - bisherige Start/Ziel-
    Deko (Tunnelhügel), von oben kaum zu unterscheiden.
  - `Assets/Scripts/Grid/TrackBlockSpawner.cs` - Start/Ziel-Deko und
    Marble-Trace (`CreateTrace`), auch für die Kartenblöcke der Planung
    (0077).
  - `Assets/Scripts/Grid/PipeVisual.cs` - Start/Ziel-Label.
- Akzeptanzkriterien:
  - Start-Block: Röhre mit sichtbarer Murmel, aus der die Murmel in die
    Rille rollt.
  - Ziel-Block: Loch, in das die Murmel fällt, und Fahne mit Karomuster.
  - Beides ist in der 2D-Planung (Draufsicht) und in 3D eindeutig.
  - Die Labels "Start"/"Ziel" entfallen auf den Kartenblöcken.

## Notizen

- 2026-12-07 umgesetzt (Build fehlerfrei, noch nicht in Unity getestet).
  - **Neue Deko:** `StartGoalDecoration` ersetzt `TunnelPortalDecoration` (gelöscht). Sie gilt für echte Track-Blöcke, Preview-Blöcke und die Kartenblöcke der Planung (0077).
  - **Start:** Ein senkrechtes, oben offenes Rohr in heller Akzentfarbe (`startGoalAccentColor` am TrackBlockSpawner) steht über dem Rillenende. Unten hat es eine Öffnung zur Rille hin. Darin liegen bis zu 2 gestapelte Deko-Murmeln im aktuellen Murmel-Design (`MarbleController.MarbleMaterial`). Die echte Murmel wartet unten im Rohr und rollt durch die Öffnung heraus (Start-Trace beginnt bei `StartGoalDecoration.StartMarbleZ`).
  - **Ziel:** Golfloch aus dunkler Scheibe (`tunnelColor`) mit hellem Rand über dem Rillenende. Dahinter steht eine Fahnenstange mit Schachbrett-Tuch (prozedurale 2x2-Textur). Das Tuch ist um ca. 65° aus der Senkrechten gekippt, damit es auch von oben als Karomuster lesbar ist. Neuer Trace `GoalHoleMarbleTrace`: Die Murmel rollt bis zur Lochmitte (75 % des Beats) und fällt dann beschleunigt 3 Murmelradien tief unter die Scheibe.
  - Alle Deko-Höhen bleiben unter `PipeVisual.OverlayLift`, damit die Planungs-Rahmen darüber liegen.
  - **Labels:** "Start"/"Ziel" werden auf Karten mit Kartenblock nicht mehr angezeigt. Ohne Kartenblock (Szene ohne Spawner) bleiben sie als Fallback.
- 2026-12-07 überarbeitet nach Feedback (Build fehlerfrei, noch nicht in Unity getestet): Das Startrohr, die Deko-Murmeln und die Zielfahne sind entfernt. Start und Ziel sind jetzt beide ein rundes Loch mit hellem Rand (`startGoalAccentColor`) am Rillenende.
  - **Start:** Dunkles Loch (`tunnelColor`). Neuer Trace `StartHoleMarbleTrace`: Die Murmel kommt durch ein schräges Rohr im Block (35° gegen die Fahrtrichtung, 3 Murmelradien tief) durch das Loch hoch. Das dauert 35 % des Beats, danach rollt sie in der Rille weiter. Vor dem Lap-Start wartet sie verdeckt im Block.
  - **Ziel:** Die Lochöffnung ist mit dem Schachbrettmuster gefüllt (4 Felder über den Durchmesser). Die Murmel rollt hinein und versinkt darin (`GoalHoleMarbleTrace`, unverändert).
  - Technisch ist das Loch eine Scheibe knapp über der Oberfläche. Alles, was von der Murmel darunter liegt, wird verdeckt. Den Block-Mesh muss man dafür nicht aufschneiden.
