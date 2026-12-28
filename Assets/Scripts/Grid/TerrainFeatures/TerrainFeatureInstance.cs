using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>A named number on a feature instance (e.g. "sway" for a
    /// music-reactive tree later) - kept generic so new feature types need
    /// no new fields.</summary>
    [System.Serializable]
    public struct TerrainFeatureParameter
    {
        public string name;
        public float value;

        public TerrainFeatureParameter(string name, float value)
        {
            this.name = name;
            this.value = value;
        }
    }

    /// <summary>
    /// One placed Local feature (ticket 0090) - pure data, never tied to a
    /// GameObject (TerrainFeatureRenderer builds those from it).
    ///
    /// Where it is, is stored the way the terrain puzzle needs it: the cell
    /// it was placed in (OriginalCell) and its position relative to that
    /// cell's center (LocalPosition, X/Z in world units). Together they
    /// restore the exact spot - TerrainFeatureSpace.ToPosition - and when
    /// the cell's terrain block is moved in the puzzle the feature goes
    /// with it simply by being drawn at the block's new cell.
    ///
    /// The height is NOT stored: it follows the terrain surface wherever
    /// the feature is drawn (sculpting, a block's height in the puzzle),
    /// plus HeightOffset along the surface. So sculpting never leaves a
    /// tree floating.
    ///
    /// Rotation and Scale are the feature's own - drawing adds the
    /// definition's surface alignment on top (TerrainFeaturePlacementRules.
    /// alignToSurface).
    ///
    /// Cell and position are changed only through TerrainFeatureLayer, which
    /// keeps the cell assignment consistent.
    /// </summary>
    [System.Serializable]
    public class TerrainFeatureInstance
    {
        [SerializeField] private int id;
        [SerializeField] private TerrainFeatureDefinition definition;
        [SerializeField] private string featureTypeId; // the definition's key at placement time - survives a missing asset (validation, debug)
        [SerializeField] private Vector2Int originalCell;
        [SerializeField] private Vector2 localPosition;
        [SerializeField] private float heightOffset;
        [SerializeField] private Quaternion rotation = Quaternion.identity;
        [SerializeField] private Vector3 scale = Vector3.one;
        [SerializeField] private int seed;
        [SerializeField] private List<TerrainFeatureParameter> parameters = new List<TerrainFeatureParameter>();

        public int Id => id;
        public TerrainFeatureDefinition Definition => definition;
        public string FeatureTypeId => definition != null ? definition.FeatureTypeId : featureTypeId;
        public Vector2Int OriginalCell => originalCell;
        public Vector2 LocalPosition => localPosition;
        public IReadOnlyList<TerrainFeatureParameter> Parameters => parameters;

        public float HeightOffset { get => heightOffset; set => heightOffset = value; }
        public Quaternion Rotation { get => rotation; set => rotation = value; }
        public Vector3 Scale { get => scale; set => scale = value; }
        /// Fixed random number per instance - lets drawing vary details
        /// (color, sway phase) without storing them.
        public int Seed { get => seed; set => seed = value; }

        internal TerrainFeatureInstance(int id, TerrainFeatureDefinition definition, Vector2Int cell, Vector2 local)
        {
            this.id = id;
            this.definition = definition;
            featureTypeId = definition != null ? definition.FeatureTypeId : null;
            originalCell = cell;
            localPosition = local;
        }

        internal void SetId(int newId) => id = newId;

        internal void SetPlacement(Vector2Int cell, Vector2 local)
        {
            originalCell = cell;
            localPosition = local;
        }

        public float GetParameter(string parameterName, float fallback = 0f)
        {
            if (parameters != null)
            {
                foreach (TerrainFeatureParameter parameter in parameters)
                {
                    if (parameter.name == parameterName) return parameter.value;
                }
            }
            return fallback;
        }

        public void SetParameter(string parameterName, float value)
        {
            if (parameters == null) parameters = new List<TerrainFeatureParameter>();
            for (int i = 0; i < parameters.Count; i++)
            {
                if (parameters[i].name != parameterName) continue;
                parameters[i] = new TerrainFeatureParameter(parameterName, value);
                return;
            }
            parameters.Add(new TerrainFeatureParameter(parameterName, value));
        }

        /// A full copy with the same id - for snapshots (Phase 4: the
        /// features a terrain block was cut with).
        public TerrainFeatureInstance Clone()
        {
            TerrainFeatureInstance copy = (TerrainFeatureInstance)MemberwiseClone();
            copy.parameters = parameters != null ? new List<TerrainFeatureParameter>(parameters) : new List<TerrainFeatureParameter>();
            return copy;
        }
    }
}
