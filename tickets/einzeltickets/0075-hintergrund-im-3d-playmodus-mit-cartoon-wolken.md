---
id: 0075
title: Hintergrund im 3D-Playmodus mit Cartoon-Wolken
type: Feature
priority: Medium
status: Open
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

