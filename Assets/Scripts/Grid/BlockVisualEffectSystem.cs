using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Plays the per-cell visual effects authored in the Level Grid
    /// Editor's Visuals tab (see 0068, CellVisualEffect). Listens to every
    /// block's trigger through the static BlockTrigger.AnyFired, looks up
    /// the triggered cell's effects in the level and runs every ticked
    /// one - so an instrument still drives the visuals, but neither the
    /// content asset nor the block prefab knows anything about them.
    /// Color Flash: the blocks of the SubLevel (or only the triggering
    /// cell's, scope Block) jump to the flash color and lerp back to their
    /// own base color - track, preview and filler blocks alike, except
    /// blocked cells.
    /// Flash: the triggering cell's block(s) glow up white-hot and die down.
    /// Wave: a glow + scale pulse travels outward from the triggering cell
    /// across its SubLevel, nearest blocks first.
    /// Resonance: the whole SubLevel swells to a strong glow and fades
    /// out - with AfterWave once the cell's own Wave has crossed it.
    /// A new trigger restarts an effect of the same kind on the same area.
    /// The color goes through a MaterialPropertyBlock on the block's main
    /// material slot only (index 0 - shoulders/walls), since
    /// TrackBlockSpawner shares one Material between many blocks; the
    /// groove keeps its own color.
    /// Combining: the Color Flashes are applied first each frame; every
    /// glow effect touching a block is then summed on top of that color
    /// (the strongest scale pulse wins), so nothing overrides anything.
    /// Added automatically by TrackBlockSpawner, no scene setup needed.
    /// </summary>
    [DisallowMultipleComponent]
    public class BlockVisualEffectSystem : MonoBehaviour
    {
        private const int MainMaterialIndex = 0;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"); // URP/Lit
        private static readonly int ColorId = Shader.PropertyToID("_Color"); // Standard fallback
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private const string EmissionKeyword = "_EMISSION";

        // Curve shapes between the authored values.
        private const float FlashWhite = 0.6f; // how far the Flash is pushed towards white at its peak
        private const float WaveAttack = 0.2f; // share of a block's pulse spent lighting up
        private const float ResonanceRise = 0.12f; // seconds the SubLevel takes to swell to the resonance peak
        private const float WaveSpanForResonance = 0.6f; // AfterWave: the resonance swells once the last block's pulse is this far through

        private class ColorFlash
        {
            public RectInt Area;
            public Color Color;
            public float Duration;
            public float Elapsed;
            public readonly List<TrackBlock> Blocks = new List<TrackBlock>();
        }

        private enum GlowKind { Flash, Wave, Resonance }

        private struct GlowBlock
        {
            public TrackBlock Block;
            public float Delay; // seconds after the trigger this block's part starts
        }

        /// One running Flash, Wave or Resonance.
        private class GlowEffect
        {
            public GlowKind Kind;
            public RectInt Area;
            public Color Color;
            public float Intensity;
            public float Duration; // Flash: its length, Wave: one block's pulse, Resonance: the fade
            public float PulseStrength; // Wave only
            public float Elapsed;
            public float End;
            public readonly List<GlowBlock> Blocks = new List<GlowBlock>();
        }

        /// Every glow effect touching one block this frame, summed.
        private struct GlowSum
        {
            public float Glow; // sum of the effects' glow (0..1 each)
            public Color WeightedColor; // sum of color * glow
            public float Boost; // sum of intensity * glow
            public float Scale; // strongest pulse
        }

        private TrackBlockSpawner spawner;
        private PathGrid grid;
        private readonly List<ColorFlash> flashes = new List<ColorFlash>();
        private readonly List<GlowEffect> glows = new List<GlowEffect>();
        private MaterialPropertyBlock properties;

        private readonly List<TrackBlock> collectBuffer = new List<TrackBlock>();
        private readonly Dictionary<TrackBlock, Color> flashColorsThisFrame = new Dictionary<TrackBlock, Color>();
        private readonly Dictionary<TrackBlock, GlowSum> glowSums = new Dictionary<TrackBlock, GlowSum>();
        private readonly Dictionary<TrackBlock, Vector3> restScales = new Dictionary<TrackBlock, Vector3>(); // scale of every block a glow effect holds, from before it touched it
        private HashSet<TrackBlock> glowBlocksLastFrame = new HashSet<TrackBlock>();
        private HashSet<TrackBlock> glowBlocksThisFrame = new HashSet<TrackBlock>();

        public void Init(TrackBlockSpawner owner, PathGrid pathGrid)
        {
            spawner = owner;
            grid = pathGrid;
        }

        private void Awake()
        {
            properties = new MaterialPropertyBlock();
        }

        private void OnEnable()
        {
            BlockTrigger.AnyFired += HandleFired;
        }

        private void OnDisable()
        {
            BlockTrigger.AnyFired -= HandleFired;
            foreach (ColorFlash flash in flashes) ResetBlocks(flash);
            flashes.Clear();

            foreach (TrackBlock block in glowBlocksLastFrame) ResetGlowBlock(block, clearColor: true);
            glowBlocksLastFrame.Clear();
            glows.Clear();
            restScales.Clear();
        }

        private void HandleFired(BlockTrigger trigger)
        {
            if (grid == null || spawner == null || trigger == null) return;
            if (!trigger.TryGetComponent(out TrackBlock block)) return;

            Vector2Int coord = block.Definition.Coord;
            CellVisualEffect effect = grid.GetVisualEffect(coord);
            if (effect == null) return;

            RectInt subLevelArea = grid.GetVisualEffectArea(coord);
            RectInt cellArea = new RectInt(coord.x, coord.y, 1, 1); // only the blocks standing on this very cell

            if (effect.ColorFlash.Enabled)
            {
                StartColorFlash(effect.ColorFlash.Scope == ColorFlashScope.Block ? cellArea : subLevelArea, effect.ColorFlash);
            }

            if (effect.Flash.Enabled) StartFlash(cellArea, effect.Flash);

            float waveSpan = 0f;
            if (effect.Wave.Enabled) waveSpan = StartWave(subLevelArea, coord, effect.Wave);

            if (effect.Resonance.Enabled)
            {
                float delay = effect.Resonance.Delay + (effect.Resonance.AfterWave ? waveSpan : 0f);
                StartResonance(subLevelArea, effect.Resonance, delay);
            }
        }

        // ---- Color Flash ----

        private void StartColorFlash(RectInt area, ColorFlashEffect effect)
        {
            ColorFlash flash = flashes.Find(f => f.Area.Equals(area));
            if (flash == null)
            {
                flash = new ColorFlash { Area = area };
                flashes.Add(flash);
            }

            flash.Color = effect.Color;
            flash.Duration = effect.Duration;
            flash.Elapsed = 0f;
            // Re-collected on every trigger - tracks are rebuilt between
            // plays. Every block of the area flashes, the filler terrain
            // of free cells included - only blocked cells keep their color.
            spawner.CollectBlocksInArea(area, flash.Blocks);
            flash.Blocks.RemoveAll(b => b == null || grid.IsBlocked(b.Definition.Coord));
            Apply(flash, 0f);
        }

        private void LateUpdate()
        {
            flashColorsThisFrame.Clear();

            for (int i = flashes.Count - 1; i >= 0; i--)
            {
                ColorFlash flash = flashes[i];
                flash.Elapsed += Time.deltaTime;
                float t = Mathf.Clamp01(flash.Elapsed / flash.Duration);

                if (t >= 1f)
                {
                    ResetBlocks(flash);
                    flashes.RemoveAt(i);
                    continue;
                }

                Apply(flash, t);
            }

            UpdateGlows();
        }

        /// t = 0: full flash color, t = 1: the block's own base color.
        private void Apply(ColorFlash flash, float t)
        {
            foreach (TrackBlock block in flash.Blocks)
            {
                if (block == null || !block.TryGetComponent(out MeshRenderer renderer)) continue;

                Color color = Color.Lerp(flash.Color, BaseColor(block.Material), t);
                properties.Clear();
                properties.SetColor(BaseColorId, color);
                properties.SetColor(ColorId, color);
                renderer.SetPropertyBlock(properties, MainMaterialIndex);
                flashColorsThisFrame[block] = color; // glow effects on the same block shine on top of this
            }
        }

        /// An empty property block removes the override, so the block shows its own material again.
        private void ResetBlocks(ColorFlash flash)
        {
            if (properties == null) return;
            properties.Clear();
            foreach (TrackBlock block in flash.Blocks)
            {
                if (block == null) continue;
                if (block.TryGetComponent(out MeshRenderer renderer)) renderer.SetPropertyBlock(properties, MainMaterialIndex);
            }
        }

        // ---- Flash / Wave / Resonance ----

        private GlowEffect Restart(GlowKind kind, RectInt area, Color color, float intensity, float duration)
        {
            GlowEffect glow = glows.Find(g => g.Kind == kind && g.Area.Equals(area));
            if (glow == null)
            {
                glow = new GlowEffect { Kind = kind, Area = area };
                glows.Add(glow);
            }

            glow.Color = color;
            glow.Intensity = intensity;
            glow.Duration = duration;
            glow.PulseStrength = 0f;
            glow.Elapsed = 0f;
            glow.Blocks.Clear();
            return glow;
        }

        /// Collects the area's blocks (blocked cells excepted) into collectBuffer and remembers their rest scale.
        private void CollectGlowBlocks(RectInt area)
        {
            spawner.CollectBlocksInArea(area, collectBuffer);
            collectBuffer.RemoveAll(b => b == null || grid.IsBlocked(b.Definition.Coord));
            foreach (TrackBlock block in collectBuffer)
            {
                if (!restScales.ContainsKey(block)) restScales[block] = block.transform.localScale;
            }
        }

        private void StartFlash(RectInt cellArea, GlowFlashEffect effect)
        {
            GlowEffect glow = Restart(GlowKind.Flash, cellArea, effect.Color, effect.Intensity, effect.Duration);
            CollectGlowBlocks(cellArea);
            foreach (TrackBlock block in collectBuffer) glow.Blocks.Add(new GlowBlock { Block = block });
            glow.End = effect.Duration;
        }

        /// Returns the wave's span: seconds until the SubLevel-wide Resonance should swell (see AfterWave).
        private float StartWave(RectInt area, Vector2Int origin, GlowWaveEffect effect)
        {
            GlowEffect glow = Restart(GlowKind.Wave, area, effect.Color, effect.Intensity, effect.PulseDuration);
            glow.PulseStrength = effect.PulseStrength;
            CollectGlowBlocks(area);

            float maxDelay = 0f;
            foreach (TrackBlock block in collectBuffer)
            {
                float delay = Vector2Int.Distance(block.Definition.Coord, origin) / effect.PropagationSpeed;
                maxDelay = Mathf.Max(maxDelay, delay);
                glow.Blocks.Add(new GlowBlock { Block = block, Delay = delay });
            }

            glow.End = maxDelay + effect.PulseDuration;
            return maxDelay + effect.PulseDuration * WaveSpanForResonance;
        }

        private void StartResonance(RectInt area, ResonanceEffect effect, float delay)
        {
            GlowEffect glow = Restart(GlowKind.Resonance, area, effect.Color, effect.Intensity, effect.FadeDuration);
            CollectGlowBlocks(area);
            foreach (TrackBlock block in collectBuffer) glow.Blocks.Add(new GlowBlock { Block = block, Delay = delay });
            glow.End = delay + ResonanceRise + effect.FadeDuration;
        }

        private void UpdateGlows()
        {
            glowSums.Clear();
            glowBlocksThisFrame.Clear();

            for (int i = glows.Count - 1; i >= 0; i--)
            {
                GlowEffect glow = glows[i];
                glow.Elapsed += Time.deltaTime;
                if (glow.Elapsed >= glow.End)
                {
                    glows.RemoveAt(i);
                    continue; // its blocks are reset below, unless another effect still holds them
                }

                foreach (GlowBlock entry in glow.Blocks)
                {
                    if (entry.Block == null) continue;
                    Sample(glow, glow.Elapsed - entry.Delay, out float amount, out Color color, out float scale);

                    glowSums.TryGetValue(entry.Block, out GlowSum sum);
                    if (sum.Scale == 0f) sum.Scale = 1f;
                    sum.Glow += amount;
                    sum.WeightedColor += color * amount;
                    sum.Boost += glow.Intensity * amount;
                    sum.Scale = Mathf.Max(sum.Scale, scale);
                    glowSums[entry.Block] = sum;
                    glowBlocksThisFrame.Add(entry.Block);
                }
            }

            foreach (KeyValuePair<TrackBlock, GlowSum> pair in glowSums) ApplyGlow(pair.Key, pair.Value);

            // Blocks no glow effect touches any more get their own look
            // back - the color only if no Color Flash paints them this frame.
            foreach (TrackBlock block in glowBlocksLastFrame)
            {
                if (glowBlocksThisFrame.Contains(block)) continue;
                ResetGlowBlock(block, clearColor: block == null || !flashColorsThisFrame.ContainsKey(block));
            }

            HashSet<TrackBlock> swap = glowBlocksLastFrame;
            glowBlocksLastFrame = glowBlocksThisFrame;
            glowBlocksThisFrame = swap;
        }

        /// One block's part of an effect, `local` seconds after it started
        /// for that block: glow (0..1), its color and the scale factor.
        private static void Sample(GlowEffect glow, float local, out float amount, out Color color, out float scale)
        {
            amount = 0f;
            color = glow.Color;
            scale = 1f;
            if (local < 0f) return;

            switch (glow.Kind)
            {
                case GlowKind.Flash:
                {
                    float f = 1f - Mathf.Clamp01(local / glow.Duration);
                    f *= f;
                    amount = f;
                    color = Color.Lerp(glow.Color, Color.white, FlashWhite * f);
                    break;
                }
                case GlowKind.Wave:
                {
                    if (local >= glow.Duration) return;
                    float attack = glow.Duration * WaveAttack;
                    amount = local < attack
                        ? local / attack
                        : 1f - Mathf.SmoothStep(0f, 1f, (local - attack) / (glow.Duration - attack));
                    scale = 1f + glow.PulseStrength * Mathf.Sin(Mathf.PI * local / glow.Duration);
                    break;
                }
                case GlowKind.Resonance:
                {
                    amount = local < ResonanceRise
                        ? Mathf.SmoothStep(0f, 1f, local / ResonanceRise)
                        : 1f - Mathf.SmoothStep(0f, 1f, (local - ResonanceRise) / glow.Duration);
                    break;
                }
            }
            color.a = 1f;
        }

        private void ApplyGlow(TrackBlock block, GlowSum sum)
        {
            if (block == null) return;

            if (restScales.TryGetValue(block, out Vector3 rest)) block.transform.localScale = rest * sum.Scale;

            if (!block.TryGetComponent(out MeshRenderer renderer)) return;

            // Start from what the block would show without glow: a running
            // Color Flash's color, else its own material color.
            Color baseColor = flashColorsThisFrame.TryGetValue(block, out Color flashed) ? flashed : BaseColor(block.Material);
            Color glowColor = sum.Glow > 1e-4f ? sum.WeightedColor / sum.Glow : baseColor;
            glowColor.a = 1f;

            // Tint towards the glow color, then push it into HDR: above ~1
            // the lit result crosses the bloom threshold.
            Color color = Color.Lerp(baseColor, glowColor, Mathf.Clamp01(sum.Glow));
            float boost = 1f + sum.Boost;
            color = new Color(color.r * boost, color.g * boost, color.b * boost, baseColor.a);

            properties.Clear();
            properties.SetColor(BaseColorId, color);
            properties.SetColor(ColorId, color);

            // Emission adds a light-independent glow where the material has
            // emission switched on. The flat (planning-view) copies carry
            // their whole color in emission, so they are left alone.
            Material material = renderer.sharedMaterial; // slot 0 = MainMaterialIndex, without sharedMaterials' per-call array
            if (!block.FlatShaded && material != null && material.HasProperty(EmissionColorId) && material.IsKeywordEnabled(EmissionKeyword))
            {
                Color emission = material.GetColor(EmissionColorId) + glowColor * sum.Boost;
                emission.a = 1f;
                properties.SetColor(EmissionColorId, emission);
            }

            renderer.SetPropertyBlock(properties, MainMaterialIndex);
        }

        private void ResetGlowBlock(TrackBlock block, bool clearColor)
        {
            if (block == null)
            {
                restScales.Remove(block);
                return;
            }

            if (restScales.TryGetValue(block, out Vector3 rest))
            {
                block.transform.localScale = rest;
                restScales.Remove(block);
            }

            if (clearColor && properties != null && block.TryGetComponent(out MeshRenderer renderer))
            {
                properties.Clear();
                renderer.SetPropertyBlock(properties, MainMaterialIndex);
            }
        }

        private static Color BaseColor(Material material)
        {
            if (material == null) return Color.white;
            if (material.HasProperty(BaseColorId)) return material.GetColor(BaseColorId);
            if (material.HasProperty(ColorId)) return material.GetColor(ColorId);
            return Color.white;
        }
    }
}
