using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Example effect (ticket 0090, Phase 5): the water of a river flows - a
    /// soft ripple pattern moves downstream along the water's V coordinate
    /// (distance along the river, see TerrainRiverGeometry.BuildRibbon).
    /// Works with the default water (no material needed); a custom water
    /// material keeps its own look and just gets its texture offset moved.
    /// "Nur mit Musik": the water stands still and flows only with matching
    /// notes (by default the bass) - fast at once, then slower until the
    /// note has faded.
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

        [Header("Musik")]
        [Tooltip("An: Das Wasser steht still und fließt nur, wenn ein passender Ton gespielt wird – erst schnell, dann immer langsamer, bis der Ton verklungen ist. Erst der nächste passende Ton lässt es weiterfließen. Aus: Es fließt gleichmäßig mit „Speed“.")]
        public bool onlyWithMusic = true;
        [Tooltip("Welche Töne das Wasser antreiben: alle, deren Klang (Audio-Clip) diesen Text im Namen hat, z. B. „Bass“ für Bass_E, Bass_Dis … Leer = jeder Ton.")]
        public string soundFilter = "Bass";
        [Tooltip("Fließgeschwindigkeit direkt beim Ton (Welteinheiten pro Sekunde); sie sinkt bis zum Verklingen auf 0.")]
        [Min(0f)] public float pulseSpeed = 0.9f;

        public override bool AppliesTo(TerrainFeaturePart part) => part == TerrainFeaturePart.Water;

        public override void Attach(TerrainFeatureView view)
        {
            TerrainWaterFlow flow = view.gameObject.AddComponent<TerrainWaterFlow>();
            flow.Configure(speed, rippleScale, view.Definition == null || view.Definition.WaterMaterial == null ? rippleStrength : 0f);
            if (onlyWithMusic) flow.ConfigureMusic(pulseSpeed, soundFilter);
        }
    }
}
