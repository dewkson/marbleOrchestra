---
id: 0076
title: 3D-Playmodus startet mit gelöstem Sublevel im Kamerabild
type: Feature
priority: Medium
status: Open
area: Gameplay
created: 2026-12-07
---

# 0076 - 3D-Playmodus startet mit gelöstem Sublevel im Kamerabild

## Beschreibung

3D Play Modus immer so starten dass das aktuell gelöste Sublevel vollständig im 3D View der Kamera ist, also die gesamte Murmelbahn. Die Kamera-Follow-Komponente soll vorerst ausgeschaltet werden, weil es zu unruhig wirkt.

## Details

- Betroffene Systeme:
  - `Assets/Scripts/Grid/CameraModeTransition.cs`: Kamerafahrt in den
    3D-Modus und `FollowMarble()` (SmoothDamp-Follow, Zoom über
    `followOrthographicSize`, vgl. 0035/0057).
  - Ggf. `Assets/Scripts/Grid/CameraFitter.cs` für die Bildausschnitt-Berechnung.
- Akzeptanzkriterien:
  - Beim Start des 3D-Playmodus ist die gesamte Murmelbahn des aktuell
    gelösten Sublevels vollständig im Kamerabild.
  - Der Kamera-Follow auf die Murmel ist vorerst deaktiviert. Die Kamera
    bleibt beim Gesamtbild des Sublevels.

## Notizen

