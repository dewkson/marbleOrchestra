using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Main overlay UI on top of the full-screen game view (see
    /// GameViewLayout):
    /// - Bottom center, music-player style: a round Play/Pause button
    ///   (Play = planning -> play mode, Pause = back to planning, same as
    ///   SPACE via MarbleController.TogglePlay) with a caption below, and
    ///   round "Zurück"/"Weiter" skip buttons left and right of it that
    ///   switch SubLevels (MarbleController.PressPreviousSubLevel /
    ///   PressNextSubLevel). The skip buttons only exist in levels with
    ///   several SubLevels and are dimmed while there is nowhere to go.
    ///   Buttons and caption sit together on one rounded panel, which
    ///   shrinks to the play button when there are no skip buttons.
    /// - Top center (below a notch, see GameViewLayout.SafeTopRef): a status
    ///   text field - how to proceed while planning,
    ///   and the winning message (see 0070) once every SubLevel has a valid
    ///   track (MarbleController.IsLevelComplete), with a short pop-in.
    /// Builds its own Canvas at runtime, matching this project's pattern of
    /// procedurally-built visuals - no scene/prefab setup needed.
    /// marbleController is wired in the Inspector or auto-found at Awake.
    /// </summary>
    public class PlaybackHintUI : MonoBehaviour
    {
        [SerializeField] private MarbleController marbleController;
        [SerializeField] private Color readyColor = new Color(0.35f, 0.9f, 0.45f);
        [SerializeField] private Color notReadyColor = new Color(0.85f, 0.85f, 0.85f, 0.6f);
        [SerializeField] private Color playingColor = new Color(0.95f, 0.8f, 0.3f);

        [Header("Texte")]
        [SerializeField] private string playCaption = "Bahn testen";
        [SerializeField] private string pauseCaption = "Bahn planen";
        [SerializeField] private string connectText = "Verbinde Start und Ziel, um die Bahn zu testen.";
        [SerializeField] private string trackReadyText = "Verbindung steht! Du kannst die Bahn jetzt testen.";
        [SerializeField] private string completePlanningText = "Level abgeschlossen. Du kannst die Bahn jetzt testen.";
        [SerializeField] private string completePlayingText = "Level abgeschlossen. Nicer Track";

        [Header("Statusfeld")]
        [Tooltip("Maximale Schriftgröße - die Schrift schrumpft automatisch, falls das Feld zu schmal ist.")]
        [SerializeField] private int statusFontSize = 36;
        [Tooltip("Dauer des Einblend-Effekts bei \"Level abgeschlossen\" in Sekunden.")]
        [SerializeField, Min(0.01f)] private float popDuration = 0.35f;

        private static readonly Color ButtonFill = new Color(0.12f, 0.12f, 0.14f, 0.92f);
        private static readonly Color StatusFill = new Color(0.1f, 0.1f, 0.12f, 0.85f);
        private static readonly Color PanelFill = new Color(0.06f, 0.06f, 0.08f, 0.72f);

        private PathGrid grid;
        private CanvasScaler canvasScaler;

        private RectTransform controlsRect;
        private RectTransform panelRect;
        private RoundButton playButton, prevButton, nextButton;
        private Text caption;

        private RectTransform statusRect;
        private Outline statusOutline;
        private Text statusText;
        private string shownStatus;
        private float popElapsed = float.MaxValue;

        /// A round button: dark disc, colored ring, icon in the middle.
        private class RoundButton
        {
            public GameObject GameObject;
            public RectTransform Rect;
            public Button Button;
            public Image Ring;
            public Image Icon;
            public CanvasGroup Group;

            public void SetActive(bool active)
            {
                if (GameObject.activeSelf != active) GameObject.SetActive(active);
            }

            public void SetUsable(bool usable)
            {
                Button.interactable = usable;
                Group.alpha = usable ? 1f : 0.35f;
            }
        }

        private void Awake()
        {
            if (marbleController == null) marbleController = FindAnyObjectByType<MarbleController>();
            grid = FindAnyObjectByType<PathGrid>(FindObjectsInactive.Include); // inactive while playing (see MarbleController.PlayRoutine)
            EnsureEventSystem();
            BuildUI();
            if (GetComponent<GodModeButtonUI>() == null) gameObject.AddComponent<GodModeButtonUI>(); // hidden godmode hotspot (see 0072)
            if (GetComponent<SubLevelProgressUI>() == null) gameObject.AddComponent<SubLevelProgressUI>(); // SubLevel progress icons (see 0073)
        }

        private void Update()
        {
            GameViewLayout.ApplyTo(canvasScaler); // Desktop / Mobile reference resolution
            UpdateLayout();
            if (marbleController == null) return;

            UpdatePlayButton();
            UpdateSkipButtons();
            UpdateStatus();
        }

        private void UpdateLayout()
        {
            controlsRect.anchoredPosition = new Vector2(0f, GameViewLayout.ControlsBottomY);
            statusRect.anchoredPosition = new Vector2(0f, -GameViewLayout.StatusTopY);
            statusRect.sizeDelta = new Vector2(GameViewLayout.StatusWidthRef, GameViewLayout.StatusHeight);
        }

        private void UpdatePlayButton()
        {
            bool playing = marbleController.IsPlaying;
            bool usable = playing || marbleController.CanPlay;
            Color color = playing ? playingColor : usable ? readyColor : notReadyColor;

            playButton.Icon.sprite = playing ? UISprites.Pause : UISprites.Play;
            playButton.Icon.rectTransform.anchoredPosition = new Vector2(playing ? 0f : 9f, 0f); // the triangle's weight sits left of its box center
            playButton.Icon.color = color;
            playButton.Ring.color = color;
            playButton.Button.interactable = usable;
            playButton.Group.alpha = usable ? 1f : 0.6f;

            caption.text = playing ? pauseCaption : playCaption;
            caption.color = color;
        }

        private void UpdateSkipButtons()
        {
            bool show = grid != null && grid.SubLevelCount > 1;
            prevButton.SetActive(show);
            nextButton.SetActive(show);
            UpdatePanel(show);
            if (!show) return;

            prevButton.SetUsable(marbleController.PreviousSubLevelTarget >= 0);
            nextButton.SetUsable(marbleController.NextSubLevelTarget >= 0);
        }

        private void UpdateStatus()
        {
            bool playing = marbleController.IsPlaying;
            bool complete = marbleController.IsLevelComplete;
            string text = complete ? (playing ? completePlayingText : completePlanningText)
                : playing ? null
                : marbleController.CanPlay ? trackReadyText
                : connectText;

            bool show = !string.IsNullOrEmpty(text);
            if (statusRect.gameObject.activeSelf != show) statusRect.gameObject.SetActive(show);
            GameViewLayout.StatusVisible = show; // SubLevelProgressUI moves its tiles up into the free spot

            if (text != shownStatus)
            {
                // Pop in whenever the winning message newly appears.
                bool wasComplete = shownStatus == completePlanningText || shownStatus == completePlayingText;
                if (complete && !wasComplete) popElapsed = 0f;
                shownStatus = text;
                if (show) statusText.text = text;
            }
            if (!show) return;

            statusText.color = complete ? readyColor : Color.white;
            statusText.fontStyle = complete ? FontStyle.Bold : FontStyle.Normal;
            statusOutline.effectColor = complete ? readyColor : new Color(1f, 1f, 1f, 0.5f);
            if (statusText.resizeTextMaxSize != statusFontSize) statusText.resizeTextMaxSize = statusText.fontSize = statusFontSize;

            // Overshooting pop-in (ease-out-back): 0 -> ~1.1 -> 1.
            float scale = 1f;
            if (popElapsed < popDuration)
            {
                popElapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(popElapsed / popDuration) - 1f;
                const float c1 = 1.70158f;
                scale = Mathf.Max(0f, 1f + (c1 + 1f) * u * u * u + c1 * u * u);
            }
            statusRect.localScale = Vector3.one * scale;
        }

        private static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;

            GameObject eventSystemGO = new GameObject("EventSystem");
            eventSystemGO.AddComponent<EventSystem>();
            eventSystemGO.AddComponent<InputSystemUIInputModule>();
        }

        private void BuildUI()
        {
            GameObject canvasGO = new GameObject("PlaybackHintCanvas");
            canvasGO.transform.SetParent(transform, false);

            Canvas canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            canvasScaler = canvasGO.AddComponent<CanvasScaler>();
            canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            GameViewLayout.ApplyTo(canvasScaler);

            canvasGO.AddComponent<GraphicRaycaster>();

            BuildControls(canvasGO.transform);
            BuildStatus(canvasGO.transform);
            UpdateLayout();
        }

        /// Player controls, anchored at the bottom center. The container's
        /// origin is the bottom of the shared panel; the caption sits one
        /// panel padding above it, the buttons above the caption.
        private void BuildControls(Transform parent)
        {
            GameObject controlsGO = new GameObject("PlayerControls", typeof(RectTransform));
            controlsGO.transform.SetParent(parent, false);
            controlsRect = (RectTransform)controlsGO.transform;
            controlsRect.anchorMin = controlsRect.anchorMax = controlsRect.pivot = new Vector2(0.5f, 0f);
            controlsRect.sizeDelta = Vector2.zero;

            // Shared panel first, so it draws behind buttons and caption.
            // Takes presses (raycastTarget) so a tap between the buttons
            // never reaches the grid/camera underneath.
            GameObject panelGO = new GameObject("ControlsPanel", typeof(RectTransform));
            panelGO.transform.SetParent(controlsRect, false);
            panelRect = (RectTransform)panelGO.transform;
            panelRect.anchorMin = panelRect.anchorMax = panelRect.pivot = new Vector2(0.5f, 0f);
            panelRect.anchoredPosition = Vector2.zero;
            Image panel = panelGO.AddComponent<Image>();
            panel.sprite = UISprites.RoundedRect;
            panel.type = Image.Type.Sliced;
            panel.color = PanelFill;
            UpdatePanel(false);

            float pad = GameViewLayout.ControlsPanelPadding;
            float buttonsCenterY = pad + GameViewLayout.CaptionHeight + GameViewLayout.CaptionGap + GameViewLayout.PlayButtonDiameter / 2f;
            float skipX = GameViewLayout.PlayButtonDiameter / 2f + GameViewLayout.SkipButtonGap + GameViewLayout.SkipButtonDiameter / 2f;

            playButton = CreateRoundButton(controlsRect, "PlayPauseButton", GameViewLayout.PlayButtonDiameter, new Vector2(0f, buttonsCenterY), 0.42f, () => marbleController.TogglePlay());
            prevButton = CreateRoundButton(controlsRect, "PrevSubLevelButton", GameViewLayout.SkipButtonDiameter, new Vector2(-skipX, buttonsCenterY), 0.45f, () => marbleController.PressPreviousSubLevel());
            nextButton = CreateRoundButton(controlsRect, "NextSubLevelButton", GameViewLayout.SkipButtonDiameter, new Vector2(skipX, buttonsCenterY), 0.45f, () => marbleController.PressNextSubLevel());
            prevButton.Icon.sprite = UISprites.Skip(false);
            nextButton.Icon.sprite = UISprites.Skip(true);
            prevButton.Icon.color = nextButton.Icon.color = Color.white;
            prevButton.Ring.color = nextButton.Ring.color = Color.white;

            GameObject captionGO = new GameObject("Caption", typeof(RectTransform));
            captionGO.transform.SetParent(controlsRect, false);
            caption = captionGO.AddComponent<Text>();
            caption.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            caption.fontSize = 42;
            caption.alignment = TextAnchor.MiddleCenter;
            caption.horizontalOverflow = HorizontalWrapMode.Overflow;
            caption.raycastTarget = false;
            AddShadow(captionGO);
            RectTransform captionRect = (RectTransform)captionGO.transform;
            captionRect.anchorMin = captionRect.anchorMax = new Vector2(0.5f, 0f);
            captionRect.pivot = new Vector2(0.5f, 0f);
            captionRect.anchoredPosition = new Vector2(0f, pad);
            captionRect.sizeDelta = new Vector2(600f, GameViewLayout.CaptionHeight);
        }

        /// Panel size: around all three buttons, or just the play button
        /// (at least ControlsPanelMinWidth wide, for the caption). The
        /// corner radius is capped at half the panel's smaller side.
        private void UpdatePanel(bool withSkipButtons)
        {
            float pad = GameViewLayout.ControlsPanelPadding;
            float height = 2f * pad + GameViewLayout.CaptionHeight + GameViewLayout.CaptionGap + GameViewLayout.PlayButtonDiameter;
            float width = withSkipButtons
                ? GameViewLayout.PlayButtonDiameter + 2f * (GameViewLayout.SkipButtonGap + GameViewLayout.SkipButtonDiameter + pad)
                : Mathf.Max(GameViewLayout.ControlsPanelMinWidth, GameViewLayout.PlayButtonDiameter + 2f * pad);
            Vector2 size = new Vector2(width, height);
            if (panelRect.sizeDelta == size) return;

            panelRect.sizeDelta = size;
            float radius = Mathf.Min(GameViewLayout.ControlsPanelCornerRadius, width / 2f, height / 2f);
            ((Image)panelRect.GetComponent<Image>()).pixelsPerUnitMultiplier = UISprites.RoundedRectRadiusPixels / radius;
        }

        private RoundButton CreateRoundButton(Transform parent, string name, float diameter, Vector2 center, float iconFraction, UnityEngine.Events.UnityAction onClick)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = center;
            rect.sizeDelta = new Vector2(diameter, diameter);

            Image fill = go.AddComponent<Image>();
            fill.sprite = UISprites.Disc;
            fill.color = ButtonFill;
            fill.alphaHitTestMinimumThreshold = 0.5f; // only the round area takes clicks

            Button button = go.AddComponent<Button>();
            button.targetGraphic = fill;
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(1.4f, 1.4f, 1.4f, 1f);
            colors.pressedColor = new Color(2f, 2f, 2f, 1f);
            colors.disabledColor = Color.white; // CanvasGroup alpha signals "not usable"
            button.colors = colors;
            button.onClick.AddListener(onClick);

            Image ring = CreateChildImage(rect, "Ring", UISprites.Ring, Vector2.one * diameter);
            Image icon = CreateChildImage(rect, "Icon", null, Vector2.one * diameter * iconFraction);
            icon.preserveAspect = true;

            return new RoundButton
            {
                GameObject = go,
                Rect = rect,
                Button = button,
                Ring = ring,
                Icon = icon,
                Group = go.AddComponent<CanvasGroup>(),
            };
        }

        private static Image CreateChildImage(RectTransform parent, string name, Sprite sprite, Vector2 size)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Image image = go.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = size;
            return image;
        }

        /// Status text field at the top center. Purely informative - never
        /// takes clicks.
        private void BuildStatus(Transform parent)
        {
            GameObject statusGO = new GameObject("StatusField", typeof(RectTransform));
            statusGO.transform.SetParent(parent, false);
            statusRect = (RectTransform)statusGO.transform;
            statusRect.anchorMin = statusRect.anchorMax = statusRect.pivot = new Vector2(0.5f, 1f);

            Image statusBackground = statusGO.AddComponent<Image>();
            statusBackground.color = StatusFill;
            statusBackground.raycastTarget = false;
            statusOutline = statusGO.AddComponent<Outline>();
            statusOutline.effectDistance = new Vector2(2f, 2f);

            GameObject labelGO = new GameObject("Label", typeof(RectTransform));
            labelGO.transform.SetParent(statusRect, false);
            statusText = labelGO.AddComponent<Text>();
            statusText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            statusText.fontSize = statusFontSize;
            statusText.alignment = TextAnchor.MiddleCenter;
            statusText.resizeTextForBestFit = true;
            statusText.resizeTextMinSize = 18;
            statusText.resizeTextMaxSize = statusFontSize;
            statusText.raycastTarget = false;

            RectTransform labelRect = (RectTransform)labelGO.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = new Vector2(24f, 8f); // padding inside the frame
            labelRect.offsetMax = new Vector2(-24f, -8f);
        }

        private static void AddShadow(GameObject go)
        {
            Shadow shadow = go.AddComponent<Shadow>(); // readable over the level without a background
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            shadow.effectDistance = new Vector2(2f, -2f);
        }
    }
}
