using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>Runtime part of TerrainNoteSwayEffect: a damped swing around the plant's foot.</summary>
    public sealed class TerrainNoteSway : MonoBehaviour
    {
        private const float Swings = 2.5f; // back-and-forth swings over the duration

        [SerializeField] private float radius = 1.8f;
        [SerializeField] private float maxAngle = 7f;
        [SerializeField] private float duration = 0.9f;
        private Quaternion rest;
        private bool hasRest;
        private Vector3 axis = Vector3.right; // parent-local, horizontal
        private float amplitude;
        private float time;

        public float CurrentAngle { get; private set; }
        public bool IsSwaying => amplitude > 0f;

        public void Configure(float reactRadius, float angle, float swayDuration)
        {
            radius = reactRadius;
            maxAngle = angle;
            duration = swayDuration;
        }

        private void OnEnable() => TerrainFeatureEvents.NotePlayed += React;

        private void OnDisable()
        {
            TerrainFeatureEvents.NotePlayed -= React;
            if (hasRest) transform.localRotation = rest;
            amplitude = 0f;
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

            if (!hasRest) { rest = transform.localRotation; hasRest = true; }
            Vector3 direction = distance > 1e-4f ? away / distance : Vector3.forward;
            Vector3 worldAxis = Vector3.Cross(Vector3.up, direction);
            axis = transform.parent != null ? transform.parent.InverseTransformDirection(worldAxis) : worldAxis;
            amplitude = Mathf.Max(amplitude * DecayAt(time), maxAngle * (1f - distance / radius));
            time = 0f;
        }

        /// Advances the swing (public for tests; Update calls it).
        public void Step(float deltaTime)
        {
            if (amplitude <= 0f) return;
            time += deltaTime;
            if (time >= duration)
            {
                amplitude = 0f;
                CurrentAngle = 0f;
                transform.localRotation = rest;
                return;
            }
            CurrentAngle = amplitude * DecayAt(time) * Mathf.Sin(2f * Mathf.PI * Swings * time / duration + 0.5f * Mathf.PI);
            transform.localRotation = Quaternion.AngleAxis(CurrentAngle, axis) * rest;
        }

        private float DecayAt(float t) => Mathf.Exp(-3f * t / Mathf.Max(0.01f, duration));
    }
}
