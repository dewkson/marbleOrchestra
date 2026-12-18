using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace MarbleOrchestra.Grid
{
    public enum ViewLayoutMode
    {
        /// Landscape reference resolution (1920 x 1080).
        Desktop,
        /// Portrait reference resolution (1080 x 1920).
        Mobile,
    }

    /// <summary>
    /// Shared screen layout. The MainCamera (2D planning / 3D play view)
    /// fills the whole screen; the UI floats on top of it as an overlay:
    /// a status text field at the top center, the SubLevel progress tiles
    /// centered below it (see 0073, SubLevelProgressUI), and music-player
    /// style controls (Zurück /
    /// Play-Pause / Weiter) at the bottom center (see PlaybackHintUI). Both stay inside the
    /// device's safe area (notch / camera cutout, home indicator). All UI canvases scale with match-width against
    /// <see cref="ReferenceWidth"/> x <see cref="ReferenceHeight"/>, so the
    /// numbers below are canvas reference pixels, not real pixels.
    /// The mode only picks the reference resolution (landscape vs.
    /// portrait); it is persisted and can be switched at runtime (see
    /// GameViewLayoutSwitcher); listeners re-layout on <see cref="Changed"/>.
    /// </summary>
    public static class GameViewLayout
    {
        private const string PrefKey = "GameViewLayoutMode";

        /// General distance of the overlay UI from the screen edges.
        public const float EdgeMargin = 40f;

        // Top: status text field, the SubLevel progress tiles below it.
        // Measured from the top of the safe area
        // (below a notch / camera cutout).
        public const float StatusTopMargin = 30f;
        public const float StatusHeight = 110f;
        public const float StatusMaxWidth = 1100f;
        public const float ProgressGap = 36f; // between the status field and the progress tiles
        public const float ProgressTileSizeDesktop = 88f;
        public const float ProgressTileSpacingDesktop = 14f;
        // Mobile: the tiles spread over the screen width - as large as fits
        // (up to the max size), with at least / at most this gap between them.
        public const float ProgressTileSizeMobileMax = 200f;
        public const float ProgressTileSpacingMobileMin = 30f;
        public const float ProgressTileSpacingMobileMax = 80f;

        /// Set by SubLevelProgressUI: how many tiles the row currently has.
        public static int ProgressTileCount { get; set; }

        /// Tile edge length for the current mode and tile count.
        public static float ProgressTileSize
        {
            get
            {
                if (!IsMobile) return ProgressTileSizeDesktop;
                int n = Mathf.Max(1, ProgressTileCount);
                float available = ReferenceWidth - 2f * EdgeMargin;
                return Mathf.Min(ProgressTileSizeMobileMax, (available - (n - 1) * ProgressTileSpacingMobileMin) / n);
            }
        }

        /// Gap between two tiles for the current mode and tile count.
        public static float ProgressTileSpacing
        {
            get
            {
                if (!IsMobile) return ProgressTileSpacingDesktop;
                int n = ProgressTileCount;
                if (n < 2) return ProgressTileSpacingMobileMin;
                float available = ReferenceWidth - 2f * EdgeMargin;
                float spacing = (available - n * ProgressTileSize) / (n - 1);
                return Mathf.Clamp(spacing, ProgressTileSpacingMobileMin, ProgressTileSpacingMobileMax);
            }
        }

        // Bottom: player controls, caption under the play button. Measured
        // from the bottom of the safe area (above a home indicator).
        public const float ControlsBottomMargin = 40f;
        public const float PlayButtonDiameter = 195f;
        public const float SkipButtonDiameter = 135f;
        public const float SkipButtonGap = 24f; // between the play button and a skip button
        public const float CaptionHeight = 54f;
        public const float CaptionGap = 9f;
        // Shared rounded panel behind buttons + caption: inner padding,
        // and its corner radius - concentric with the skip buttons' outer
        // edge, so the corners follow the round buttons.
        public const float ControlsPanelPadding = 24f;
        public const float ControlsPanelCornerRadius = SkipButtonDiameter / 2f + ControlsPanelPadding;
        public const float ControlsPanelMinWidth = 320f; // room for the caption when there are no skip buttons
        /// Fill of the rounded panels (player controls, terrain-puzzle stars).
        public static readonly Color ControlsPanelFill = new Color(0.06f, 0.06f, 0.08f, 0.72f);

        /// Distance of the status field's top edge from the screen top.
        public static float StatusTopY => SafeTopRef + StatusTopMargin;
        /// Distance of the player controls' bottom edge from the screen bottom.
        public static float ControlsBottomY => SafeBottomRef + ControlsBottomMargin;

        /// Distance of the SubLevel progress tiles' top edge from the screen
        /// top, below the status field. Also what the reserved top band
        /// (TopReservedRef) is based on, whether the status is shown or not,
        /// so the camera framing never jumps with it.
        public static float ProgressTopY => StatusTopY + StatusHeight + ProgressGap;

        /// Set by PlaybackHintUI: whether the status field is currently shown
        /// (while playing it is hidden unless the level is complete).
        public static bool StatusVisible { get; set; } = true;

        /// Where the progress tiles actually go: below the status field, or
        /// moved up into its place while it is hidden.
        public static float ProgressTopYCurrent => StatusVisible ? ProgressTopY
            : PuzzleStarsShown ? StatusTopY + PuzzleStarsHeight + ProgressGap // below the terrain-puzzle stars
            : StatusTopY;

        /// Set by SubLevelProgressUI while its tiles are shown - the
        /// reserved top band then grows by their row.
        public static bool SubLevelProgressVisible { get; set; }

        /// Space at the top / bottom of the screen covered by the overlay
        /// UI - CameraFitter keeps the planning grid clear of it.
        public static float TopReservedRef => (SubLevelProgressVisible
            ? ProgressTopY + ProgressTileSize + 12f
            : StatusTopY + StatusHeight + 12f) + PuzzleStarsExtra;

        /// How far the terrain-puzzle star panel reaches below the status
        /// field's band while shown (it takes the field's place) - 0
        /// otherwise, so the planning view's framing never changes.
        private static float PuzzleStarsExtra => PuzzleStarsShown ? Mathf.Max(0f, PuzzleStarsHeight - StatusHeight) : 0f;
        /// Distance of the player controls' top edge (top of their shared
        /// panel) from the screen bottom.
        public static float ControlsTopY => ControlsBottomY + 2f * ControlsPanelPadding + CaptionHeight + CaptionGap + PlayButtonDiameter;
        public static float BottomReservedRef => ControlsTopY + 20f;

        // Terrain-puzzle stars (see 0083, TerrainStarsUI): a row centered at
        // the top, only in the 3D play view. It takes the status field's
        // place - the field is hidden for terrain puzzles while playing
        // (PlaybackHintUI) - and the SubLevel progress tiles stay below it.
        // Whatever the panel is taller than the status field widens the
        // reserved top band while it is shown (PuzzleStarsExtra).

        /// Set by TerrainStarsUI: height of its row (0 = no terrain puzzle).
        public static float PuzzleStarsHeight { get; set; }

        /// Set by TerrainStarsUI: whether the row is shown right now
        /// (queried, not cached, so a camera fit in the same frame as a
        /// play/plan switch already sees the right band).
        public static Func<bool> PuzzleStarsShownQuery { get; set; }

        public static bool PuzzleStarsShown => PuzzleStarsHeight > 0f && PuzzleStarsShownQuery != null && PuzzleStarsShownQuery();

        /// Distance of the star row's top edge from the screen top: in the
        /// status field's place.
        public static float PuzzleStarsTopY => StatusTopY;

#if UNITY_WEBGL && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")]
        private static extern float MO_GetSafeAreaInset(int side); // Plugins/WebGL/SafeArea.jslib
#endif

        private static int safeAreaFrame = -1;
        private static float safeTopFraction, safeBottomFraction;

        /// Screen area hidden by a notch / camera cutout at the top, in
        /// canvas reference pixels.
        public static float SafeTopRef { get { RefreshSafeArea(); return safeTopFraction * ScreenHeightRef; } }

        /// Screen area hidden by a home indicator / gesture bar at the
        /// bottom, in canvas reference pixels.
        public static float SafeBottomRef { get { RefreshSafeArea(); return safeBottomFraction * ScreenHeightRef; } }

        /// Reads the safe area once per frame, as fractions of the screen
        /// height. WebGL: Unity's Screen.safeArea doesn't know the browser's
        /// insets, so they come from CSS env(safe-area-inset-*) via the
        /// jslib. Everywhere else (incl. the editor's Device Simulator):
        /// Screen.safeArea.
        private static void RefreshSafeArea()
        {
            if (safeAreaFrame == Time.frameCount) return;
            safeAreaFrame = Time.frameCount;
#if UNITY_WEBGL && !UNITY_EDITOR
            safeTopFraction = Mathf.Clamp(MO_GetSafeAreaInset(0), 0f, 0.3f);
            safeBottomFraction = Mathf.Clamp(MO_GetSafeAreaInset(1), 0f, 0.3f);
#else
            float h = Mathf.Max(1, Screen.height);
            Rect safe = Screen.safeArea;
            safeTopFraction = Mathf.Clamp((h - safe.yMax) / h, 0f, 0.3f);
            safeBottomFraction = Mathf.Clamp(safe.yMin / h, 0f, 0.3f);
#endif
        }

        private static ViewLayoutMode? mode;

        public static event Action Changed;

        public static ViewLayoutMode Mode
        {
            get
            {
                // Phones/tablets (incl. a WebGL build opened in a mobile
                // browser) always start in the portrait layout - a saved
                // Desktop choice from the editor must never leak onto them.
                if (mode == null) mode = Application.isMobilePlatform
                    ? ViewLayoutMode.Mobile
                    : (ViewLayoutMode)PlayerPrefs.GetInt(PrefKey, (int)ViewLayoutMode.Desktop);
                return mode.Value;
            }
            set
            {
                if (mode == value) return;
                mode = value;
                PlayerPrefs.SetInt(PrefKey, (int)value);
                Changed?.Invoke();
            }
        }

        public static void Toggle() => Mode = Mode == ViewLayoutMode.Desktop ? ViewLayoutMode.Mobile : ViewLayoutMode.Desktop;

        public static bool IsMobile => Mode == ViewLayoutMode.Mobile;

        public static float ReferenceWidth => IsMobile ? 1080f : 1920f;
        public static float ReferenceHeight => IsMobile ? 1920f : 1080f;

        /// Screen pixels per canvas reference pixel (CanvasScaler match-width).
        public static float CanvasScale => Screen.width / ReferenceWidth;

        /// Canvas height in reference pixels (match-width scaling).
        public static float ScreenHeightRef => Screen.height / CanvasScale;

        /// Width of the status text field at the top.
        public static float StatusWidthRef => Mathf.Min(StatusMaxWidth, ReferenceWidth - 2f * EdgeMargin);

        private static readonly List<RaycastResult> uiHits = new List<RaycastResult>();
        private static PointerEventData uiPointerData;
        private static EventSystem uiPointerEventSystem;

        /// True if the screen position hits any raycast-target UI element
        /// (buttons etc.) - such presses belong to the UI, not to the grid
        /// or the camera underneath.
        public static bool IsOverUI(Vector2 screenPos)
        {
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem == null) return false;

            if (uiPointerData == null || uiPointerEventSystem != eventSystem)
            {
                uiPointerData = new PointerEventData(eventSystem);
                uiPointerEventSystem = eventSystem;
            }
            uiPointerData.position = screenPos;
            uiHits.Clear();
            eventSystem.RaycastAll(uiPointerData, uiHits);
            return uiHits.Count > 0;
        }

        /// The main view covers the whole screen; only the UI on top of it
        /// takes presses away.
        public static bool IsInMainView(Vector2 screenPos) => !IsOverUI(screenPos);

        /// Gives a UI canvas the reference resolution of the current mode.
        public static void ApplyTo(UnityEngine.UI.CanvasScaler scaler)
        {
            Vector2 reference = new Vector2(ReferenceWidth, ReferenceHeight);
            if (scaler.referenceResolution != reference) scaler.referenceResolution = reference;
        }

        /// Uniform button look: dark gray fill with a white border.
        public static void StyleAsButton(UnityEngine.UI.Image image)
        {
            image.color = new Color(0.15f, 0.15f, 0.15f, 1f);
            UnityEngine.UI.Outline outline = image.gameObject.AddComponent<UnityEngine.UI.Outline>();
            outline.effectColor = Color.white;
            outline.effectDistance = new Vector2(3f, 3f);
        }

        /// The main camera fills the whole screen.
        public static void ApplyTo(Camera mainCamera)
        {
            mainCamera.rect = new Rect(0f, 0f, 1f, 1f);
        }
    }
}
