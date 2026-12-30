using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// One continuous feature defined by its course (ticket 0090, Phase 3):
    /// a river now, later roads, paths, ridges. Stored ONCE for the whole
    /// landscape - control points in the spawner's local X/Z, the course
    /// running from the first point (source) to the last (mouth) - never
    /// copied per cell. Which cells it crosses, in which order and through
    /// which sides is derived from it (TerrainPathSegmentation), so it
    /// keeps one identity (Id, shared with the Local features' ids) however
    /// it is cut into blocks.
    ///
    /// The smooth course through the points, the water level and the bed
    /// are computed (TerrainRiverGeometry): the bed is never written into
    /// the heightmap, the displayed terrain is heightmap + bed
    /// (TerrainAuthoringData.CreateSurfaceView), so the river stays editable.
    /// </summary>
    [System.Serializable]
    public class TerrainPathFeature
    {
        [SerializeField] private int id;
        [SerializeField] private TerrainFeatureDefinition definition;
        [SerializeField] private string featureTypeId;
        [SerializeField] private List<Vector2> points = new List<Vector2>();
        [SerializeField] private float width = 0.35f;
        [SerializeField] private float depth = 0.1f;

        public int Id => id;
        public TerrainFeatureDefinition Definition => definition;
        public string FeatureTypeId => definition != null ? definition.FeatureTypeId : featureTypeId;
        public IReadOnlyList<Vector2> Points => points;
        public int PointCount => points.Count;

        /// Water surface width (world units).
        public float Width { get => width; set => width = Mathf.Max(0.02f, value); }
        /// How deep the bed lies below the water surface at the center (world units).
        public float Depth { get => depth; set => depth = Mathf.Max(0f, value); }

        /// Drawn and cut only with at least two points.
        public bool IsComplete => points.Count >= 2;

        internal TerrainPathFeature(int id, TerrainFeatureDefinition definition)
        {
            this.id = id;
            this.definition = definition;
            featureTypeId = definition != null ? definition.FeatureTypeId : null;
            if (definition != null)
            {
                width = definition.PathWidth;
                depth = definition.PathDepth;
            }
        }

        internal void SetId(int newId) => id = newId;

        public void AddPoint(Vector2 point) => points.Add(point);
        public void InsertPoint(int index, Vector2 point) => points.Insert(Mathf.Clamp(index, 0, points.Count), point);
        public void SetPoint(int index, Vector2 point) { if (index >= 0 && index < points.Count) points[index] = point; }
        public void RemovePoint(int index) { if (index >= 0 && index < points.Count) points.RemoveAt(index); }
        /// Source and mouth swap - the river flows the other way.
        public void Reverse() => points.Reverse();

        public TerrainPathFeature Clone()
        {
            TerrainPathFeature copy = (TerrainPathFeature)MemberwiseClone();
            copy.points = new List<Vector2>(points);
            return copy;
        }

        /// Hash of everything that shapes the bed - the editor rebuilds the
        /// displayed terrain when it changes.
        internal void Mix(ref uint hash)
        {
            unchecked
            {
                void MixInt(ref uint h, int value) { for (int b = 0; b < 4; b++) { h ^= (byte)(value >> (8 * b)); h *= 16777619; } }
                MixInt(ref hash, id);
                MixInt(ref hash, System.BitConverter.SingleToInt32Bits(width));
                MixInt(ref hash, System.BitConverter.SingleToInt32Bits(depth));
                foreach (Vector2 p in points)
                {
                    MixInt(ref hash, System.BitConverter.SingleToInt32Bits(p.x));
                    MixInt(ref hash, System.BitConverter.SingleToInt32Bits(p.y));
                }
            }
        }
    }
}
