using System;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Extension point for visual effects on terrain features (ticket 0090,
    /// Phase 5): a reusable asset listed on a TerrainFeatureDefinition
    /// (Effects). Whenever the renderer draws an object of that type - a
    /// tree, a river's water or its bed - it calls Attach for every effect
    /// that applies to that part; the effect adds whatever it needs to the
    /// object (a component, a particle system, a light). The data never
    /// changes; effects are pure decoration and vanish with the object.
    ///
    /// Write a new effect: derive from this class, add
    /// [CreateAssetMenu], create an asset, list it on the definition. Time
    /// comes from Unity (Update), music from TerrainFeatureEvents.
    /// Examples: TerrainWaterFlowEffect, TerrainNoteSwayEffect.
    /// </summary>
    public abstract class TerrainFeatureEffect : ScriptableObject
    {
        public abstract bool AppliesTo(TerrainFeaturePart part);

        /// Called once per drawn object (also in editor previews - add only
        /// components that do their work at runtime, in Update/OnEnable).
        public abstract void Attach(TerrainFeatureView view);
    }

    /// <summary>
    /// One played note, for effects that care what was played: where, the
    /// sound (null if unknown) and how long it rings (the clip's length).
    /// </summary>
    public struct TerrainNote
    {
        public Vector3 Position;
        public AudioClip Clip;
        public float Duration;

        public string SoundName => Clip != null ? Clip.name : string.Empty;

        /// True if the sound's name contains `filter` (case ignored) - an
        /// empty filter matches every note.
        public bool Matches(string filter) =>
            string.IsNullOrEmpty(filter) || SoundName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// What effects can listen to (ticket 0090, Phase 5): NotePlayed with the
    /// world position whenever a block's trigger fires - i.e. a note of the
    /// track's music is played there (BlockTrigger.AnyFired) - and NoteStarted
    /// with the sound and its length as well. Other sources (a beat clock,
    /// the audio system) can raise them too (RaiseNote).
    /// </summary>
    public static class TerrainFeatureEvents
    {
        public const float DefaultNoteDuration = 1f; // a note without a known clip

        public static event Action<Vector3> NotePlayed;
        public static event Action<TerrainNote> NoteStarted;

        public static void RaiseNote(Vector3 worldPosition) =>
            RaiseNote(new TerrainNote { Position = worldPosition, Duration = DefaultNoteDuration });

        public static void RaiseNote(TerrainNote note)
        {
            NotePlayed?.Invoke(note.Position);
            NoteStarted?.Invoke(note);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Hook()
        {
            NotePlayed = null; // fresh listeners per Play (domain reload may be off)
            NoteStarted = null;
            BlockTrigger.AnyFired -= OnTrigger;
            BlockTrigger.AnyFired += OnTrigger;
        }

        private static void OnTrigger(BlockTrigger trigger)
        {
            if (trigger == null) return;
            AudioClip clip = trigger.TryGetComponent(out TrackBlock block) ? block.Definition.AudioEvent : null;
            RaiseNote(new TerrainNote
            {
                Position = trigger.transform.position,
                Clip = clip,
                Duration = clip != null && clip.length > 0f ? clip.length : DefaultNoteDuration
            });
        }
    }
}
