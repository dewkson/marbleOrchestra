---
id: 0085
title: 3D-Terrain-Rekonstruktion aus Terrainblöcken in der Simulation
type: Feature
priority: High
status: Done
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
- 2026-12-20 **Neuausrichtung: Terrain-First-Authoring** (Track ist Vorgabe, Terrain wird separat erzeugt, von Hand
  modelliert und erst am Ende in Blöcke geschnitten). Phasen: 2a Track-Solver, 2b Basis-Terrain + `TerrainAuthoringData`
  (eigenes Asset), 3 Sculpting (Unity-Terrain als Editor-Werkbank, Spurschutz), 4 Raster-Schnittvorschau, 5 Blockextraktion.
  **Phase 2a erledigt:** Höhen-/Gefälleregeln aus `TrackBlockSpawner.BuildTrack` in den reinen `TrackConstraintSolver`
  ausgelagert (Blocktyp, Richtungen, Kurve, Yaw, Trigger-Fall inkl. Minimum, Neigung, Körperhöhe mit minBlockHeight,
  Schulterhöhe); Spawner und `TrackBlock.ShoulderSurfaceY` nutzen ihn. Zufällige `dropSteps` des Generators entfernt,
  ebenso `TerrainInclination`/`TerrainStartHeight` im Spawner - das Terrain verändert die Bahn nicht mehr; Gefälle
  kommen nur aus dem Track-System (Trigger-Fälle bleiben). Tests: `TrackConstraintSolverTests`. Bestehende Terrains
  neu generieren.
- 2026-12-20 **Phase 2b umgesetzt:** `TerrainAuthoringData` (eigenes Asset, in LevelData referenziert): eine Heightmap über
  das ganze Grid, `stepsPerCell` Schritte pro Zelle, Nachbarzellen teilen ihre Kantensamples. `TrackLayout` ermittelt
  ohne Play-Modus alle Schienen (komplette Tracks über `TrackConstraintSolver`, übrige Karten als Vorschau-Schienen
  wie `SyncPreviewBlocks`) samt Schulterhöhe und Fingerprint. `BaseTerrainGenerator`: Samples auf Schienenzellen exakt
  auf Schulterhöhe gepinnt, dazwischen harmonische Füllung (SOR), außerhalb des Schutzkorridors
  (`protectionMargin`/`blendDistance`) `landscapeOffset` + deterministisches Rauschen (`DeterministicNoise`, aus dem
  TerrainGenerator ausgelagert). Level Grid Editor: neuer Tab **Terrain** (Asset anlegen/zuweisen, Einstellungen,
  Generate/Reset, 3D-Vorschau in der Scene-View mit Rillen-Mittellinien, Hinweis bei geändertem Track); das
  Terrain-Puzzle-Panel ist in diesen Tab umgezogen. `SeamlessTerrain` nutzt die Heightmap direkt (ohne Resampling/
  Glättung), die Schienen-Korrektur bleibt als Sicherheitsnetz und meldet Abweichungen. Tests: `BaseTerrainTests`.
- 2026-12-20 **Blöcke werden Terrain (Variante B):** Schienenzellen eines kompletten Tracks sind jetzt Landschaft;
  fest ist nur noch der Schienenkorridor (Rille + `railShoulderWidth` Schulter, auf Schulterhöhe gepinnt), der Rest
  der Zelle ist freie Heightmap. Die Rille wird exakt ausgeschnitten (`RailCellSurface`, feines Raster mit Clipping
  an der Rillenkante, auch in Kurven) und vom TrackBlock im neuen Modus `GrooveInsert` gefüllt (nur Rille + eigene
  Wände sichtbar, Collider/Traces/Trigger/Effekte bleiben am Block). Optionales Rillenmaterial (z. B. Stein) in den
  Terrain-Einstellungen. Vorschaukarten bleiben ganze Blöcke; Moos auf Einsatz-Blöcken ausgeblendet. Vorschau im
  Editor baut dasselbe. Wände zwischen Schienenzellen zeigen Trigger-Stufen. Bestehende Terrain-Assets neu generieren.
- 2026-12-20 **Phase 3 umgesetzt (Modellieren):** `TerrainSculptSession` legt ein temporäres Unity-Terrain (nicht
  gespeichert) 1:1 über die Heightmap (gleicher Punktabstand, Rest des 2^n+1-Quadrats als Löcher); Unity-Pinsel
  (Raise/Lower, Smooth, Set Height, Stamp) arbeiten darauf. Nach jedem Strich (`TerrainCallbacks.heightmapChanged`,
  verzögertes `SyncHeightmap`) setzt `TerrainSculptRules` den Schienenkorridor exakt zurück, blendet den Strich zur
  Bahn hin aus (`Openness`, abschaltbar: „Übergang schützen“) und hält den Höhenbereich ein. Farben per Terrain-Layer
  (Korridor/Schutzbereich/Landschaft). „Übernehmen“ schreibt ins Asset (Undo), „Verwerfen“ verwirft; Play-Modus und
  Skript-Reload übernehmen automatisch. Terrain-Tab und Terrain-Puzzle-Panel komplett auf Deutsch (Labels + erklärende
  Tooltips). Tests: `TerrainSculptRulesTests`.
- 2026-12-20 **Phase 4 umgesetzt (Rasterschnitt-Vorschau):** `TerrainCut`/`AuthoredCellSurface` beschreiben jedes Feld
  so, wie es in Phase 5 ausgeschnitten wird (Art Landschaft/Schiene/Vorschaukarte, Strecke-Block-ID, Höhenbereich, vier
  Kantenprofile) und finden Kanten, an denen Nachbarn nicht aufeinanderpassen (Stufen, z. B. Trigger-Fälle). Die
  3D-Vorschau wird jetzt Feld für Feld gebaut (Normalen aus der gemeinsamen Heightmap) und zeigt im Terrain-Tab unter
  „Rasterschnitt“ Schnittlinien entlang der Oberfläche (rot = Stufe), Feldinfos und kann die Blöcke auseinanderziehen.
  Tests: `Cut_*` in `BaseTerrainTests`.
- 2026-12-20 **Phase 5 umgesetzt (Terrain-Blöcke ausschneiden):** `AuthoredTerrainSlicer` schneidet das modellierte
  Terrain in einen `TerrainBlockData` pro Feld (über denselben `TerrainBlockGenerator.Slice` wie das alte Puzzle, also
  funktionieren Mischen, Sterne, Prüfen und Kartenmarker unverändert). Jeder Block behält Geometrie (die Samples seines
  Feldes, Kanten mit dem Nachbarn geteilt), Feldposition, Strecken-Block (Karte, Ein-/Ausgang, auf der Strecke),
  vier Kantenprofile und Merkmale (Korridor = Track, sonst Ground). Höhen relativ zur Rillensohle am Eingang; Blöcke
  tragen keine eigenen Stufen – das Gefälle gerader Blöcke rechnet die Validator-Kette jetzt nach Laufrichtung mit
  (`TerrainPuzzleData.StraightTrackDrop`), Trigger-Fälle wie bisher. Im Spiel baut `SeamlessTerrain` das Gelände bei
  solchen Puzzles aus den gerade liegenden Blöcken (`AuthoredBlocks`); in der Original-Anordnung ergibt das exakt das
  modellierte Terrain. Terrain-Tab: neuer Abschnitt „Terrain-Blöcke“ (Erzeugen, Hinweis bei verändertem Terrain oder
  Track). `TerrainPuzzleData` merkt sich die Quelle (Hash der Heightmap). Tests: `Blocks_*` in `BaseTerrainTests`.
  Bekannte Grenzen: mit „Instrument-Pads anzeigen“ hebt der Solver Trigger-Fälle an, die Validator-Kette nicht;
  ein vertauschter gerader Block wird im Spiel von der Schienenkorrektur gebogen (nur optisch).
- 2026-12-20 **Nachträge Phase 5:** Slicer nutzt für den Schienenkorridor die Auflösung, mit der das Terrain erzeugt
  wurde (nicht die evtl. geänderte Einstellung). 15-Puzzle: Felder ohne Block (freier Platz) zeigen im Spiel die
  modellierte Landschaft ihres Feldes (bleibt am Feld, wandert nicht mit).
