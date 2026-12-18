---
id: 0088
title: Umschalter im Level-Editor - Trackblöcke mit Kanten / nahtloses Terrain
type: Feature
priority: High
status: In Progress
area: Gameplay
created: 2026-12-18
---

# 0088 - Umschalter im Level-Editor: Trackblöcke mit Kanten / nahtloses Terrain

## Beschreibung

Pro Level im Level-Editor wählbar, wie die 3D-Ansicht aufgebaut wird:

- **Blocks** (Standard, alle bestehenden Levels): wie bisher - jede Zelle ein eigener Block mit Kanten,
  Schienenblöcke plus flache Filler-Blöcke. Verhalten exakt wie vor 0085.
- **Seamless Terrain:** Die Schienenblöcke liegen in einem durchgehenden Terrain ohne Kanten und Stufen.
  Auf Terrain-Puzzles folgt das Terrain den Heightmaps der Terrainblöcke.

## Details

- Einstellung: `LevelData.SurfaceStyle` (`SurfaceStyle.Blocks` / `SeamlessTerrain`), Level-Editor > Visuals >
  „3D Surface". Der Kantenradius ist im nahtlosen Modus ausgegraut (Schienenblöcke haben dort scharfe Kanten,
  sonst entstehen Kerben an jeder Blockfuge).
- `SeamlessTerrain`: ein Höhenfeld-Mesh über alle Zellen ohne Schiene (Auflösung
  `TrackBlockSpawner.seamlessTerrainResolution`, Standard 16 Punkte pro Zellkante).
  - An allen Kanten zu Schienenblöcken exakt auf deren Schulterhöhe festgenagelt (`TrackBlock.ShoulderSurfaceY`);
    an Ecken zweier unterschiedlich hoher Schienenblöcke gewinnt der niedrigere (die Seitenwand schließt die Lücke).
  - Dazwischen: Basisfeld (Filler-Höhen zwischen Zellmitten interpoliert bzw. Terrainblock-Heightmaps, leicht
    geglättet) plus glattes Korrekturfeld (Laplace/SOR), das es auf die Schienenkanten biegt.
  - Außenrand (Grid-Rand, noch nicht freigeschaltete SubLevels): Wand bis zum Boden.
  - Ein Submesh pro Blockmaterial - Zell-/SubLevel-Farben und Visuals-Materialien bleiben erhalten.
  - Wächst/schrumpft beim 2D<->3D-Übergang mit den Blöcken.
- Filler-Blöcke bleiben unsichtbar bestehen (`forceRenderingOff`): Basis-Höhen, Kamera-Einpassung, Effekte.
- Terrain-Puzzle + Seamless: Rillengefälle und Starthöhe aus den Terrainblöcken (`TerrainInclination`,
  `TerrainStartHeight`); mit „Blocks" wie vor 0085.

## Notizen

- 2026-12-18 Erste Umsetzung (Build fehlerfrei, Harness grün, in Unity noch nicht getestet).
  - Bekannte Grenzen: Moos nur auf den Schienenschultern, nicht auf dem Terrain; Visuals-Tab-Effekte auf
    Filler-Zellen sind im nahtlosen Modus unsichtbar; direkt benachbarte Schienenblöcke unterschiedlicher Höhe
    zeigen weiterhin eine Stufe (Seitenwand); Terrain-Merkmale (Fluss, See) noch ohne eigene Farbe.
