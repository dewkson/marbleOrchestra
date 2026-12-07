---
id: 0076
title: 3D-Playmodus startet mit gelöstem Sublevel im Kamerabild
type: Feature
priority: Medium
status: Done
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

- 2026-12-07: Umgesetzt (noch nicht in Unity getestet, Build per dotnet fehlerfrei).
  - `CameraModeTransition`: neuer Inspector-Schalter `followMarble`, standardmäßig aus. Ohne Follow hält die Kamera nach der Kamerafahrt das Gesamtbild der Murmelbahn des betrachteten SubLevels (`HoldOverview`). Beim Springen zwischen SubLevels im Playmodus und beim Zurückkehren aus der freien Kamera gleitet sie per SmoothDamp dorthin. Mit `followMarble = true` ist das alte Verhalten aus 0035/0057 wieder da.
  - Der Bildausschnitt (`TryComputeOverviewPose`) berücksichtigt jetzt wie `CameraFitter` die UI-Bänder oben (Statusfeld, SubLevel-Kacheln) und unten (Player-Controls). Die Bahn wird in den freien Bereich dazwischen eingepasst und dort zentriert, statt teils unter der UI zu liegen.
  - `TrackBlockSpawner.TryGetTracksWorldBounds`/`TryGetTracksTopHeights` haben einen optionalen SubLevel-Index (Standard: das bearbeitete SubLevel), damit im Playmodus auch ein angesprungenes SubLevel eingerahmt wird.
  - Das Track-Wechsel-Panel (`FreeCameraReturnButtonUI`) ist ohne Follow ausgeblendet. Damit gibt es, wie bisher schon bei nur einem Track, keinen eigenen Button zurück aus der freien Kamera. Zurück geht es über einen SubLevel-Wechsel oder ein erneutes Starten.
