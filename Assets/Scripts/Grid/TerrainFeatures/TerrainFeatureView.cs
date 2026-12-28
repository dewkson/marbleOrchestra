using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Marks the GameObject drawn for one feature instance (ticket 0090) -
    /// the link back from the scene to the data: the placement tools
    /// (Phase 2) find the clicked feature by it, and later visual effects
    /// (music-reactive trees, Phase 5) can find features by type. Holds no
    /// state of its own; the data stays in TerrainFeatureLayer.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class TerrainFeatureView : MonoBehaviour
    {
        [SerializeField] private int featureId;
        [SerializeField] private TerrainFeatureDefinition definition;

        public int FeatureId => featureId;
        public TerrainFeatureDefinition Definition => definition;

        public void Init(int id, TerrainFeatureDefinition featureDefinition)
        {
            featureId = id;
            definition = featureDefinition;
        }
    }
}
