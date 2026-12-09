using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// SubLevel progress bar (see 0073): one square tile per SubLevel of the
    /// current level - a dark background with a frame, the SubLevel's icon
    /// (SubLevelDefinition.Icon, set in the Level Grid Editor) on top.
    /// Placement: centered at the top, below the status field
    /// (GameViewLayout.ProgressTopY); while shown, the reserved top band
    /// grows by the row (GameViewLayout.SubLevelProgressVisible), so
    /// CameraFitter keeps the grid clear of it. While the status field is
    /// hidden (play mode without a hint), the row glides up into its place
    /// (GameViewLayout.ProgressTopYCurrent). Too many tiles for the
    /// screen width shrink the whole row.
    /// Each tile is a button: a click jumps straight to that SubLevel, as
    /// far as it's unlocked (MarbleController.CanJumpToSubLevel /
    /// PressSubLevelTile - same handling as Zurück/Weiter).
    /// - Unsolved: grayscale, semi-transparent icon, faint frame.
    /// - Solved (valid Start-to-Goal track, MarbleController.
    ///   GetValidSubLevelIndices - same source as the winning check in
    ///   0070): full-color icon, green frame, short pop-in.
    /// - In focus (the edited SubLevel while planning, the followed one
    ///   while playing): thick highlight frame - not in free camera
    ///   (CameraModeTransition.IsFreeCamera), where no SubLevel is in focus;
    ///   the solved state stays visible there.
    /// SubLevels without an icon get a plain disc as placeholder; a level
    /// without any SubLevel icon shows no bar at all.
    /// Builds its own Canvas at runtime; PlaybackHintUI adds this component
    /// automatically - no scene setup needed.
    /// </summary>
    public class SubLevelProgressUI : MonoBehaviour
    {
        [SerializeField] private MarbleController marbleController;
        [SerializeField] private CameraModeTransition cameraModeTransition;

        [Header("Kacheln")]
        [Tooltip("Icon size as a fraction of the tile.")]
        [SerializeField, Range(0.3f, 1f)] private float iconFraction = 0.72f;
        [SerializeField] private Color tileFill = new Color(0.1f, 0.1f, 0.12f, 0.85f);
        [Tooltip("Alpha of the grayscale icon of a not yet solved SubLevel.")]
        [SerializeField, Range(0f, 1f)] private float unsolvedAlpha = 0.45f;

        [Header("Rahmen")]
        [SerializeField] private Color unsolvedFrame = new Color(1f, 1f, 1f, 0.3f);
        [SerializeField] private Color solvedFrame = new Color(0.35f, 0.9f, 0.45f, 0.9f);
        [SerializeField] private Color focusFrame = new Color(1f, 0.85f, 0.3f, 1f);
        [SerializeField, Min(0f)] private float frameThickness = 2f;
        [SerializeField, Min(0f)] private float focusFrameThickness = 5f;

        [Tooltip("Duration of the pop-in when a SubLevel gets solved, in seconds.")]
        [SerializeField, Min(0.01f)] private float popDuration = 0.4f;
        [Tooltip("How quickly the row glides up/down when the status field above it hides/shows.")]
        [SerializeField, Min(0.1f)] private float glideSpeed = 10f;

        private static readonly Color PlaceholderSolved = new Color(0.35f, 0.9f, 0.45f);
        private static readonly Color PlaceholderUnsolved = new Color(0.8f, 0.8f, 0.8f);
        private static readonly Dictionary<Sprite, Sprite> GrayscaleCache = new Dictionary<Sprite, Sprite>();

        private PathGrid grid;
        private CanvasScaler canvasScaler;
        private RectTransform rowRect;
        private float rowTopY = float.NaN; // smoothed - see UpdatePlacement

        private LevelData builtLevel;
        private int builtCount = -1;
        private readonly List<Entry> entries = new List<Entry>();

        private class Entry
        {
            public RectTransform Rect;
            public RectTransform FillRect;
            public Image Frame;
            public Image Fill;
            public Image Icon;
            public RectTransform IconRect;
            public Button Button;
            public Sprite Color;  // null = placeholder disc
            public Sprite Gray;
            public bool Solved;
            public float PopElapsed = float.MaxValue;
        }

        private void Awake()
        {
            if (marbleController == null) marbleController = FindAnyObjectByType<MarbleController>();
            if (cameraModeTransition == null) cameraModeTransition = FindAnyObjectByType<CameraModeTransition>();
            grid = FindAnyObjectByType<PathGrid>(FindObjectsInactive.Include); // inactive while playing (see MarbleController.PlayRoutine)
            BuildCanvas();
            RebuildIfNeeded();
            UpdatePlacement(); // sets GameViewLayout.SubLevelProgressVisible before CameraFitter's first fit
        }

        private void OnDestroy()
        {
            GameViewLayout.SubLevelProgressVisible = false;
        }

        private void Update()
        {
            GameViewLayout.ApplyTo(canvasScaler);
            RebuildIfNeeded();
            UpdatePlacement();
            if (entries.Count == 0 || marbleController == null) return;

            List<int> solved = marbleController.GetValidSubLevelIndices();
            // IsFreeCamera may stay set after leaving play mode - only counts while playing.
            bool freeCamera = marbleController.IsPlaying && cameraModeTransition != null && cameraModeTransition.IsFreeCamera;
            int focused = freeCamera ? -1 : marbleController.ViewedSubLevelIndex;
            float dt = Time.unscaledDeltaTime;

            for (int i = 0; i < entries.Count; i++)
            {
                Entry entry = entries[i];
                bool isSolved = solved.Contains(i);
                if (isSolved != entry.Solved)
                {
                    entry.Solved = isSolved;
                    ApplyIconLook(entry);
                    entry.PopElapsed = isSolved ? 0f : float.MaxValue;
                }

                bool isFocused = i == focused;
                entry.Frame.color = isFocused ? focusFrame : isSolved ? solvedFrame : unsolvedFrame;
                float thickness = isFocused ? focusFrameThickness : frameThickness;
                entry.FillRect.offsetMin = new Vector2(thickness, thickness);
                entry.FillRect.offsetMax = new Vector2(-thickness, -thickness);
                entry.Button.interactable = marbleController.CanJumpToSubLevel(i);

                float pop = 1f;
                if (entry.PopElapsed < popDuration)
                {
                    entry.PopElapsed += dt;
                    // Overshooting pop-in (ease-out-back) from 0.6: 0.6 -> ~1.1 -> 1.
                    float u = Mathf.Clamp01(entry.PopElapsed / popDuration) - 1f;
                    const float c1 = 1.70158f;
                    pop = 0.6f + 0.4f * (1f + (c1 + 1f) * u * u * u + c1 * u * u);
                }
                entry.Rect.localScale = Vector3.one * pop;
            }
        }

        /// Centered at the top below the status field; shrunk if wider
        /// than the screen.
        private void UpdatePlacement()
        {
            bool show = entries.Count > 0;
            if (rowRect.gameObject.activeSelf != show) rowRect.gameObject.SetActive(show);
            GameViewLayout.SubLevelProgressVisible = show;
            GameViewLayout.ProgressTileCount = entries.Count;
            if (!show) return;

            // Tile size/spacing depend on the layout mode (Mobile: spread
            // over the screen width), so the tiles are laid out every frame.
            float size = GameViewLayout.ProgressTileSize;
            float step = size + GameViewLayout.ProgressTileSpacing;
            for (int i = 0; i < entries.Count; i++)
            {
                Entry entry = entries[i];
                entry.Rect.anchoredPosition = new Vector2(size / 2f + i * step, 0f);
                entry.Rect.sizeDelta = new Vector2(size, size);
                entry.IconRect.sizeDelta = Vector2.one * size * (entry.Color != null ? iconFraction : iconFraction * 0.5f);
            }

            float rowWidth = entries.Count * size + (entries.Count - 1) * GameViewLayout.ProgressTileSpacing;
            float maxWidth = GameViewLayout.ReferenceWidth - 2f * GameViewLayout.EdgeMargin;
            float scale = rowWidth > maxWidth ? maxWidth / rowWidth : 1f;

            // Glide (instead of jump) when the status field appears/vanishes.
            float target = GameViewLayout.ProgressTopYCurrent;
            rowTopY = float.IsNaN(rowTopY) ? target : Mathf.Lerp(rowTopY, target, 1f - Mathf.Exp(-glideSpeed * Time.unscaledDeltaTime));
            rowRect.anchoredPosition = new Vector2(0f, -rowTopY);
            rowRect.sizeDelta = new Vector2(rowWidth, size);
            rowRect.localScale = Vector3.one * scale;
        }

        /// (Re)builds the tiles whenever the level or its SubLevel count
        /// changes.
        private void RebuildIfNeeded()
        {
            LevelData level = grid != null ? grid.Level : null;
            int count = level != null ? level.SubLevels.Count : 0;
            if (level == builtLevel && count == builtCount) return;

            builtLevel = level;
            builtCount = count;
            foreach (Entry entry in entries) Destroy(entry.Rect.gameObject);
            entries.Clear();

            bool anyIcon = false;
            for (int i = 0; i < count; i++) anyIcon |= level.SubLevels[i].Icon != null;
            if (!anyIcon) return;
            GameViewLayout.ProgressTileCount = count;

            float size = GameViewLayout.ProgressTileSize;
            float step = size + GameViewLayout.ProgressTileSpacing;
            for (int i = 0; i < count; i++)
            {
                Sprite icon = level.SubLevels[i].Icon;

                RectTransform rect = CreateRect($"SubLevelTile_{i}", rowRect);
                rect.anchorMin = rect.anchorMax = new Vector2(0f, 0.5f);
                rect.pivot = new Vector2(0.5f, 0.5f);
                rect.anchoredPosition = new Vector2(size / 2f + i * step, 0f);
                rect.sizeDelta = new Vector2(size, size);

                // Frame = full tile (and the button's click area), fill
                // inset by the frame thickness on top.
                Image frame = rect.gameObject.AddComponent<Image>();

                RectTransform fillRect = CreateRect("Fill", rect);
                fillRect.anchorMin = Vector2.zero;
                fillRect.anchorMax = Vector2.one;
                Image fill = fillRect.gameObject.AddComponent<Image>();
                fill.color = tileFill;
                fill.raycastTarget = false;

                RectTransform iconRect = CreateRect("Icon", rect);
                iconRect.anchorMin = iconRect.anchorMax = iconRect.pivot = new Vector2(0.5f, 0.5f);
                iconRect.sizeDelta = Vector2.one * size * (icon != null ? iconFraction : iconFraction * 0.5f);
                Image iconImage = iconRect.gameObject.AddComponent<Image>();
                iconImage.preserveAspect = true;
                iconImage.raycastTarget = false;

                // Hover/press brighten the fill; a locked tile simply isn't
                // interactable (no extra dimming - the icon look already
                // tells solved from unsolved).
                Button button = rect.gameObject.AddComponent<Button>();
                button.targetGraphic = fill;
                ColorBlock colors = button.colors;
                colors.highlightedColor = new Color(2.2f, 2.2f, 2.2f, 1f);
                colors.pressedColor = new Color(3f, 3f, 3f, 1f);
                colors.selectedColor = Color.white;
                colors.disabledColor = Color.white;
                button.colors = colors;
                Navigation navigation = button.navigation;
                navigation.mode = Navigation.Mode.None; // no lingering "selected" state after a click
                button.navigation = navigation;
                int index = i;
                button.onClick.AddListener(() => marbleController?.PressSubLevelTile(index));

                Entry entry = new Entry
                {
                    Rect = rect,
                    FillRect = fillRect,
                    Frame = frame,
                    Fill = fill,
                    Icon = iconImage,
                    IconRect = iconRect,
                    Button = button,
                    Color = icon,
                    Gray = icon != null ? GetGrayscale(icon) : null,
                };
                ApplyIconLook(entry);
                entries.Add(entry);
            }
        }

        private void ApplyIconLook(Entry entry)
        {
            Image image = entry.Icon;
            if (entry.Color == null)
            {
                image.sprite = UISprites.Disc;
                Color c = entry.Solved ? PlaceholderSolved : PlaceholderUnsolved;
                c.a = entry.Solved ? 1f : unsolvedAlpha;
                image.color = c;
                return;
            }

            if (entry.Solved)
            {
                image.sprite = entry.Color;
                image.color = Color.white;
            }
            else if (entry.Gray != null)
            {
                image.sprite = entry.Gray;
                image.color = new Color(1f, 1f, 1f, unsolvedAlpha);
            }
            else
            {
                // No grayscale copy possible (see GetGrayscale): darken instead.
                image.sprite = entry.Color;
                image.color = new Color(0.45f, 0.45f, 0.45f, unsolvedAlpha);
            }
        }

        /// Grayscale copy of a sprite, built once and cached. Imported
        /// textures usually aren't CPU-readable, so the texture goes through
        /// a RenderTexture (Graphics.Blit + ReadPixels) instead of GetPixels -
        /// no import settings or custom shader needed. Returns null if the
        /// sprite can't be copied (e.g. tightly packed into an atlas).
        private static Sprite GetGrayscale(Sprite source)
        {
            if (GrayscaleCache.TryGetValue(source, out Sprite cached)) return cached;

            Sprite result = null;
            try
            {
                if (source.packed && source.packingMode == SpritePackingMode.Tight) throw new System.InvalidOperationException("tight-packed sprite");

                Texture2D texture = source.texture;
                Rect r = source.textureRect;
                int w = Mathf.Max(1, Mathf.RoundToInt(r.width));
                int h = Mathf.Max(1, Mathf.RoundToInt(r.height));

                RenderTexture rt = RenderTexture.GetTemporary(texture.width, texture.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                RenderTexture previous = RenderTexture.active;
                Graphics.Blit(texture, rt);
                RenderTexture.active = rt;

                Texture2D gray = new Texture2D(w, h, TextureFormat.RGBA32, false, false);
                gray.ReadPixels(new Rect(r.x, r.y, w, h), 0, 0);
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(rt);

                Color32[] pixels = gray.GetPixels32();
                for (int i = 0; i < pixels.Length; i++)
                {
                    Color32 p = pixels[i];
                    byte l = (byte)Mathf.Clamp(Mathf.RoundToInt(0.299f * p.r + 0.587f * p.g + 0.114f * p.b), 0, 255);
                    pixels[i] = new Color32(l, l, l, p.a);
                }
                gray.SetPixels32(pixels);
                gray.wrapMode = TextureWrapMode.Clamp;
                gray.filterMode = texture.filterMode;
                gray.Apply(false, true);

                Vector2 pivot = new Vector2(source.pivot.x / source.rect.width, source.pivot.y / source.rect.height);
                result = Sprite.Create(gray, new Rect(0, 0, w, h), pivot, source.pixelsPerUnit);
                result.name = source.name + "_Gray";
            }
            catch (System.Exception e)
            {
                Debug.LogWarning($"SubLevelProgressUI: no grayscale copy of '{source.name}' ({e.Message}) - using a darkened tint instead.");
                result = null;
            }

            GrayscaleCache[source] = result;
            return result;
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        private void BuildCanvas()
        {
            GameObject canvasGO = new GameObject("SubLevelProgressCanvas");
            canvasGO.transform.SetParent(transform, false);

            Canvas canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            canvasScaler = canvasGO.AddComponent<CanvasScaler>();
            canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            GameViewLayout.ApplyTo(canvasScaler);

            canvasGO.AddComponent<GraphicRaycaster>(); // the tiles are buttons

            // Anchored by its top center at the screen's top center.
            rowRect = CreateRect("SubLevelProgress", canvasGO.transform);
            rowRect.anchorMin = rowRect.anchorMax = rowRect.pivot = new Vector2(0.5f, 1f);
            rowRect.gameObject.SetActive(false);
        }
    }
}
