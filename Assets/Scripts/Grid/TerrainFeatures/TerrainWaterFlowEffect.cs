using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Example effect (ticket 0090, Phase 5): the water of a river flows - a
    /// soft ripple pattern moves downstream along the water's V coordinate
    /// (distance along the river, see TerrainRiverGeometry.BuildRibbon).
    /// Works with the default water (no material needed); a custom water
    /// material keeps its own look and just gets its texture offset moved.
    /// </summary>
    [CreateAssetMenu(menuName = "MarbleOrchestra/Terrain Feature Effect/Fließendes Wasser", fileName = "Wasser fließt")]
    public sealed class TerrainWaterFlowEffect : TerrainFeatureEffect
    {
        [Tooltip("Fließgeschwindigkeit (Welteinheiten pro Sekunde, 1 Feld = 1,2).")]
        [Min(0f)] public float speed = 0.25f;
        [Tooltip("Wie oft sich das Wellenmuster pro Welteinheit entlang des Flusses wiederholt.")]
        [Min(0.01f)] public float rippleScale = 1.5f;
        [Tooltip("Wie deutlich die Wellen hell und dunkel werden (0 = unsichtbar, 1 = stark). Nur beim Standard-Wasser ohne eigenes Material.")]
        [Range(0f, 1f)] public float rippleStrength = 0.18f;

        public override bool AppliesTo(TerrainFeaturePart part) => part == TerrainFeaturePart.Water;

        public override void Attach(TerrainFeatureView view)
        {
            TerrainWaterFlow flow = view.gameObject.AddComponent<TerrainWaterFlow>();
            flow.Configure(speed, rippleScale, view.Definition == null || view.Definition.WaterMaterial == null ? rippleStrength : 0f);
        }
    }
}
