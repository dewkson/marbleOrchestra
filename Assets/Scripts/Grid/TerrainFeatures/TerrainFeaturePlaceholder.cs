using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Simple procedural stand-ins for feature definitions without a prefab
    /// (ticket 0090) - a low-poly pine, a bush, a rock - so features can be
    /// placed and tested before real art exists. Built from the engine's
    /// built-in meshes plus one generated cone, like TerrainDecoration's
    /// moss clumps (no imported assets). Sized for a 1.2-unit cell: a tree
    /// is about 0.45 units tall at scale 1, its pivot at the foot.
    /// </summary>
    public static class TerrainFeaturePlaceholder
    {
        private static readonly Color TrunkColor = new Color(0.42f, 0.29f, 0.18f);

        private static Mesh coneMesh;
        private static Material material;

        public static void Build(Transform parent, TerrainFeatureDefinition definition, int seed)
        {
            TerrainFeaturePlaceholderShape shape = definition != null ? definition.PlaceholderShape : TerrainFeaturePlaceholderShape.Tree;
            Color color = definition != null ? definition.PlaceholderColor : Color.magenta;
            // A little brightness variation per instance, fixed by its seed.
            float shade = 0.88f + 0.24f * Hash01(seed);
            color = new Color(color.r * shade, color.g * shade, color.b * shade, 1f);

            switch (shape)
            {
                case TerrainFeaturePlaceholderShape.Bush:
                    Part(parent, BuiltinMesh("Sphere.fbx"), new Vector3(0f, 0.06f, 0f), new Vector3(0.2f, 0.14f, 0.2f), color);
                    break;
                case TerrainFeaturePlaceholderShape.Rock:
                    Part(parent, BuiltinMesh("Cube.fbx"), new Vector3(0f, 0.03f, 0f), new Vector3(0.14f, 0.09f, 0.11f), color, Quaternion.Euler(8f, 25f, 12f));
                    break;
                default:
                    Part(parent, BuiltinMesh("Cylinder.fbx"), new Vector3(0f, 0.05f, 0f), new Vector3(0.035f, 0.05f, 0.035f), TrunkColor);
                    Part(parent, ConeMesh(), new Vector3(0f, 0.09f, 0f), new Vector3(0.2f, 0.22f, 0.2f), color);
                    Part(parent, ConeMesh(), new Vector3(0f, 0.22f, 0f), new Vector3(0.15f, 0.23f, 0.15f), color);
                    break;
            }
        }

        private static void Part(Transform parent, Mesh mesh, Vector3 position, Vector3 scale, Color color, Quaternion? rotation = null)
        {
            GameObject part = new GameObject("Part");
            part.transform.SetParent(parent, false);
            part.transform.localPosition = position;
            part.transform.localRotation = rotation ?? Quaternion.identity;
            part.transform.localScale = scale;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = GetMaterial();
            MaterialPropertyBlock properties = new MaterialPropertyBlock();
            properties.SetColor("_BaseColor", color);
            properties.SetColor("_Color", color);
            renderer.SetPropertyBlock(properties);
        }

        private static float Hash01(int seed)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u;
                h ^= h >> 15;
                return (h & 0xffff) / 65535f;
            }
        }

        private static Mesh BuiltinMesh(string name) => Resources.GetBuiltinResource<Mesh>(name);

        /// Unit cone: base radius 0.5 at y 0, tip at y 1 - flat-shaded
        /// (own vertices per face), matching the game's low-poly look.
        private static Mesh ConeMesh()
        {
            if (coneMesh != null) return coneMesh;
            const int sides = 8;
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            Vector3 tip = Vector3.up;
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2f / sides;
                float a1 = (i + 1) * Mathf.PI * 2f / sides;
                Vector3 p0 = new Vector3(Mathf.Cos(a0) * 0.5f, 0f, Mathf.Sin(a0) * 0.5f);
                Vector3 p1 = new Vector3(Mathf.Cos(a1) * 0.5f, 0f, Mathf.Sin(a1) * 0.5f);
                int b = vertices.Count;
                vertices.Add(p0); vertices.Add(tip); vertices.Add(p1); // side, outward-facing
                triangles.Add(b); triangles.Add(b + 1); triangles.Add(b + 2);
                b = vertices.Count;
                vertices.Add(p0); vertices.Add(p1); vertices.Add(Vector3.zero); // base, downward-facing
                triangles.Add(b); triangles.Add(b + 1); triangles.Add(b + 2);
            }
            coneMesh = new Mesh { name = "FeatureCone", hideFlags = HideFlags.DontSave };
            coneMesh.SetVertices(vertices);
            coneMesh.SetTriangles(triangles, 0);
            coneMesh.RecalculateNormals();
            coneMesh.RecalculateBounds();
            return coneMesh;
        }

        private static Material GetMaterial()
        {
            if (material != null) return material;
            material = new Material(RuntimeShaders.Lit) { enableInstancing = true, hideFlags = HideFlags.DontSave };
            if (material.HasProperty("_Smoothness")) material.SetFloat("_Smoothness", 0.1f);
            if (material.HasProperty("_Metallic")) material.SetFloat("_Metallic", 0f);
            return material;
        }
    }
}
