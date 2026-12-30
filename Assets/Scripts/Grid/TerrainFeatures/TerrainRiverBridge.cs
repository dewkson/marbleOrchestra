using System;
using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The little stone bridge where a river passes under the track (ticket
    /// 0084 follow-up of 0090). The water of a river piece stops at the rail
    /// corridor (its dry points, see TerrainBlockFeatureCutter); every
    /// change from wet to dry is one bridge FACE: a stone wall along the
    /// TRACK (its direction at that point, from the block's openings: the
    /// axis of a straight, the quarter circle of a curve) at the last wet
    /// point, long enough to span the river however obliquely it crosses,
    /// from just below the water up past the
    /// track ground (the part above it is the parapet beside the rail),
    /// with a dark arch opening the water seems to flow into. Built from the
    /// piece alone, so the bridge belongs to the block and travels with it.
    /// Pure output, like the water and bed meshes.
    /// </summary>
    public static class TerrainRiverBridge
    {
        public const float Parapet = 0.06f;   // how far the wall rises above the track ground
        public const float Thickness = 0.05f; // wall thickness, towards the track
        public const float Footing = 0.06f;   // how far the wall reaches below the water
        private const float ArchWidthShare = 0.85f; // arch width / water width
        private const float ArchOffset = 0.003f;    // in front of the wall, against z-fighting
        private const int ArchSegments = 14;

        /// One wall of a bridge, in the piece's own units (relative to its
        /// cell center): at the last wet point Wet, next to the dry point
        /// Dry; Side runs along the wall (the track), Outward is
        /// perpendicular to it, away from the track towards the water.
        public struct Face
        {
            public int Wet;
            public int Dry;
            public Vector2 Position;
            public Vector2 Outward;
            public Vector2 Side;
            public float HalfSpan; // half the wall's length: water + bank, as wide as the river meets the wall
            public float Stretch;  // 1 / how squarely the river meets the wall (>= 1)
        }

        /// The bridge faces of a river piece - none if its definition hides
        /// bridges or the piece never passes under the track. `connections`:
        /// the openings of the block carrying the piece (the track's
        /// direction); `cellSize`: the cell size the piece is measured in.
        /// Without openings the walls stand square to the river.
        public static List<Face> Faces(TerrainBlockRiverPiece piece, Direction connections = Direction.None, float cellSize = 1f)
        {
            List<Face> faces = new List<Face>();
            if (piece == null || piece.PointCount < 2) return faces;
            TerrainFeatureDefinition definition = piece.Definition;
            if (definition != null && !definition.ShowBridge) return faces;

            float halfSpan = 0.5f * (piece.Width + TerrainRiverGeometry.BankWidth(definition));
            IReadOnlyList<bool> dry = piece.Dry;
            for (int i = 0; i < piece.PointCount - 1; i++)
            {
                if (dry[i] == dry[i + 1]) continue;
                int wet = dry[i] ? i + 1 : i;
                int dryIndex = dry[i] ? i : i + 1;
                Vector2 outward = piece.Points[wet] - piece.Points[dryIndex];
                Vector2 tangent = piece.Tangents[wet];
                if (tangent.sqrMagnitude > 1e-8f) outward = Vector2.Dot(tangent, outward) >= 0f ? tangent : -tangent; // smoother than the chord
                if (outward.sqrMagnitude < 1e-10f) continue;
                outward.Normalize();

                Vector2 side = TrackDirection(connections, piece.Points[wet], cellSize);
                float stretch = 1f;
                if (side != Vector2.zero)
                {
                    Vector2 wall = new Vector2(side.y, -side.x); // perpendicular to the track
                    if (Vector2.Dot(wall, outward) < 0f) wall = -wall;
                    stretch = 1f / Mathf.Max(0.35f, Vector2.Dot(wall, outward)); // an oblique river crosses a longer stretch of wall
                    outward = wall;
                }
                else side = new Vector2(-outward.y, outward.x);

                faces.Add(new Face
                {
                    Wet = wet, Dry = dryIndex, Position = piece.Points[wet], Outward = outward, Side = side,
                    HalfSpan = halfSpan * stretch, Stretch = stretch
                });
            }
            return faces;
        }

        /// The track's direction at `point` (relative to the cell center) of
        /// a block with these openings: a straight's axis, a curve's quarter
        /// circle around the corner between its two openings, a Start/Goal's
        /// axis to its opening. Zero without openings.
        public static Vector2 TrackDirection(Direction connections, Vector2 point, float cellSize)
        {
            Direction first = Direction.None, second = Direction.None;
            foreach (Direction side in DirectionExtensions.All)
            {
                if ((connections & side) == 0) continue;
                if (first == Direction.None) first = side;
                else if (second == Direction.None) second = side;
            }
            if (first == Direction.None) return Vector2.zero;
            Vector2 a = (Vector2)first.ToGridOffset();
            if (second == Direction.None || second == first.Opposite()) return a.normalized;

            Vector2 corner = 0.5f * cellSize * (a + (Vector2)second.ToGridOffset());
            Vector2 radial = point - corner;
            return radial.sqrMagnitude > 1e-8f ? new Vector2(-radial.y, radial.x).normalized : a.normalized;
        }

        /// The bridge of one river piece: the stone walls (submesh 0) and
        /// their arch openings (submesh 1), placed like the piece's water
        /// (positions = center + point * scale, water = waterBase + level),
        /// the walls' tops from `ground` along the dry stretch (the track
        /// ground). Null without a face.
        public static Mesh Build(TerrainBlockRiverPiece piece, Direction connections, float pieceCellSize, Vector2 center, float scale, float waterBase,
            Func<Vector2, float> ground, Mesh reuse, string name)
        {
            List<Face> faces = Faces(piece, connections, pieceCellSize);
            if (faces.Count == 0 || ground == null) return null;

            List<Vector3> vertices = new List<Vector3>();
            List<Vector3> normals = new List<Vector3>();
            List<Vector2> uvs = new List<Vector2>();
            List<int> stone = new List<int>();
            List<int> arches = new List<int>();

            foreach (Face face in faces)
            {
                // The track ground: the highest surface along the dry stretch
                // behind this wall (the groove itself lies lower).
                float deck = float.NegativeInfinity;
                int step = face.Dry - face.Wet;
                for (int k = face.Dry; k >= 0 && k < piece.PointCount && piece.Dry[k]; k += step)
                {
                    float y = ground(center + piece.Points[k] * scale);
                    if (!float.IsNaN(y)) deck = Mathf.Max(deck, y);
                }
                if (float.IsNegativeInfinity(deck)) continue;

                float water = waterBase + piece.Levels[face.Wet];
                float top = deck + Parapet * scale;
                if (top <= water + 0.01f * scale) continue;
                float bottom = water - Footing * scale;

                Vector2 p = center + face.Position * scale;
                Vector3 front = new Vector3(p.x, 0f, p.y);
                Vector3 outward = new Vector3(face.Outward.x, 0f, face.Outward.y);
                Vector3 side = new Vector3(face.Side.x, 0f, face.Side.y);
                float half = face.HalfSpan * scale;
                AddWall(vertices, normals, uvs, stone, front, outward, side, half, Thickness * scale, bottom, top);

                float rx = Mathf.Min(0.5f * ArchWidthShare * piece.Width * face.Stretch * scale, 0.8f * half);
                float ry = Mathf.Min(0.85f * (deck - water), 1.2f * rx);
                if (rx > 0.005f && ry > 0.005f)
                    AddArch(vertices, normals, uvs, arches, front + outward * (ArchOffset * scale) + Vector3.up * water, outward, side, rx, ry);
            }
            if (stone.Count == 0) return null;

            Mesh mesh = reuse != null ? reuse : new Mesh { name = name, hideFlags = HideFlags.DontSave };
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.subMeshCount = 2;
            mesh.SetTriangles(stone, 0);
            mesh.SetTriangles(arches, 1);
            mesh.RecalculateBounds();
            return mesh;
        }

        /// A box: front plane at `front` (facing `outward`), `thickness`
        /// deep towards the track, ±`half` along `side`, bottom..top.
        private static void AddWall(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> tris,
            Vector3 front, Vector3 outward, Vector3 side, float half, float thickness, float bottom, float top)
        {
            Vector3 back = front - outward * thickness;
            Vector3 Corner(Vector3 plane, float s, float y) => plane + side * s + Vector3.up * y;

            AddQuad(v, n, uv, tris, outward, Corner(front, -half, bottom), Corner(front, half, bottom), Corner(front, half, top), Corner(front, -half, top), 2f * half, top - bottom);
            AddQuad(v, n, uv, tris, -outward, Corner(back, half, bottom), Corner(back, -half, bottom), Corner(back, -half, top), Corner(back, half, top), 2f * half, top - bottom);
            AddQuad(v, n, uv, tris, Vector3.up, Corner(front, -half, top), Corner(front, half, top), Corner(back, half, top), Corner(back, -half, top), 2f * half, thickness);
            AddQuad(v, n, uv, tris, side, Corner(front, half, bottom), Corner(back, half, bottom), Corner(back, half, top), Corner(front, half, top), thickness, top - bottom);
            AddQuad(v, n, uv, tris, -side, Corner(back, -half, bottom), Corner(front, -half, bottom), Corner(front, -half, top), Corner(back, -half, top), thickness, top - bottom);
        }

        private static void AddQuad(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> tris, Vector3 normal,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d, float uSize, float vSize)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            for (int k = 0; k < 4; k++) n.Add(normal);
            uv.Add(new Vector2(0f, 0f)); uv.Add(new Vector2(uSize, 0f)); uv.Add(new Vector2(uSize, vSize)); uv.Add(new Vector2(0f, vSize));
            AddTriangle(v, tris, normal, i, i + 1, i + 2);
            AddTriangle(v, tris, normal, i, i + 2, i + 3);
        }

        /// A half ellipse standing on the water line, facing `outward`.
        private static void AddArch(List<Vector3> v, List<Vector3> n, List<Vector2> uv, List<int> tris,
            Vector3 baseCenter, Vector3 outward, Vector3 side, float rx, float ry)
        {
            int center = v.Count;
            v.Add(baseCenter); n.Add(outward); uv.Add(new Vector2(0.5f, 0f));
            for (int a = 0; a <= ArchSegments; a++)
            {
                float angle = Mathf.PI * a / ArchSegments;
                v.Add(baseCenter + side * (rx * Mathf.Cos(angle)) + Vector3.up * (ry * Mathf.Sin(angle)));
                n.Add(outward);
                uv.Add(new Vector2(0.5f + 0.5f * Mathf.Cos(angle), Mathf.Sin(angle)));
            }
            for (int a = 0; a < ArchSegments; a++) AddTriangle(v, tris, outward, center, center + 1 + a, center + 2 + a);
        }

        /// Unity draws a triangle's front where it runs clockwise - i.e.
        /// where cross(b - a, c - a) points; flipped to face `normal`.
        private static void AddTriangle(List<Vector3> v, List<int> tris, Vector3 normal, int a, int b, int c)
        {
            if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[c] - v[a]), normal) < 0f) (b, c) = (c, b);
            tris.Add(a); tris.Add(b); tris.Add(c);
        }
    }
}
