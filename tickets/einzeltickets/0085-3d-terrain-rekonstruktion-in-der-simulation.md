---
id: 0085
title: 3D-Terrain-Rekonstruktion aus Terrainblöcken in der Simulation
type: Feature
priority: High
status: In Progress
area: Gameplay
created: 2026-12-18
---

# 0085 - 3D-Terrain-Rekonstruktion aus Terrainblöcken in der Simulation

## Beschreibung

Phase 5: Beim Start der Simulation das Terrain aus den aktuell angeordneten
Terrainblöcken rekonstruieren: jeder Block an seiner aktuellen Grid-Position, mit
seiner Original-Geometrie, funktionale Rillenübergänge gültig, bestehende
Murmelsimulation funktioniert weiter. Bei perfekter Anordnung entsteht eine
durchgehende Miniaturlandschaft ohne Lücken, Überlappungen oder Höhensprünge. Das
3D-Terrain soll bei jeder Änderung der Anordnung neu aufgebaut werden können.

## Details

- Betroffen: `TrackBlockSpawner` (`BuildTrack`, `SyncFillerBlocks`,
  `SyncPreviewBlocks`, `GrowToGameplay`/`ShrinkToFlat`), `TrackBlock`, Traces.
- Absolute Blockhöhen liefert `PathGrid.LastTerrainEvaluation.PlacedReference`
  (Bahnblöcke hängen an der Kette, alle anderen behalten ihre Original-Höhe).
- Mesh: `TerrainBlockMeshBuilder` (heute nur Editor-Vorschau) zu echten Blöcken
  ausbauen: Rille in das Heightmap-Mesh schneiden, Seitenwände, Material/Moos.
- Rillengefälle: Das Blockgefälle (`TrackSideHeight`) ersetzt bei Terrain-Levels die
  konstante `normalInclinationDegrees`-Neigung; Kurven mit Gefälle brauchen eine
  geneigte Kurven-Rille und passende `IMarbleTrace`-Varianten.
- Trigger-Fall bleibt zellgebunden (Klippe an der Eintrittskante des Blocks).
- Filler-Terrain wird bei Terrain-Levels durch die Terrainblöcke ersetzt.
- Akzeptanz: Original-Anordnung ist in 3D nahtlos; die Murmel läuft auf jeder
  funktionalen Anordnung im Beat-Raster.

## Notizen

- 2026-12-18 Schritt 1 umgesetzt (Build fehlerfrei, Generator per Harness/EditMode-Test geprüft, in Unity noch nicht getestet):
  - **Gefälle in 3D:** `TrackBlockSpawner.TerrainInclination` - bei Terrain-Levels kommt die Neigung eines
    Normal-Blocks aus dem Terrainblock auf der Zelle (Rillenhöhe Eintritts- minus Austrittsseite, als Tilt),
    statt der festen `normalInclinationDegrees`. Blöcke ohne Gefälle bleiben flach; Kurven werden mit geneigt
    (TrackBlock rampt den Drop schon entlang des Bogens). Starthöhe aus `TerrainPuzzleContext.StartHeight`
    (`TerrainStartHeight`), damit die 3D-Kette der Bewertung entspricht.
  - **Landschaft in 3D:** Zellen ohne Schiene zeigen statt der flachen Filler den Terrainblock, der dort liegt
    (`TerrainLandscapeBlock`, Heightmap aus `TerrainBlockMeshBuilder`) auf seiner absoluten Höhe in der
    aktuellen Anordnung (`PathGrid.TryGetPlacedTerrainBlock`), um die Rillentiefe angehoben (Bahnhöhe =
    Rillenboden, Schulter liegt `grooveRadius` darüber). Wächst/schrumpft mit (`GrowToGameplay`/`ShrinkToFlat`),
    zählt für die Kamera-Einpassung (`TryGetSubLevelTopSurface`). Freie 15-Puzzle-Zelle: niedriger Filler.
  - **Generator:** neue Einstellung `flatRailCells` (Standard an) - Schienenzellen bleiben über die ganze Zelle
    auf Bahnhöhe, die Landschaft blendet erst ab der Zellkante über. So treffen die 3D-Schienenblöcke (flache
    Schultern über die ganze Zelle) ohne Stufe auf die Landschaft. Bestehende Terrains neu generieren.
  - **Offen:** Rille in das Heightmap-Mesh schneiden (Schienenzellen sind weiterhin TrackBlocks mit flachen
    Schultern, keine Landschaft darauf); Moos/Material der Landschaft (aktuell Farbtextur der Editor-Vorschau);
    Visuals-Tab-Effekte erfassen die Landschaftsblöcke nicht; Stufen zwischen Schienenblock und Landschaft an
    Trigger-Klippen/Kurvenecken.
- 2026-12-18 Schritt 2 nach Test des Nutzers: Im Test-Level (4x4, 15-Puzzle) trägt jede Zelle mit Terrainblock eine
  Schiene - Schritt 1 zeigte deshalb keine Landschaft (nur Zellen ohne Schiene bekamen sie). Neu:
  `TerrainLandscapeBlock.BuildRailRelief` - auf jedem Schienen- und Vorschau-Block liegt das Relief seines
  Terrainblocks (nur was über die Schultern hinausragt; die Rille liegt im Korridor auf Schulterhöhe und bleibt
  frei; Wände an den Zellkanten bis zur Schulter). Wächst beim 2D->3D-Übergang mit dem Moos aus den Schultern.
  Gelände unterhalb der Schultern (Täler, Fluss) bleibt auf Schienenzellen verborgen.
  `flatRailCells` wieder entfernt (machte genau dieses Relief auf Schienenzellen flach).
- 2026-12-18 Bugfix: Relief/Landschaft blendete die ganze 3D-Ansicht weiß (NaN-Pixel -> Bloom). Ursache: doppelseitige Wände teilten sich Vertices (Normalen heben sich auf), Wände ohne Höhe und gleiche UVs oben/unten (NaN-Tangenten). Fix: `TerrainBlockMeshBuilder.FinishMesh` (Normalen/Tangenten absichern wie TrackBlock), Rückseiten mit eigenen Vertices, Wände ohne Höhe entfallen.
- 2026-12-18 **Richtungswechsel nach Test des Nutzers:** Landschaft pro Block (Landschaftsblöcke, Relief auf Schienenblöcken)
  wirkte als Flickenteppich mit Kanten - gewünscht ist ein nahtloses Terrain. `TerrainLandscapeBlock` komplett entfernt,
  `TrackBlockSpawner` auf den Stand vor heute zurückgesetzt. Weiter in **0088** (Umschalter Blöcke / Nahtloses Terrain);
  Terrain-Gefälle und -Starthöhe gelten dort nur noch im Modus „Seamless Terrain".
