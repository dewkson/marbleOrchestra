using MarbleOrchestra.Localization;
using UnityEngine;
using UnityEngine.UI;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Prototype star display of the terrain puzzle (first step of 0083):
    /// three stars centered at the top, only in the 3D play view (hidden
    /// while planning) - in the status field's place, which is hidden
    /// meanwhile; the SubLevel progress tiles stay below them (see
    /// GameViewLayout.PuzzleStarsTopY) - for the SubLevel in focus - Path (Star 1), Music (Star 2), Landscape (Star 3) - straight
    /// from PathGrid.GetPuzzleRating, so they update with every swap. A star
    /// that is earned lights up with a short pop.
    /// PathGrid creates this automatically for terrain-puzzle levels
    /// (EnsureFor) on its own GameObject - the planning grid's GameObject is
    /// deactivated in the 3D view, which would hide the stars with it.
    /// Builds its own Canvas, no scene setup needed.
    /// </summary>
    public class TerrainStarsUI : MonoBehaviour
    {
        [SerializeField] private float starSize = 64f;
        [SerializeField] private int labelFontSize = 28;
        [SerializeField] private Color earnedColor = new Color(1f, 0.82f, 0.2f);
        [SerializeField] private Color missingColor = new Color(1f, 1f, 1f, 0.22f);
        [SerializeField, Min(0.01f)] private float popDuration = 0.35f;

        private static readonly LocKey[] Labels = { LocKey.StarPath, LocKey.StarMusic, LocKey.StarLandscape };
        private static Sprite starSprite;

        private PathGrid grid;
        private MarbleController marbleController;
        private CanvasScaler canvasScaler;
        private RectTransform panel;
        private readonly Image[] stars = new Image[3];
        private readonly Text[] labels = new Text[3];
        private readonly bool[] earned = new bool[3];
        private readonly float[] popTime = { -1f, -1f, -1f };

        private float LabelHeight => labelFontSize + 8f;

        private static float Padding => GameViewLayout.ControlsPanelPadding;

        /// Height of the whole panel: stars + labels + padding.
        private float RowHeight => starSize + LabelHeight + 4f + 2f * Padding;

        /// The star display for `pathGrid`, created on its own root
        /// GameObject if there is none yet.
        public static TerrainStarsUI EnsureFor(PathGrid pathGrid)
        {
            TerrainStarsUI ui = FindAnyObjectByType<TerrainStarsUI>();
            if (ui == null) ui = new GameObject("TerrainStarsUI").AddComponent<TerrainStarsUI>();
            ui.grid = pathGrid;
            GameViewLayout.PuzzleStarsHeight = pathGrid.IsTerrainPuzzle ? ui.RowHeight : 0f;
            return ui;
        }

        private void Awake()
        {
            grid = FindAnyObjectByType<PathGrid>();
            marbleController = FindAnyObjectByType<MarbleController>();
            BuildCanvas();
            GameViewLayout.PuzzleStarsShownQuery = IsShown;
        }

        private void OnDestroy()
        {
            GameViewLayout.PuzzleStarsHeight = 0f;
            if (GameViewLayout.PuzzleStarsShownQuery == (System.Func<bool>)IsShown) GameViewLayout.PuzzleStarsShownQuery = null;
        }

        /// Only in the 3D play view, never while planning.
        private bool IsShown() => grid != null && grid.IsTerrainPuzzle && marbleController != null && marbleController.IsPlaying;

        private void Update()
        {
            GameViewLayout.PuzzleStarsHeight = grid != null && grid.IsTerrainPuzzle ? RowHeight : 0f;
            bool shown = IsShown();
            if (panel.gameObject.activeSelf != shown) panel.gameObject.SetActive(shown);
            if (!shown) return;

            GameViewLayout.ApplyTo(canvasScaler);
            panel.anchoredPosition = new Vector2(0f, -GameViewLayout.PuzzleStarsTopY);

            int area = grid.SubLevelCount == 0 ? 0 : marbleController != null ? marbleController.ViewedSubLevelIndex : grid.ActiveSubLevelIndex;
            PuzzleRating rating = grid.GetPuzzleRating(area);
            bool[] now = { rating.Playable, rating.MusicCorrect, rating.PerfectLandscape };

            for (int i = 0; i < 3; i++)
            {
                if (now[i] && !earned[i]) popTime[i] = Time.time;
                earned[i] = now[i];
                stars[i].color = now[i] ? earnedColor : missingColor;
                labels[i].text = Loc.Get(Labels[i]);

                float t = popTime[i] < 0f ? 1f : (Time.time - popTime[i]) / popDuration;
                float scale = t < 1f ? 1f + Mathf.Sin(t * Mathf.PI) * 0.45f : 1f;
                stars[i].rectTransform.localScale = Vector3.one * scale;
            }
        }

        private void BuildCanvas()
        {
            GameObject canvasGO = new GameObject("TerrainStarsCanvas");
            canvasGO.transform.SetParent(transform, false);
            Canvas canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5;
            canvasScaler = canvasGO.AddComponent<CanvasScaler>();
            canvasScaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            GameViewLayout.ApplyTo(canvasScaler);

            // Top-center panel - same rounded dark background as the player
            // controls (PlaybackHintUI): stars, labels below them.
            panel = CreateRect("TerrainStars", canvasGO.transform);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 1f);
            float cell = Mathf.Max(starSize * 1.7f, labelFontSize * 6f);
            float pad = Padding;
            panel.sizeDelta = new Vector2(cell * 3f + 2f * pad, RowHeight);

            Image background = panel.gameObject.AddComponent<Image>();
            background.sprite = UISprites.RoundedRect;
            background.type = Image.Type.Sliced;
            background.color = GameViewLayout.ControlsPanelFill;
            background.raycastTarget = false;
            float radius = Mathf.Min(GameViewLayout.ControlsPanelCornerRadius, panel.sizeDelta.x / 2f, panel.sizeDelta.y / 2f);
            background.pixelsPerUnitMultiplier = UISprites.RoundedRectRadiusPixels / radius;

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            for (int i = 0; i < 3; i++)
            {
                RectTransform starRect = CreateRect($"Star_{i}", panel);
                starRect.anchorMin = starRect.anchorMax = new Vector2(0f, 1f);
                starRect.pivot = new Vector2(0.5f, 0.5f);
                starRect.sizeDelta = new Vector2(starSize, starSize);
                starRect.anchoredPosition = new Vector2(pad + cell * (i + 0.5f), -pad - starSize * 0.5f);
                stars[i] = starRect.gameObject.AddComponent<Image>();
                stars[i].sprite = GetStarSprite();
                stars[i].raycastTarget = false;

                RectTransform labelRect = CreateRect($"Label_{i}", panel);
                labelRect.anchorMin = labelRect.anchorMax = new Vector2(0f, 1f);
                labelRect.pivot = new Vector2(0.5f, 1f);
                labelRect.sizeDelta = new Vector2(cell, LabelHeight);
                labelRect.anchoredPosition = new Vector2(pad + cell * (i + 0.5f), -pad - starSize - 4f);
                labels[i] = labelRect.gameObject.AddComponent<Text>();
                labels[i].font = font;
                labels[i].fontSize = labelFontSize;
                labels[i].alignment = TextAnchor.UpperCenter;
                labels[i].color = new Color(1f, 1f, 1f, 0.9f);
                labels[i].text = Loc.Get(Labels[i]);
                labels[i].raycastTarget = false;
                Outline outline = labelRect.gameObject.AddComponent<Outline>();
                outline.effectColor = new Color(0f, 0f, 0f, 0.6f);
            }
        }

        private static RectTransform CreateRect(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// A white five-pointed star, generated once.
        private static Sprite GetStarSprite()
        {
            if (starSprite != null) return starSprite;

            const int size = 64;
            Vector2[] polygon = new Vector2[10];
            for (int i = 0; i < 10; i++)
            {
                float angle = Mathf.PI * 0.5f + i * Mathf.PI / 5f;
                float radius = i % 2 == 0 ? 0.48f : 0.2f;
                polygon[i] = new Vector2(0.5f + Mathf.Cos(angle) * radius, 0.5f + Mathf.Sin(angle) * radius);
            }

            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "TerrainStar", wrapMode = TextureWrapMode.Clamp };
            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // 4x supersampling for soft edges.
                    int inside = 0;
                    for (int s = 0; s < 4; s++)
                    {
                        Vector2 p = new Vector2((x + 0.25f + (s % 2) * 0.5f) / size, (y + 0.25f + (s / 2) * 0.5f) / size);
                        if (Contains(polygon, p)) inside++;
                    }
                    pixels[y * size + x] = new Color(1f, 1f, 1f, inside / 4f);
                }
            }
            texture.SetPixels(pixels);
            texture.Apply();
            starSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
            return starSprite;
        }

        private static bool Contains(Vector2[] polygon, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
            {
                if ((polygon[i].y > p.y) != (polygon[j].y > p.y) &&
                    p.x < (polygon[j].x - polygon[i].x) * (p.y - polygon[i].y) / (polygon[j].y - polygon[i].y) + polygon[i].x)
                    inside = !inside;
            }
            return inside;
        }
    }
}
