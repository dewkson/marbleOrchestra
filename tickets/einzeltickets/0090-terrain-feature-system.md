---
id: 0090
title: Terrain Feature System (Gesamtticket, 5 Phasen)
type: Feature
priority: Medium
status: In Progress
area: Level Editor
created: 2026-12-28
---

# 0090 - Terrain Feature System (Gesamtticket, 5 Phasen)

## Beschreibung

Modulare Feature-Ebene über dem Authoring-Terrain – lokale Features (Bäume, Büsche, Felsen) und
zusammenhängende Pfad-Features (Flüsse, Straßen, Kämme). Daten getrennt vom Rendering, gespeichert im
TerrainAuthoringData-Asset (Entscheidung A), Definitionen als direkte Asset-Referenz
(TerrainFeatureDefinition ScriptableObject).

Phasen:
1. Datenmodell, IDs, Zellzuordnung, Serialisierung
2. Placement-Tools (Single/Paint/Erase, terrain-aware)
3. Pfad-Features + Fluss + Segmentierung
4. Integration in Terrain-Blöcke (Schnappschuss in TerrainPuzzleData, Rendern an gelegter Zelle, Reversibilität)
5. TerrainFeatureValidator + Erweiterungspunkte für Effekte

Jede Phase endet mit einem Review durch den User. Das Track-System bleibt unverändert.

## Details

- Neuer Ordner `Assets/Scripts/Grid/TerrainFeatures/`.
- Erweitert: `TerrainAuthoringData` (Feature-Ebene + Oberflächen-Abfrage), `TerrainAuthoringPanel` (Reiter Terrain).
- Das bestehende Enum `TerrainFeature` (Klasse pro Höhenpunkt, Basis der Kantenprüfung) bleibt; Flüsse
  sollen es beim Schneiden füllen (Phase 3/4).
- Features speichern Originalzelle + lokale Position (relativ zur Zellmitte) + Abstand zur Oberfläche statt
  absoluter Höhe; Y wird beim Darstellen aus der Oberfläche berechnet.
- Akzeptanz: pro Phase kompilierbar, EditMode-Tests grün, manuell im Level Editor testbar.

## Notizen

- 2026-12-28: Entscheidungen: Feature-Daten im TerrainAuthoringData-Asset (A), Definitionen als direkte Asset-Referenz.
- 2026-12-28: Phase 1 umgesetzt (TerrainFeatureDefinition/-Instance/-Layer/-Space, ITerrainFeatureSurface +
  AuthoredFeatureSurface, TerrainFeatureRenderer/-View/-Placeholder, Abschnitt „Features (Test)“ im Terrain-Reiter,
  TerrainFeatureTests). Review 1 bestanden (Tests grün).
- 2026-12-28: Phase 2 umgesetzt: Werkzeuge Einzeln/Malen/Radieren in der 3D-Vorschau (TerrainFeatureTool,
  TerrainFeaturePanel), Regeln in TerrainFeaturePlacement (Hang, Schienenkorridor, Mindestabstand, Dichte),
  TerrainFeatureSpatialIndex, TerrainFeatureCorridor, TerrainFeatureRaycast, „Regeln prüfen“ nach Modellieren/
  Neu erzeugen, TerrainFeaturePlacementTests. Wartet auf Review 2.
