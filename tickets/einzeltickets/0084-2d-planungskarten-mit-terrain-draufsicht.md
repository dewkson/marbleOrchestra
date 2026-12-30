---
id: 0084
title: 2D-Planungskarten mit Terrain-Draufsicht
type: Feature
priority: Medium
status: In Progress
area: UI
created: 2026-12-18
---

# 0084 - 2D-Planungskarten mit Terrain-Draufsicht

## Beschreibung

Phase 5: Die 2D-Planungsansicht erweitern, damit die Karten mehr als ihre
Pipe-Richtungen zeigen: Draufsicht des Terrains, Höhenlinien, Höhenfarben, Flüsse
und Wasserflächen, Bergrücken und andere Landmarken, plus die bestehende
Pipe-/Rillendarstellung. Das Terrain-Puzzle soll von oben verständlich sein.
Das komplette Original-Terrain darf nicht unter den gemischten Karten sichtbar sein.
Das bestehende Interaktionsmodell bleibt.

## Details

- Betroffen: `PlanningCardBlocks`, `TrackBlockSpawner.BuildCardBlock`, `PipeVisual`.
- Der Block steckt am `PathPipe` (`TerrainBlockId`), die Daten in
  `LevelData.TerrainPuzzle`. Farbpalette als Startpunkt:
  `TerrainBlockMeshBuilder.SampleColor` / `BuildTexture`.
- Gefälle eines Blocks (Einbahn-Richtung) sollte erkennbar sein (z.B. Pfeil/Höhenlinien),
  sonst ist Stern 1 Raten.
- Zellgebundene Dinge (Instrument-Icons, Zellfarben) bleiben an der Zelle.

## Notizen

- 2026-12-18 Erster Schritt: `TerrainCardMarker` - Gefälle-Pfeile (ein Winkel pro Stufe, vom höchsten
  zum tiefsten Ausgang) auf den Karten, rot bei Bergauf. Offen: eigentliche Terrain-Draufsicht.
- 2026-12-30 Wunsch nach Abschluss von 0090: Das Terrain, so wie es gestaltet ist, soll schemenhaft auch auf den
  2D-Karten erkennbar sein. Dazu gehören jetzt auch die Features aus 0090 (Bäume/Felsen als Symbole, Flüsse mit
  Flussbett), die schon pro Block im Schnappschuss liegen (`TerrainBlockData.FeatureSnapshot`) und mit der Karte
  wandern müssen. Vor der Umsetzung Ansatz abstimmen (z.B. Draufsicht-Textur pro Block vs. flaches Mesh).
