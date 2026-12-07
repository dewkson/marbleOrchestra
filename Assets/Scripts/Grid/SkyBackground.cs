using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Cartoon cloud backdrop (see 0075): a light-blue sky with
    /// flat-bottomed, white puffy clouds behind the level, which stands on
    /// a GroundIsland. By default visible in both views, so the 2D->3D
    /// camera swing just tilts one continuous scene (island in the sky).
    /// With showInPlanningView off it is only shown while
    /// MarbleController.IsPlaying (same polling pattern as
    /// CameraModeTransition), fading in/out with the camera swing, and the
    /// planning view keeps the camera's own solid background color.
    ///
    /// The picture is generated procedurally at runtime (no imported art,
    /// matching the rest of the codebase - see TerrainDecoration), in
    /// several alternative styles (Style - incl. one abstract warm-orange one): pick one in the Inspector, or
    /// cycle through them live with the H key while playing. Each style is
    /// generated once and cached.
    ///
    /// Rendering: its own Screen Space - Camera canvas pushed almost to the
    /// camera's far clip plane, holding one RawImage that always covers the
    /// whole screen (so it follows pans/zooms and the orthographic size for
    /// free). The opaque track blocks occlude it through the depth buffer;
    /// the very low sortingOrder draws it before every other transparent
    /// (2D sprites, marble trails). No GraphicRaycaster, so it never eats
    /// input. The texture tiles horizontally, which lets the clouds drift
    /// slowly sideways via the RawImage's uvRect.
    /// Lives on its own scene object (menu "Marble Orchestra > Umgebung
    /// (Himmel + Insel) in Szene anlegen") so its settings are editable in
    /// the Inspector; if the scene has none, CameraModeTransition adds one
    /// to the camera at runtime as a fallback.
    /// </summary>
    public class SkyBackground : MonoBehaviour
    {
        public enum Style
        {
            SoftPuffs,   // big round cumulus clouds, soft light-blue underside
            Outlined,    // same shapes with a comic-style blue outline
            CloudBank,   // rolling cloud bank along the bottom, a few clouds above
            Scattered,   // many small clouds in a slightly deeper blue sky
            WarmAbstract // abstract: soft layered orange waves and glows, own warm palette
        }

        [Tooltip("Camera the sky is drawn behind. Empty: this object's own Camera, else Camera.main.")]
        [SerializeField] private Camera targetCamera;
        [SerializeField] private MarbleController marbleController;

        [Header("Look")]
        [SerializeField] private Style style = Style.WarmAbstract;
        [Tooltip("Cycles through the styles (planning or playing), to compare them live.")]
        [SerializeField] private Key cycleStyleKey = Key.H;
        [Tooltip("Changes the cloud layout of every style.")]
        [SerializeField] private int seed = 7;
        [SerializeField] private Color skyTop = new Color(0.42f, 0.70f, 0.96f);
        [SerializeField] private Color skyBottom = new Color(0.80f, 0.92f, 1.00f);
        [SerializeField] private Color cloudColor = Color.white;
        [SerializeField] private Color cloudShade = new Color(0.78f, 0.88f, 0.98f);
        [SerializeField] private Color outlineColor = new Color(0.30f, 0.52f, 0.82f);

        [Tooltip("Also show the sky in the 2D planning view (around the GroundIsland). Off: only in 3D, fading in/out with the camera swing.")]
        [SerializeField] private bool showInPlanningView = true;

        [Header("Animation")]
        [Tooltip("Fade-in/-out duration when entering/leaving the 3D view, in seconds.")]
        [SerializeField, Min(0.01f)] private float fadeDuration = 1.1f;
        [Tooltip("Horizontal cloud drift, in texture widths per second.")]
        [SerializeField] private float driftSpeed = 0.004f;

        private const int TextureWidth = 1024;
        private const int TextureHeight = 512;

        private Camera cam;
        private Canvas canvas;
        private RawImage image;
        private float alpha;
        private float driftOffset;
        private Style builtStyle;
        private int builtSeed;
        private readonly Dictionary<Style, Texture2D> cache = new Dictionary<Style, Texture2D>();

        public Style CurrentStyle
        {
            get => style;
            set => style = value;
        }

        private void Awake()
        {
            cam = targetCamera != null ? targetCamera : GetComponent<Camera>();
            if (cam == null) cam = Camera.main;
            if (cam == null) cam = FindAnyObjectByType<Camera>();
            if (marbleController == null) marbleController = FindAnyObjectByType<MarbleController>();
            BuildCanvas();
            ApplyTexture();
            SetAlpha(0f);
        }

        private void OnDestroy()
        {
            foreach (Texture2D texture in cache.Values)
                if (texture != null) Destroy(texture);
            cache.Clear();
            if (canvas != null) Destroy(canvas.gameObject);
        }

        private void Update()
        {
            bool playing = marbleController != null && marbleController.IsPlaying;

            if (Keyboard.current != null && Keyboard.current[cycleStyleKey].wasPressedThisFrame)
            {
                style = (Style)(((int)style + 1) % System.Enum.GetValues(typeof(Style)).Length);
                Debug.Log($"SkyBackground: style {style}");
            }
            if (style != builtStyle || seed != builtSeed) ApplyTexture();

            float target = playing || showInPlanningView ? 1f : 0f;
            if (!Mathf.Approximately(alpha, target))
                SetAlpha(Mathf.MoveTowards(alpha, target, Time.deltaTime / fadeDuration));

            if (alpha > 0f) UpdateFraming();
        }

        private void BuildCanvas()
        {
            GameObject canvasGO = new GameObject("SkyBackgroundCanvas");
            canvas = canvasGO.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.sortingOrder = short.MinValue; // before every other transparent
            canvas.planeDistance = cam.farClipPlane * 0.95f;

            GameObject imageGO = new GameObject("Sky");
            imageGO.transform.SetParent(canvasGO.transform, false);
            image = imageGO.AddComponent<RawImage>();
            image.raycastTarget = false;
            RectTransform rect = image.rectTransform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private void SetAlpha(float value)
        {
            alpha = value;
            image.color = new Color(1f, 1f, 1f, alpha);
            bool visible = alpha > 0f;
            if (canvas.enabled != visible) canvas.enabled = visible;
        }

        /// Shows the full texture height and as much width as the screen's
        /// aspect asks for - the texture tiles horizontally, so a screen
        /// wider than 2:1 simply repeats it. Plus the slow sideways drift.
        private void UpdateFraming()
        {
            float planeDistance = cam.farClipPlane * 0.95f;
            if (!Mathf.Approximately(canvas.planeDistance, planeDistance)) canvas.planeDistance = planeDistance;

            float screenAspect = Screen.height > 0 ? (float)Screen.width / Screen.height : 1f;
            float textureAspect = (float)TextureWidth / TextureHeight;
            float width = screenAspect / textureAspect;

            driftOffset = Mathf.Repeat(driftOffset + driftSpeed * Time.deltaTime, 1f);
            float centered = 0.5f - width * 0.5f;
            image.uvRect = new Rect(centered + driftOffset, 0f, width, 1f);
        }

        private void ApplyTexture()
        {
            if (builtSeed != seed)
            {
                foreach (Texture2D texture in cache.Values)
                    if (texture != null) Destroy(texture);
                cache.Clear();
            }

            if (!cache.TryGetValue(style, out Texture2D tex) || tex == null)
            {
                tex = CloudSkyGenerator.Generate(style, TextureWidth, TextureHeight, seed,
                    new CloudSkyGenerator.Palette(skyTop, skyBottom, cloudColor, cloudShade, outlineColor));
                cache[style] = tex;
            }

            image.texture = tex;
            builtStyle = style;
            builtSeed = seed;
        }
    }

    /// <summary>
    /// Paints the cartoon cloud skies of SkyBackground into a Texture2D.
    /// Each cloud is a union of circles cut off by a flat bottom line,
    /// evaluated as a signed distance per pixel - that one number gives
    /// the anti-aliased edge, the optional outline and the light-blue
    /// underside (the same cloud shifted up and shrunk: whatever of the
    /// cloud lies outside that copy is shade). Horizontal distances wrap
    /// around, so the texture tiles seamlessly left-to-right.
    /// </summary>
    public static class CloudSkyGenerator
    {
        public readonly struct Palette
        {
            public readonly Color SkyTop, SkyBottom, Cloud, Shade, Outline;

            public Palette(Color skyTop, Color skyBottom, Color cloud, Color shade, Color outline)
            {
                SkyTop = skyTop;
                SkyBottom = skyBottom;
                Cloud = cloud;
                Shade = shade;
                Outline = outline;
            }
        }

        private struct Puff
        {
            public float X, Y, R;
            public bool Pillar; // circle plus a straight column below its center - for the cloud bank
            public Puff(float x, float y, float r, bool pillar = false) { X = x; Y = y; R = r; Pillar = pillar; }
        }

        private class Cloud
        {
            public readonly List<Puff> Puffs = new List<Puff>();
            public float Bottom;      // flat base line (pixels, y up)
            public float Haze;        // 0 = crisp foreground, 1 = blends into the sky
            public bool Shaded = true; // light-blue underside (off for the bank - its columns would leave seams)
        }

        private struct Settings
        {
            public float ShadeOffset;   // how far up the shade copy is shifted, as a fraction of the puff radius
            public float OutlineWidth;  // pixels, 0 = none
            public float SkyDarken;     // 0..1 - deeper blue sky
        }

        public static Texture2D Generate(SkyBackground.Style style, int width, int height, int seed, Palette palette)
        {
            Random.State previous = Random.state;
            Random.InitState(seed * 7919 + (int)style * 104729);

            Color[] pixels = new Color[width * height];
            List<Cloud> clouds = new List<Cloud>();
            Settings settings = new Settings { ShadeOffset = 0.28f };
            bool cloudSky = true;
            switch (style)
            {
                case SkyBackground.Style.SoftPuffs:
                    AddScatteredClouds(clouds, width, height, 7, 0.75f, 1.25f);
                    break;
                case SkyBackground.Style.Outlined:
                    AddScatteredClouds(clouds, width, height, 7, 0.75f, 1.25f);
                    settings.OutlineWidth = 3.5f;
                    break;
                case SkyBackground.Style.CloudBank:
                    AddScatteredClouds(clouds, width, height, 3, 0.45f, 0.7f, minY: 0.55f);
                    AddCloudBank(clouds, width, height, 0.30f, 0.45f, haze: 0.45f);
                    AddCloudBank(clouds, width, height, 0.17f, 0.30f, haze: 0f);
                    break;
                case SkyBackground.Style.Scattered:
                    AddScatteredClouds(clouds, width, height, 16, 0.35f, 0.65f);
                    settings.SkyDarken = 0.15f;
                    break;
                case SkyBackground.Style.WarmAbstract:
                    PaintWarmAbstract(pixels, width, height);
                    cloudSky = false;
                    break;
            }

            Random.state = previous;

            if (cloudSky)
            {
                PaintSky(pixels, width, height, palette, settings.SkyDarken);
                // Back to front: hazy (far) clouds first.
                clouds.Sort((a, b) => b.Haze.CompareTo(a.Haze));
                foreach (Cloud cloud in clouds)
                    PaintCloud(pixels, width, height, cloud, palette, settings);
            }

            Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = $"CloudSky_{style}",
                wrapModeU = TextureWrapMode.Repeat,
                wrapModeV = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static void AddScatteredClouds(List<Cloud> clouds, int width, int height, int count, float minScale, float maxScale, float minY = 0.12f)
        {
            // Spread evenly across the width with jitter, so clouds neither
            // pile up nor leave a big empty gap at the seam.
            float slot = (float)width / count;
            for (int i = 0; i < count; i++)
            {
                float scale = Random.Range(minScale, maxScale);
                float x = slot * (i + Random.Range(0.15f, 0.85f));
                float y = height * Random.Range(minY, 0.82f);
                // Higher up = further away: smaller and hazier.
                float depth = Mathf.InverseLerp(height * 0.1f, height * 0.85f, y);
                scale *= Mathf.Lerp(1.1f, 0.7f, depth);
                clouds.Add(MakeCloud(x, y, scale * height * 0.075f, Mathf.Lerp(0f, 0.35f, depth)));
            }
        }

        /// One classic cartoon cloud: a big puff in the middle, a chain of
        /// shrinking puffs to each side (every one overlapping the one
        /// before it, so nothing floats loose), all resting on one flat
        /// base line, plus an off-center top bump against symmetry.
        private static Cloud MakeCloud(float centerX, float baseY, float unit, float haze)
        {
            Cloud cloud = new Cloud { Bottom = baseY, Haze = haze };
            float mainR = unit * Random.Range(1.35f, 1.6f);
            cloud.Puffs.Add(new Puff(centerX, baseY + mainR * 0.6f, mainR));

            for (int side = -1; side <= 1; side += 2)
            {
                float x = centerX;
                float previousR = mainR;
                int count = Random.Range(1, 4);
                for (int i = 0; i < count; i++)
                {
                    float r = Mathf.Max(unit * 0.45f, previousR * Random.Range(0.6f, 0.8f));
                    x += side * (previousR * Random.Range(0.55f, 0.75f) + r * 0.35f);
                    cloud.Puffs.Add(new Puff(x, baseY + r * Random.Range(0.3f, 0.55f), r));
                    previousR = r;
                }
            }

            float bumpSide = Random.value < 0.5f ? -1f : 1f;
            float bumpR = mainR * Random.Range(0.65f, 0.8f);
            cloud.Puffs.Add(new Puff(centerX + bumpSide * mainR * Random.Range(0.6f, 0.85f), baseY + mainR * 0.75f, bumpR));
            return cloud;
        }

        /// A row of overlapping round bumps spanning the full (wrapping)
        /// width, each continuing as a straight column down past the
        /// bottom edge, so the bank reads as one solid mass.
        private static void AddCloudBank(List<Cloud> clouds, int width, int height, float minTop, float maxTop, float haze)
        {
            Cloud bank = new Cloud { Bottom = -height, Haze = haze, Shaded = false };
            float x = 0f;
            while (x < width)
            {
                float r = height * Random.Range(0.08f, 0.14f);
                float top = height * Random.Range(minTop, maxTop);
                bank.Puffs.Add(new Puff(x, top - r, r, pillar: true));
                x += r * Random.Range(1.1f, 1.5f);
            }
            clouds.Add(bank);
        }

        /// The abstract warm variant: a three-stop orange-to-cream
        /// gradient, two large soft glows, and a few overlapping wave bands
        /// with very wide, semi-transparent edges - no hard line anywhere.
        /// Waves use whole sine cycles across the width and the glows wrap,
        /// so it tiles like the cloud skies. Uses its own fixed palette
        /// (the Inspector colors are the blue cloud-sky ones). A touch of
        /// deterministic noise breaks up 8-bit banding in the gradients.
        private static void PaintWarmAbstract(Color[] pixels, int width, int height)
        {
            Color top = new Color(0.95f, 0.50f, 0.24f);
            Color middle = new Color(0.99f, 0.70f, 0.40f);
            Color bottom = new Color(1.00f, 0.90f, 0.74f);
            Color glow = new Color(1.00f, 0.94f, 0.72f);

            for (int y = 0; y < height; y++)
            {
                float t = (float)y / (height - 1);
                Color row = t > 0.5f
                    ? Color.Lerp(middle, top, Mathf.SmoothStep(0f, 1f, (t - 0.5f) * 2f))
                    : Color.Lerp(bottom, middle, Mathf.SmoothStep(0f, 1f, t * 2f));
                for (int x = 0; x < width; x++) pixels[y * width + x] = row;
            }

            // Large soft glows, gaussian falloff.
            for (int g = 0; g < 2; g++)
            {
                float cx = width * (g * 0.5f + Random.Range(0.1f, 0.4f));
                float cy = height * Random.Range(0.5f, 0.8f);
                float radius = height * Random.Range(0.3f, 0.45f);
                float strength = Random.Range(0.45f, 0.6f);
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        float dx = Mathf.Repeat(x - cx + width * 0.5f, width) - width * 0.5f;
                        float dy = y - cy;
                        float k = Mathf.Exp(-(dx * dx + dy * dy) / (radius * radius)) * strength;
                        int i = y * width + x;
                        pixels[i] = Color.Lerp(pixels[i], glow, k);
                    }
                }
            }

            // Wave bands, back (high, deeper and more transparent) to front
            // (low, light peach). Each fills everything below its curve.
            Color[] bandColors =
            {
                new Color(0.97f, 0.58f, 0.36f),
                new Color(0.99f, 0.66f, 0.42f),
                new Color(1.00f, 0.76f, 0.52f),
                new Color(1.00f, 0.86f, 0.66f)
            };
            float[] bandAlpha = { 0.45f, 0.55f, 0.65f, 0.75f };
            for (int b = 0; b < bandColors.Length; b++)
            {
                float baseY = height * Mathf.Lerp(0.58f, 0.16f, b / (bandColors.Length - 1f));
                float amplitude1 = height * Random.Range(0.04f, 0.08f);
                float amplitude2 = height * Random.Range(0.015f, 0.035f);
                int cycles1 = Random.Range(1, 3);
                int cycles2 = Random.Range(3, 6);
                float phase1 = Random.Range(0f, Mathf.PI * 2f);
                float phase2 = Random.Range(0f, Mathf.PI * 2f);
                float softness = height * 0.05f;

                for (int x = 0; x < width; x++)
                {
                    float u = (float)x / width * Mathf.PI * 2f;
                    float curve = baseY + amplitude1 * Mathf.Sin(u * cycles1 + phase1) + amplitude2 * Mathf.Sin(u * cycles2 + phase2);
                    int yMax = Mathf.Min(height - 1, Mathf.CeilToInt(curve + softness));
                    for (int y = 0; y <= yMax; y++)
                    {
                        // Soft edge, plus slightly stronger toward the band's base.
                        float edge = 1f - Mathf.SmoothStep(0f, 1f, (y - (curve - softness)) / (softness * 2f));
                        int i = y * width + x;
                        pixels[i] = Color.Lerp(pixels[i], bandColors[b], edge * bandAlpha[b]);
                    }
                }
            }

            for (int i = 0; i < pixels.Length; i++)
            {
                uint h = (uint)i * 2654435761u;
                h ^= h >> 15;
                float n = ((h & 1023u) / 1023f - 0.5f) * (1.5f / 255f);
                Color c = pixels[i];
                pixels[i] = new Color(c.r + n, c.g + n, c.b + n, 1f);
            }
        }

        private static void PaintSky(Color[] pixels, int width, int height, Palette palette, float darken)
        {
            Color top = Color.Lerp(palette.SkyTop, palette.SkyTop * 0.75f, darken);
            top.a = 1f;
            for (int y = 0; y < height; y++)
            {
                float t = (float)y / (height - 1);
                Color row = Color.Lerp(palette.SkyBottom, top, Mathf.SmoothStep(0f, 1f, t));
                row.a = 1f;
                int offset = y * width;
                for (int x = 0; x < width; x++) pixels[offset + x] = row;
            }
        }

        private static void PaintCloud(Color[] pixels, int width, int height, Cloud cloud, Palette palette, Settings settings)
        {
            float minX = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (Puff p in cloud.Puffs)
            {
                minX = Mathf.Min(minX, p.X - p.R);
                maxX = Mathf.Max(maxX, p.X + p.R);
                maxY = Mathf.Max(maxY, p.Y + p.R);
            }
            float pad = settings.OutlineWidth + 2f;
            int x0 = Mathf.FloorToInt(minX - pad);
            int x1 = Mathf.CeilToInt(maxX + pad);
            int y0 = Mathf.Max(0, Mathf.FloorToInt(cloud.Bottom - pad));
            int y1 = Mathf.Min(height - 1, Mathf.CeilToInt(maxY + pad));
            if (x1 - x0 >= width) { x0 = 0; x1 = width - 1; }

            Color body = Color.Lerp(palette.Cloud, palette.SkyTop, cloud.Haze * 0.5f);
            Color shade = Color.Lerp(palette.Shade, palette.SkyTop, cloud.Haze * 0.5f);
            Color outline = Color.Lerp(palette.Outline, palette.SkyTop, cloud.Haze);
            float outlineWidth = settings.OutlineWidth * (1f - cloud.Haze);

            for (int y = y0; y <= y1; y++)
            {
                for (int xi = x0; xi <= x1; xi++)
                {
                    int x = ((xi % width) + width) % width;
                    float sd = CloudDistance(cloud, xi, y, 0f, 1f, width);
                    if (sd > outlineWidth + 1f) continue;

                    // Shade: inside the cloud but outside a copy of it that
                    // is shifted up and slightly shrunk.
                    Color fill = body;
                    if (cloud.Shaded)
                    {
                        float shadeSd = CloudDistance(cloud, xi, y, settings.ShadeOffset, 0.92f, width);
                        fill = Color.Lerp(body, shade, Mathf.Clamp01(shadeSd + 0.5f));
                    }

                    float fillCoverage = Mathf.Clamp01(0.5f - sd);
                    if (outlineWidth > 0f)
                    {
                        // Outline straddles the edge: everything within
                        // outlineWidth outside the shape, drawn under the fill.
                        float lineCoverage = Mathf.Clamp01(outlineWidth + 0.5f - sd);
                        fill = Color.Lerp(outline, fill, Mathf.Clamp01(-sd - 0.5f + 1f));
                        fillCoverage = lineCoverage;
                    }

                    int index = y * width + x;
                    Color c = Color.Lerp(pixels[index], fill, fillCoverage);
                    c.a = 1f;
                    pixels[index] = c;
                }
            }
        }

        /// Signed distance (pixels, negative inside) to the union of the
        /// cloud's puffs - each moved up by lift * radius and scaled by
        /// shrink - intersected with the half-plane above the flat base.
        private static float CloudDistance(Cloud cloud, float x, float y, float lift, float shrink, int width)
        {
            float best = float.MaxValue;
            foreach (Puff p in cloud.Puffs)
            {
                float dx = Mathf.Repeat(x - p.X + width * 0.5f, width) - width * 0.5f; // wrap for seamless tiling
                float dy = y - (p.Y + lift * p.R);
                float d = p.Pillar && dy < 0f
                    ? Mathf.Abs(dx) - p.R * shrink
                    : Mathf.Sqrt(dx * dx + dy * dy) - p.R * shrink;
                if (d < best) best = d;
            }
            float baseDistance = (cloud.Bottom + lift * 20f) - y;
            return Mathf.Max(best, baseDistance);
        }
    }
}
