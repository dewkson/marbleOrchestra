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
    /// a status text field at the top center and music-player style
    /// controls (Zurück / Play-Pause / Weiter) at the bottom center
    /// (see PlaybackHintUI). All UI canvases scale with match-width against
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

        // Top: status text field, the SubLevel name below it.
        public const float StatusTopMargin = 30f;
        public const float StatusHeight = 80f;
        public const float StatusMaxWidth = 1100f;
        public const float LevelTitleGap = 12f;
        public const float LevelTitleHeight = 56f;

        // Bottom: player controls, caption under the play button.
        public const float ControlsBottomMargin = 40f;
        public const float PlayButtonDiameter = 130f;
        public const float SkipButtonDiameter = 90f;
        public const float SkipButtonGap = 50f; // between the play button and a skip button
        public const float CaptionHeight = 36f;
        public const float CaptionGap = 6f;

        /// Space at the top / bottom of the screen covered by the overlay
        /// UI - CameraFitter keeps the planning grid clear of it.
        public const float TopReservedRef = StatusTopMargin + StatusHeight + LevelTitleGap + LevelTitleHeight;
        public const float BottomReservedRef = ControlsBottomMargin + CaptionHeight + CaptionGap + PlayButtonDiameter + 20f;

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
