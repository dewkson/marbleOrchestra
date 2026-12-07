using System;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Procedurally built white UI sprites (tinted via Image.color), shared
    /// by the runtime-built UIs - no texture assets needed. Each is built
    /// once and cached. All shapes get a soft 1px edge.
    /// </summary>
    public static class UISprites
    {
        private const int Size = 128;
        private const int RoundSize = 256;

        private static Sprite disc, ring, play, pause, skipNext, skipPrev, roundedRect;

        /// Corner radius of RoundedRect in texture pixels - set
        /// Image.pixelsPerUnitMultiplier = RoundedRectRadiusPixels / wantedRadius
        /// (sprite at 100 ppu = canvas units) for any corner radius.
        public const float RoundedRectRadiusPixels = 60f;

        /// Rounded rectangle for 9-sliced backgrounds (Image.type = Sliced).
        public static Sprite RoundedRect => roundedRect ??= Build(Size, (u, v) =>
        {
            float r = RoundedRectRadiusPixels / Size;
            float qx = Mathf.Abs(u - 0.5f) - (0.5f - r);
            float qy = Mathf.Abs(v - 0.5f) - (0.5f - r);
            float outside = new Vector2(Mathf.Max(qx, 0f), Mathf.Max(qy, 0f)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0f);
            return r - outside; // outside = distance to the inner, shrunk rectangle
        }, border: Size / 2f - 1f);

        /// Filled circle (round button background).
        public static Sprite Disc => disc ??= Build(RoundSize, (u, v) => 0.5f - Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f)));

        /// Circle outline (round button border).
        public static Sprite Ring => ring ??= Build(RoundSize, (u, v) =>
        {
            float r = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f));
            const float thickness = 0.03f;
            return Mathf.Min(0.5f - r, r - (0.5f - thickness));
        });

        /// Play triangle.
        public static Sprite Play => play ??= Build(Size, (u, v) =>
        {
            // Triangle (0.22,0.1) (0.22,0.9) (0.85,0.5).
            float d1 = u - 0.22f;
            float d2 = (0.4f * (0.85f - u) / 0.63f - Mathf.Abs(v - 0.5f)) * 0.844f;
            return Mathf.Min(d1, d2);
        });

        /// Pause: two vertical bars.
        public static Sprite Pause => pause ??= Build(Size, (u, v) =>
        {
            float vertical = Mathf.Min(v - 0.12f, 0.88f - v);
            float left = Mathf.Min(u - 0.2f, 0.4f - u);
            float right = Mathf.Min(u - 0.6f, 0.8f - u);
            return Mathf.Min(vertical, Mathf.Max(left, right));
        });

        /// Music-player "skip" icon: a triangle with a bar at its tip -
        /// next (|>| pointing right) or previous (mirrored).
        public static Sprite Skip(bool next) => next
            ? skipNext ??= BuildSkip(true)
            : skipPrev ??= BuildSkip(false);

        private static Sprite BuildSkip(bool next)
        {
            const float slope = 0.35f / 0.48f; // triangle half-height over its length
            float slopeNorm = Mathf.Sqrt(1f + slope * slope);
            return Build(Size, (u, v) =>
            {
                if (!next) u = 1f - u; // mirror for "previous"

                // Triangle (0.2,0.15) (0.2,0.85) (0.68,0.5).
                float dEdge = u - 0.2f;
                float dSlant = (slope * (0.68f - u) - Mathf.Abs(v - 0.5f)) / slopeNorm;
                float triangle = Mathf.Min(dEdge, dSlant);

                // Bar at the tip.
                float bar = Mathf.Min(Mathf.Min(u - 0.7f, 0.82f - u), Mathf.Min(v - 0.15f, 0.85f - v));
                return Mathf.Max(triangle, bar);
            });
        }

        /// signedDistance(u, v): positive inside the shape, in UV units.
        private static Sprite Build(int size, Func<float, float, float> signedDistance, float border = 0f)
        {
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size, v = (y + 0.5f) / size;
                float a = Mathf.Clamp01(signedDistance(u, v) * size + 0.5f);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            tex.SetPixels32(pixels);
            tex.Apply(); // stays readable, so Image.alphaHitTestMinimumThreshold works on it
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, border > 0f ? SpriteMeshType.FullRect : SpriteMeshType.Tight, Vector4.one * border);
        }
    }
}
