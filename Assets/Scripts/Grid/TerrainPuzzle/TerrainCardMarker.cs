using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Terrain information on a 2D planning card (ticket 0084): the block's
    /// terrain top view (TerrainCardImage - height colors and contour
    /// lines, faint, the groove left visible), and on top one chevron per drop step, pointing downhill from the block's
    /// highest opening to its lowest. A marble can't roll uphill, so this is
    /// what tells the player which way a sloped block works. Turns red
    /// while the current arrangement makes the marble roll it uphill (or
    /// below the floor) - see PathGrid.Revalidate.
    /// Lives on the PathPipe's GameObject, so it travels with the card,
    /// hides with its SubLevel and is lifted by PipeVisual.SetDragElevated
    /// like every other child; only its sorting order is boosted here.
    /// Flat blocks show no chevrons.
    /// </summary>
    public class TerrainCardMarker : MonoBehaviour
    {
        private const int SortingOrder = 4;      // above the pipe arms/hub (2/3), below the role label (5)
        private const int ImageSortingOrder = -2; // below the card frame (-1), so the frame stays crisp on top
        public const float ImageLift = 0.005f;    // just above the card face, below the chevrons
        private const int DragSortingBoost = 100; // same as PipeVisual's default
        private const float ChevronSize = 0.2f;   // in card units (a card spans -0.5..0.5)
        private const float ChevronSpacing = 0.14f;

        private static Sprite chevronSprite;
        private static readonly Color NormalColor = new Color(1f, 1f, 1f, 0.95f);
        private static readonly Color ProblemColor = new Color(1f, 0.25f, 0.2f, 1f);

        private SpriteRenderer[] chevrons = new SpriteRenderer[0];
        private TerrainCardImageView image;
        private bool dragElevated;

        /// The terrain top view, if the card shows one.
        public SpriteRenderer Image => image != null ? image.Renderer : null;

        public void Init(TerrainBlockData block)
        {
            foreach (SpriteRenderer chevron in chevrons) if (chevron != null) Destroy(chevron.gameObject);
            chevrons = new SpriteRenderer[0];
            if (image != null) Destroy(image.gameObject);
            image = null;
            if (block == null) return;

            image = TerrainCardImageView.Create(transform, "TerrainImage", TerrainCardImage.FromBlock(block),
                new Vector3(0f, 0f, -PipeVisual.OverlayLift - ImageLift), ImageSortingOrder + (dragElevated ? DragSortingBoost : 0)); // grid-local -Z points towards the camera

            if (!TryGetDownhill(block, out Vector2 downhill, out int steps)) return;

            float angle = Mathf.Atan2(downhill.y, downhill.x) * Mathf.Rad2Deg;
            chevrons = new SpriteRenderer[steps];
            for (int i = 0; i < steps; i++)
            {
                GameObject go = new GameObject($"DropChevron_{i}");
                go.transform.SetParent(transform, false);
                float along = (i - (steps - 1) * 0.5f) * ChevronSpacing;
                Vector2 position = downhill * along;
                go.transform.localPosition = new Vector3(position.x, position.y, -PipeVisual.OverlayLift - 0.01f); // grid-local -Z points towards the camera
                go.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
                go.transform.localScale = Vector3.one * ChevronSize;

                SpriteRenderer renderer = go.AddComponent<SpriteRenderer>();
                renderer.sprite = GetChevronSprite();
                renderer.sortingOrder = SortingOrder + (dragElevated ? DragSortingBoost : 0);
                renderer.color = NormalColor;
                chevrons[i] = renderer;
            }
        }

        public void SetProblem(bool problem)
        {
            foreach (SpriteRenderer chevron in chevrons) chevron.color = problem ? ProblemColor : NormalColor;
        }

        public void SetDragElevated(bool elevated)
        {
            if (dragElevated == elevated) return;
            dragElevated = elevated;
            int boost = elevated ? DragSortingBoost : -DragSortingBoost;
            foreach (SpriteRenderer chevron in chevrons) chevron.sortingOrder += boost;
            if (Image != null) Image.sortingOrder += boost;
        }

        /// Downhill direction (card-local, grid Up = +y) from the highest to
        /// the lowest opening, and the drop between them in whole steps of
        /// the block's own drop. False for a flat block.
        public static bool TryGetDownhill(TerrainBlockData block, out Vector2 direction, out int steps)
        {
            direction = Vector2.zero;
            steps = block.DropSteps;
            Direction high = Direction.None, low = Direction.None;
            float highest = float.NegativeInfinity, lowest = float.PositiveInfinity;
            foreach (Direction side in DirectionExtensions.All)
            {
                float height = block.TrackSideHeight(side);
                if (float.IsNaN(height)) continue;
                if (height > highest) { highest = height; high = side; }
                if (height < lowest) { lowest = height; low = side; }
            }

            if (high == Direction.None || low == high || highest - lowest <= TerrainCompatibilityValidator.HeightTolerance) return false;
            if (steps <= 0) steps = 1;

            Vector2 from = (Vector2)high.ToGridOffset();
            Vector2 to = (Vector2)low.ToGridOffset();
            direction = (to - from).normalized;
            return true;
        }

        /// A white chevron pointing +x, generated once.
        private static Sprite GetChevronSprite()
        {
            if (chevronSprite != null) return chevronSprite;

            const int size = 32;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "DropChevron", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // A ">" made of two thick strokes meeting at the right.
                    float u = (x + 0.5f) / size, v = (y + 0.5f) / size - 0.5f;
                    float stroke = Mathf.Abs(u - (0.75f - Mathf.Abs(v) * 0.9f));
                    float alpha = Mathf.Clamp01((0.13f - stroke) * size * 0.5f) * (Mathf.Abs(v) < 0.45f ? 1f : 0f);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            texture.SetPixels(pixels);
            texture.Apply();
            chevronSprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
            return chevronSprite;
        }
    }
}
