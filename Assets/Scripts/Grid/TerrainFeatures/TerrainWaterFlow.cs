using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Runtime part of TerrainWaterFlowEffect: moves the texture offset every
    /// frame - steadily, or (music driven) only after a matching note: fast
    /// at once, then slower and slower until the note has faded; the next
    /// matching note starts it again.
    /// </summary>
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class TerrainWaterFlow : MonoBehaviour
    {
        private static readonly Dictionary<int, Texture2D> ripples = new Dictionary<int, Texture2D>(); // per strength (percent)
        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseMapST = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int MainTex = Shader.PropertyToID("_MainTex");
        private static readonly int MainTexST = Shader.PropertyToID("_MainTex_ST");

        [SerializeField] private float speed = 0.25f;
        [SerializeField] private float scale = 1.5f;
        [SerializeField] private float strength = 0.18f;
        [SerializeField] private bool musicDriven;
        [SerializeField] private string soundFilter = "Bass";
        [SerializeField] private float pulseSpeed = 0.9f;
        private MeshRenderer meshRenderer;
        private MaterialPropertyBlock properties;
        private float offset;
        private float pulseTime;
        private float pulseDuration; // 0 = no note ringing

        public float Offset => offset;

        /// The flow speed right now (world units per second).
        public float CurrentSpeed => !musicDriven ? speed
            : pulseDuration > 0f && pulseTime < pulseDuration ? pulseSpeed * Envelope(pulseTime / pulseDuration) : 0f;

        public void Configure(float flowSpeed, float rippleScale, float rippleStrength)
        {
            speed = flowSpeed;
            scale = rippleScale;
            strength = rippleStrength;
            musicDriven = false;
        }

        /// Flows only with matching notes (TerrainNote.Matches): starting at
        /// `peakSpeed`, slowing down to a stop when the note has faded.
        public void ConfigureMusic(float peakSpeed, string filter)
        {
            musicDriven = true;
            pulseSpeed = peakSpeed;
            soundFilter = filter;
        }

        private void OnEnable() => TerrainFeatureEvents.NoteStarted += OnNote;
        private void OnDisable() => TerrainFeatureEvents.NoteStarted -= OnNote;
        private void OnNote(TerrainNote note) => Pulse(note);

        /// A note: if it matches, the water starts flowing again (public for
        /// tests; called from TerrainFeatureEvents.NoteStarted).
        public bool Pulse(TerrainNote note)
        {
            if (!musicDriven || !note.Matches(soundFilter)) return false;
            pulseTime = 0f;
            pulseDuration = Mathf.Max(0.1f, note.Duration);
            return true;
        }

        /// 1 at the note's start, falling ever slower to 0 when it has faded.
        private static float Envelope(float t)
        {
            float rest = 1f - Mathf.Clamp01(t);
            return rest * rest;
        }

        private void Start()
        {
            meshRenderer = GetComponent<MeshRenderer>();
            properties = new MaterialPropertyBlock();
            meshRenderer.GetPropertyBlock(properties);
            if (strength > 0f)
            {
                Texture2D texture = Ripples();
                properties.SetTexture(BaseMap, texture);
                properties.SetTexture(MainTex, texture);
            }
            Apply();
        }

        private void Update()
        {
            Step(Time.deltaTime);
            Apply();
        }

        /// Advances the flow (pattern moves downstream = towards larger V).
        public void Step(float deltaTime)
        {
            float current = CurrentSpeed;
            if (musicDriven && pulseDuration > 0f)
            {
                pulseTime += deltaTime;
                if (pulseTime >= pulseDuration) pulseDuration = 0f;
            }
            if (current > 0f) offset = Mathf.Repeat(offset - current * scale * deltaTime, 1f);
        }

        private void Apply()
        {
            if (meshRenderer == null) return;
            Vector4 st = new Vector4(1f, scale, 0f, offset);
            properties.SetVector(BaseMapST, st);
            properties.SetVector(MainTexST, st);
            meshRenderer.SetPropertyBlock(properties);
        }

        /// A soft, tileable stripe pattern across the flow, brightness 1 - strength .. 1.
        private Texture2D Ripples()
        {
            int key = Mathf.RoundToInt(strength * 100f);
            if (ripples.TryGetValue(key, out Texture2D cached) && cached != null) return cached;
            const int size = 64;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "TerrainWaterRipples", wrapMode = TextureWrapMode.Repeat, hideFlags = HideFlags.DontSave };
            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size, v = y / (float)size;
                    float wave = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * (2f * v + 0.15f * Mathf.Sin(2f * Mathf.PI * u)));
                    float value = 1f - strength * wave * wave;
                    pixels[y * size + x] = new Color(value, value, value, 1f);
                }
            }
            texture.SetPixels(pixels);
            texture.Apply(true);
            ripples[key] = texture;
            return texture;
        }
    }
}
