using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The single effect a cell had before effects could be combined (see
    /// 0068). Only read to migrate old level data into CellVisualEffect's
    /// slots (see CellVisualEffect.OnAfterDeserialize) - keep the values
    /// and their order, saved assets store them as indices.
    /// </summary>
    public enum VisualEffectType
    {
        None,
        SubLevelColorFlash,
        BlockColorFlash,
        SubLevelEnergyWave, // Flash + Wave + Resonance in one - split into the three slots on load
    }

    /// Which blocks a Color Flash recolors.
    public enum ColorFlashScope
    {
        SubLevel, // every TrackBlock of the triggering cell's SubLevel
        Block, // only the triggering cell's own block(s)
    }

    /// <summary>
    /// Color Flash: the blocks jump to Color, then lerp back to their own
    /// base color over Duration. Its color also becomes an instrument
    /// cell's block color (LevelData.GetInstrumentColorAt).
    /// </summary>
    [System.Serializable]
    public class ColorFlashEffect
    {
        [SerializeField] private bool enabled;
        [SerializeField] private ColorFlashScope scope = ColorFlashScope.SubLevel;
        [SerializeField] private Color color = Color.white;
        [SerializeField, Min(0.01f)] private float duration = 0.4f; // seconds from the flash peak back to the base color

        public bool Enabled { get => enabled; set => enabled = value; }
        public ColorFlashScope Scope { get => scope; set => scope = value; }
        public Color Color { get => color; set => color = value; }
        public float Duration { get => Mathf.Max(0.01f, duration); set => duration = Mathf.Max(0.01f, value); }
    }

    /// <summary>
    /// Flash: the triggering block's own block(s) light up bright and
    /// white-hot (HDR glow) and die down over Duration.
    /// </summary>
    [System.Serializable]
    public class GlowFlashEffect
    {
        [SerializeField] private bool enabled;
        [SerializeField] private Color color = new Color(0.6f, 0.85f, 1f);
        [SerializeField, Min(0f)] private float intensity = 4f; // HDR multiplier - above ~1 it reaches the bloom threshold
        [SerializeField, Min(0.01f)] private float duration = 0.15f;

        public bool Enabled { get => enabled; set => enabled = value; }
        public Color Color { get => color; set => color = value; }
        public float Intensity { get => Mathf.Max(0f, intensity); set => intensity = Mathf.Max(0f, value); }
        public float Duration { get => Mathf.Max(0.01f, duration); set => duration = Mathf.Max(0.01f, value); }
    }

    /// <summary>
    /// Wave: a glow + scale pulse travelling from the triggering cell
    /// across its SubLevel, nearest blocks first. Every block pulses for
    /// PulseDuration as the front reaches it (scale 1 -> 1+PulseStrength -> 1).
    /// </summary>
    [System.Serializable]
    public class GlowWaveEffect
    {
        [SerializeField] private bool enabled;
        [SerializeField] private Color color = new Color(0.25f, 0.6f, 1f);
        [SerializeField, Min(0f)] private float intensity = 2.5f;
        [SerializeField, Min(0.1f)] private float propagationSpeed = 12f; // cells per second
        [SerializeField, Range(0f, 0.25f)] private float pulseStrength = 0.04f;
        [SerializeField, Min(0.05f)] private float pulseDuration = 0.3f; // seconds of one block's pulse

        public bool Enabled { get => enabled; set => enabled = value; }
        public Color Color { get => color; set => color = value; }
        public float Intensity { get => Mathf.Max(0f, intensity); set => intensity = Mathf.Max(0f, value); }
        public float PropagationSpeed { get => Mathf.Max(0.1f, propagationSpeed); set => propagationSpeed = Mathf.Max(0.1f, value); }
        public float PulseStrength { get => Mathf.Clamp(pulseStrength, 0f, 0.25f); set => pulseStrength = Mathf.Clamp(value, 0f, 0.25f); }
        public float PulseDuration { get => Mathf.Max(0.05f, pulseDuration); set => pulseDuration = Mathf.Max(0.05f, value); }
    }

    /// <summary>
    /// Resonance: the whole SubLevel swells to a strong glow at once, then
    /// fades back to its base look over FadeDuration. Starts Delay seconds
    /// after the trigger - plus, with AfterWave, once the same cell's Wave
    /// has crossed the SubLevel.
    /// </summary>
    [System.Serializable]
    public class ResonanceEffect
    {
        [SerializeField] private bool enabled;
        [SerializeField] private Color color = new Color(0.25f, 0.6f, 1f);
        [SerializeField, Min(0f)] private float intensity = 3f;
        [SerializeField, Min(0.01f)] private float fadeDuration = 0.6f;
        [SerializeField, Min(0f)] private float delay;
        [SerializeField] private bool afterWave = true;

        public bool Enabled { get => enabled; set => enabled = value; }
        public Color Color { get => color; set => color = value; }
        public float Intensity { get => Mathf.Max(0f, intensity); set => intensity = Mathf.Max(0f, value); }
        public float FadeDuration { get => Mathf.Max(0.01f, fadeDuration); set => fadeDuration = Mathf.Max(0.01f, value); }
        public float Delay { get => Mathf.Max(0f, delay); set => delay = Mathf.Max(0f, value); }
        public bool AfterWave { get => afterWave; set => afterWave = value; }
    }

    /// <summary>
    /// The visual effects bound to a grid cell (see 0068) - authored in
    /// the Level Grid Editor's Visuals tab, independent of the cell's
    /// content (sound/instrument). Every effect is a slot of its own that
    /// is ticked on or off, so they combine freely; all of them fire
    /// whenever the marble triggers that cell's block.
    /// New effects: add a slot class + field here, its fields in the
    /// editor's DrawEffectFields and its playback in BlockVisualEffectSystem.
    /// Unity never stores null for a [Serializable] class in a list - it
    /// stores a default-constructed one, i.e. all slots off (IsSet false).
    /// </summary>
    [System.Serializable]
    public class CellVisualEffect : ISerializationCallbackReceiver
    {
        [SerializeField] private ColorFlashEffect colorFlash = new ColorFlashEffect();
        [SerializeField] private GlowFlashEffect flash = new GlowFlashEffect();
        [SerializeField] private GlowWaveEffect wave = new GlowWaveEffect();
        [SerializeField] private ResonanceEffect resonance = new ResonanceEffect();

        // Pre-slot data (one effect per cell) - migrated on load, then cleared.
        [SerializeField, HideInInspector] private VisualEffectType type = VisualEffectType.None;
        [SerializeField, HideInInspector] private Color flashColor = Color.white;
        [SerializeField, HideInInspector] private float duration = 0.4f;
        [SerializeField, HideInInspector] private LegacyEnergyWave energyWave;

        [System.Serializable]
        private class LegacyEnergyWave
        {
            public Color glowColor = new Color(0.25f, 0.6f, 1f);
            public float intensity = 2.5f;
            public float propagationSpeed = 12f;
            public float pulseStrength = 0.04f;
            public float fadeDuration = 0.6f;
        }

        public ColorFlashEffect ColorFlash => colorFlash ?? (colorFlash = new ColorFlashEffect());
        public GlowFlashEffect Flash => flash ?? (flash = new GlowFlashEffect());
        public GlowWaveEffect Wave => wave ?? (wave = new GlowWaveEffect());
        public ResonanceEffect Resonance => resonance ?? (resonance = new ResonanceEffect());

        public bool IsSet => ColorFlash.Enabled || Flash.Enabled || Wave.Enabled || Resonance.Enabled;

        public CellVisualEffect() { }

        public CellVisualEffect Clone() => JsonUtility.FromJson<CellVisualEffect>(JsonUtility.ToJson(this));

        public bool SameAs(CellVisualEffect other) => other != null && JsonUtility.ToJson(other) == JsonUtility.ToJson(this);

        public void OnBeforeSerialize() { }

        public void OnAfterDeserialize()
        {
            if (type == VisualEffectType.None) return;

            switch (type)
            {
                case VisualEffectType.SubLevelColorFlash:
                case VisualEffectType.BlockColorFlash:
                    ColorFlash.Enabled = true;
                    ColorFlash.Scope = type == VisualEffectType.BlockColorFlash ? ColorFlashScope.Block : ColorFlashScope.SubLevel;
                    ColorFlash.Color = flashColor;
                    ColorFlash.Duration = duration;
                    break;
                case VisualEffectType.SubLevelEnergyWave:
                    LegacyEnergyWave old = energyWave ?? new LegacyEnergyWave();
                    Flash.Enabled = true;
                    Flash.Color = Color.Lerp(old.glowColor, Color.white, 0.6f);
                    Flash.Intensity = old.intensity * 1.6f;
                    Wave.Enabled = true;
                    Wave.Color = old.glowColor;
                    Wave.Intensity = old.intensity * 0.8f;
                    Wave.PropagationSpeed = old.propagationSpeed;
                    Wave.PulseStrength = old.pulseStrength;
                    Resonance.Enabled = true;
                    Resonance.Color = old.glowColor;
                    Resonance.Intensity = old.intensity;
                    Resonance.FadeDuration = old.fadeDuration;
                    Resonance.AfterWave = true;
                    break;
            }

            type = VisualEffectType.None;
            energyWave = null;
        }
    }

    /// <summary>
    /// Optional look of every TrackBlock in an area (see 0068/0074) - a
    /// SubLevel's own, or the level-wide one for cells outside any
    /// SubLevel: a base color and/or a material for the block body, plus
    /// an optional groove material. All off/empty by default, so levels
    /// authored before this keep their card-/override-derived block
    /// colors unchanged.
    /// A body material replaces the cards' colors; a base color (or a
    /// card-less cell's own Block Color) still tints it, through a copy
    /// with that _BaseColor (see TrackBlockSpawner.ResolveBlockMaterial).
    /// </summary>
    [System.Serializable]
    public class BlockColorSettings
    {
        [SerializeField] private bool useBaseColor;
        [SerializeField] private Color baseColor = new Color(0.30f, 0.45f, 0.20f); // TrackBlockSpawner's own default terrain color (see 0032)
        [SerializeField] private Material material; // block body (shoulders, walls, rounded rim) - null = plain color material
        [SerializeField] private Material grooveMaterial; // rollable groove - null = TrackBlockSpawner's global groove color

        public bool UseBaseColor => useBaseColor;
        public Color BaseColor => baseColor;
        public Material Material => material;
        public Material GrooveMaterial => grooveMaterial;

        public void Set(bool use, Color color)
        {
            useBaseColor = use;
            baseColor = color;
        }

        public void SetMaterials(Material bodyMaterial, Material groove)
        {
            material = bodyMaterial;
            grooveMaterial = groove;
        }
    }
}
