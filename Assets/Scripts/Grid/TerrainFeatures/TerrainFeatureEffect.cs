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
    /// What effects can listen to (ticket 0090, Phase 5): NotePlayed with the
    /// world position whenever a block's trigger fires - i.e. a note of the
    /// track's music is played there (BlockTrigger.AnyFired). Other sources
    /// (a beat clock, the audio system) can raise it too (RaiseNote).
    /// </summary>
    public static class TerrainFeatureEvents
    {
        public static event Action<Vector3> NotePlayed;

        public static void RaiseNote(Vector3 worldPosition) => NotePlayed?.Invoke(worldPosition);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Hook()
        {
            NotePlayed = null; // fresh listeners per Play (domain reload may be off)
            BlockTrigger.AnyFired -= OnTrigger;
            BlockTrigger.AnyFired += OnTrigger;
        }

        private static void OnTrigger(BlockTrigger trigger)
        {
            if (trigger != null) RaiseNote(trigger.transform.position);
        }
    }
}
