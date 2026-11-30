using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Secondary overlay UI (see GameViewLayout). There is no guided/free
    /// camera toggle button (anymore, see 0044): a click/drag/zoom on the 3D
    /// view enters free camera (CameraModeTransition), and the track-switch
    /// buttons lead back to the guided camera.
    /// - Track switching (previous/next track, auto-cycle) in the
    ///   bottom-right corner while playing with more than one track in the
    ///   active SubLevel (see 0057).
    /// - The name of the SubLevel in focus, centered below the status field
    ///   at the top (see PlaybackHintUI).
    /// SubLevel switching lives in PlaybackHintUI's player controls.
    /// Builds its own Canvas/Buttons at runtime - no scene/prefab setup
    /// needed. A clickable uGUI Button needs an EventSystem with an input
    /// module; since this project is New Input System only, this also
    /// creates a minimal EventSystem + InputSystemUIInputModule if the scene
    /// doesn't already have one.
    /// cameraModeTransition and marbleController are wired in the
    /// Inspector or auto-found at Awake.
    /// </summary>
    public class FreeCameraReturnButtonUI : MonoBehaviour
    {
        [SerializeField] private CameraModeTransition cameraModeTransition;
        [SerializeField] private MarbleController marbleController;
        [SerializeField] private int levelTitleFontSize = 44;

        private const float M = GameViewLayout.EdgeMargin;
        private const float TrackButtonHeight = 52f;
        private const float TrackPanelWidth = 240f;
        private const float TrackButtonGap = 10f;
        private const float TrackIconSize = 38f;

        private CanvasScaler canvasScaler;
        private GameObject trackPanelGO;
        private RectTransform trackPanelRect;
        private Text autoCycleText;

        private PathGrid grid;

        // Name of the level/SubLevel on screen (see UpdateLevelTitle).
        private RectTransform levelTitleRect;
        private Text levelTitleText;

        private void Awake()
        {
            if (cameraModeTransition == null) cameraModeTransition = FindAnyObjectByType<CameraModeTransition>();
            if (marbleController == null) marbleController = FindAnyObjectByType<MarbleController>();
            grid = FindAnyObjectByType<PathGrid>(FindObjectsInactive.Include); // inactive while playing (see MarbleController.PlayRoutine)

            EnsureEventSystem();
            BuildUI();
        }

        private void Update()
        {
            GameViewLayout.ApplyTo(canvasScaler);
            trackPanelRect.anchoredPosition = new Vector2(-M, GameViewLayout.ControlsBottomMargin);

            bool tracksVisible = IsTrackPanelVisible(cameraModeTransition, marbleController);
            if (trackPanelGO.activeSelf != tracksVisible) trackPanelGO.SetActive(tracksVisible);
            if (tracksVisible) autoCycleText.text = AutoLabel(cameraModeTransition.AutoCycleTracks);

            UpdateLevelTitle();
        }

        /// Track switching (see 0057) while playing with more than one
        /// track - also in free camera: a click on a track button is the way
        /// back to the guided camera (CameraModeTransition.SwitchTrack).
        public static bool IsTrackPanelVisible(CameraModeTransition cameraModeTransition, MarbleController marbleController) =>
            cameraModeTransition != null && marbleController != null
            && marbleController.IsPlaying && cameraModeTransition.TrackCount > 1;

        /// Name of the SubLevel in focus (the edited one, while playing the
        /// one the camera follows) as named in the level editor, as plain
        /// text centered below the status field.
        private void UpdateLevelTitle()
        {
            string title = grid != null && marbleController != null ? grid.GetSubLevelName(marbleController.ViewedSubLevelIndex) : string.Empty;
            bool show = !string.IsNullOrEmpty(title);
            if (levelTitleRect.gameObject.activeSelf != show) levelTitleRect.gameObject.SetActive(show);
            if (!show) return;

            if (levelTitleText.text != title) levelTitleText.text = title;
            if (levelTitleText.fontSize != levelTitleFontSize) levelTitleText.fontSize = levelTitleFontSize;

            float top = GameViewLayout.StatusTopMargin + GameViewLayout.StatusHeight + GameViewLayout.LevelTitleGap;
            levelTitleRect.anchoredPosition = new Vector2(0f, -top);
            levelTitleRect.sizeDelta = new Vector2(levelTitleText.preferredWidth + 2f * M, GameViewLayout.LevelTitleHeight);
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
            GameObject canvasGO = new GameObject("FreeCameraReturnCanvas");
            canvasGO.transform.SetParent(transform, false);

            Canvas canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            canvasScaler = canvasGO.AddComponent<CanvasScaler>();
            canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            GameViewLayout.ApplyTo(canvasScaler);

            canvasGO.AddComponent<GraphicRaycaster>();

            // Track switching (see 0057), bottom-right corner: prev/next
            // track side by side, the auto-cycle toggle below them.
            trackPanelGO = new GameObject("TrackSwitchPanel", typeof(RectTransform));
            trackPanelGO.transform.SetParent(canvasGO.transform, false);
            trackPanelRect = (RectTransform)trackPanelGO.transform;
            trackPanelRect.anchorMin = trackPanelRect.anchorMax = trackPanelRect.pivot = new Vector2(1f, 0f);
            trackPanelRect.sizeDelta = new Vector2(TrackPanelWidth, 2f * TrackButtonHeight + TrackButtonGap);

            float halfWidth = (TrackPanelWidth - TrackButtonGap) / 2f;
            Vector2 topRow = new Vector2(0f, TrackButtonHeight + TrackButtonGap);
            GameObject prevTrackGO = CreateButton(trackPanelRect, "PrevTrackButton", "", topRow + new Vector2(-halfWidth - TrackButtonGap, 0f), new Vector2(halfWidth, TrackButtonHeight), () => cameraModeTransition?.PreviousTrack(), out Text prevTrackText);
            prevTrackText.gameObject.SetActive(false);
            AddIcon(prevTrackGO.transform, UISprites.Skip(false), TrackIconSize);
            GameObject nextTrackGO = CreateButton(trackPanelRect, "NextTrackButton", "", topRow, new Vector2(halfWidth, TrackButtonHeight), () => cameraModeTransition?.NextTrack(), out Text nextTrackText);
            nextTrackText.gameObject.SetActive(false);
            AddIcon(nextTrackGO.transform, UISprites.Skip(true), TrackIconSize);
            CreateButton(trackPanelRect, "AutoCycleButton", AutoLabel(false), Vector2.zero, new Vector2(TrackPanelWidth, TrackButtonHeight), () => cameraModeTransition?.ToggleAutoCycleTracks(), out autoCycleText);
            trackPanelGO.SetActive(false);

            // SubLevel name as plain text below the status field.
            GameObject titleGO = new GameObject("LevelTitle", typeof(RectTransform));
            titleGO.transform.SetParent(canvasGO.transform, false);
            levelTitleRect = (RectTransform)titleGO.transform;
            levelTitleRect.anchorMin = levelTitleRect.anchorMax = levelTitleRect.pivot = new Vector2(0.5f, 1f);

            GameObject titleLabelGO = new GameObject("Label", typeof(RectTransform));
            titleLabelGO.transform.SetParent(titleGO.transform, false);
            levelTitleText = titleLabelGO.AddComponent<Text>();
            levelTitleText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            levelTitleText.fontSize = levelTitleFontSize;
            levelTitleText.alignment = TextAnchor.MiddleCenter;
            levelTitleText.color = Color.white;
            levelTitleText.raycastTarget = false;
            levelTitleText.horizontalOverflow = HorizontalWrapMode.Overflow;
            Shadow titleShadow = titleLabelGO.AddComponent<Shadow>(); // keeps it readable over the level without a background
            titleShadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            titleShadow.effectDistance = new Vector2(2f, -2f);
            RectTransform titleLabelRect = (RectTransform)titleLabelGO.transform;
            titleLabelRect.anchorMin = Vector2.zero;
            titleLabelRect.anchorMax = Vector2.one;
            titleLabelRect.offsetMin = titleLabelRect.offsetMax = Vector2.zero;
            titleGO.SetActive(false);
        }

        private static string AutoLabel(bool on) => on ? "Auto-Wechsel: an" : "Auto-Wechsel: aus";

        /// Button anchored by its bottom-right corner at the given position
        /// inside the parent's bottom-right corner.
        private static GameObject CreateButton(Transform parent, string name, string text, Vector2 anchoredPosition, Vector2 size, UnityEngine.Events.UnityAction onClick, out Text labelText)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);

            Image image = go.AddComponent<Image>();
            GameViewLayout.StyleAsButton(image);

            RectTransform rect = go.GetComponent<RectTransform>();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(1f, 0f);
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;

            Button button = go.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(onClick);

            GameObject labelGO = new GameObject("Label");
            labelGO.transform.SetParent(go.transform, false);

            labelText = labelGO.AddComponent<Text>();
            labelText.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            labelText.fontSize = 22;
            labelText.alignment = TextAnchor.MiddleCenter;
            labelText.color = Color.white;
            labelText.text = text;
            labelText.raycastTarget = false;

            RectTransform labelRect = labelGO.GetComponent<RectTransform>();
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = Vector2.zero;
            labelRect.offsetMax = Vector2.zero;

            return go;
        }

        /// Centered white icon inside a button (no raycast, the button takes the click).
        private static void AddIcon(Transform button, Sprite sprite, float size)
        {
            GameObject go = new GameObject("Icon", typeof(RectTransform));
            go.transform.SetParent(button, false);
            Image image = go.AddComponent<Image>();
            image.sprite = sprite;
            image.color = Color.white;
            image.raycastTarget = false;
            image.preserveAspect = true;

            RectTransform rect = (RectTransform)go.transform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(size, size);
        }
    }
}
