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
- 2026-12-30 Entscheidung: Draufsicht-Bild pro Block. Pro Terrain-Block wird einmal eine kleine Textur erzeugt
  (Höhenfarben aus `SampleColor`, leichte Schattierung fürs Relief, Höhenlinien, Fluss/See, Feature-Symbole aus
  `FeatureSnapshot` nach `PlaceholderShape`/`PlaceholderColor`). Sie liegt als Sprite auf der Karte (Kind des
  PathPipe, wie `TerrainCardMarker`), wandert also beim Tauschen/Schieben mit; der Schienenkorridor bleibt
  transparent, damit die Rille sichtbar bleibt. Gefälle-Pfeile bleiben darüber.
- 2026-12-30 Abgestimmt: schemenhaft (70 % deckend, Palette leicht entsättigt), Höhenfarben + Höhenlinien
  (alle 0,1), keine Feature-Symbole/Relief-Schattierung; 15-Puzzle-freie Felder zeigen ihr Terrain wie im Spiel.
  Umgesetzt: `TerrainCardImage` (Textur aus Block bzw. Authoring-Zelle), `TerrainCardImageView` (Sprite, gibt
  Textur frei), `TerrainCardMarker` zeichnet das Bild unter Rahmen und Pfeilen, `PlanningCardBlocks.BuildSlotTerrain`
  + `PathGrid.SetSlotTerrainImage` (sichtbar nur ohne Karte, geschaltet in `Revalidate`). Tests `CardImage_*` in
  TerrainBlockFeatureTests. Wartet auf Test durch den User.
- 2026-12-30 Fix: Terrainbild freier Felder lag unter dem Zell-Grundblock (unsichtbar) - jetzt auf Höhe der
  Kartenbilder, Sichtbarkeit weiterhin explizit per Belegung.
- 2026-12-30 Brücke (Wunsch): Steinbogen, wo ein Fluss unter der Schiene durchgeht - `TerrainRiverBridge` (je
  Übergang nass→trocken eines Flussstücks eine Steinwand quer zum Fluss mit dunkler Bogenöffnung, oben Brüstung),
  gerendert in `TerrainFeatureRenderer` (Teil `Bridge`), wandert mit dem Block; Definition: showBridge/bridgeColor/
  bridgeMaterial. Auf der 2D-Karte helle Brüstungsstriche. Tests `Bridge_*`.
- 2026-12-30 Entscheidung: Leere Felder verraten sonst die passende Karte. Nur echte Lücken (kein Block auch in der
  Lösung, `TerrainPuzzleData.GetCellsWithoutOriginalBlock`) zeigen ihr Terrain - in 2D (`BuildSlotTerrain`) und
  in 3D (`SeamlessTerrain.Input.AuthoredGapCells`); andere leere Felder: 2D dunkel, 3D neutrales Gelände
  (harmonisch zwischen den Nachbarn, ohne Flussbett). Brückenwände jetzt entlang der Bahn
  (`TerrainRiverBridge.TrackDirection`: Gerade = Achse, Kurve = Viertelkreis), bei schrägem Fluss länger.
