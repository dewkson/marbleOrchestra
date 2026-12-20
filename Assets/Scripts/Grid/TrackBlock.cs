using System.Collections.Generic;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Universal building block for the marble track: a solid, closed box
    /// whose size, height, material and orientation are configurable, and
    /// whose rollable top-surface shape comes from a pluggable Profile
    /// (flat by default, see IBlockProfile). Terrain, gameplay and
    /// instrument blocks are meant to reuse this same prefab/component and
    /// only swap the Profile or add sibling components (e.g. a future
    /// instrument trigger reading EntryPointLocal/ExitPointLocal) - never
    /// subclass it, since a Unity prefab can't swap a component's type per
    /// instance.
    /// Orientation is split in two: Yaw rotates the whole transform around
    /// the vertical axis (the block's footprint stays a normal, level box -
    /// flat bottom, vertical sides - at any yaw), while Tilt is baked
    /// directly into the mesh (the entry/exit rings of the top surface are
    /// shifted up/down by half the tilt-implied drop each), so only the
    /// rollable top surface itself slopes - never the block's bounding box.
    /// Rebuild() regenerates the mesh from the current Size/Height/Tilt/
    /// Profile; call it after changing any of those at runtime. Yaw alone
    /// is a cheap transform op and doesn't require a rebuild.
    /// A block normally sweeps its Profile's cross-section linearly from
    /// entry (local -Z) to exit (local +Z) - see BuildStraightMesh. SetCurve
    /// (see 0040) switches a block to a curved 90-degree sweep instead, for
    /// a Normal block whose path actually turns - see BuildCurvedMesh.
    /// How the MARBLE moves across the block is a separate, equally
    /// pluggable concern (Profile is the shape, Trace is the movement):
    /// see Trace/IMarbleTrace/0038.
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter))]
    [RequireComponent(typeof(MeshRenderer))]
    [RequireComponent(typeof(MeshCollider))]
    public class TrackBlock : MonoBehaviour
    {
        [SerializeField] private Vector2 size = Vector2.one; // x = width (lateral), y = length (along travel direction)
        [SerializeField] private float height = 0.2f; // solid body thickness below the rollable top surface
        [SerializeField] private Material material;
        [SerializeField] private Material grooveMaterial; // rollable-groove submesh; falls back to `material` when unset (e.g. FlatBoxProfile blocks, which have no groove segments at all)
        [SerializeField] private float yawDegrees; // rotation around world/local Y - facing direction
        [SerializeField] private float tiltDegrees; // downhill slope of the top surface, entry (higher) to exit (lower)
        [SerializeField] private BlockDefinition definition; // WHAT this block is - see the Definition property below

        [SerializeField] private bool isCurved; // true: BuildCurvedMesh instead of BuildStraightMesh - see SetCurve/0040
        [SerializeField] private Vector3 curveInVec = Vector3.forward; // horizontal unit vector, travel direction entering - see SetCurve
        [SerializeField] private Vector3 curveOutVec = Vector3.forward; // horizontal unit vector, travel direction exiting - see SetCurve

        [Tooltip("Radius of the rounded top edges (see 0074). 0 = sharp box edges. Clamped per block so it never eats into the groove or the block's own height.")]
        [SerializeField, Min(0f)] private float edgeRadius;

        public Vector2 Size { get => size; set { size = value; Rebuild(); } }
        public float Height { get => height; set { height = value; Rebuild(); } }

        /// Radius of the rounded top edges (see 0074) - the whole top
        /// perimeter is rounded, the vertical corners stay crisp (mitered).
        /// 0 = the plain sharp-edged box from before.
        public float EdgeRadius
        {
            get => edgeRadius;
            set
            {
                float clamped = Mathf.Max(0f, value);
                if (Mathf.Approximately(clamped, edgeRadius)) return;
                edgeRadius = clamped;
                Rebuild();
            }
        }

        public Material Material
        {
            get => material;
            set { material = value; ApplyMaterial(); }
        }

        /// See GrooveMaterial's field comment - the groove submesh's own
        /// material (e.g. an earthy brown, distinct from the shoulders'
        /// grass color - see 0032).
        public Material GrooveMaterial
        {
            get => grooveMaterial;
            set { grooveMaterial = value; ApplyMaterial(); }
        }

        public float YawDegrees { get => yawDegrees; set { yawDegrees = value; ApplyOrientation(); } }

        /// Changing Tilt reshapes the mesh (see class remarks), so it
        /// triggers a Rebuild rather than a cheap transform update.
        public float TiltDegrees { get => tiltDegrees; set { tiltDegrees = value; Rebuild(); } }

        private IBlockProfile profile = FlatBoxProfile.Instance;
        public IBlockProfile Profile
        {
            get => profile;
            set { profile = value ?? FlatBoxProfile.Instance; Rebuild(); }
        }

        /// True once SetCurve has switched this block to a curved 90-degree
        /// sweep (see 0040) instead of the default linear one.
        public bool IsCurved => isCurved;

        /// Switches this block to a curved sweep between two perpendicular
        /// travel directions instead of the default straight -Z-to-+Z one -
        /// see BuildCurvedMesh/0040 for the geometry. inputDirectionLocal/
        /// outputDirectionLocal are horizontal unit vectors in this block's
        /// OWN local space (e.g. Direction.ToLocalVector3()) - a curved
        /// block is built grid-axis-aligned, so callers should also leave
        /// YawDegrees at 0 rather than deriving it from a travel direction.
        /// Never meaningful together with an IClosedEndBlockProfile (see
        /// Rebuild's guard) - Start/Goal never turn either way (see
        /// TrackBlockSpawner's isTurn). Normal and Trigger blocks (see
        /// 0052 follow-up) both use a plain groove and so can turn.
        public void SetCurve(Vector3 inputDirectionLocal, Vector3 outputDirectionLocal)
        {
            isCurved = true;
            curveInVec = inputDirectionLocal.normalized;
            curveOutVec = outputDirectionLocal.normalized;
            Rebuild();
        }

        /// Reverts to the default straight sweep - a no-op (no wasted
        /// Rebuild) if this block was never curved in the first place.
        public void ClearCurve()
        {
            if (!isCurved) return;
            isCurved = false;
            Rebuild();
        }

        /// WHAT this block is (grid/content-derived facts), as opposed to
        /// this component's own concern of HOW it looks - see 0027. Set
        /// once by whoever spawns the block (TrackBlockSpawner); TrackBlock
        /// itself never reads or depends on it. Backed by a [SerializeField]
        /// (rather than an auto-property) specifically so it shows up in
        /// the Inspector for debugging - external code still can't mutate
        /// it through a live block reference, since the getter returns a
        /// copy of the struct.
        public BlockDefinition Definition => definition;
        public void SetDefinition(BlockDefinition value) => definition = value;

        private IMarbleTrace trace;

        /// The path the marble takes THROUGH this block in Kinematic3D
        /// (see IMarbleTrace/0038) - the movement counterpart to Profile:
        /// swapped per block variant by whoever spawns the block
        /// (TrackBlockSpawner), never subclassed. Defaults to a straight
        /// roll along this block's own groove floor, from its entry edge
        /// to its exit edge, so a block always has a usable trace even if
        /// nobody set one.
        public IMarbleTrace Trace => trace ?? StraightMarbleTrace.BetweenZ(this, -HalfLength, HalfLength);

        public void SetTrace(IMarbleTrace value) => trace = value;

        /// Total vertical descent of the top surface from entry to exit,
        /// implied by TiltDegrees over the block's own length.
        private float Drop => size.y * Mathf.Tan(tiltDegrees * Mathf.Deg2Rad);

        /// Local-space point on the rollable surface at the entry (higher)
        /// edge, used to chain this block to the previous one's exit point.
        /// Only its Y is meaningful for a curved block (see BuildCurvedMesh) -
        /// its X/Z are always the straight-sweep entry point, never the
        /// curve's own (see SampleGroovePointLocal instead for that).
        public Vector3 EntryPointLocal => profile.EntryPoint(size) + Vector3.up * (Drop * 0.5f);

        /// Local-space point on the rollable surface at the exit (lower)
        /// edge, used to chain this block to the next one's entry point.
        public Vector3 ExitPointLocal => profile.ExitPoint(size) - Vector3.up * (Drop * 0.5f);

        /// Local-space point on this block's own rollable surface at
        /// fractional position t (0 = entry, 1 = exit) - the TRUE geometric
        /// point, unmodified (matching EntryPointLocal/ExitPointLocal
        /// exactly at t=0/1). Sampled by CurvedMarbleTrace (see 0038) and,
        /// for its own roll phase, by TriggerFallMarbleTrace (see 0052
        /// follow-up), i.e. the marble follows this arc as it really is:
        /// since every block's trace covers exactly its own extent, a
        /// straight neighbor's own
        /// trace simply ends where this one begins, and neither has to be
        /// distorted to meet the other (earlier attempts blended this
        /// method's endpoints toward the grid cell centers instead, which
        /// stretched the whole curve out of shape - its true chord is
        /// considerably shorter than a cell-center-to-cell-center span for
        /// a 90-degree turn; see 0039/0041 follow-ups).
        public Vector3 SampleGroovePointLocal(float t)
        {
            t = Mathf.Clamp01(t);
            if (!isCurved) return Vector3.Lerp(EntryPointLocal, ExitPointLocal, t);

            // Same ring-center formula as BuildCurvedMesh, at this single
            // fractional position - see that method's own remarks for the
            // full derivation. The centerline is exactly the ring center
            // itself (cross-section x = 0), so no `right` axis is needed.
            float radius = HalfLength;
            Vector3 center = radius * (curveOutVec - curveInVec);
            float angle = t * Mathf.PI * 0.5f;
            Vector3 radial = Mathf.Cos(angle) * -curveOutVec + Mathf.Sin(angle) * curveInVec;
            Vector3 ringCenter = center + radius * radial;
            float dy = Drop * (0.5f - t);
            return ringCenter + Vector3.up * (profile.EntryPoint(size).y + dy);
        }

        /// For decorations sitting on the flat shoulders (see
        /// TerrainDecoration): the top surface's local Y above a horizontal
        /// local-space point, plus that point's lateral distance from the
        /// groove's centerline - |x| for a straight sweep, the radial
        /// distance from the quarter-circle arc for a curved one (same
        /// center as BuildCurvedMesh), so a caller can keep clear of the
        /// groove on either. The Y is shoulder level (cross-section Y 0)
        /// with Tilt's Drop ramped along the sweep exactly like the mesh
        /// itself - only meaningful outside the groove.
        public float ShoulderSurfaceY(Vector3 localPoint, out float distanceFromCenterline) =>
            TrackConstraintSolver.ShoulderOffsetY(localPoint, size.y, Drop, isCurved && !(profile is IClosedEndBlockProfile),
                curveInVec, curveOutVec, out distanceFromCenterline);

        /// Distance (world units) of a horizontal local-space point from the
        /// groove's centerline, a closed end's (Start/Goal) groove ending at
        /// the block center - see TrackConstraintSolver.CenterlineDistance.
        /// Defines the rail corridor of an authored terrain (ticket 0085).
        public float CenterlineDistance(Vector3 localPoint)
        {
            int closedSide = profile is IClosedEndBlockProfile closedEnd ? (closedEnd.ClosedAtEntry ? -1 : 1) : 0;
            return TrackConstraintSolver.CenterlineDistance(localPoint, size.y, isCurved && closedSide == 0,
                curveInVec, curveOutVec, closedSide);
        }

        /// Start/Goal: which half has no groove and where its internal wall
        /// sits (local Z, clamped exactly like Rebuild). False otherwise.
        public bool TryGetClosedEnd(out bool closedAtEntry, out float wallZ)
        {
            closedAtEntry = false;
            wallZ = 0f;
            if (!(profile is IClosedEndBlockProfile closedEnd)) return false;
            closedAtEntry = closedEnd.ClosedAtEntry;
            wallZ = Mathf.Clamp(closedEnd.WallZ, -HalfLength * 0.9f, HalfLength * 0.9f);
            return true;
        }

        private MeshFilter meshFilter;
        private MeshRenderer meshRenderer;
        private MeshCollider meshCollider;
        private List<int> insertExtraTriangles; // GrooveInsert: walls that belong to the groove (closed end's internal wall, end walls below the groove) - collected during Rebuild

        private void OnEnable()
        {
            Rebuild();
        }

        [ContextMenu("Rebuild")]
        public void Rebuild()
        {
            CacheComponents();

            List<Vector3> vertices = new List<Vector3>();
            List<int> mainTriangles = new List<int>();
            List<int> grooveTriangles = new List<int>();
            List<Vector3> rimLoop = new List<Vector3>(); // the top surface's outer boundary, before the rounding inset - see AppendRimAndWalls
            List<bool> rimLoopGroove = new List<bool>(); // per rimLoop edge (point i -> i+1): groove material or not
            insertExtraTriangles = new List<int>();

            bool curvedSweep = isCurved && !(profile is IClosedEndBlockProfile);
            footprintHalfX = curvedSweep ? HalfLength : size.x * 0.5f; // a curved block's footprint is the square of side 2*HalfLength (see BuildCurvedMesh)
            float radius = ComputeEdgeRadius();

            // A curved sweep only ever makes sense for a plain through-
            // rolling groove - an IClosedEndBlockProfile (Start/Goal)
            // never turns (see SetCurve's remarks and TrackBlockSpawner,
            // which never calls SetCurve for those types), but this guard
            // keeps Rebuild itself safe regardless. Trigger blocks use a
            // plain groove too (see 0052) and DO turn when their path
            // does, taking the curved-mesh path below exactly like a
            // turning Normal block.
            if (curvedSweep)
                BuildCurvedMesh(vertices, mainTriangles, grooveTriangles, rimLoop, rimLoopGroove, radius);
            else
                BuildStraightMesh(vertices, mainTriangles, grooveTriangles, rimLoop, rimLoopGroove, radius);

            AppendRimAndWalls(rimLoop, rimLoopGroove, radius, vertices, mainTriangles, grooveTriangles);

            // The rim inset (InsetTopVertices) and collapsed rails leave
            // zero-area triangles behind - they'd feed NaN into normals/
            // tangents, which URP's bloom blows up into bright flashes.
            RemoveDegenerateTriangles(vertices, mainTriangles);
            RemoveDegenerateTriangles(vertices, grooveTriangles);

            Mesh mesh = new Mesh { name = "TrackBlock" };
            mesh.SetVertices(vertices);
            if (grooveOnly)
            {
                // Just the rollable groove (see GrooveOnly) - one submesh.
                mesh.subMeshCount = 1;
                mesh.SetTriangles(grooveTriangles, 0);
            }
            else
            {
                mesh.subMeshCount = 2; // 0 = shoulders/walls/skirts/bottom (`material`), 1 = the groove itself (`grooveMaterial`) - see IBlockProfile.IsGrooveSegment
                mesh.SetTriangles(mainTriangles, 0);
                mesh.SetTriangles(grooveTriangles, 1);
            }
            mesh.RecalculateNormals();
            Vector3[] normals = SanitizeNormals(mesh.normals);
            mesh.normals = normals;
            mesh.SetUVs(0, BuildBoxProjectedUVs(vertices, normals));
            mesh.RecalculateTangents();
            mesh.tangents = SanitizeTangents(mesh.tangents, normals);
            mesh.RecalculateBounds();

            // A groove insert (see GrooveInsert) renders only the groove and
            // its own walls; the collider keeps the whole block.
            Mesh renderMesh = mesh;
            if (grooveInsert && !grooveOnly)
            {
                renderMesh = Instantiate(mesh);
                renderMesh.name = "TrackBlockGrooveInsert";
                List<int> insertTriangles = new List<int>(grooveTriangles);
                insertTriangles.AddRange(insertExtraTriangles);
                RemoveDegenerateTriangles(vertices, insertTriangles);
                renderMesh.subMeshCount = 1;
                renderMesh.SetTriangles(insertTriangles, 0);
                renderMesh.RecalculateBounds();
            }

            meshFilter.sharedMesh = renderMesh;
            // A groove-only block (see GrooveOnly) is a planning-view
            // picture, never rolled on - and may well have no triangles at
            // all (e.g. still on its default flat profile), which PhysX
            // rejects as a collision mesh.
            meshCollider.sharedMesh = grooveOnly ? null : mesh;
            if (grooveOnly) meshCollider.enabled = false;
            meshCollider.sharedMaterial = LowFrictionMaterial();

            ApplyMaterial();
            ApplyOrientation();
        }

        /// Default sweep: entry (local Z = -HalfLength) straight to exit
        /// (local Z = +HalfLength) - unchanged since before 0040, used for
        /// every block except an actual 90-degree turn (see isCurved).
        /// Appends the top surface (inset for the rounded rim, see
        /// InsetTopVertices) and the flat bottom; the walls and the rounded
        /// rim come from the boundary loop it hands back (see
        /// AppendRimAndWalls).
        private void BuildStraightMesh(List<Vector3> vertices, List<int> mainTriangles, List<int> grooveTriangles,
            List<Vector3> rimLoop, List<bool> rimLoopGroove, float rimRadius)
        {
            float halfDrop = Drop * 0.5f;

            Vector2[] entryCrossSection;
            Vector2[] exitCrossSection;
            bool entryFlat = false; // closed-end flat half: shoulder material all the way across (see forceShoulderMaterial)
            bool exitFlat = false;

            if (profile is IClosedEndBlockProfile closedEnd)
            {
                // Groove-shaped on the open half, a flattened (same points,
                // Y=0) version of it on the closed half, so both halves
                // share the same point layout and the internal wall between
                // them (see AppendInternalWall) can connect them point for
                // point - only the arc points actually differ in height,
                // since the shoulder points already sit at Y=0 either way.
                Vector2[] grooveShape = profile.BuildCrossSection(size);
                Vector2[] flatShape = FlattenToRim(grooveShape);
                float wallZ = Mathf.Clamp(closedEnd.WallZ, -HalfLength * 0.9f, HalfLength * 0.9f);

                if (closedEnd.ClosedAtEntry)
                {
                    entryCrossSection = OffsetY(flatShape, halfDrop);
                    exitCrossSection = OffsetY(grooveShape, -halfDrop);
                    entryFlat = true;

                    AppendTopSurface(entryCrossSection, -HalfLength, flatShape, wallZ, vertices, mainTriangles, grooveTriangles, forceShoulderMaterial: true);
                    AppendTopSurface(grooveShape, wallZ, exitCrossSection, HalfLength, vertices, mainTriangles, grooveTriangles);
                    int wallStart = mainTriangles.Count;
                    AppendInternalWall(flatShape, grooveShape, wallZ, vertices, mainTriangles, flip: true);
                    insertExtraTriangles.AddRange(mainTriangles.GetRange(wallStart, mainTriangles.Count - wallStart));
                }
                else
                {
                    entryCrossSection = OffsetY(grooveShape, halfDrop);
                    exitCrossSection = OffsetY(flatShape, -halfDrop);
                    exitFlat = true;

                    AppendTopSurface(entryCrossSection, -HalfLength, grooveShape, wallZ, vertices, mainTriangles, grooveTriangles);
                    AppendTopSurface(flatShape, wallZ, exitCrossSection, HalfLength, vertices, mainTriangles, grooveTriangles, forceShoulderMaterial: true);
                    int wallStart = mainTriangles.Count;
                    AppendInternalWall(flatShape, grooveShape, wallZ, vertices, mainTriangles, flip: false);
                    insertExtraTriangles.AddRange(mainTriangles.GetRange(wallStart, mainTriangles.Count - wallStart));
                }
            }
            else
            {
                Vector2[] baseCrossSection = profile.BuildCrossSection(size);
                entryCrossSection = OffsetY(baseCrossSection, halfDrop);
                exitCrossSection = OffsetY(baseCrossSection, -halfDrop);
                AppendTopSurface(entryCrossSection, -HalfLength, exitCrossSection, HalfLength, vertices, mainTriangles, grooveTriangles);
            }

            InsetTopVertices(vertices, rimRadius);

            // Boundary loop: entry edge left to right, then exit edge right
            // to left - the two side edges are the implicit closing edges
            // between them (see AppendRimAndWalls).
            int n = entryCrossSection.Length;
            for (int j = 0; j < n; j++)
            {
                rimLoop.Add(new Vector3(entryCrossSection[j].x, entryCrossSection[j].y, -HalfLength));
                rimLoopGroove.Add(j < n - 1 && !entryFlat && profile.IsGrooveSegment(j, size));
            }
            for (int j = n - 1; j >= 0; j--)
            {
                rimLoop.Add(new Vector3(exitCrossSection[j].x, exitCrossSection[j].y, HalfLength));
                rimLoopGroove.Add(j > 0 && !exitFlat && profile.IsGrooveSegment(j - 1, size));
            }

            AppendBottom(entryCrossSection, vertices, mainTriangles);
        }

        private const int CurveRingSegments = 8; // resolution of the 90-degree arc sweep - see 0040

        /// Curved 90-degree sweep for a turning Normal block (see 0040):
        /// builds CurveRingSegments+1 rings along a quarter-circle arc from
        /// the entry edge (curveInVec side of the square footprint) to the
        /// exit edge (curveOutVec side), instead of BuildStraightMesh's
        /// single linear sweep.
        /// Geometry (see the 0040 plan for the full derivation): with
        /// R = HalfLength (== half the square footprint's width too),
        /// entry point A = -curveInVec*R, exit point B = curveOutVec*R, the
        /// arc center is C = R*(curveOutVec - curveInVec) - this places
        /// both A and B at distance R from C for ANY curveInVec/curveOutVec,
        /// and since they're perpendicular here, exactly a 90-degree arc.
        /// At parameter t in [0,1] (angle = t*90 degrees):
        ///   position(t)  = C + R * (cos(angle)*(-curveOutVec) + sin(angle)*curveInVec)
        ///   forward(t)   ~ sin(angle)*curveOutVec + cos(angle)*curveInVec
        ///   right(t)     = Cross(up, forward(t)) - same convention as the
        ///                  implicit right=+X when forward=+Z in the
        ///                  straight sweep, just rotated per ring.
        /// Each ring's own Y offset ramps Tilt's Drop linearly across the
        /// sweep, same as the straight sweep's halfDrop but generalized
        /// from 2 rings to N.
        /// Like BuildStraightMesh, only the top surface (inset for the
        /// rounded rim) and the bottom are built here - the outer walls and
        /// the rim come from the boundary loop (see AppendRimAndWalls): the
        /// entry ring, the outer far edges (fill points) or the inner rail,
        /// the exit ring, and back.
        private void BuildCurvedMesh(List<Vector3> vertices, List<int> mainTriangles, List<int> grooveTriangles,
            List<Vector3> rimLoop, List<bool> rimLoopGroove, float rimRadius)
        {
            float radius = HalfLength;
            Vector3 center = radius * (curveOutVec - curveInVec);

            int ringCount = CurveRingSegments + 1;
            Vector2[] crossSection = profile.BuildCrossSection(size);

            // Which cross-section index (0 or the last one) is the
            // channel's OUTER rail - the one that actually needs the
            // corner filler - versus the INNER one that collapses exactly
            // onto the pivot corner (see AppendCurvedFillerSegment) depends
            // on the turn's rotational sense: Cross(up, curveInVec) equals
            // +curveOutVec for a "clockwise" turn (outer = index 0) and
            // -curveOutVec for "counter-clockwise" (outer = the last
            // index) - verified by hand for both senses. Getting this
            // backwards for one of the two senses is exactly what made the
            // filler attach to the wrong (already-at-the-corner) side,
            // stretching it across the groove instead of into the empty
            // far corner.
            bool isClockwise = Vector3.Dot(Vector3.Cross(Vector3.up, curveInVec), curveOutVec) > 0f;
            int railIndex = isClockwise ? 0 : crossSection.Length - 1;
            bool railFirst = !isClockwise; // see AppendCurvedFillerSegment's natural-order requirement

            Vector3[] ringCenters = new Vector3[ringCount];
            Vector3[] ringRights = new Vector3[ringCount];
            Vector2[][] ringCrossSections = new Vector2[ringCount][];
            Vector3[] ringFillPoints = new Vector3[ringCount]; // see AppendCurvedFillerSegment - fills the square's far corner

            for (int r = 0; r < ringCount; r++)
            {
                float t = (float)r / CurveRingSegments;
                float angle = t * Mathf.PI * 0.5f;
                Vector3 radial = Mathf.Cos(angle) * -curveOutVec + Mathf.Sin(angle) * curveInVec;
                Vector3 forward = Mathf.Sin(angle) * curveOutVec + Mathf.Cos(angle) * curveInVec;

                ringCenters[r] = center + radius * radial;
                ringRights[r] = Vector3.Cross(Vector3.up, forward);
                ringCrossSections[r] = OffsetY(crossSection, Drop * (0.5f - t));

                // Distance from center, along the same radial direction, to
                // where it hits the block's TRUE square boundary (the two
                // far edges, meeting at the corner diagonally opposite the
                // curve's pivot corner) - see the 0040 follow-up fix's
                // derivation. sin/cos of angle are exactly radial's own
                // dot products with curveInVec/-curveOutVec here, so this
                // needs no separate trig call; Max avoids a divide-by-zero
                // at the two ends, where it correctly matches the
                // cross-section's own half-width (radius) exactly.
                float fillDistance = 2f * radius / Mathf.Max(Mathf.Sin(angle), Mathf.Cos(angle));
                ringFillPoints[r] = center + fillDistance * radial + Vector3.up * (Drop * (0.5f - t));
            }

            // Top first (inset as a whole for the rounded rim), bottom after.
            for (int pass = 0; pass < 2; pass++)
            {
                bool bottom = pass == 1;
                for (int r = 0; r < ringCount - 1; r++)
                {
                    if (bottom)
                        AppendCurvedBottomSegment(ringCenters[r], ringRights[r], ringCrossSections[r],
                            ringCenters[r + 1], ringRights[r + 1], ringCrossSections[r + 1], vertices, mainTriangles);
                    else
                        AppendCurvedTopSurfaceSegment(ringCenters[r], ringRights[r], ringCrossSections[r],
                            ringCenters[r + 1], ringRights[r + 1], ringCrossSections[r + 1], vertices, mainTriangles, grooveTriangles);

                    Vector3 nearRail = RingPoint(ringCenters[r], ringRights[r], ringCrossSections[r][railIndex]);
                    Vector3 farRail = RingPoint(ringCenters[r + 1], ringRights[r + 1], ringCrossSections[r + 1][railIndex]);
                    AppendCurvedFillerSegment(nearRail, ringFillPoints[r], farRail, ringFillPoints[r + 1], railFirst, bottom, vertices, mainTriangles);
                }

                if (!bottom) InsetTopVertices(vertices, rimRadius);
            }

            // Boundary loop. Ring 0 and the last ring sit exactly on the
            // entry/exit edges; between them the outer side follows the
            // fill points (the true square boundary - its ends coincide
            // with the outer rail's), the inner side the inner rail (which
            // collapses onto the pivot corner for a full-width cross-
            // section - AppendRimAndWalls drops those duplicates).
            int n = crossSection.Length;
            int last = ringCount - 1;
            for (int j = 0; j < n; j++)
            {
                rimLoop.Add(RingPoint(ringCenters[0], ringRights[0], ringCrossSections[0][j]));
                rimLoopGroove.Add(j < n - 1 && profile.IsGrooveSegment(j, size));
            }
            for (int r = 1; r < last; r++)
            {
                rimLoop.Add(railIndex == n - 1 ? ringFillPoints[r] : RingPoint(ringCenters[r], ringRights[r], ringCrossSections[r][n - 1]));
                rimLoopGroove.Add(false);
            }
            for (int j = n - 1; j >= 0; j--)
            {
                rimLoop.Add(RingPoint(ringCenters[last], ringRights[last], ringCrossSections[last][j]));
                rimLoopGroove.Add(j > 0 && profile.IsGrooveSegment(j - 1, size));
            }
            for (int r = last - 1; r >= 1; r--)
            {
                rimLoop.Add(railIndex == 0 ? ringFillPoints[r] : RingPoint(ringCenters[r], ringRights[r], ringCrossSections[r][0]));
                rimLoopGroove.Add(false);
            }
        }

        /// Maps a profile's 2D cross-section point (x = lateral offset,
        /// y = vertical offset) into 3D through a ring's own center/right
        /// transform - the curved-sweep equivalent of a straight sweep's
        /// implicit (x, y, z) construction.
        private static Vector3 RingPoint(Vector3 center, Vector3 right, Vector2 point) => center + right * point.x + Vector3.up * point.y;

        private static Vector3 RingFloorPoint(Vector3 center, Vector3 right, float x, float bottomY) => center + right * x + Vector3.up * bottomY;

        /// Curved analogue of AppendTopSurface: identical winding/groove-
        /// split logic, just mapping each cross-section point through its
        /// own ring's center/right transform instead of a shared (x, y, z).
        private void AppendCurvedTopSurfaceSegment(Vector3 nearCenter, Vector3 nearRight, Vector2[] nearCrossSection,
            Vector3 farCenter, Vector3 farRight, Vector2[] farCrossSection,
            List<Vector3> vertices, List<int> mainTriangles, List<int> grooveTriangles)
        {
            int nearRing = vertices.Count;
            for (int j = 0; j < nearCrossSection.Length; j++)
                vertices.Add(RingPoint(nearCenter, nearRight, nearCrossSection[j]));

            int farRing = vertices.Count;
            for (int j = 0; j < farCrossSection.Length; j++)
                vertices.Add(RingPoint(farCenter, farRight, farCrossSection[j]));

            for (int j = 0; j < nearCrossSection.Length - 1; j++)
            {
                int a = nearRing + j;
                int b = nearRing + j + 1;
                int c = farRing + j;
                int d = farRing + j + 1;

                List<int> triangles = profile.IsGrooveSegment(j, size) ? grooveTriangles : mainTriangles;
                triangles.Add(a); triangles.Add(c); triangles.Add(b);
                triangles.Add(b); triangles.Add(c); triangles.Add(d);
            }
        }

        /// Curved analogue of AppendBottom, one ring-segment at a time -
        /// both rings' left/right footprint points at BottomY, still a flat
        /// quad since BottomY is constant across every ring.
        private void AppendCurvedBottomSegment(Vector3 nearCenter, Vector3 nearRight, Vector2[] nearCrossSection,
            Vector3 farCenter, Vector3 farRight, Vector2[] farCrossSection, List<Vector3> vertices, List<int> triangles)
        {
            float nearLeftX = nearCrossSection[0].x;
            float nearRightX = nearCrossSection[nearCrossSection.Length - 1].x;
            float farLeftX = farCrossSection[0].x;
            float farRightX = farCrossSection[farCrossSection.Length - 1].x;

            AppendQuad(
                RingFloorPoint(nearCenter, nearRight, nearLeftX, BottomY), RingFloorPoint(nearCenter, nearRight, nearRightX, BottomY),
                RingFloorPoint(farCenter, farRight, farLeftX, BottomY), RingFloorPoint(farCenter, farRight, farRightX, BottomY),
                vertices, triangles, flip: true);
        }

        /// Fills the block's TRUE square footprint out to its actual edges:
        /// the channel tube built by AppendCurved*Segment above is
        /// deliberately narrower than the full square (its own outer rail -
        /// nearRail/farRail, at whichever cross-section index BuildCurvedMesh
        /// determined is the outer one for this turn's rotational sense -
        /// traces an arc that cuts across the corner diagonally opposite
        /// the curve's pivot corner instead of reaching it), so without
        /// this the block's silhouette would be rounded there instead of
        /// square. This adds the missing flat shoulder strip from that
        /// same outer rail out to nearFill/farFill (the true square
        /// boundary, see BuildCurvedMesh's fillDistance) - its top
        /// (bottom = false) or its bottom (bottom = true). The exterior
        /// wall at the fill boundary is part of the boundary loop since
        /// 0074 (see AppendRimAndWalls).
        /// railFirst says whether the rail point sits at the LOWER lateral
        /// index than the (virtual, one-step-further-out) fill point, or
        /// the other way around - it flips between the two rotational
        /// senses because the outer rail itself is at index 0 for one
        /// sense and at the last index for the other (see BuildCurvedMesh),
        /// and getting this order backwards inverts the resulting normal -
        /// see AppendCurvedTopSurfaceSegment's own (a, c, b)(b, c, d)
        /// pattern, which this mirrors for a "natural low-to-high index"
        /// pair plus AppendQuad's flip.
        private void AppendCurvedFillerSegment(Vector3 nearRail, Vector3 nearFill, Vector3 farRail, Vector3 farFill,
            bool railFirst, bool bottom, List<Vector3> vertices, List<int> triangles)
        {
            if (bottom)
            {
                nearRail.y = BottomY;
                nearFill.y = BottomY;
                farRail.y = BottomY;
                farFill.y = BottomY;
            }

            Vector3 nearLow = railFirst ? nearRail : nearFill;
            Vector3 nearHigh = railFirst ? nearFill : nearRail;
            Vector3 farLow = railFirst ? farRail : farFill;
            Vector3 farHigh = railFirst ? farFill : farRail;

            // Same natural-low-to-high-index pattern as
            // AppendCurvedTopSurfaceSegment/AppendCurvedBottomSegment
            // (flip:false for the up-facing top, flip:true for the
            // down-facing bottom), just with the rail/fill order swapped
            // per railFirst.
            AppendQuad(nearLow, nearHigh, farLow, farHigh, vertices, triangles, flip: bottom);
        }

        private static PhysicsMaterial lowFrictionMaterial;

        /// Low friction/no bounce so a marble rolls smoothly across block
        /// boundaries instead of catching or bouncing at an edge.
        private static PhysicsMaterial LowFrictionMaterial()
        {
            if (lowFrictionMaterial == null)
            {
                lowFrictionMaterial = new PhysicsMaterial("TrackBlockSurface")
                {
                    dynamicFriction = 0.05f,
                    staticFriction = 0.05f,
                    bounciness = 0f,
                    frictionCombine = PhysicsMaterialCombine.Minimum,
                    bounceCombine = PhysicsMaterialCombine.Minimum
                };
            }
            return lowFrictionMaterial;
        }

        private static Vector2[] OffsetY(Vector2[] source, float dy)
        {
            Vector2[] result = new Vector2[source.Length];
            for (int i = 0; i < source.Length; i++) result[i] = new Vector2(source[i].x, source[i].y + dy);
            return result;
        }

        private void CacheComponents()
        {
            if (meshFilter == null) meshFilter = GetComponent<MeshFilter>();
            if (meshRenderer == null) meshRenderer = GetComponent<MeshRenderer>();
            if (meshCollider == null) meshCollider = GetComponent<MeshCollider>();
        }

        private void ApplyMaterial()
        {
            CacheComponents();
            if (material == null) return;
            Material groove = grooveMaterial != null ? grooveMaterial : material;
            if (grooveOnly || grooveInsert)
            {
                meshRenderer.sharedMaterials = new[] { flatShaded ? FlatShading.GetFlat(groove) : groove };
                return;
            }
            meshRenderer.sharedMaterials = flatShaded
                ? new[] { FlatShading.GetFlat(material), FlatShading.GetFlat(groove) }
                : new[] { material, groove };
        }

        private bool flatShaded;
        private bool grooveOnly;
        private bool grooveInsert;

        /// Renders only the groove itself - its surface, a closed end's
        /// internal wall and the end walls below it - set into an authored
        /// terrain that forms everything around it (terrain-first workflow,
        /// ticket 0085: SeamlessTerrain cuts the matching hole). Unlike
        /// GrooveOnly the block stays a full gameplay block: same geometry,
        /// collider, traces and triggers; and the visual effects (see
        /// BlockVisualEffectSystem) now act on the groove.
        public bool GrooveInsert
        {
            get => grooveInsert;
            set
            {
                if (grooveInsert == value) return;
                grooveInsert = value;
                Rebuild();
            }
        }

        /// Builds and renders only the rollable groove, no body - used by
        /// the planning view's cards (see TrackBlockSpawner.BuildCardBlock),
        /// which show just their pipe shape on top of the cell's own base
        /// block, so the card itself has no color of its own.
        public bool GrooveOnly
        {
            get => grooveOnly;
            set
            {
                if (grooveOnly == value) return;
                grooveOnly = value;
                Rebuild();
            }
        }

        /// Renders with FlatShading's light-independent copies of Material/
        /// GrooveMaterial instead of the originals (see 0077) - kept across
        /// every Rebuild, which reassigns the materials. Material and
        /// GrooveMaterial themselves stay the originals.
        public bool FlatShaded
        {
            get => flatShaded;
            set
            {
                if (flatShaded == value) return;
                flatShaded = value;
                ApplyMaterial();
            }
        }

        /// Yaw only - rotates the whole block around the vertical axis so
        /// it faces the travel direction. Tilt lives in the mesh itself
        /// (see Rebuild), not in the transform, so the block's footprint
        /// stays a normal, level box (flat bottom, vertical sides) at any
        /// yaw, and yaw/tilt never need to be composed into one rotation.
        private void ApplyOrientation()
        {
            transform.localRotation = Quaternion.Euler(0f, yawDegrees, 0f);
        }

        private float HalfLength => size.y * 0.5f;
        private float BottomY => -height;

        /// Splits the top surface's quads across the two submeshes (see
        /// Rebuild) by asking the profile which cross-section segments are
        /// groove vs. shoulder, so e.g. GrooveBlockProfile's rollable U can
        /// render in its own material distinct from the flat shoulders.
        /// nearZ/farZ let a closed-end block (see IClosedEndBlockProfile)
        /// call this twice - once per half - instead of always spanning the
        /// full -HalfLength..HalfLength range. forceShoulderMaterial skips
        /// the groove/shoulder split entirely (always shoulder material) -
        /// used for a closed-end block's flat half, which has no groove to
        /// speak of even though it shares the groove profile's own point
        /// layout (see FlattenToRim).
        private void AppendTopSurface(Vector2[] nearCrossSection, float nearZ, Vector2[] farCrossSection, float farZ, List<Vector3> vertices, List<int> mainTriangles, List<int> grooveTriangles, bool forceShoulderMaterial = false)
        {
            int nearRing = vertices.Count;
            for (int j = 0; j < nearCrossSection.Length; j++)
                vertices.Add(new Vector3(nearCrossSection[j].x, nearCrossSection[j].y, nearZ));

            int farRing = vertices.Count;
            for (int j = 0; j < farCrossSection.Length; j++)
                vertices.Add(new Vector3(farCrossSection[j].x, farCrossSection[j].y, farZ));

            for (int j = 0; j < nearCrossSection.Length - 1; j++)
            {
                int a = nearRing + j;
                int b = nearRing + j + 1;
                int c = farRing + j;
                int d = farRing + j + 1;

                List<int> triangles = !forceShoulderMaterial && profile.IsGrooveSegment(j, size) ? grooveTriangles : mainTriangles;
                triangles.Add(a); triangles.Add(c); triangles.Add(b);
                triangles.Add(b); triangles.Add(c); triangles.Add(d);
            }
        }

        /// Same X positions as the given cross-section, but flattened to
        /// Y=0 (the shoulder/rim height) - the "closed" counterpart to a
        /// groove cross-section, used by a closed-end block's flat half
        /// (see IClosedEndBlockProfile) so it shares that cross-section's
        /// exact point layout and can be joined to it point-for-point by
        /// AppendInternalWall.
        private static Vector2[] FlattenToRim(Vector2[] source)
        {
            Vector2[] result = new Vector2[source.Length];
            for (int i = 0; i < source.Length; i++) result[i] = new Vector2(source[i].x, 0f);
            return result;
        }

        /// Seals the step between a closed-end block's flat half and its
        /// groove half at their shared Z (see Rebuild) - like an outer wall,
        /// but dropping to another cross-section's own per-point height
        /// instead of a constant BottomY, so it exactly fills the gap where
        /// the flat top (Y=0 throughout) sits above the groove's arc
        /// (dipping below Y=0). Degenerates to a zero-height, invisible
        /// quad on the shoulder segments, where both cross-sections already
        /// agree (Y=0), which is harmless.
        private static void AppendInternalWall(Vector2[] topCrossSection, Vector2[] bottomCrossSection, float z, List<Vector3> vertices, List<int> triangles, bool flip)
        {
            for (int j = 0; j < topCrossSection.Length - 1; j++)
            {
                Vector2 topA = topCrossSection[j];
                Vector2 topB = topCrossSection[j + 1];
                Vector2 bottomA = bottomCrossSection[j];
                Vector2 bottomB = bottomCrossSection[j + 1];
                AppendQuad(
                    new Vector3(topA.x, topA.y, z), new Vector3(topB.x, topB.y, z),
                    new Vector3(bottomA.x, bottomA.y, z), new Vector3(bottomB.x, bottomB.y, z),
                    vertices, triangles, flip);
            }
        }

        private const int EdgeRoundSegments = 4; // resolution of the rounded top edge's quarter circle - see AppendRimAndWalls/0074

        private float footprintHalfX; // half the footprint's X extent for the current Rebuild - see InsetPoint

        /// The rounding radius actually used for this block (see 0074):
        /// edgeRadius, but never wider than the flat shoulder next to the
        /// groove (so the inset never reaches the groove's rim), never
        /// deeper than the block's own body below the groove's lowest
        /// point, and never past a closed-end block's internal wall.
        private float ComputeEdgeRadius()
        {
            if (edgeRadius <= 0f) return 0f;

            float radius = Mathf.Min(edgeRadius, 0.45f * Mathf.Min(size.x, size.y));

            Vector2[] crossSection = profile.BuildCrossSection(size);
            int n = crossSection.Length;
            float minY = 0f;
            for (int i = 0; i < n; i++) minY = Mathf.Min(minY, crossSection[i].y);
            if (n >= 3)
            {
                float shoulder = Mathf.Min(crossSection[1].x - crossSection[0].x, crossSection[n - 1].x - crossSection[n - 2].x);
                radius = Mathf.Min(radius, 0.9f * shoulder);
            }

            minY -= Mathf.Abs(Drop) * 0.5f;
            radius = Mathf.Min(radius, 0.9f * (minY - BottomY));

            if (profile is IClosedEndBlockProfile closedEnd)
            {
                float wallZ = Mathf.Clamp(closedEnd.WallZ, -HalfLength * 0.9f, HalfLength * 0.9f);
                radius = Mathf.Min(radius, 0.9f * (HalfLength - Mathf.Abs(wallZ)));
            }

            return Mathf.Max(0f, radius);
        }

        /// Pulls a point inside the footprint shrunk by `inset` on all four
        /// sides - a point on the footprint's boundary moves exactly
        /// `inset` inward (both ways at a corner), anything further in
        /// stays put. Only X/Z change.
        private Vector3 InsetPoint(Vector3 point, float inset)
        {
            float halfX = Mathf.Max(0f, footprintHalfX - inset);
            float halfZ = Mathf.Max(0f, HalfLength - inset);
            return new Vector3(Mathf.Clamp(point.x, -halfX, halfX), point.y, Mathf.Clamp(point.z, -halfZ, halfZ));
        }

        /// Shrinks the just-built top surface (every vertex appended so
        /// far) by the rounding radius, making room for the rounded rim
        /// around it (see AppendRimAndWalls). No-op for radius 0.
        private void InsetTopVertices(List<Vector3> vertices, float radius)
        {
            if (radius <= 0f) return;
            for (int i = 0; i < vertices.Count; i++) vertices[i] = InsetPoint(vertices[i], radius);
        }

        /// A boundary point on level `level` of the rounded rim: level 0
        /// is the top surface's own (inset) edge, level EdgeRoundSegments
        /// the true footprint edge, `radius` lower - a quarter circle in
        /// between. Insetting the WHOLE loop per level makes the rim's
        /// strips meet in clean miters at the footprint corners.
        private Vector3 RimPoint(Vector3 boundaryPoint, float radius, int level)
        {
            float angle = (float)level / EdgeRoundSegments * Mathf.PI * 0.5f;
            float inset = radius * (1f - Mathf.Sin(angle));
            float drop = radius * (1f - Mathf.Cos(angle));
            return InsetPoint(boundaryPoint, inset) + Vector3.down * drop;
        }

        /// Everything around the top surface (see 0074): the rounded rim
        /// (radius > 0) and the vertical outer walls down to the bottom.
        /// rimLoop is the top surface's outer boundary BEFORE the rounding
        /// inset (every point on the true footprint edge), rimLoopGroove[i]
        /// whether the edge from point i to i+1 runs across the groove (so
        /// the rim over it keeps the groove material). With radius 0 this
        /// builds exactly the old side walls/end skirts.
        private void AppendRimAndWalls(List<Vector3> rimLoop, List<bool> rimLoopGroove, float radius,
            List<Vector3> vertices, List<int> mainTriangles, List<int> grooveTriangles)
        {
            RemoveDuplicateLoopPoints(rimLoop, rimLoopGroove);
            int count = rimLoop.Count;
            if (count < 3) return;

            // Walk the loop in one fixed rotational sense (positive signed
            // area in X/Z), which is what the triangle windings below are
            // derived for: (P, Q, P') / (Q, Q', P') then faces outward.
            float signedArea = 0f;
            for (int i = 0; i < count; i++)
            {
                Vector3 p = rimLoop[i];
                Vector3 q = rimLoop[(i + 1) % count];
                signedArea += p.x * q.z - q.x * p.z;
            }
            if (signedArea < 0f) ReverseLoop(rimLoop, rimLoopGroove);

            if (radius > 0f) AppendRoundedRim(rimLoop, rimLoopGroove, radius, vertices, mainTriangles, grooveTriangles);

            for (int i = 0; i < count; i++)
            {
                Vector3 p = radius > 0f ? RimPoint(rimLoop[i], radius, EdgeRoundSegments) : rimLoop[i];
                Vector3 q = radius > 0f ? RimPoint(rimLoop[(i + 1) % count], radius, EdgeRoundSegments) : rimLoop[(i + 1) % count];
                if (new Vector2(q.x - p.x, q.z - p.z).sqrMagnitude < 1e-10f) continue; // e.g. a curved block's inner rail collapsed onto its pivot corner

                int b = vertices.Count;
                vertices.Add(p);
                vertices.Add(q);
                vertices.Add(new Vector3(p.x, BottomY, p.z));
                vertices.Add(new Vector3(q.x, BottomY, q.z));
                mainTriangles.Add(b); mainTriangles.Add(b + 1); mainTriangles.Add(b + 2);
                mainTriangles.Add(b + 1); mainTriangles.Add(b + 3); mainTriangles.Add(b + 2);
                if (rimLoopGroove[i] && insertExtraTriangles != null)
                {
                    // The wall below the groove's own cross-section (a
                    // trigger drop's step): part of a groove insert.
                    insertExtraTriangles.Add(b); insertExtraTriangles.Add(b + 1); insertExtraTriangles.Add(b + 2);
                    insertExtraTriangles.Add(b + 1); insertExtraTriangles.Add(b + 3); insertExtraTriangles.Add(b + 2);
                }
            }
        }

        /// The rounded rim itself: EdgeRoundSegments+1 copies of the loop
        /// (see RimPoint), stitched level to level. Vertices are shared
        /// along each straight run so the rounding (and the groove's dip at
        /// an entry/exit edge) shades smoothly, but split at the
        /// footprint's corners so those stay crisp miters.
        private void AppendRoundedRim(List<Vector3> rimLoop, List<bool> rimLoopGroove, float radius,
            List<Vector3> vertices, List<int> mainTriangles, List<int> grooveTriangles)
        {
            int count = rimLoop.Count;

            List<int> breaks = new List<int>();
            for (int i = 0; i < count; i++)
            {
                Vector3 incoming = Horizontal(rimLoop[i] - rimLoop[(i - 1 + count) % count]).normalized;
                Vector3 outgoing = Horizontal(rimLoop[(i + 1) % count] - rimLoop[i]).normalized;
                if (Vector3.Dot(incoming, outgoing) < 0.7f) breaks.Add(i);
            }
            if (breaks.Count == 0) breaks.Add(0);

            int levels = EdgeRoundSegments + 1;
            for (int b = 0; b < breaks.Count; b++)
            {
                int start = breaks[b];
                int length = (breaks[(b + 1) % breaks.Count] - start + count) % count;
                if (length == 0) length = count; // a single break: the run is the whole loop
                int rowSize = length + 1;

                int baseIndex = vertices.Count;
                for (int k = 0; k < levels; k++)
                    for (int s = 0; s <= length; s++)
                        vertices.Add(RimPoint(rimLoop[(start + s) % count], radius, k));

                for (int k = 0; k < levels - 1; k++)
                {
                    for (int s = 0; s < length; s++)
                    {
                        int p = baseIndex + k * rowSize + s;
                        int q = p + 1;
                        int pBelow = p + rowSize;
                        int qBelow = pBelow + 1;

                        List<int> triangles = rimLoopGroove[(start + s) % count] ? grooveTriangles : mainTriangles;
                        triangles.Add(p); triangles.Add(q); triangles.Add(pBelow);
                        triangles.Add(q); triangles.Add(qBelow); triangles.Add(pBelow);
                    }
                }
            }
        }

        private static Vector3 Horizontal(Vector3 v) => new Vector3(v.x, 0f, v.z);

        /// Drops consecutive identical points (e.g. a curved block's inner
        /// rail, collapsed onto its pivot corner), keeping the material
        /// flag of the edge that actually leaves the surviving point.
        private static void RemoveDuplicateLoopPoints(List<Vector3> loop, List<bool> groove)
        {
            List<Vector3> keptPoints = new List<Vector3>(loop.Count);
            List<bool> keptGroove = new List<bool>(loop.Count);
            for (int i = 0; i < loop.Count; i++)
            {
                if (keptPoints.Count > 0 && (loop[i] - keptPoints[keptPoints.Count - 1]).sqrMagnitude < 1e-10f)
                {
                    keptGroove[keptGroove.Count - 1] = groove[i];
                    continue;
                }
                keptPoints.Add(loop[i]);
                keptGroove.Add(groove[i]);
            }
            if (keptPoints.Count > 1 && (keptPoints[keptPoints.Count - 1] - keptPoints[0]).sqrMagnitude < 1e-10f)
            {
                keptPoints.RemoveAt(keptPoints.Count - 1);
                keptGroove.RemoveAt(keptGroove.Count - 1);
            }

            loop.Clear(); loop.AddRange(keptPoints);
            groove.Clear(); groove.AddRange(keptGroove);
        }

        /// Reverses the loop's direction; edge i (point i -> i+1) becomes
        /// the edge between the same two points walked the other way, so
        /// its flag moves along with it.
        private static void ReverseLoop(List<Vector3> loop, List<bool> groove)
        {
            int count = loop.Count;
            List<bool> reversedGroove = new List<bool>(count);
            for (int i = 0; i < count; i++) reversedGroove.Add(groove[(2 * count - 2 - i) % count]);
            loop.Reverse();
            groove.Clear(); groove.AddRange(reversedGroove);
        }

        /// Drops triangles with (near) zero area - see Rebuild.
        private static void RemoveDegenerateTriangles(List<Vector3> vertices, List<int> triangles)
        {
            int write = 0;
            for (int read = 0; read + 2 < triangles.Count; read += 3)
            {
                int a = triangles[read], b = triangles[read + 1], c = triangles[read + 2];
                Vector3 cross = Vector3.Cross(vertices[b] - vertices[a], vertices[c] - vertices[a]);
                if (cross.sqrMagnitude < 1e-14f) continue;

                triangles[write++] = a;
                triangles[write++] = b;
                triangles[write++] = c;
            }
            triangles.RemoveRange(write, triangles.Count - write);
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);

        /// Any NaN/zero normal (a vertex only used by dropped triangles,
        /// or numerical noise) becomes plain up instead of poisoning the
        /// lighting.
        private static Vector3[] SanitizeNormals(Vector3[] normals)
        {
            for (int i = 0; i < normals.Length; i++)
            {
                if (!IsFinite(normals[i]) || normals[i].sqrMagnitude < 1e-8f) normals[i] = Vector3.up;
            }
            return normals;
        }

        /// RecalculateTangents yields NaN/zero tangents wherever a
        /// triangle's UVs are degenerate (e.g. where the box projection
        /// switches axis inside one triangle of the rounded rim) - URP Lit
        /// builds its normal through the tangent frame, so one such vertex
        /// renders as a NaN pixel that bloom turns into a flash. Replace
        /// them with any unit vector perpendicular to the normal.
        private static Vector4[] SanitizeTangents(Vector4[] tangents, Vector3[] normals)
        {
            for (int i = 0; i < tangents.Length; i++)
            {
                Vector4 t = tangents[i];
                Vector3 n = normals[i];
                Vector3 t3 = new Vector3(t.x, t.y, t.z);
                bool valid = IsFinite(t3) && !float.IsNaN(t.w) && t3.sqrMagnitude > 1e-8f && Mathf.Abs(Vector3.Dot(t3.normalized, n)) < 0.99f;
                if (valid) continue;

                Vector3 axis = Mathf.Abs(n.x) < 0.9f ? Vector3.right : Vector3.forward;
                Vector3 tangent = Vector3.Cross(axis, n).normalized;
                tangents[i] = new Vector4(tangent.x, tangent.y, tangent.z, 1f);
            }
            return tangents;
        }

        /// Box-projected UVs in block-local meters (see 0074): top/bottom
        /// faces use X/Z, walls X/Y or Z/Y - whichever axis the vertex
        /// normal leans to - so a textured material set in the Visuals tab
        /// tiles evenly (its own Tiling scales it) instead of sampling a
        /// single texel.
        private static List<Vector2> BuildBoxProjectedUVs(List<Vector3> vertices, Vector3[] normals)
        {
            List<Vector2> uvs = new List<Vector2>(vertices.Count);
            for (int i = 0; i < vertices.Count; i++)
            {
                Vector3 p = vertices[i];
                Vector3 n = i < normals.Length ? normals[i] : Vector3.up;
                float ax = Mathf.Abs(n.x), ay = Mathf.Abs(n.y), az = Mathf.Abs(n.z);
                if (ay >= ax && ay >= az) uvs.Add(new Vector2(p.x, p.z));
                else if (ax >= az) uvs.Add(new Vector2(p.z, p.y));
                else uvs.Add(new Vector2(p.x, p.y));
            }
            return uvs;
        }

        /// Flat bottom rectangle. X range is identical for the entry and
        /// exit rings (tilt only ever changes Y), so either can be used.
        private void AppendBottom(Vector2[] crossSection, List<Vector3> vertices, List<int> triangles)
        {
            float left = crossSection[0].x;
            float right = crossSection[crossSection.Length - 1].x;

            AppendQuad(
                new Vector3(left, BottomY, -HalfLength), new Vector3(right, BottomY, -HalfLength),
                new Vector3(left, BottomY, HalfLength), new Vector3(right, BottomY, HalfLength),
                vertices, triangles, flip: true);
        }

        private static void AppendQuad(Vector3 topLeft, Vector3 topRight, Vector3 bottomLeft, Vector3 bottomRight,
            List<Vector3> vertices, List<int> triangles, bool flip)
        {
            int baseIndex = vertices.Count;
            vertices.Add(topLeft);
            vertices.Add(topRight);
            vertices.Add(bottomLeft);
            vertices.Add(bottomRight);

            if (!flip)
            {
                triangles.Add(baseIndex); triangles.Add(baseIndex + 2); triangles.Add(baseIndex + 1);
                triangles.Add(baseIndex + 1); triangles.Add(baseIndex + 2); triangles.Add(baseIndex + 3);
            }
            else
            {
                triangles.Add(baseIndex); triangles.Add(baseIndex + 1); triangles.Add(baseIndex + 2);
                triangles.Add(baseIndex + 1); triangles.Add(baseIndex + 3); triangles.Add(baseIndex + 2);
            }
        }
    }
}
