---
id: 0075
title: Hintergrund im 3D-Playmodus mit Cartoon-Wolken
type: Feature
priority: Medium
status: Done
area: Gameplay
created: 2026-12-07
---

# 0075 - Hintergrund im 3D-Playmodus mit Cartoon-Wolken

## Beschreibung

im 3D Playmodus den Hintergrund visuell aufwerten, bzw. Alternativen generieren. Ein Wolkenbild im Cartoonstyle und den Farben hellblau und weiß.

## Details

- Im Code gibt es bisher keine eigene Hintergrund-/Skybox-Logik
  (kein Zugriff auf `Skybox`, `clearFlags` oder `backgroundColor` der Kamera).
  Der Hintergrund kommt also aus dem Kamera- und Szenen-Setup.
- Akzeptanzkriterien:
  - Im 3D-Playmodus ist ein Wolkenhintergrund im Cartoonstil in Hellblau
    und Weiß zu sehen.
  - Es werden Alternativen erzeugt, aus denen gewählt werden kann.

## Notizen

Umgesetzt in `Assets/Scripts/Grid/SkyBackground.cs` (wird von
`CameraModeTransition.Awake` automatisch an die MainCamera gehängt - kein
Szenen-Setup nötig):

- Prozedural zur Laufzeit erzeugter Wolkenhimmel (keine importierten
  Assets): hellblauer Verlauf, weiße Cartoon-Wolken mit flacher Unterseite
  und hellblauer Schattierung. Textur kachelt horizontal nahtlos, die Wolken
  driften langsam seitwärts (`driftSpeed`).
- Standardmäßig in beiden Ansichten sichtbar (`showInPlanningView`), damit
  die Kamerafahrt 2D -> 3D nur eine durchgehende Szene kippt. Mit
  `showInPlanningView = false` erscheint der Himmel nur in 3D und blendet mit
  der Kamerafahrt ein/aus (`fadeDuration`).
- Darstellung über ein eigenes Screen-Space-Camera-Canvas kurz vor der Far
  Clip Plane (deckt immer den ganzen Screen ab, auch bei Pan/Zoom der
  Free-Cam), ohne GraphicRaycaster - schluckt also keine Eingaben.
- Alternativen (`Style`), im Inspector wählbar oder live im Playmodus mit
  **H** durchschaltbar:
  - `SoftPuffs` - große runde Wolken, weiche hellblaue Unterseite
  - `Outlined` - gleiche Formen mit blauer Comic-Kontur
  - `CloudBank` - Wolkenbank am unteren Rand, wenige kleine Wolken darüber
  - `Scattered` - viele kleine Wolken, etwas tieferes Blau
  - `WarmAbstract` - abstrakt statt Wolken: weiche, überlagerte Wellen und
    Lichtschimmer in Orange bis Creme, eigene feste Warm-Palette (Default)
- Farben (Himmel oben/unten, Wolke, Schatten, Kontur) und `seed` (anderes
  Wolkenlayout) sind im Inspector einstellbar.

Nachtrag - Boden-Insel (`Assets/Scripts/Grid/GroundIsland.cs`): Im
Planungsmodus sah man top-down auf die Blöcke, beim Wechsel tauchte dann
plötzlich der Himmel dahinter auf. Jetzt steht das ganze Grid auf einer
schwebenden Insel (abgerundete Platte unter allen SubLevel-Bereichen, Oberseite
knapp unter dem Block-Boden). Top-down sieht man die sandfarbene Oberseite,
beim Kippen kommen Kante und braune Seitenwände ins Bild, dahinter der Himmel.
Ohne Collider, empfängt die Schatten der Blöcke. Rand, Eckenradius, Dicke und
Farben sind im Inspector einstellbar; wird bei Level-Wechsel (Grid-Größe)
neu gebaut.
