using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Every Local feature of one authored landscape (ticket 0090), stored
    /// on TerrainAuthoringData next to the heightmap - a separate layer of
    /// information: the heights never know about features, and features
    /// only read the surface when they are drawn.
    ///
    /// Ids are unique within the layer and never reused (nextId only
    /// grows), so an id keeps meaning the same feature through removing,
    /// cutting into blocks and validation. Repair() restores that after
    /// manual edits of the asset.
    ///
    /// All placement changes go through here, so each instance's
    /// OriginalCell always is the cell its position lies in while
    /// authoring. (Once cut into blocks, Phase 4, the cell is frozen - a
    /// moved block never reassigns its features.)
    /// </summary>
    [Serializable]
    public class TerrainFeatureLayer
    {
        public const int NoId = 0;

        [SerializeField] private int nextId = 1;
        [SerializeField] private List<TerrainFeatureInstance> instances = new List<TerrainFeatureInstance>();

        public int Count => instances.Count;
        public IReadOnlyList<TerrainFeatureInstance> Instances => instances;
        public int NextId => nextId;

        /// Adds a feature at a spawner-local X/Z position; null if the
        /// position is outside the grid.
        public TerrainFeatureInstance Add(TerrainFeatureDefinition definition, TerrainFeatureSpace space, Vector2 position)
        {
            if (!space.TryLocate(position, out Vector2Int cell, out Vector2 local)) return null;
            return AddAt(definition, cell, local);
        }

        /// Adds a feature by cell and position relative to the cell's center.
        public TerrainFeatureInstance AddAt(TerrainFeatureDefinition definition, Vector2Int cell, Vector2 local)
        {
            int id = nextId++;
            TerrainFeatureInstance instance = new TerrainFeatureInstance(id, definition, cell, local)
            {
                Seed = unchecked(id * 73856093 ^ cell.x * 19349663 ^ cell.y * 83492791)
            };
            instances.Add(instance);
            return instance;
        }

        public TerrainFeatureInstance Find(int id)
        {
            foreach (TerrainFeatureInstance instance in instances)
            {
                if (instance.Id == id) return instance;
            }
            return null;
        }

        public bool Remove(int id)
        {
            for (int i = 0; i < instances.Count; i++)
            {
                if (instances[i].Id != id) continue;
                instances.RemoveAt(i);
                return true;
            }
            return false;
        }

        /// Removes every instance matching `match`; returns how many.
        public int RemoveAll(Predicate<TerrainFeatureInstance> match) => instances.RemoveAll(match);

        /// Removes all features. Ids are still not reused afterwards.
        public void Clear() => instances.Clear();

        /// Moves a feature to a new spawner-local X/Z position - into
        /// another cell if it crosses a border. False if the id is unknown
        /// or the position outside the grid (then nothing changes).
        public bool Move(int id, TerrainFeatureSpace space, Vector2 position)
        {
            TerrainFeatureInstance instance = Find(id);
            if (instance == null || !space.TryLocate(position, out Vector2Int cell, out Vector2 local)) return false;
            instance.SetPlacement(cell, local);
            return true;
        }

        /// Features whose cell is this one, in the order they were added.
        public void GetInCell(Vector2Int cell, List<TerrainFeatureInstance> result)
        {
            result.Clear();
            foreach (TerrainFeatureInstance instance in instances)
            {
                if (instance.OriginalCell == cell) result.Add(instance);
            }
        }

        public int CountOutside(TerrainFeatureSpace space)
        {
            int count = 0;
            foreach (TerrainFeatureInstance instance in instances)
            {
                if (!space.InBounds(instance.OriginalCell)) count++;
            }
            return count;
        }

        /// Puts the layer back into a consistent state after a manual
        /// edit of the asset: duplicate or missing ids get fresh ones, and
        /// nextId lies above every id in use. Returns how many ids changed.
        public int Repair()
        {
            int changed = 0;
            int highest = NoId;
            foreach (TerrainFeatureInstance instance in instances)
            {
                if (instance != null) highest = Mathf.Max(highest, instance.Id);
            }
            nextId = Mathf.Max(nextId, highest + 1);

            instances.RemoveAll(i => i == null);
            HashSet<int> seen = new HashSet<int>();
            foreach (TerrainFeatureInstance instance in instances)
            {
                if (instance.Id > NoId && seen.Add(instance.Id)) continue;
                instance.SetId(nextId++);
                seen.Add(instance.Id);
                changed++;
            }
            return changed;
        }

        /// A deep copy (same ids) - Phase 4 stores one with the cut blocks.
        public TerrainFeatureLayer Clone()
        {
            TerrainFeatureLayer copy = new TerrainFeatureLayer { nextId = nextId };
            foreach (TerrainFeatureInstance instance in instances) copy.instances.Add(instance.Clone());
            return copy;
        }
    }
}
