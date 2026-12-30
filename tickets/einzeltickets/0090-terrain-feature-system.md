---
id: 0090
title: Terrain Feature System (Gesamtticket, 5 Phasen)
type: Feature
priority: Medium
status: Done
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
  Neu erzeugen, TerrainFeaturePlacementTests. Review 2 freigegeben.
- 2026-12-29: Entscheidungen Phase 3: Flussbett wird berechnet (Heightmap bleibt unverändert, angezeigtes Gelände =
  TerrainAuthoringData.CreateSurfaceView), Fluss läuft im Schienenkorridor unter der Schiene durch.
- 2026-12-29: Phase 3 umgesetzt: TerrainPathFeature (Kontrollpunkte, Breite, Tiefe; ID aus gemeinsamem Zähler),
  TerrainRiverGeometry (Catmull-Rom-Verlauf, fallender Wasserspiegel, Flussbett, Wasser-Mesh), TerrainPathSegmentation
  (TerrainFeatureSegment je Feld mit Reihenfolge, Ein-/Austritt, Wasserspiegel), Werkzeug „Verlauf“, Regel „im Wasser“,
  TerrainRiverTests. Spiel/Blöcke zeigen Flüsse erst ab Phase 4. Review 3 bestanden.
- 2026-12-29: Wunsch aus Review 3 (für Phase 5, Erweiterungspunkte Optik): Flussbett bekommt eine eigene Farbe bzw.
  ein eigenes Material, damit man auch ohne Wasser erkennt, wo Wasser fließt bzw. fließen kann – im Spiel und in
  den Blöcken, nicht nur in der Editor-Vorschau (dort schon als Bettfarbe in der Textur).
- 2026-12-29: Entscheidungen Phase 4: Blöcke tragen eine Kopie ihrer Features (Schnappschuss beim Schneiden);
  Änderungen danach = Warnung „bitte neu schneiden“; im Spiel nur im Terrain-Puzzle (nicht bei reinem modelliertem Terrain).
- 2026-12-29: Phase 4 umgesetzt: TerrainBlockFeatures/TerrainBlockRiverPiece (Schnappschuss je Block, Flussabschnitt mit
  Punkten relativ zur Zellmitte und Wasserspiegel relativ zur Block-Referenz), TerrainBlockFeatureCutter, Slicer schneidet
  aus der Oberfläche mit Flussbett und markiert TerrainFeature.River, PlacedFeatureSurface (Feature am Feld, auf dem sein
  Block gerade liegt), TerrainFeatureRenderer.RebuildPlaced, SeamlessTerrain.TrySampleHeight, Anzeige im Spiel
  (TrackBlockSpawner) und in der 3D-Vorschau des Terrain-Puzzles, TerrainPuzzleData.FeatureSource + Warnung im
  Terrain-Reiter, TerrainBlockFeatureTests.
- 2026-12-30: Review 4: Im 15-Puzzle fehlten Features auf Feldern ohne Karte (freie Plätze haben keinen Block).
  Entscheidung: wie das Gelände – TerrainSlotFeatures in TerrainPuzzleData, sichtbar solange das Feld leer ist;
  das Gelände freier Felder zeigt im Spiel jetzt auch das Flussbett. Test FifteenPuzzle_FreeSlotsKeepTheirFeatures_WhileEmpty.
- 2026-12-30: Review 4 freigegeben. Entscheidungen Phase 5: Validator für Diagnose (Editor) + Hinweis bei fehlendem Stern 3
  (Sternregeln unverändert), Flussbett als Band auf dem Gelände (eigene Farbe/Material), Effekte als Schnittstelle + 2 Beispiele.
- 2026-12-30: Phase 5 umgesetzt: TerrainFeatureValidator (ValidateCut: Identität, Position, Reihenfolge, Kanten, Wasserspiegel,
  Vollständigkeit; ValidateArrangement: Fluss unterbrochen/Stufe/verdeckt, verschobene Features), Ausgabe in „Prüfen“ und nach
  dem Schneiden, Stern-3-Hinweis in PuzzleValidator; TerrainRiverBed (Bett-Band, Definition: showBed/bedColor/bedMaterial);
  TerrainFeatureEffect + TerrainFeatureEvents (NotePlayed aus BlockTrigger.AnyFired), Beispiele TerrainWaterFlowEffect und
  TerrainNoteSwayEffect („Beispiele anlegen“ legt sie an und hängt sie an Fluss/Kiefer/Busch). Tests in TerrainBlockFeatureTests.
  Review 5 bestanden (2026-12-30).
- 2026-12-30 Nachbesserung „Wippen bei Musik“: kräftiger (16°, Ausschlag beginnt voll, sqrt-Abfall mit der
  Entfernung), Squash-and-Stretch-Hüpfer und kurzer Farbblitz (flashColor/flashStrength, Farbe wird danach
  wiederhergestellt). Ticket abgeschlossen. Folgewunsch Terrain auf den 2D-Karten → 0084.
- 2026-12-30 Nachtrag: `TerrainLandscapeComposer` + Knopf „Landschaft gestalten“ (Terrain-Reiter) - Hügel, Berge
  abseits der Bahn, Flusstal mit Fluss (günstigster Weg Rand zu Rand, kreuzt die Bahn knapp), Kiefernwäldchen,
  Uferbüsche, Felsen; Schienenkorridor exakt, Undo, deterministisch pro Startwert.
