using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The terrain top view of a 2D planning card (ticket 0084): a small
    /// texture per block - the terrain preview's palette
    /// (TerrainBlockMeshBuilder.SampleColor: height colors, river and lake
    /// blue, mountains), slightly muted, with contour lines every
    /// ContourInterval, drawn at Opacity so the cell color below still
    /// shows faintly. The rail corridor (TerrainFeature.Track) stays
    /// transparent, so the card's groove keeps showing through.
    /// Heights use the palette's convention, reference + relative (see
    /// AuthoredTerrainSlicer), so contour lines of neighbouring cards meet
    /// where the blocks lie in their original arrangement.
    /// Texture x = the block's i (grid +x), texture y = j (grid +y) - the
    /// card's local axes (see TerrainCardMarker).
    /// Where a river of the block passes under the track, its bridge
    /// (TerrainRiverBridge) shows as light parapet strokes across the river.
    /// </summary>
    public static class TerrainCardImage
    {
        public const int Size = 64;              // pixels per card side
        public const float Opacity = 0.7f;        // "schemenhaft": the cell color shines through a little
        public const float ContourInterval = 0.1f; // height between two contour lines (world units)
        private const float ContourWidth = 1.1f;  // in pixels
        private const float ContourDarken = 0.55f; // a line's color = terrain color * this
        private const float Muting = 0.3f;        // share of grey mixed into the palette
        private const float ParapetWidth = 1.6f;  // bridge parapet stroke, in pixels
        private static readonly Color ParapetColor = new Color(0.93f, 0.91f, 0.86f, 1f);
        private static readonly Color ParapetOutline = new Color(0.18f, 0.17f, 0.16f, 1f);

        /// The view of a terrain block - what its card shows wherever it lies.
        public static Texture2D FromBlock(TerrainBlockData block)
        {
            int n = block.Resolution;
            float[] heights = new float[n * n];
            TerrainFeature[] features = new TerrainFeature[n * n];
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    heights[j * n + i] = block.ReferenceHeight + block.GetHeight(i, j);
                    features[j * n + i] = block.GetFeature(i, j);
                }
            }
            return Build(heights, features, n, $"TerrainCard_{block.BlockId}", block.FeatureSnapshot, block.Connections);
        }

        /// The view of one cell of an authored terrain (a 15-Puzzle's free
        /// slot, which has no block): `surface` = the shown terrain
        /// (TerrainAuthoringData.CreateSurfaceView, so rivers count), heights
        /// brought into the blocks' convention by taking the groove radius
        /// off (absolute = reference + relative + grooveRadius).
        public static Texture2D FromTerrain(TerrainAuthoringData surface, Vector2Int cell, float grooveRadius)
        {
            int steps = surface.StepsPerCell;
            int n = steps + 1;
            float[] heights = new float[n * n];
            TerrainFeature[] features = new TerrainFeature[n * n];
            for (int j = 0; j < n; j++)
            {
                for (int i = 0; i < n; i++)
                {
                    int vx = cell.x * steps + i, vy = cell.y * steps + j;
                    heights[j * n + i] = surface.GetHeight(vx, vy) - grooveRadius;
                    features[j * n + i] = surface.WaterAt(surface.SampleIndex(vx, vy)) > TerrainRiverGeometry.WetThreshold
                        ? TerrainFeature.River : TerrainFeature.Ground;
                }
            }
            return Build(heights, features, n, $"TerrainSlot_{cell.x}_{cell.y}");
        }

        /// A card-sized sprite (1 x 1 card units, centered) of such a texture.
        public static Sprite CreateSprite(Texture2D texture) =>
            Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), texture.width);

        /// n x n samples spanning the card edge to edge; `snapshot`: the
        /// block's features, for its bridges (null = none).
        public static Texture2D Build(float[] heights, TerrainFeature[] features, int n, string name, TerrainBlockFeatures snapshot = null,
            Direction connections = Direction.None)
        {
            Color[] sampleColors = new Color[n * n];
            float[] track = new float[n * n];
            for (int k = 0; k < n * n; k++)
            {
                Color color = TerrainBlockMeshBuilder.SampleColor(features[k], heights[k]);
                float grey = color.grayscale;
                sampleColors[k] = Color.Lerp(color, new Color(grey, grey, grey), Muting);
                track[k] = features[k] == TerrainFeature.Track ? 1f : 0f;
            }

            // Heights per pixel first - the contour lines need their gradient.
            float[] pixelHeights = new float[Size * Size];
            for (int py = 0; py < Size; py++)
            {
                for (int px = 0; px < Size; px++)
                {
                    pixelHeights[py * Size + px] = Bilinear(heights, n, px, py);
                }
            }

            Color[] pixels = new Color[Size * Size];
            for (int py = 0; py < Size; py++)
            {
                for (int px = 0; px < Size; px++)
                {
                    float h = pixelHeights[py * Size + px];
                    Color color = BilinearColor(sampleColors, n, px, py);

                    float gx = 0.5f * (pixelHeights[py * Size + Mathf.Min(px + 1, Size - 1)] - pixelHeights[py * Size + Mathf.Max(px - 1, 0)]);
                    float gy = 0.5f * (pixelHeights[Mathf.Min(py + 1, Size - 1) * Size + px] - pixelHeights[Mathf.Max(py - 1, 0) * Size + px]);
                    float gradient = Mathf.Sqrt(gx * gx + gy * gy); // height change per pixel
                    float line = ContourLine(h, gradient);
                    color = Color.Lerp(color, color * ContourDarken, line);

                    color.a = Opacity * (1f - Bilinear(track, n, px, py));
                    pixels[py * Size + px] = color;
                }
            }

            if (snapshot != null) DrawBridges(pixels, snapshot, connections);

            Texture2D texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                name = name,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels(pixels);
            texture.Apply();
            return texture;
        }

        /// 0..1: how much a pixel at height `h` lies on a contour line, from
        /// its distance to the nearest line in pixels (height distance /
        /// height change per pixel). Flat ground has no lines - also when it
        /// lies exactly at a line's height.
        public static float ContourLine(float h, float gradient)
        {
            if (gradient < 1e-6f) return 0f;
            float distance = Mathf.Abs(h - Mathf.Round(h / ContourInterval) * ContourInterval) / gradient;
            return Mathf.Clamp01(ContourWidth - distance);
        }

        /// Each bridge face as a stroke across the river (its wall, seen from
        /// above) with a thin dark outline - drawn opaque, on top.
        private static void DrawBridges(Color[] pixels, TerrainBlockFeatures snapshot, Direction connections)
        {
            float cellSize = snapshot.CellSize > 0f ? snapshot.CellSize : 1f;
            foreach (TerrainBlockRiverPiece piece in snapshot.Rivers)
            {
                foreach (TerrainRiverBridge.Face face in TerrainRiverBridge.Faces(piece, connections, cellSize))
                {
                    Vector2 side = face.Side * face.HalfSpan;
                    Vector2 a = ToPixel(face.Position - side, cellSize);
                    Vector2 b = ToPixel(face.Position + side, cellSize);
                    DrawStroke(pixels, a, b, ParapetWidth + 1.2f, ParapetOutline);
                    DrawStroke(pixels, a, b, ParapetWidth, ParapetColor);
                }
            }
        }

        private static Vector2 ToPixel(Vector2 local, float cellSize) =>
            new Vector2((local.x / cellSize + 0.5f) * Size - 0.5f, (local.y / cellSize + 0.5f) * Size - 0.5f);

        private static void DrawStroke(Color[] pixels, Vector2 a, Vector2 b, float width, Color color)
        {
            float half = 0.5f * width;
            int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, b.x) - half - 1f)), x1 = Mathf.Min(Size - 1, Mathf.CeilToInt(Mathf.Max(a.x, b.x) + half + 1f));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, b.y) - half - 1f)), y1 = Mathf.Min(Size - 1, Mathf.CeilToInt(Mathf.Max(a.y, b.y) + half + 1f));
            Vector2 ab = b - a;
            float length = ab.sqrMagnitude;
            for (int py = y0; py <= y1; py++)
            {
                for (int px = x0; px <= x1; px++)
                {
                    Vector2 p = new Vector2(px, py);
                    float t = length > 1e-6f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / length) : 0f;
                    float coverage = Mathf.Clamp01(half + 0.5f - Vector2.Distance(p, a + ab * t));
                    if (coverage <= 0f) continue;
                    Color before = pixels[py * Size + px];
                    Color after = Color.Lerp(before, color, coverage);
                    after.a = Mathf.Max(before.a, coverage);
                    pixels[py * Size + px] = after;
                }
            }
        }

        private static void SamplePosition(int n, int px, int py, out int i0, out int j0, out float fx, out float fy)
        {
            float sx = (px + 0.5f) / Size * (n - 1);
            float sy = (py + 0.5f) / Size * (n - 1);
            i0 = Mathf.Clamp(Mathf.FloorToInt(sx), 0, n - 2);
            j0 = Mathf.Clamp(Mathf.FloorToInt(sy), 0, n - 2);
            fx = sx - i0;
            fy = sy - j0;
        }

        private static float Bilinear(float[] values, int n, int px, int py)
        {
            SamplePosition(n, px, py, out int i0, out int j0, out float fx, out float fy);
            float bottom = Mathf.Lerp(values[j0 * n + i0], values[j0 * n + i0 + 1], fx);
            float top = Mathf.Lerp(values[(j0 + 1) * n + i0], values[(j0 + 1) * n + i0 + 1], fx);
            return Mathf.Lerp(bottom, top, fy);
        }

        private static Color BilinearColor(Color[] values, int n, int px, int py)
        {
            SamplePosition(n, px, py, out int i0, out int j0, out float fx, out float fy);
            Color bottom = Color.Lerp(values[j0 * n + i0], values[j0 * n + i0 + 1], fx);
            Color top = Color.Lerp(values[(j0 + 1) * n + i0], values[(j0 + 1) * n + i0 + 1], fx);
            return Color.Lerp(bottom, top, fy);
        }
    }
}
