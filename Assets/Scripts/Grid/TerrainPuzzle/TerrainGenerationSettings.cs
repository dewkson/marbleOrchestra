using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Every knob of the terrain puzzle's generation (see TerrainGenerator).
    /// Deterministic: the same level + the same settings always produce the
    /// exact same terrain and block heights, so the original landscape can
    /// always be rebuilt. Lengths are in CELLS unless noted, heights in
    /// world units (same as TrackBlockSpawner's heights).
    /// </summary>
    [System.Serializable]
    public class TerrainGenerationSettings
    {
        [Tooltip("Seed of all random decisions (drops, noise, river course). Same seed = same terrain.")]
        public int seed = 1;

        [Tooltip("Height samples per block edge (incl. both corners). Neighbouring blocks share their edge samples - that is why they fit seamlessly in the original.")]
        [Range(3, 33)] public int samplesPerEdge = 9;

        [Header("Track Drops")]
        [Tooltip("Height of one drop step (world units). A block's drop is a whole multiple of it, so blocks with the same drop are exactly interchangeable.")]
        [Min(0.01f)] public float heightStep = 0.1f;
        [Tooltip("Chance that a normal track block (not start/goal/trigger) gets a drop in the original.")]
        [Range(0f, 1f)] public float dropChance = 0.35f;
        [Tooltip("Maximum drop of a block, in steps.")]
        [Range(1, 4)] public int maxDropSteps = 2;
        [Tooltip("Lowest allowed groove height (world units). Drops that would take the track below it are not handed out; a player arrangement below it is invalid.")]
        public float minTrackHeight = 0.15f;
        [Tooltip("Start height for cells without their own height / SubLevel height (matches TrackBlockSpawner.startHeight).")]
        public float defaultStartHeight = 1f;

        [Header("Landscape")]
        [Tooltip("Half width of the flat corridor around the groove (cells).")]
        [Range(0.05f, 0.5f)] public float trackCorridorHalfWidth = 0.28f;
        [Tooltip("Distance over which the terrain blends from the corridor into the open landscape (cells).")]
        [Range(0.05f, 2f)] public float blendDistance = 0.5f;
        [Tooltip("Strength of hills/hollows away from the track (world units).")]
        [Min(0f)] public float noiseAmplitude = 0.35f;
        [Tooltip("Size of the landforms: noise waves per cell.")]
        [Min(0.01f)] public float noiseFrequency = 0.45f;
        [Tooltip("Above this (normalized) noise value, terrain becomes mountain.")]
        [Range(0f, 1f)] public float mountainThreshold = 0.45f;
        [Tooltip("Below this (negative, normalized) noise value, a lake forms.")]
        [Range(0f, 1f)] public float lakeThreshold = 0.35f;
        [Tooltip("Lowest allowed terrain point (world units) - the blocks stand on a shared ground plane at 0.")]
        public float minTerrainHeight = 0.03f;

        [Header("River")]
        public bool river = true;
        [Tooltip("Half width of the river bed (cells).")]
        [Range(0.05f, 1f)] public float riverWidth = 0.22f;
        [Tooltip("Depth of the river bed (world units).")]
        [Min(0f)] public float riverDepth = 0.2f;
        [Tooltip("Amplitude of the river meanders (cells).")]
        [Min(0f)] public float riverMeander = 0.8f;

        public int Resolution => Mathf.Clamp(samplesPerEdge, 3, 33);

        public TerrainGenerationSettings Clone() => (TerrainGenerationSettings)MemberwiseClone();
    }
}
