using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Runtime part of TerrainNoteSwayEffect: a damped swing around the plant's
    /// foot, a short squash-and-stretch hop and a color flash that fades out.
    /// </summary>
    public sealed class TerrainNoteSway : MonoBehaviour
    {
        private const float Swings = 2.5f;    // back-and-forth swings over the duration
        private const float FlashShare = 0.45f; // the flash fades within this share of the duration
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        [SerializeField] private float radius = 1.8f;
        [SerializeField] private float maxAngle = 16f;
        [SerializeField] private float duration = 1.1f;
        [SerializeField] private float squash = 0.18f;
        [SerializeField] private Color flashColor = new Color(1f, 0.92f, 0.45f);
        [SerializeField] private float flashStrength = 0.65f;

        private Quaternion rest;
        private Vector3 restScale = Vector3.one;
        private Vector3 axis = Vector3.right; // parent-local, horizontal
        private float amplitude; // 0..1 share of the full reaction
        private float time;

        private readonly List<Renderer> renderers = new List<Renderer>();
        private readonly List<Color> restColors = new List<Color>();
        private readonly List<bool> hadColor = new List<bool>();
        private MaterialPropertyBlock properties;

        public float CurrentAngle { get; private set; }
        public float CurrentFlash { get; private set; }
        public float CurrentSquash { get; private set; }
        public bool IsSwaying => amplitude > 0f;

        public void Configure(float reactRadius, float angle, float swayDuration) =>
            Configure(reactRadius, angle, swayDuration, squash, flashColor, flashStrength);

        public void Configure(float reactRadius, float angle, float swayDuration, float hop, Color flash, float flashAmount)
        {
            radius = reactRadius;
            maxAngle = angle;
            duration = swayDuration;
            squash = hop;
            flashColor = flash;
            flashStrength = flashAmount;
        }

        private void OnEnable() => TerrainFeatureEvents.NotePlayed += React;

        private void OnDisable()
        {
            TerrainFeatureEvents.NotePlayed -= React;
            if (IsSwaying) Settle();
        }

        private void Update()
        {
            if (amplitude > 0f) Step(Time.deltaTime);
        }

        /// A note at this world position: sway away from it if close enough.
        public void React(Vector3 worldPosition)
        {
            Vector3 away = transform.position - worldPosition;
            away.y = 0f;
            float distance = away.magnitude;
            if (distance > radius) return;

            if (!IsSwaying) CaptureRest(); // the plant may have been re-placed since the last swing
            Vector3 direction = distance > 1e-4f ? away / distance : Vector3.forward;
            Vector3 worldAxis = Vector3.Cross(Vector3.up, direction);
            axis = transform.parent != null ? transform.parent.InverseTransformDirection(worldAxis) : worldAxis;
            // Close notes hit hard, far ones still noticeably (sqrt falloff).
            float strength = Mathf.Sqrt(1f - distance / radius);
            amplitude = Mathf.Max(amplitude * DecayAt(time), strength);
            time = 0f;
        }

        /// Advances the reaction (public for tests; Update calls it).
        public void Step(float deltaTime)
        {
            if (amplitude <= 0f) return;
            time += deltaTime;
            if (time >= duration)
            {
                Settle();
                return;
            }

            float phase = 2f * Mathf.PI * Swings * time / duration;
            float decay = amplitude * DecayAt(time);
            // Kick: the first swing starts at full tilt, so the hit reads at once.
            CurrentAngle = maxAngle * decay * Mathf.Cos(phase);
            transform.localRotation = Quaternion.AngleAxis(CurrentAngle, axis) * rest;

            // Squash on the hit, stretch on the rebound - volume roughly kept.
            CurrentSquash = squash * decay * Mathf.Cos(2f * phase);
            float y = 1f - CurrentSquash;
            float xz = 1f + 0.5f * CurrentSquash;
            transform.localScale = new Vector3(restScale.x * xz, restScale.y * y, restScale.z * xz);

            float flashTime = time / Mathf.Max(0.01f, duration * FlashShare);
            CurrentFlash = flashTime < 1f ? flashStrength * amplitude * (1f - flashTime) * (1f - flashTime) : 0f;
            ApplyColor(CurrentFlash);
        }

        private float DecayAt(float t) => Mathf.Exp(-3f * t / Mathf.Max(0.01f, duration));

        private void CaptureRest()
        {
            rest = transform.localRotation;
            restScale = transform.localScale;

            properties ??= new MaterialPropertyBlock();
            renderers.Clear();
            restColors.Clear();
            hadColor.Clear();
            GetComponentsInChildren(true, renderers);
            foreach (Renderer target in renderers)
            {
                target.GetPropertyBlock(properties);
                bool own = properties.HasColor(BaseColorId) || properties.HasColor(ColorId);
                hadColor.Add(own);
                restColors.Add(own ? (properties.HasColor(BaseColorId) ? properties.GetColor(BaseColorId) : properties.GetColor(ColorId))
                                   : MaterialColor(target.sharedMaterial));
            }
        }

        private static Color MaterialColor(Material material)
        {
            if (material == null) return Color.white;
            if (material.HasProperty(BaseColorId)) return material.GetColor(BaseColorId);
            if (material.HasProperty(ColorId)) return material.GetColor(ColorId);
            return Color.white;
        }

        private void ApplyColor(float flash)
        {
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer target = renderers[i];
                if (target == null) continue;
                Color color = Color.Lerp(restColors[i], flashColor, flash);
                color.a = restColors[i].a;
                target.GetPropertyBlock(properties);
                properties.SetColor(BaseColorId, color);
                properties.SetColor(ColorId, color);
                target.SetPropertyBlock(properties);
            }
        }

        private void Settle()
        {
            amplitude = 0f;
            CurrentAngle = 0f;
            CurrentSquash = 0f;
            CurrentFlash = 0f;
            transform.localRotation = rest;
            transform.localScale = restScale;
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer target = renderers[i];
                if (target == null) continue;
                target.GetPropertyBlock(properties);
                if (hadColor[i])
                {
                    properties.SetColor(BaseColorId, restColors[i]);
                    properties.SetColor(ColorId, restColors[i]);
                    target.SetPropertyBlock(properties);
                }
                else
                {
                    target.SetPropertyBlock(null); // back to the material's own color
                }
            }
        }
    }
}
