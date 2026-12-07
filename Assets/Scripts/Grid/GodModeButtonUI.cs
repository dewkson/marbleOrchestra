using UnityEngine;
using UnityEngine.UI;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Hidden godmode button (see 0072): an invisible hotspot in the top-left
    /// corner (below a notch, see GameViewLayout.SafeTopRef). Tapping it
    /// tapsRequired times in quick succession solves the current level
    /// (MarbleController.GodModeSolveLevel) - a single stray tap does
    /// nothing, so normal players won't stumble into it. It's a regular uGUI
    /// Button, so mouse clicks and touch taps both work.
    /// Shows a short, fading confirmation text afterwards.
    /// Builds its own Canvas at runtime; PlaybackHintUI adds this component
    /// automatically - no scene setup needed.
    /// </summary>
    public class GodModeButtonUI : MonoBehaviour
    {
        [SerializeField] private MarbleController marbleController;
        [Tooltip("Off = hotspot is not built at all.")]
        [SerializeField] private bool godModeEnabled = true;
        [Tooltip("Taps in quick succession needed to trigger godmode.")]
        [SerializeField, Min(1)] private int tapsRequired = 3;
        [Tooltip("Max. seconds between two taps of the sequence.")]
        [SerializeField, Min(0.05f)] private float tapInterval = 0.5f;
        [Tooltip("Edge length of the invisible hotspot (reference units, see GameViewLayout).")]
        [SerializeField, Min(20f)] private float hotspotSize = 150f;
        [Tooltip("Seconds the confirmation text stays visible (it fades out over the last third).")]
        [SerializeField, Min(0.1f)] private float feedbackDuration = 1.6f;

        private const string SolvedText = "Godmode: Level gelöst";
        private const string FailedText = "Godmode: keine vollständige Lösung gefunden";

        private CanvasScaler canvasScaler;
        private RectTransform hotspotRect;
        private Text feedbackText;
        private int tapCount;
        private float lastTapTime = float.NegativeInfinity;
        private float feedbackElapsed = float.MaxValue;

        private void Awake()
        {
            if (marbleController == null) marbleController = FindAnyObjectByType<MarbleController>();
            if (!godModeEnabled) return;
            BuildUI();
        }

        private void Update()
        {
            if (canvasScaler == null) return;

            GameViewLayout.ApplyTo(canvasScaler);
            hotspotRect.anchoredPosition = new Vector2(0f, -GameViewLayout.SafeTopRef);
            hotspotRect.sizeDelta = new Vector2(hotspotSize, hotspotSize);

            if (feedbackElapsed < feedbackDuration)
            {
                feedbackElapsed += Time.unscaledDeltaTime;
                float fadeStart = feedbackDuration * 2f / 3f;
                float alpha = feedbackElapsed < fadeStart ? 1f : 1f - Mathf.Clamp01((feedbackElapsed - fadeStart) / (feedbackDuration - fadeStart));
                Color color = feedbackText.color;
                color.a = alpha;
                feedbackText.color = color;
                if (feedbackElapsed >= feedbackDuration) feedbackText.gameObject.SetActive(false);
            }
        }

        private void OnHotspotTapped()
        {
            float now = Time.unscaledTime;
            tapCount = now - lastTapTime <= tapInterval ? tapCount + 1 : 1;
            lastTapTime = now;
            if (tapCount < tapsRequired) return;

            tapCount = 0;
            if (marbleController == null) return;

            bool solved = marbleController.GodModeSolveLevel();
            ShowFeedback(solved ? SolvedText : FailedText, solved);
        }

        private void ShowFeedback(string text, bool success)
        {
            feedbackText.text = text;
            feedbackText.color = success ? new Color(0.35f, 0.9f, 0.45f) : new Color(1f, 0.55f, 0.35f);
            feedbackText.gameObject.SetActive(true);
            feedbackElapsed = 0f;
        }

        private void BuildUI()
        {
            GameObject canvasGO = new GameObject("GodModeCanvas");
            canvasGO.transform.SetParent(transform, false);

            Canvas canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 100; // above the other overlays, so the hotspot gets the tap

            canvasScaler = canvasGO.AddComponent<CanvasScaler>();
            canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            GameViewLayout.ApplyTo(canvasScaler);

            canvasGO.AddComponent<GraphicRaycaster>();

            // Fully transparent, but still a raycast target - invisible yet
            // clickable/tappable.
            GameObject hotspotGO = new GameObject("Hotspot", typeof(RectTransform));
            hotspotGO.transform.SetParent(canvasGO.transform, false);
            hotspotRect = (RectTransform)hotspotGO.transform;
            hotspotRect.anchorMin = hotspotRect.anchorMax = hotspotRect.pivot = new Vector2(0f, 1f);
            hotspotRect.anchoredPosition = new Vector2(0f, -GameViewLayout.SafeTopRef);
            hotspotRect.sizeDelta = new Vector2(hotspotSize, hotspotSize);

            Image hotspotImage = hotspotGO.AddComponent<Image>();
            hotspotImage.color = new Color(0f, 0f, 0f, 0f);

            Button button = hotspotGO.AddComponent<Button>();
            button.targetGraphic = hotspotImage;
            button.transition = Selectable.Transition.None;
            Navigation navigation = button.navigation;
            navigation.mode = Navigation.Mode.None;
            button.navigation = navigation;
            button.onClick.AddListener(OnHotspotTapped);

            // Confirmation text right of/below the hotspot - no raycasts.
            GameObject textGO = new GameObject("Feedback", typeof(RectTransform));
            textGO.transform.SetParent(hotspotRect, false);
            feedbackText = textGO.AddComponent<Text>();
            feedbackText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            feedbackText.fontSize = 30;
            feedbackText.fontStyle = FontStyle.Bold;
            feedbackText.alignment = TextAnchor.UpperLeft;
            feedbackText.horizontalOverflow = HorizontalWrapMode.Overflow;
            feedbackText.raycastTarget = false;
            Shadow shadow = textGO.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            shadow.effectDistance = new Vector2(2f, -2f);

            RectTransform textRect = (RectTransform)textGO.transform;
            textRect.anchorMin = textRect.anchorMax = textRect.pivot = new Vector2(0f, 0f);
            textRect.anchoredPosition = new Vector2(GameViewLayout.EdgeMargin, -40f);
            textRect.sizeDelta = new Vector2(600f, 40f);
            textGO.SetActive(false);
        }
    }
}
