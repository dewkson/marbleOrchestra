---
id: 0074
title: Trackblocks visuell aufwerten - abgerundete Kanten und Material
type: Feature
priority: Medium
status: Open
area: Gameplay
created: 2026-12-07
---

# 0074 - Trackblocks visuell aufwerten - abgerundete Kanten und Material

## Beschreibung

Trackblocks visuell aufwerten: Ich möchte dass die Trackblocks etwas hübscher aussehen. Dazu gehören folgende Punkte: Die Kanten auf der Oberseite der Trackblocks sollen abgerundet werden. Und dann soll ein Material definierbar sein, anstatt einfach nur einer Farbe. Das sind Einstellungen, die ich über den LevelEditor im Visuals Feld vornehmen möchte.

## Details

- Betroffene Systeme:
  - Mesh-Erzeugung der Blöcke in `Assets/Scripts/Grid/TrackBlock.cs`
    (Oberkanten abrunden).
  - `BlockColorSettings` in `Assets/Scripts/Grid/CellVisualEffect.cs`
    (bisher nur Farbe, vgl. 0050/0068) bzw. `SubLevelDefinition.BlockColors`
    in `LevelData.cs`: um ein Material erweitern.
  - Visuals-Reiter in `Assets/Scripts/Grid/Editor/LevelGridEditorWindow.cs`
    (vgl. 0068).
- Akzeptanzkriterien:
  - Die Kanten auf der Oberseite der Trackblocks sind abgerundet.
  - Statt nur einer Farbe kann ein Material für die Trackblocks
    festgelegt werden.
  - Beide Einstellungen sind im Level Editor im Visuals-Reiter einstellbar.

## Notizen

