---
id: 0074
title: Trackblocks visuell aufwerten - abgerundete Kanten und Material
type: Feature
priority: Medium
status: Done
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

- 2026-12-07 umgesetzt (Build fehlerfrei, noch nicht in Unity getestet).
  - **Abgerundete Kanten:** `TrackBlock` hat ein neues Feld `edgeRadius` (`EdgeRadius`). Die Oberseite wird um den Radius nach innen gesetzt. Rundherum entsteht ein Viertelkreis-Rand (4 Segmente), bevor die senkrechten Wände beginnen. Die senkrechten Ecken bleiben scharf (Gehrung). Das gilt für gerade, gebogene (0040) und Start/Ziel-Blöcke sowie für Füllblöcke. Wände und Stirnseiten werden dafür jetzt aus einer gemeinsamen Randschleife erzeugt (ersetzt `AppendSideWalls`/`AppendEndCaps`/`AppendCurvedSkirt`/`AppendCurvedSideWallSegment`). Der Radius wird pro Block begrenzt: höchstens 90 % der Schulterbreite, damit er nie in die Rille reicht, und nicht tiefer als der Blockkörper.
  - Auch der Rillen-Rand an Ein- und Ausgang wird gerundet. An jedem Blockübergang hat die Rille deshalb eine kleine Kerbe (rein optisch, die Murmel folgt im Kinematic3D der Trace).
  - Das Mesh hat jetzt UVs (Box-Projektion in Block-Metern) und Tangenten, damit texturierte Materialien funktionieren. Tiling kommt über das Material.
  - **Material:** `BlockColorSettings` (pro SubLevel bzw. Level-Default) hat zusätzlich `Material` (Blockkörper) und `GrooveMaterial` (Rille). Ein Körper-Material ersetzt die Kartenfarben. Ist die Basisfarbe an oder hat eine Zelle ohne Karte eine eigene Block Color, wird eine gecachte, damit getönte Kopie verwendet (`_BaseColor`). Leeres Rillen-Material = globale Rillenfarbe des Spawners. Neu dafür: `LevelData.ResolveBlockSettings`, `PathGrid.GetBlockSettings` und `GetBlockColorOverride(..., includeCardColor)`.
  - **Level Editor, Visuals-Reiter:** Slider "Kantenradius" (`LevelData.blockEdgeRadius`, Default 0.05, gilt auch für bestehende Level). Unter jeder Basisfarben-Zeile gibt es Felder "Material" und "Rille". Der Farbstreifen in der Grid-Vorschau zeigt bei gesetztem Material dessen Farbe.
- 2026-12-07 Bugfix: Beim Kameradrag traten im Playmodus Lichtblitze auf (Bloom auf NaN-Pixeln). Ursache waren entartete Dreiecke durch das Einrücken der Oberseite und NaN-Tangenten aus `RecalculateTangents`. `TrackBlock.Rebuild` entfernt jetzt Dreiecke ohne Fläche und ersetzt ungültige Normalen und Tangenten.
