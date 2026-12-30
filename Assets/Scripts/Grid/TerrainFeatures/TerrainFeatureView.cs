using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>Which part of a feature a TerrainFeatureView draws (ticket 0090, Phase 5).</summary>
    public enum TerrainFeaturePart
    {
        Instance, // a local feature (tree, bush, rock)
        Water,    // a river's water surface
        Bed,      // a river's bed band
        Bridge    // a river's bridge where it passes under the track
    }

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
        [SerializeField] private TerrainFeaturePart part;

        public int FeatureId => featureId;
        public TerrainFeatureDefinition Definition => definition;
        public TerrainFeaturePart Part => part;

        public void Init(int id, TerrainFeatureDefinition featureDefinition, TerrainFeaturePart featurePart = TerrainFeaturePart.Instance)
        {
            featureId = id;
            definition = featureDefinition;
            part = featurePart;
        }
    }
}
