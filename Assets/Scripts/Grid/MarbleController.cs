using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// Drives the marbles of every completed Start-to-Goal track of
    /// PathGrid's last validation, all running concurrently. Each track
    /// loops on one shared BeatClock (see 0043): only the blocks between
    /// Start and Goal count as the loop's steps, Start and Goal overlap
    /// the neighbouring laps - so a 16-step loop is an 18-block track -
    /// and every lap starts on a downbeat of its own SubLevel's loop
    /// (SubLevelDefinition.LoopLengthSteps, falling back to
    /// LevelData.LoopLengthSteps) - every track starts on the same beat 0,
    /// so Takte that are multiples of each other always share a downbeat
    /// (e.g. a 4-step kick under a 16-step melody). Play is refused whenever no track is
    /// currently complete.
    /// Keyboard-driven for now: SPACE toggles between planning (stopped,
    /// pipes editable) and simulation (playing) - S stops without clearing,
    /// R resets - so it is testable without any UI; the public methods are
    /// ready for UI buttons later.
    /// Lives on its own GameObject; grid is wired in the Inspector or
    /// auto-found at Awake. Cell-content reactions (sound, visual
    /// feedback) live entirely on the triggered TrackBlock's sibling
    /// components (see 0023) - this class only decides WHETHER a block
    /// triggers, never HOW it reacts, so it has no AudioSource of its own.
    /// </summary>
    public class MarbleController : MonoBehaviour
    {
        /// See 0014: three ways to try the marble's movement.
        /// Kinematic2D is the original, flat 2D grid movement (unchanged).
        /// Kinematic3D samples TrackBlockSpawner's groove directly, no
        /// physics engine involved. Physics3D drops a Rigidbody marble onto
        /// the spawned blocks' MeshColliders and lets gravity/collision roll it.
        public enum MovementMode { Kinematic2D, Kinematic3D, Physics3D }

        [SerializeField] private PathGrid grid;
        [SerializeField] private TrackBlockSpawner terrain;
        [SerializeField] private CameraFitter cameraFitter;
        [SerializeField] private MovementMode movementMode = MovementMode.Kinematic2D;
        [SerializeField] private float cellsPerSecond = 3f;
        [SerializeField] private float marbleRadius = 0.15f;
        [SerializeField] private float marbleRadius3D = 0.1f; // separate, smaller by default so it doesn't stick in the groove
        [SerializeField] private Color marbleColor = new Color(0.1f, 0.1f, 0.1f);
        [SerializeField] private float physicsDropHeight = 0.05f; // extra height above the Start the physics marble drops from
        [SerializeField] private float physicsSpawnOffset = 0.3f; // fraction of the first cell the physics marble spawns past Start, so it lands where the slope is already there
        [SerializeField] private float physicsGoalRadius = 0.25f; // horizontal distance to Goal at which a physics marble counts as arrived
        [SerializeField] private float physicsTimeoutMultiplier = 4f; // safety margin over the kinematic duration before a stuck physics marble is force-ended

        [Tooltip("Sekunden, in denen Rahmen, Labels und Instrument-Icons der 2D-Planung beim Wechsel in den Play-Modus ausblenden (see 0077).")]
        [SerializeField, Min(0f)] private float overlayFadeDuration = 0.25f;

        [Tooltip("Look of the 3D marble (see 0061). Empty = built-in walnut.")]
        [SerializeField] private MarbleDesign marbleDesign;

        private MarbleDesign fallbackDesign;
        private MarbleDesign ActiveDesign
        {
            get
            {
                if (marbleDesign != null) return marbleDesign;
                if (fallbackDesign == null) fallbackDesign = MarbleDesign.CreateWalnut();
                return fallbackDesign;
            }
        }

        private readonly List<Marble> marbles = new List<Marble>();
        private int activeRunCount;
        private BeatClock clock;

        /// True from the moment Play() is called until PlayRoutine has
        /// actually spawned the marble coroutines - keeps IsPlaying (and
        /// everything that polls it: CameraModeTransition's 2D->isometric
        /// swing, GridInputHandler's edit lock, PlaybackHintUI) true
        /// throughout TrackBlockSpawner.GrowToGameplay's height animation,
        /// even though no marble is moving yet (see 0048, simplified
        /// scope) - the camera swing and the block growth should read as
        /// one synchronized moment, not two.
        private bool starting;
        private Coroutine stopRoutine; // block sink-down after Stop(), see StopRoutine

        /// How long the marble may wait for TrackBlockSpawner to actually
        /// spawn a just-completed track's blocks before this lap is given
        /// up on - the two components' Update order is undefined, so the
        /// very frame Play() was pressed the blocks may not exist yet.
        private const float TrackSpawnTimeoutSeconds = 1f;

        private CameraModeTransition cameraTransition;

        private SubLevelSwitchAnimator subLevelAnimator;

        /// SubLevel to edit next, requested while the play->planning return
        /// (or a previous SubLevel switch) was still animating - carried out
        /// the moment it has finished (see ProcessPendingSubLevelSwitch),
        /// since switching mid-animation left the camera and blocks in a
        /// mixed state. -1 = nothing pending.
        private int pendingSubLevelTarget = -1;

        /// While playing: the SubLevel the guided camera follows - starts
        /// on the edited one at Play, but can be switched to any other
        /// SubLevel that currently has a valid track (see
        /// PressNextSubLevel). -1 = not playing, use the active one.
        private int viewedSubLevelIndex = -1;

        public bool IsPlaying => starting || activeRunCount > 0;
        /// Testing needs a valid track in the SubLevel being edited - an
        /// earlier, already solved SubLevel's track doesn't count (it still
        /// loops alongside once playing). Without SubLevels the whole grid
        /// is the active area, so this is simply "any valid track".
        public bool CanPlay => HasCompletedTrackInActiveSubLevel();

        /// The SubLevel the guided camera and minimap focus on: the viewed
        /// one while playing, otherwise the one being edited.
        public int ViewedSubLevelIndex => IsPlaying && viewedSubLevelIndex >= 0 ? viewedSubLevelIndex : grid.ActiveSubLevelIndex;

        /// True while the 3D->2D return is still animating (blocks sinking,
        /// camera swinging back to top-down).
        public bool IsReturningToPlanning => !IsPlaying
            && (stopRoutine != null || (cameraTransition != null && cameraTransition.IsTransitioning));

        /// True while the 2D planning view animates from one SubLevel to
        /// another (see SubLevelSwitchAnimator) - editing is locked meanwhile.
        public bool IsSwitchingSubLevel => subLevelAnimator != null && subLevelAnimator.IsAnimating;

        private bool IsSubLevelSwitchBusy => IsReturningToPlanning || IsSwitchingSubLevel;
        public float MarbleRadius => marbleRadius;
        public float MarbleRadius3D => marbleRadius3D;

        /// The marble a follow-camera (see CameraModeTransition) should
        /// track: the first currently active one whose Start belongs to
        /// the SubLevel being edited right now (see 0046) - with several
        /// SubLevels unlocked and looping at once, an unscoped "first in
        /// the list" pick could just as well land on an already-finished
        /// earlier SubLevel's marble instead of the one the player is
        /// actually working on. Null while the active SubLevel has no
        /// marble running (e.g. its track isn't complete/playing yet) -
        /// CameraModeTransition's FollowMarble already no-ops on null.
        public Transform PrimaryMarbleTransform
        {
            get
            {
                foreach (Marble marble in marbles)
                {
                    if (marble != null && IsInViewedSubLevel(marble.StartCoord)) return marble.transform;
                }
                return null;
            }
        }

        /// Number of distinct tracks (one per Start) that currently have a
        /// marble in the SubLevel being edited (see 0057) - what the guided
        /// camera can switch between.
        public int ActiveTrackCount => CollectActiveStartCoords().Count;

        /// The marble of the trackIndex-th track of the active SubLevel
        /// (wrapped around ActiveTrackCount, tracks ordered by Start
        /// position so the order stays stable while laps come and go), or
        /// null while none is running (see 0057).
        public Transform GetTrackMarbleTransform(int trackIndex)
        {
            List<Vector2Int> starts = CollectActiveStartCoords();
            if (starts.Count == 0) return null;

            Vector2Int start = starts[((trackIndex % starts.Count) + starts.Count) % starts.Count];
            foreach (Marble marble in marbles)
            {
                if (marble != null && marble.StartCoord == start) return marble.transform;
            }
            return null;
        }

        private List<Vector2Int> CollectActiveStartCoords()
        {
            List<Vector2Int> starts = new List<Vector2Int>();
            foreach (Marble marble in marbles)
            {
                if (marble == null || !IsInViewedSubLevel(marble.StartCoord)) continue;
                if (!starts.Contains(marble.StartCoord)) starts.Add(marble.StartCoord);
            }
            starts.Sort((a, b) => a.y != b.y ? a.y.CompareTo(b.y) : a.x.CompareTo(b.x));
            return starts;
        }

        private bool IsInViewedSubLevel(Vector2Int coord)
        {
            if (grid.SubLevelCount == 0) return true;
            return grid.TryGetSubLevelIndexAt(coord, out int index) && index == ViewedSubLevelIndex;
        }

        /// Indices (ascending) of every unlocked SubLevel that currently
        /// has a valid Start-to-Goal track - the ones that loop while
        /// playing, and so the ones worth jumping to / showing on the minimap.
        public List<int> GetValidSubLevelIndices()
        {
            List<int> indices = new List<int>();
            if (grid == null || grid.SubLevelCount == 0) return indices;

            foreach (PathValidationResult result in grid.LastValidations)
            {
                if (!result.GoalReached || result.OrderedPath.Count == 0) continue;
                Vector2Int start = result.OrderedPath[0];
                if (!grid.IsInUnlockedSubLevel(start) || !grid.TryGetSubLevelIndexAt(start, out int index)) continue;
                if (!indices.Contains(index)) indices.Add(index);
            }
            indices.Sort();
            return indices;
        }

        private bool IsSubLevelValid(int index) => GetValidSubLevelIndices().Contains(index);

        /// The whole level is solved (see 0070): every SubLevel has a valid
        /// Start-to-Goal track at the same time - or, without SubLevels,
        /// the single implicit one does.
        public bool IsLevelComplete
        {
            get
            {
                if (grid == null) return false;
                if (grid.SubLevelCount == 0) return HasCompletedTrackInActiveSubLevel();
                return GetValidSubLevelIndices().Count == grid.SubLevelCount;
            }
        }

        /// Whether the player may switch the planning view to this SubLevel:
        /// any SubLevel reached so far, plus the first not-yet-reached one
        /// once the last reached SubLevel has a valid track.
        private bool CanEditSubLevel(int index)
        {
            if (grid.SubLevelCount == 0 || index < 0 || index >= grid.SubLevelCount) return false;
            int highest = grid.HighestReachedSubLevelIndex;
            if (index <= highest) return true;
            return index == highest + 1 && IsSubLevelValid(highest);
        }

        /// The SubLevel the "Zurück"/"Weiter" button leads to, or -1 if it
        /// should be hidden. Always the direct neighbour - of the edited
        /// SubLevel while planning, of the viewed one while playing.
        public int PreviousSubLevelTarget
        {
            get
            {
                int target = ViewedSubLevelIndex - 1;
                return grid.SubLevelCount > 0 && target >= 0 ? target : -1;
            }
        }

        public int NextSubLevelTarget
        {
            get
            {
                if (grid.SubLevelCount == 0) return -1;
                int target = ViewedSubLevelIndex + 1;
                if (target >= grid.SubLevelCount) return -1;
                if (!IsPlaying) return CanAdvanceSubLevel ? target : -1;
                return IsSubLevelValid(target) || CanEditSubLevel(target) ? target : -1;
            }
        }

        public void PressPreviousSubLevel() => PressSubLevel(PreviousSubLevelTarget);
        public void PressNextSubLevel() => PressSubLevel(NextSubLevelTarget);

        /// Whether a click on this SubLevel's progress tile (see 0073,
        /// SubLevelProgressUI) may jump straight to it: any unlocked
        /// SubLevel (CanEditSubLevel - reached before, or the next one once
        /// the last reached one is solved), while playing also any SubLevel
        /// with a valid track. Not the one already in focus.
        public bool CanJumpToSubLevel(int index)
        {
            if (grid == null || index < 0 || index >= grid.SubLevelCount || index == ViewedSubLevelIndex) return false;
            return CanEditSubLevel(index) || (IsPlaying && IsSubLevelValid(index));
        }

        /// Jumps straight to a SubLevel (progress tile click, see 0073) - same
        /// handling as the Zurück/Weiter buttons, just any distance.
        public void PressSubLevelTile(int index)
        {
            if (CanJumpToSubLevel(index)) PressSubLevel(index);
        }

        /// A SubLevel button / N / B key. While playing: a SubLevel with a
        /// valid track is simply watched (the guided camera jumps there,
        /// the simulation keeps running); any other one is meant to be
        /// built, so play mode is left first and the switch to it runs
        /// once the return animation has finished. While planning: switches
        /// right away, or queued while an animation is still running.
        private void PressSubLevel(int target)
        {
            if (target < 0) return;

            if (IsPlaying)
            {
                if (IsSubLevelValid(target))
                {
                    viewedSubLevelIndex = target;
                    return;
                }
                if (!CanEditSubLevel(target)) return;

                pendingSubLevelTarget = target;
                ResetMarble(); // back to planning first - ProcessPendingSubLevelSwitch takes over after the animation
                return;
            }

            if (IsSubLevelSwitchBusy) pendingSubLevelTarget = target;
            else TryGoToSubLevel(target);
        }

        private void ProcessPendingSubLevelSwitch()
        {
            if (pendingSubLevelTarget < 0 || IsSubLevelSwitchBusy) return;

            int target = pendingSubLevelTarget;
            pendingSubLevelTarget = -1;
            if (IsPlaying) return; // play was started again meanwhile - drop the request

            TryGoToSubLevel(target);
        }

        private void Awake()
        {
            if (grid == null) grid = FindAnyObjectByType<PathGrid>();
            if (terrain == null) terrain = FindAnyObjectByType<TrackBlockSpawner>();
            if (cameraFitter == null) cameraFitter = FindAnyObjectByType<CameraFitter>();
            cameraTransition = FindAnyObjectByType<CameraModeTransition>();

            subLevelAnimator = GetComponent<SubLevelSwitchAnimator>();
            if (subLevelAnimator == null) subLevelAnimator = gameObject.AddComponent<SubLevelSwitchAnimator>();
            subLevelAnimator.Init(grid, cameraFitter);
        }

        private void Update()
        {
            ProcessPendingSubLevelSwitch();

            if (Keyboard.current == null) return;

            if (Keyboard.current.spaceKey.wasPressedThisFrame) TogglePlay();
            if (Keyboard.current.sKey.wasPressedThisFrame) Stop();
            if (Keyboard.current.rKey.wasPressedThisFrame) ResetMarble();
            if (Keyboard.current.nKey.wasPressedThisFrame) PressNextSubLevel();
            if (Keyboard.current.bKey.wasPressedThisFrame) PressPreviousSubLevel();
        }

        /// Switches between planning (stopped, pipes editable) and
        /// simulation: stops and clears a running simulation, or starts one
        /// if a completed track exists. No-op if no track is valid yet.
        public bool TogglePlay()
        {
            if (IsPlaying)
            {
                ResetMarble();
                return true;
            }

            return Play();
        }

        public bool Play()
        {
            if (IsPlaying) return true;

            if (!CanPlay)
            {
                Debug.LogWarning("MarbleController: Play ignoriert, aktuell existiert keine gueltige Bahn.");
                return false;
            }

            if (stopRoutine != null)
            {
                StopCoroutine(stopRoutine); // Play pressed mid-return: finish the teardown instantly, then rebuild
                FinishStop();
            }

            pendingSubLevelTarget = -1;
            subLevelAnimator?.FinishNow(); // Play during a SubLevel switch: jump to its end first
            viewedSubLevelIndex = grid.ActiveSubLevelIndex;
            starting = true;
            StartCoroutine(PlayRoutine());
            return true;
        }

        /// Builds the 3D blocks, grows them from TrackBlockSpawner's flat
        /// starting height up to their real gameplay heights (see
        /// TrackBlockSpawner.GrowToGameplay/0048), and only then starts the
        /// actual marble laps - a Kinematic3D marble samples its trace at
        /// each block's FINAL local geometry regardless of the block's
        /// current Y position, so letting it roll before the grow animation
        /// finishes would visibly run it through/above a track that hasn't
        /// reached its own shape yet.
        private IEnumerator PlayRoutine()
        {
            // Builds the 3D blocks synchronously right here, before
            // anything below reads them - see TrackBlockSpawner.RebuildNow
            // - so the 3D representation only ever exists from this exact
            // switch onward, never throughout 2D planning (see 0047
            // follow-up).
            terrain?.RebuildNow();

            // The planning view's card blocks (see 0077) look exactly like
            // the 3D blocks at their flat start - same shape, same flat
            // shading - so swapping one for the other in this very frame
            // can't be seen: the cards simply start to grow. StartCoroutine
            // runs GrowToGameplay's flat setup synchronously, i.e. also in
            // this frame.
            terrain?.SetPlanningCardsVisible(false);
            Coroutine grow = terrain != null ? StartCoroutine(terrain.GrowToGameplay()) : null;

            // Frames, labels and instrument icons fade out over the first
            // moment of the growth instead of vanishing in one frame. Then
            // the whole 2D grid is hidden - otherwise Start/Goal (and every
            // other pipe) keep showing through in the 3D view (see 0048).
            // Disabling the GameObject only stops rendering/Update/input -
            // PathGrid's own data (LastValidations, CellToLocalPosition,
            // ...) stays fully readable while inactive, which
            // TrackBlockSpawner/this routine still rely on below.
            if (grid != null)
            {
                for (float t = 0f; t < overlayFadeDuration; t += Time.deltaTime)
                {
                    grid.SetOverlayFade(1f - t / overlayFadeDuration);
                    yield return null;
                }
                HidePlanningGrid();
            }

            if (grow != null) yield return grow;

            ClearMarbles();
            activeRunCount = 0;

            // Beat 0 is now - every track's first lap starts on it, right
            // as the grow animation finishes rather than when Play() was
            // first pressed.
            clock = new BeatClock(cellsPerSecond);

            foreach (PathValidationResult result in grid.LastValidations)
            {
                if (!result.GoalReached) continue;

                activeRunCount++;
                StartCoroutine(RunTrack(result.OrderedPath[0]));
            }

            starting = false;
        }

        /// Stops every track loop and every lap still in flight (see
        /// RunLap) - they're the only coroutines this component runs.
        /// Also tears down the 3D blocks (see TrackBlockSpawner.ClearAll) -
        /// IsPlaying flipping false always sends CameraModeTransition back
        /// to the 2D view anyway, so nothing of the 3D representation
        /// should still be sitting around once back in 2D planning (see
        /// 0047 follow-up).
        public void Stop()
        {
            bool wasPlaying = IsPlaying;
            AdoptViewedSubLevel();
            StopAllCoroutines(); // also cancels PlayRoutine/GrowToGameplay if Stop() lands mid-animation
            starting = false;
            activeRunCount = 0;
            stopRoutine = null;
            viewedSubLevelIndex = -1;

            // Stop() may land in the middle of PlayRoutine's overlay fade -
            // the grid must not stay visible, half-faded, above the
            // sinking blocks.
            if (wasPlaying) HidePlanningGrid();

            // Sink the blocks while CameraModeTransition swings back to
            // top-down, and only then tear them down and show the 2D grid
            // again - an instant ClearAll made the return look like a cut.
            if (terrain != null && isActiveAndEnabled)
                stopRoutine = StartCoroutine(StopRoutine());
            else
                FinishStop();
        }

        /// Leaving play mode while watching another SubLevel than the one
        /// being edited (play-mode jump, see PressSubLevel): planning
        /// continues on the watched SubLevel instead of snapping back to
        /// the one Play was started from. Runs before IsPlaying flips, so
        /// CameraModeTransition's 3D->2D swing already targets the new
        /// SubLevel's plan pose (CameraFitter fits ActiveSubLevelArea).
        private void AdoptViewedSubLevel()
        {
            if (!IsPlaying || viewedSubLevelIndex < 0 || viewedSubLevelIndex == grid.ActiveSubLevelIndex) return;
            if (!CanEditSubLevel(viewedSubLevelIndex)) return;
            grid.GoToSubLevel(viewedSubLevelIndex);
        }

        private IEnumerator StopRoutine()
        {
            yield return StartCoroutine(terrain.ShrinkToFlat());
            FinishStop();
        }

        private void FinishStop()
        {
            stopRoutine = null;
            terrain?.ClearAll();
            FlatShading.SetLitBlend(0f); // already there after ShrinkToFlat - not when it was skipped
            terrain?.SetPlanningCardsVisible(true); // the flat card blocks take over from the sunk 3D blocks, which look identical by now (see 0077)
            if (grid != null) grid.gameObject.SetActive(true);
        }

        /// Hides the 2D planning grid, its sprites restored to full
        /// opacity for the next time it shows (see PathGrid.SetOverlayFade).
        private void HidePlanningGrid()
        {
            if (grid == null) return;
            grid.SetOverlayFade(1f);
            grid.gameObject.SetActive(false);
        }

        public void ResetMarble()
        {
            Stop();
            ClearMarbles();
        }

        /// Progresses to the next SubLevel (see 0046) once the active one
        /// has a completed track - the same gate as CanPlay, so "build a
        /// valid track first" applies to advancing exactly as it does to
        /// test-playing it. Stops/clears any running simulation, since a
        /// SubLevel switch changes which tracks PathValidator resolves
        /// next (see PathGrid.ActiveSubLevelArea), and re-fits the 2D
        /// planning camera onto the newly active area right away - not
        /// just on the next play/stop transition (see CameraModeTransition,
        /// which only refits automatically when IsPlaying flips).
        /// The gate is the ACTIVE SubLevel's own track, not CanPlay - an
        /// earlier SubLevel's valid track would otherwise let the player
        /// skip ahead without ever solving this one. A SubLevel reached
        /// before needs no gate at all (see CanAdvanceSubLevel).
        public bool TryAdvanceSubLevel()
        {
            if (!CanAdvanceSubLevel)
            {
                Debug.LogWarning("MarbleController: Naechstes Sublevel ignoriert - es gibt keins, oder das aktive hat noch keine gueltige Bahn.");
                return false;
            }
            return TryGoToSubLevel(grid.ActiveSubLevelIndex + 1);
        }

        /// Steps back to the previous SubLevel for rework - always allowed.
        /// Later SubLevels already reached stay unlocked (see
        /// PathGrid.GoToSubLevel); only their GoalReached tracks play, so a
        /// broken track anywhere is simply silent.
        public bool TryGoToPreviousSubLevel() => grid.HasPreviousSubLevel && TryGoToSubLevel(grid.ActiveSubLevelIndex - 1);

        /// Makes the given SubLevel the edited one and animates the 2D
        /// planning view over to it (see SubLevelSwitchAnimator).
        private bool TryGoToSubLevel(int target)
        {
            if (!CanEditSubLevel(target)) return false;

            int from = grid.ActiveSubLevelIndex;
            if (!grid.GoToSubLevel(target)) return false;

            viewedSubLevelIndex = -1; // the explicit target wins - Stop() must not adopt the previously watched SubLevel over it
            StopForSubLevelSwitch();
            if (subLevelAnimator != null && isActiveAndEnabled) subLevelAnimator.Play(from, target);
            else cameraFitter?.Fit();
            cameraTransition?.ResyncToPlanPose(); // next 2D->3D swing starts from the new SubLevel's plan pose
            return true;
        }

        /// Godmode (see 0072, GodModeButtonUI): solves the whole level at
        /// once - every SubLevel gets a valid track and is unlocked. A
        /// running simulation goes back to planning first, since the 3D
        /// blocks were built from the old layout. Returns true if the level
        /// is complete afterwards.
        public bool GodModeSolveLevel()
        {
            if (grid == null) return false;

            pendingSubLevelTarget = -1;
            subLevelAnimator?.FinishNow();
            if (IsPlaying || stopRoutine != null) ResetMarble();
            else ClearMarbles();

            grid.SolveAllSubLevels();
            return IsLevelComplete;
        }

        /// A running simulation is stopped as before; while already planning
        /// only leftover marbles are cleared - Stop() would start another
        /// (empty) sink-down animation and delay the next queued click.
        private void StopForSubLevelSwitch()
        {
            if (IsPlaying || stopRoutine != null) ResetMarble();
            else ClearMarbles();
        }

        /// A SubLevel reached before stays reachable for good - even if the
        /// active one's track got broken while reworking it. Only a not yet
        /// reached SubLevel needs the active one's track first.
        public bool CanAdvanceSubLevel => grid.HasNextSubLevel
            && (grid.ActiveSubLevelIndex + 1 <= grid.HighestReachedSubLevelIndex || HasCompletedTrackInActiveSubLevel());
        public bool CanGoToPreviousSubLevel => grid.HasPreviousSubLevel;

        private bool HasCompletedTrackInActiveSubLevel()
        {
            IReadOnlyList<PathValidationResult> results = grid.LastValidations;
            for (int i = 0; i < results.Count; i++)
            {
                PathValidationResult result = results[i];
                if (result.GoalReached && result.OrderedPath.Count > 0 && grid.IsInActiveSubLevel(result.OrderedPath[0])) return true;
            }
            return false;
        }

        private void ClearMarbles()
        {
            foreach (Marble marble in marbles)
            {
                if (marble != null) Destroy(marble.gameObject);
            }
            marbles.Clear();
        }

        /// Keeps one track looping for as long as it stays completely
        /// validated (see 0043). Start and Goal are outside the loop's bar
        /// (always silent, see TrackBlockSpawner), so a lap's steps are
        /// only path[1..Count-2] and Start/Goal overlap the neighbouring
        /// laps: the next marble appears on Start the moment the current
        /// one reaches the last block before Goal. On a track exactly one
        /// loop long it then reaches path[1] on the very beat the current
        /// one reaches Goal - 16 steps = 18 blocks, looping every 16
        /// beats. On a shorter track it waits parked on Start until its
        /// lap is due.
        /// Each lap runs as its own coroutine (RunLap), since two marbles
        /// share the track during that overlap. Laps are scheduled on the
        /// shared clock's beat grid - lap k rolls off Start at exactly
        /// k * LapLengthInSteps beats, so nothing drifts. The path is
        /// re-resolved before every lap, so a pipe swap that breaks the
        /// track stops the loop at the next lap.
        private IEnumerator RunTrack(Vector2Int startCoord)
        {
            IReadOnlyList<Vector2Int> path = FindCurrentPath(startCoord);
            double startBeat = 0d; // beat this lap's marble rolls off Start - Play() just started the clock
            int stepsPerLoop = ResolveStepsPerLoop(startCoord);

            while (path != null)
            {
                Marble marble = CreateMarbleForMode();
                marble.SetStartCoord(startCoord);
                marbles.Add(marble);
                StartCoroutine(RunLap(marble, path, startBeat));

                double nextSpawnBeat = startBeat + path.Count - 2; // this marble reaches the last block before Goal
                startBeat += LapLengthInSteps(path.Count, stepsPerLoop);

                while (clock.CurrentBeat < nextSpawnBeat) yield return null;
                path = FindCurrentPath(startCoord);
            }

            activeRunCount--;
        }

        /// One marble's single run from Start to Goal (waiting parked on
        /// Start until startBeat first), after which it vanishes.
        private IEnumerator RunLap(Marble marble, IReadOnlyList<Vector2Int> path, double startBeat)
        {
            switch (movementMode)
            {
                case MovementMode.Kinematic3D:
                    yield return RunAlongPath3D(marble, path, startBeat);
                    break;
                case MovementMode.Physics3D:
                    yield return RunAlongPathPhysics(marble, path, startBeat);
                    break;
                default:
                    yield return RunAlongPath(marble, path, startBeat);
                    break;
            }

            marble.gameObject.SetActive(false);
            Destroy(marble.gameObject);
            marbles.Remove(marble);
        }

        /// A track's lap in beats: its steps (every block except Start and
        /// Goal) rounded up to whole loops of stepsPerLoop, so every track
        /// restarts on a shared downbeat - a shorter track rests until the
        /// next one, a longer one spans several loops. stepsPerLoop 0 falls
        /// back to the step count itself. Never below one beat, so a bare
        /// Start-Goal track can't spawn marbles endlessly.
        private static int LapLengthInSteps(int pathLength, int stepsPerLoop)
        {
            int steps = Mathf.Max(pathLength - 2, 1);
            if (stepsPerLoop <= 0) return steps;
            return (steps + stepsPerLoop - 1) / stepsPerLoop * stepsPerLoop;
        }

        /// The Takt of the SubLevel this track's Start lies in (a track
        /// never leaves its own SubLevel, see PathGrid.GetOwnSubLevelArea),
        /// or the level's own Takt without SubLevels.
        private int ResolveStepsPerLoop(Vector2Int startCoord)
        {
            if (grid.Level == null) return 0;
            int subLevelIndex = grid.TryGetSubLevelIndexAt(startCoord, out int index) ? index : -1;
            return grid.Level.ResolveLoopLengthSteps(subLevelIndex);
        }

        private Marble CreateMarbleForMode()
        {
            switch (movementMode)
            {
                case MovementMode.Kinematic3D:
                    return Marble.CreateSphere3D(transform, marbleRadius3D, withPhysics: false, ActiveDesign);
                case MovementMode.Physics3D:
                    return Marble.CreateSphere3D(transform, marbleRadius3D, withPhysics: true, ActiveDesign);
                default:
                    return Marble.Create(transform, marbleRadius, marbleColor);
            }
        }

        private IReadOnlyList<Vector2Int> FindCurrentPath(Vector2Int startCoord)
        {
            foreach (PathValidationResult result in grid.LastValidations)
            {
                if (!result.GoalReached) continue;
                if (result.OrderedPath.Count == 0 || result.OrderedPath[0] != startCoord) continue;
                return result.OrderedPath;
            }
            return null;
        }

        /// Flat 2D movement: cell i is reached at beat i of the lap, and the
        /// Goal holds its beat like every other cell, so a lap is
        /// path.Count beats in this mode too. Waits parked on Start until
        /// the lap's downbeat.
        private IEnumerator RunAlongPath(Marble marble, IReadOnlyList<Vector2Int> path, double lapStartBeat)
        {
            int lastIndex = path.Count - 1;
            int nextTrigger = 0;

            while (true)
            {
                double lapBeat = clock.CurrentBeat - lapStartBeat;

                float position = (float)System.Math.Max(0d, System.Math.Min(lapBeat, lastIndex));
                int from = Mathf.FloorToInt(position);
                int to = Mathf.Min(from + 1, lastIndex);
                marble.transform.localPosition = Vector3.Lerp(grid.CellToLocalPosition(path[from]), grid.CellToLocalPosition(path[to]), position - from);

                // Every cell reached by now - several at once only after a
                // frame hitch, so no note is ever skipped.
                while (nextTrigger <= lastIndex && nextTrigger <= lapBeat) TriggerCellContent(marble, path[nextTrigger++]);

                if (lapBeat >= path.Count) yield break;
                yield return null;
            }
        }

        /// Kinematic 3D movement: no physics engine involved. Every block
        /// defines the path the marble takes across IT - a straight roll,
        /// a curve's real arc, or a Trigger block's fall-bounce-roll onto
        /// its pad (see IMarbleTrace/0038) - and this simply plays those
        /// traces back end to end, each in its own real time, so the
        /// marble rolls away from Start, actually falls where the track
        /// drops, and vanishes into the Goal hole exactly where the
        /// terrain's hole is (see 0013/0014). Its rotation is faked to
        /// match (see RollMarble) from each frame's position delta, since
        /// sampling alone never turns it.
        /// Every block takes exactly one beat (1 / cellsPerSecond, see
        /// TrackTraceSegment.Duration), whatever its geometry - a cell is
        /// a beat, which is what keeps the sounds the marble sets off in
        /// time. Only the marble's pace WITHIN a block varies.
        /// A block's own trigger fires at its trace's ImpactTime - i.e.
        /// when the marble is SEEN arriving (hitting the pad), not when it
        /// crosses the cell boundary. That phase is identical on every
        /// Trigger block (see TriggerFallMarbleTrace), so the notes stay a
        /// whole number of beats apart.
        /// Position is read off the shared clock every frame (block =
        /// whole beats into the lap, progress = the fraction), never
        /// accumulated from Time.deltaTime - so it can't drift (see 0043).
        /// Before the lap's downbeat the marble waits parked at the very
        /// beginning of Start's trace.
        private IEnumerator RunAlongPath3D(Marble marble, IReadOnlyList<Vector2Int> path, double lapStartBeat)
        {
            // Park the marble at Start right away (a rough guess is fine -
            // it's replaced by the first real trace sample below), so it
            // never shows up at the origin for the frames the track's
            // blocks may still need to appear.
            marble.transform.position = terrain.GetShoulderWorldPosition(path, 0f) + Vector3.up * marbleRadius3D;

            float waited = 0f;
            while (!terrain.HasTrackFor(path) && waited < TrackSpawnTimeoutSeconds)
            {
                waited += Time.deltaTime;
                yield return null;
            }

            bool hasPreviousPosition = false;
            Vector3 previousPosition = Vector3.zero;
            int nextTrigger = 0;

            while (true)
            {
                double lapBeat = clock.CurrentBeat - lapStartBeat;

                // Segments are re-resolved every frame rather than cached
                // for the whole lap, so a pipe swap that rebuilds this
                // track underneath a running marble ends its lap cleanly
                // (RunTrack then re-checks the path) instead of sampling
                // dead blocks.
                double position = System.Math.Max(0d, System.Math.Min(lapBeat, path.Count));
                int index = System.Math.Min((int)position, path.Count - 1);
                if (!terrain.TryGetTraceSegment(path, index, cellsPerSecond, out TrackTraceSegment segment)) yield break;

                Vector3 worldPosition = segment.SampleWorld((float)(position - index) * segment.Duration, marbleRadius3D);
                if (hasPreviousPosition) RollMarble(marble, previousPosition, worldPosition);
                marble.transform.position = worldPosition;
                previousPosition = worldPosition;
                hasPreviousPosition = true;

                // Every block whose impact moment has passed - several at
                // once only after a frame hitch, so no note is ever skipped.
                while (nextTrigger < path.Count)
                {
                    if (!terrain.TryGetTraceSegment(path, nextTrigger, cellsPerSecond, out TrackTraceSegment triggerSegment)) yield break;
                    if (lapBeat < nextTrigger + triggerSegment.ImpactTime / triggerSegment.Duration) break;
                    TriggerCellContent(marble, path[nextTrigger++]);
                }

                if (lapBeat >= path.Count) yield break;
                yield return null;
            }
        }

        /// Kinematic3D has no physics engine to derive rolling from (unlike
        /// Physics3D, where real rolling contact against the MeshCollider
        /// already produces it) - a trace only ever moves the marble's
        /// position, never its rotation. This fakes the same
        /// visual: a sphere of marbleRadius3D rolling without slipping from
        /// `from` to `to` turns by angle = distance/radius, around the axis
        /// Vector3.Cross(Vector3.up, direction) - which is exactly the
        /// world-space angular velocity a real rolling ball would have here
        /// (from v = radius * (omega x up), solved for omega), so the top
        /// of the marble always turns toward where it's actually heading
        /// instead of spinning on an arbitrary or backwards axis.
        /// Only the HORIZONTAL part of the step drives it: rolling contact
        /// is what spins a marble, and a fall (see TriggerFallMarbleTrace)
        /// has none - counting its drop as rolling distance would make the
        /// marble spin up wildly in mid-air. On the track's own gentle
        /// slopes the two are the same to within a fraction of a percent.
        private void RollMarble(Marble marble, Vector3 from, Vector3 to)
        {
            Vector3 delta = to - from;
            delta.y = 0f;
            float distance = delta.magnitude;
            if (distance < 1e-6f) return;

            Vector3 axis = Vector3.Cross(Vector3.up, delta / distance);
            if (axis.sqrMagnitude < 1e-6f) return; // travel direction parallel to world-up - no well-defined roll axis (shouldn't occur on this track)

            float angleDegrees = (distance / marbleRadius3D) * Mathf.Rad2Deg;
            marble.transform.rotation = Quaternion.AngleAxis(angleDegrees, axis.normalized) * marble.transform.rotation;
        }

        /// Physics-based movement: drops a gravity-driven Rigidbody marble
        /// just above the track - slightly past Start (physicsSpawnOffset)
        /// so it lands where the downhill slope is already present and
        /// immediately starts rolling, rather than on the flat solid cap
        /// right at Start itself - and lets Unity physics roll it along the
        /// terrain's MeshCollider groove until it gets close to the Goal
        /// hole (or a generous timeout elapses, in case it derails).
        /// Held kinematic above Start until the lap's downbeat, so it's
        /// only ever dropped ON the beat grid - the roll itself isn't.
        private IEnumerator RunAlongPathPhysics(Marble marble, IReadOnlyList<Vector2Int> path, double lapStartBeat)
        {
            Vector3 startPos = terrain.GetShoulderWorldPosition(path, physicsSpawnOffset) + Vector3.up * (marbleRadius3D + physicsDropHeight);
            marble.transform.position = startPos;

            Rigidbody rb = marble.GetComponent<Rigidbody>();
            if (rb != null) rb.isKinematic = true;
            while (clock.CurrentBeat < lapStartBeat) yield return null;

            if (rb != null)
            {
                rb.isKinematic = false;
                rb.linearVelocity = Vector3.zero;
            }

            TriggerCellContent(marble, path[0]);

            // path.Count is the very END of the last block's own trace (see
            // TrackBlockSpawner.GetShoulderWorldPosition) - i.e. the Goal's
            // sealed groove end inside the tunnel mouth, which is where a
            // marble that has really arrived ends up.
            Vector3 goalPos = terrain.GetShoulderWorldPosition(path, path.Count);
            float timeout = (path.Count - 1) / Mathf.Max(cellsPerSecond, 0.01f) * physicsTimeoutMultiplier + 2f;
            float elapsed = 0f;

            while (elapsed < timeout)
            {
                elapsed += Time.deltaTime;

                Vector3 marblePos = marble.transform.position;
                float horizontalDistSqr = new Vector2(marblePos.x - goalPos.x, marblePos.z - goalPos.z).sqrMagnitude;
                if (horizontalDistSqr <= physicsGoalRadius * physicsGoalRadius && marblePos.y <= goalPos.y + marbleRadius3D)
                {
                    break;
                }

                yield return null;
            }

            TriggerCellContent(marble, path[path.Count - 1]);
        }

        /// Fires the BlockTrigger on whichever TrackBlock sits at this
        /// cell, if it's configured to trigger at all (see 0027's
        /// BlockDefinition.Trigger, resolved once at spawn time from the
        /// cell's CellContentDefinition). What happens next - sound, visual
        /// feedback - is entirely up to that block's own sibling
        /// components (see 0023); this method deliberately knows nothing
        /// about any of that.
        private void TriggerCellContent(Marble marble, Vector2Int coord)
        {
            TrackBlock block = terrain != null ? terrain.GetBlockAt(coord) : null;
            if (block != null && block.Definition.Trigger != TriggerBehavior.None)
                block.GetComponent<BlockTrigger>()?.Fire();
        }
    }
}
