using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Where a feature is drawn right now (ticket 0090): the renderer asks
    /// the surface for each instance's position and surface normal, in the
    /// renderer root's local space (= the spawner's space). This is the one
    /// seam between the stored data and the scene:
    /// - AuthoredFeatureSurface: the authored landscape - the instance's own
    ///   OriginalCell on the sculpted heightmap (editor preview).
    /// - Phase 4 adds one for the terrain puzzle: the cell the instance's
    ///   block lies on NOW, on the game's terrain - so features travel with
    ///   their block without their data ever changing.
    /// </summary>
    public interface ITerrainFeatureSurface
    {
        /// False = don't draw this instance (outside the grid, cell has no
        /// terrain, ...).
        bool TryResolve(TerrainFeatureInstance instance, out Vector3 position, out Vector3 normal);
    }

    /// <summary>
    /// The authored landscape (TerrainAuthoringData) as a feature surface:
    /// position = OriginalCell + LocalPosition, height = the sculpted
    /// surface there + the instance's and the definition's offsets. With
    /// CellGap > 0 every cell is pulled apart like the editor preview's cut
    /// view (cell (x, y) shifted by (x, y) * CellGap).
    /// </summary>
    public sealed class AuthoredFeatureSurface : ITerrainFeatureSurface
    {
        private readonly TerrainAuthoringData data;
        private readonly TerrainFeatureSpace space;

        public float CellGap;

        public AuthoredFeatureSurface(TerrainAuthoringData data)
        {
            this.data = data;
            space = TerrainFeatureSpace.From(data);
        }

        public bool TryResolve(TerrainFeatureInstance instance, out Vector3 position, out Vector3 normal)
        {
            position = default;
            normal = Vector3.up;
            if (data == null || !data.HasTerrain || instance == null || !space.InBounds(instance.OriginalCell)) return false;

            Vector2 xz = space.ToPosition(instance.OriginalCell, instance.LocalPosition);
            normal = data.SampleNormal(xz);
            float offset = instance.HeightOffset + (instance.Definition != null ? instance.Definition.Placement.surfaceOffset : 0f);
            position = new Vector3(xz.x + instance.OriginalCell.x * CellGap, data.SampleHeight(xz), xz.y + instance.OriginalCell.y * CellGap) + normal * offset;
            return true;
        }
    }
}
