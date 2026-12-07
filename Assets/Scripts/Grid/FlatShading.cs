using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The flat, light-independent look of the 2D planning view (see
    /// 0077): the card blocks there are real TrackBlocks with the same
    /// materials as in 3D, just without light and shadow so the plan
    /// stays easy to read.
    /// Done with copies of the lit materials instead of an unlit shader:
    /// a copy keeps the same shader, but its base color is black (no
    /// diffuse light, no ambient, no shadow) and its emission carries the
    /// material's color and texture instead - on screen that is exactly
    /// the unlit color. Because it is still the lit shader, LitBlend can
    /// fade the light back in (base color up, emission down) while the
    /// blocks grow into 3D, instead of switching shaders in one frame.
    /// Specular highlights and environment reflections stay off on the
    /// copies; a block gets its original material back (ApplyLit) once
    /// it has fully grown.
    /// The copies need URP/Lit variants with _EMISSION,
    /// _SPECULARHIGHLIGHTS_OFF and _ENVIRONMENTREFLECTIONS_OFF -
    /// Resources/RuntimeLitFlat.mat keeps those in a player build (see
    /// RuntimeShaders for the same problem with the plain lit shader).
    /// A material without _BaseColor/_EmissionColor (not URP/Lit-like)
    /// is used as it is.
    /// </summary>
    public static class FlatShading
    {
        /// Name of TerrainDecoration's moss clumps: they keep their own lit
        /// material (their tint lives in a property block that would
        /// override the black base color) and are scaled in instead.
        public const string SkipObjectName = TerrainDecoration.ClumpName;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
        private static readonly int SpecularHighlightsId = Shader.PropertyToID("_SpecularHighlights");
        private static readonly int EnvironmentReflectionsId = Shader.PropertyToID("_EnvironmentReflections");

        private class Entry
        {
            public Material Lit;
            public Material Flat;
            public Color BaseColor;
            public float Smoothness;
            public float Metallic;
        }

        private static readonly Dictionary<Material, Entry> byLit = new Dictionary<Material, Entry>();
        private static readonly Dictionary<Material, Entry> byFlat = new Dictionary<Material, Entry>();
        private static readonly List<Renderer> rendererBuffer = new List<Renderer>();
        private static float litBlend;

        /// 0 = completely flat (planning view), 1 = lit like the original
        /// material (minus specular highlights). Shared by every copy -
        /// the planning card blocks and the 3D blocks are never visible
        /// at the same time (see MarbleController.PlayRoutine).
        public static float LitBlend => litBlend;

        public static void SetLitBlend(float blend)
        {
            litBlend = Mathf.Clamp01(blend);
            foreach (Entry entry in byLit.Values) ApplyBlend(entry);
        }

        /// The flat copy of `lit` (created once and cached), `lit` itself
        /// if it can't be shaded flat, or if it already is a flat copy.
        public static Material GetFlat(Material lit)
        {
            if (lit == null || byFlat.ContainsKey(lit)) return lit;
            if (byLit.TryGetValue(lit, out Entry cached) && cached.Flat != null) return cached.Flat;
            if (!lit.HasProperty(BaseColorId) || !lit.HasProperty(EmissionColorId)) return lit;

            Material flat = new Material(lit) { name = $"{lit.name} (flat)" };
            if (lit.HasProperty(BaseMapId) && flat.HasProperty(EmissionMapId))
            {
                flat.SetTexture(EmissionMapId, lit.GetTexture(BaseMapId));
            }
            flat.EnableKeyword("_EMISSION");
            flat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            if (flat.HasProperty(SpecularHighlightsId)) flat.SetFloat(SpecularHighlightsId, 0f);
            if (flat.HasProperty(EnvironmentReflectionsId)) flat.SetFloat(EnvironmentReflectionsId, 0f);
            flat.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
            flat.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");

            Entry entry = new Entry
            {
                Lit = lit,
                Flat = flat,
                BaseColor = lit.GetColor(BaseColorId),
                Smoothness = lit.HasProperty(SmoothnessId) ? lit.GetFloat(SmoothnessId) : 0f,
                Metallic = lit.HasProperty(MetallicId) ? lit.GetFloat(MetallicId) : 0f
            };
            byLit[lit] = entry;
            byFlat[flat] = entry;
            ApplyBlend(entry);
            return flat;
        }

        /// The original material behind a flat copy, or `material` itself.
        public static Material GetLit(Material material)
        {
            return material != null && byFlat.TryGetValue(material, out Entry entry) ? entry.Lit : material;
        }

        /// Switches every renderer under `root` (moss excepted, see
        /// SkipObjectName) to the flat copies of its materials.
        /// castShadows: false for the planning card blocks, which must not
        /// throw shadows onto the island around them; the growing 3D
        /// blocks keep theirs, so the shadows fade in with the light.
        public static void ApplyFlat(GameObject root, bool castShadows)
        {
            root.GetComponentsInChildren(true, rendererBuffer);
            foreach (Renderer renderer in rendererBuffer)
            {
                if (renderer.gameObject.name == SkipObjectName) continue;

                // A TrackBlock reassigns its materials on every Rebuild
                // (e.g. OnEnable) - it has to know it is flat.
                if (renderer.TryGetComponent(out TrackBlock block)) block.FlatShaded = true;
                renderer.sharedMaterials = Map(renderer.sharedMaterials, GetFlat);
                renderer.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
                renderer.receiveShadows = castShadows;
            }
        }

        /// Undoes ApplyFlat: every renderer under `root` gets its original
        /// materials back, with shadows.
        public static void ApplyLit(GameObject root)
        {
            root.GetComponentsInChildren(true, rendererBuffer);
            foreach (Renderer renderer in rendererBuffer)
            {
                if (renderer.gameObject.name == SkipObjectName) continue;

                if (renderer.TryGetComponent(out TrackBlock block)) block.FlatShaded = false;
                renderer.sharedMaterials = Map(renderer.sharedMaterials, GetLit);
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = true;
            }
        }

        private static Material[] Map(Material[] materials, System.Func<Material, Material> map)
        {
            for (int i = 0; i < materials.Length; i++) materials[i] = map(materials[i]);
            return materials;
        }

        private static void ApplyBlend(Entry entry)
        {
            if (entry.Flat == null || entry.Lit == null) return;

            Color baseColor = entry.BaseColor;
            Color litPart = Color.Lerp(Color.black, baseColor, litBlend);
            litPart.a = baseColor.a;
            Color emission = baseColor * (1f - litBlend);
            emission.a = 1f;

            entry.Flat.SetColor(BaseColorId, litPart);
            entry.Flat.SetColor(EmissionColorId, emission);
            if (entry.Flat.HasProperty(SmoothnessId)) entry.Flat.SetFloat(SmoothnessId, Mathf.Lerp(0f, entry.Smoothness, litBlend));
            if (entry.Flat.HasProperty(MetallicId)) entry.Flat.SetFloat(MetallicId, Mathf.Lerp(0f, entry.Metallic, litBlend));
        }
    }
}
