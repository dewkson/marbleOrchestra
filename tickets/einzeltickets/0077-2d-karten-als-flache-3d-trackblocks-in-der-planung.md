---
id: 0077
title: 2D-Karten als flache 3D-Trackblocks in der Planung
type: Feature
priority: Medium
status: Done
area: Gameplay
created: 2026-12-07
---

# 0077 - 2D-Karten als flache 3D-Trackblocks in der Planung

## Beschreibung

Ich möchte, dass die Karten im 2D Planungsmodus genauso aussehen wie die
Draufsicht der Trackblocks im Play-Modus, damit der Transition-Effekt noch
cooler wird.

Gewählte Lösung (Option A): In der 2D-Planung wird jede Karte durch einen
flachen TrackBlock mit gleichem Mesh/Material/Rillen-Material/Deko
dargestellt (Draufsicht = 3D-Block), sodass beim Wechsel in den Play-Modus
dieselben Blöcke ohne Austausch hochwachsen.
1. Instrumenten-Sprites (0069) und farbige Umrandungen (0071) bleiben.
2. Moos (TerrainDecoration) wird in der Planung weggelassen.
3. Kein Licht und Schatten in der Planung - lieber flach und gut lesbar.

## Details

- Betroffene Systeme:
  - `Assets/Scripts/Grid/PipeVisual.cs` - Kartenoptik (Rahmen, Hintergrund,
    Hub/Arme, Label).
  - `Assets/Scripts/Grid/TrackBlock.cs` / `TrackBlockSpawner.cs` -
    Block-Mesh, Materialien, Dekorationen.
  - `Assets/Scripts/Grid/MarbleController.cs` (`PlayRoutine`/`StopRoutine`) -
    blendet das 2D-Grid aktuell schlagartig aus und baut die Blöcke erst
    danach.
  - `Assets/Scripts/Grid/PathGrid.cs` - Lage der Planungsebene im Vergleich
    zu `flatStartHeight` der Blöcke.
- Akzeptanzkriterien:
  - Die Karten in der Planung zeigen Blockmaterial, Rille und
    Instrumenten-/Tunnel-Deko wie die Draufsicht der 3D-Blöcke.
  - Zustandsrahmen, Start/Ziel-Label, Instrumenten-Sprites und
    Instrumenten-Umrandungen bleiben sichtbar.
  - Drag & Drop, Swap und 15-Puzzle-Schieben funktionieren unverändert.
  - Planung ohne Licht/Schatten, kein Moos.
  - Beim Play gibt es keinen sichtbaren Austausch: die Blöcke wachsen aus
    der Kartenansicht heraus, beim Stop sinken sie in sie zurück.

## Notizen

- 2026-12-07 umgesetzt (Build fehlerfrei, noch nicht in Unity getestet).
  - **Kartenblöcke:** Die neue Komponente `PlanningCardBlocks` wird vom `TrackBlockSpawner` automatisch hinzugefügt. Sie baut in `Start` unter jede Karte und jede blockierte Zelle einen flachen TrackBlock (`TrackBlockSpawner.BuildCardBlock`). Der Block ist ein Kind des Karten-GameObjects, deshalb laufen Drag, Swap, 15-Puzzle-Schieben, Sublevel-Animation und Ausblenden automatisch mit.
    - Die Form kommt aus derselben Logik wie die 3D-Preview-Blöcke (0053), jetzt ausgelagert als `ConfigureCardShape` und `ConfigureFlatBlock`. Dazu gehören die Rille, Kurven und der Tunnel bei Start/Ziel.
    - Kein Moos, kein Collider.
    - Die Oberseite liegt genau auf `flatStartHeight`, also dort, wo die 3D-Blöcke ihr Wachsen beginnen.
    - Leere Karten und blockierte Zellen bekommen einen flachen Füllblock.
  - **Flach, ohne Licht:** `FlatShading` erzeugt Kopien der Lit-Materialien mit schwarzer Basisfarbe und Emission = Farbe/Textur, ohne Specular und Reflexionen. Optisch entspricht das unlit, es bleibt aber derselbe Shader. Deshalb kann `LitBlend` Licht und Schatten beim Wachsen stufenlos einblenden und beim Schrumpfen wieder ausblenden. Am Ende bekommen die Blöcke ihre Originalmaterialien zurück. `TrackBlock.FlatShaded` hält den Zustand über `Rebuild` hinweg. `Resources/RuntimeLitFlat.mat` hält die nötigen URP/Lit-Varianten (_EMISSION, _SPECULARHIGHLIGHTS_OFF, _ENVIRONMENTREFLECTIONS_OFF) im Build.
  - **Übergang:** `PlayRoutine` blendet die Kartenblöcke im selben Frame aus, in dem `GrowToGameplay` die echten Blöcke flach und flach schattiert hinstellt. Der Tausch ist dadurch unsichtbar. Rahmen, Labels und Icons faden in `overlayFadeDuration` (0.25 s) aus, danach wird das Grid deaktiviert. Beim Wachsen blendet das Licht ein und das Moos wächst von 0 hoch. Beim Stop läuft alles umgekehrt, danach übernehmen wieder die Kartenblöcke.
  - **Overlays:** `PipeVisual` legt alle Sprites auf ein Kind "Overlay", das 0.6 über der Grid-Ebene liegt, also über der Tunnel-Deko. Bei der orthografischen Draufsicht ist das nicht sichtbar.
    - Mit Kartenblock werden Kartenfläche und Rohr-Arme ausgeblendet (`SetBlockFace`).
    - Der Rahmen ist jetzt ein Ring aus 4 Streifen.
    - Kartenbilder (CardImage/CardLook) werden weiterhin darüber gezeichnet.
    - Gezogene Karten werden samt Block um `DragLift` angehoben.
  - **Instrumente (0069/0071):** Die Icons schweben mit den Overlays. Die Umrandung ist jetzt ein Ring bis zur Innenkante des Kartenrahmens. Die farbige Mitte (`InstrumentFill`) liegt wie der freie 15-Puzzle-Slot unter den Blöcken und wird, genau wie der Slot, nur auf freien Zellen angezeigt (`UpdateFreeCellVisuals`).
