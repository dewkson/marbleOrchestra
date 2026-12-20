using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace MarbleOrchestra.Grid
{
    /// <summary>
    /// The only place the terrain puzzle touches LevelData: turns the
    /// level's cell layers into the plain snapshots the pure logic works on
    /// (TerrainPuzzleContext, TerrainCellPipe[]) and runs the generation
    /// pipeline into LevelData.TerrainPuzzle. Shared by the Level Grid
    /// Editor and the runtime PathGrid.
    /// </summary>
    public static class TerrainPuzzleLevelBridge
    {
        /// Cell-bound facts: blocked cells, trigger falls, Start heights
        /// (resolved like TrackBlockSpawner.ResolveStartHeight: cell
        /// override > SubLevel Start Height > settings.defaultStartHeight),
        /// SubLevel areas.
        public static TerrainPuzzleContext BuildContext(LevelData level)
        {
            TerrainGenerationSettings settings = level.TerrainPuzzle.Settings;
            TerrainPuzzleContext context = new TerrainPuzzleContext(level.Width, level.Height, level.GameMode == GameMode.FifteenPuzzle);
            for (int i = 0; i < level.SubLevels.Count; i++)
            {
                context.SubLevelAreas.Add(level.SubLevels[i].Area);
                context.SubLevelLoopSteps.Add(level.ResolveLoopLengthSteps(i));
            }
            context.LevelLoopSteps = level.ResolveLoopLengthSteps(-1);
            Dictionary<CellContentDefinition, int> soundKeys = new Dictionary<CellContentDefinition, int>();

            for (int index = 0; index < context.CellCount; index++)
            {
                Vector2Int cell = context.Cell(index);
                context.Blocked[index] = level.IsBlockedAt(index);

                ITriggerCellContent trigger = index < level.Contents.Count ? level.Contents[index] as ITriggerCellContent : null;
                context.HasTrigger[index] = trigger != null && !context.Blocked[index];
                context.TriggerFall[index] = context.HasTrigger[index] ? Mathf.Max(0f, trigger.FallHeight) : 0f;

                // Only a sound trigger makes music (a Xylophone pad alone is
                // visual) - one key per sound asset, so two cells playing
                // the same sound count as the same note (see MusicSequenceValidator).
                if (!context.Blocked[index] && index < level.Contents.Count && level.Contents[index] is SoundTriggerContent sound)
                {
                    if (!soundKeys.TryGetValue(sound, out int key))
                    {
                        key = context.AddSound(sound.Clip != null ? sound.Clip.name : sound.name);
                        soundKeys[sound] = key;
                    }
                    context.SoundKey[index] = key;
                }

                float? cellOverride = level.GetHeightOverrideAt(index);
                float startHeight = settings.defaultStartHeight;
                if (cellOverride.HasValue) startHeight = cellOverride.Value;
                else
                {
                    for (int i = 0; i < level.SubLevels.Count; i++)
                    {
                        if (!level.SubLevels[i].Area.Contains(cell)) continue;
                        startHeight = level.SubLevels[i].StartHeight;
                        break;
                    }
                }
                context.StartHeight[index] = startHeight;
            }
            return context;
        }

        /// The level's pipe layer as it is authored right now.
        public static TerrainCellPipe[] ReadPipes(LevelData level)
        {
            TerrainCellPipe[] pipes = new TerrainCellPipe[level.Width * level.Height];
            for (int index = 0; index < pipes.Length; index++)
            {
                PipeDefinition pipe = index < level.Pipes.Count && !level.IsBlockedAt(index) ? level.Pipes[index] : null;
                pipes[index] = pipe != null ? new TerrainCellPipe(pipe, true, pipe.Connections, pipe.Role, pipe.Locked) : TerrainCellPipe.None;
            }
            return pipes;
        }

        /// Runs the whole pipeline on the level's CURRENT layout, which must
        /// be the solved, original one: generate the landscape, cut it into
        /// blocks and store them with the current layout as the reference
        /// solution. Nothing is stored if generation fails. `report` lists
        /// errors, warnings and a short summary.
        public static bool Generate(LevelData level, out string report)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            TerrainPuzzleContext context = BuildContext(level);
            TerrainCellPipe[] pipes = ReadPipes(level);
            TerrainGenerationResult generation = TerrainGenerator.Generate(context, pipes, puzzle.Settings);

            StringBuilder text = new StringBuilder();
            if (!generation.Success)
            {
                text.AppendLine(generation.Error);
                foreach (string warning in generation.Warnings) text.AppendLine("• " + warning);
                report = text.ToString().TrimEnd();
                return false;
            }

            List<TerrainBlockData> blocks = TerrainBlockGenerator.Slice(context, pipes, generation, out int[] placement);
            float minTrackHeight = Mathf.Min(puzzle.Settings.minTrackHeight, generation.LowestTrackLevel);
            puzzle.Assign(level.Width, level.Height, blocks, placement, minTrackHeight);

            int drops = 0, onPath = 0;
            foreach (TerrainBlockData block in blocks)
            {
                if (block.OnOriginalPath) onPath++;
                if (block.DropSteps > 0) drops++;
            }
            text.AppendLine($"{blocks.Count} terrain blocks generated from {generation.OriginalPaths.Count} track(s) - {onPath} on the track, {drops} of them with a drop.");
            foreach (string warning in generation.Warnings) text.AppendLine("• " + warning);
            report = text.ToString().TrimEnd();
            return true;
        }

        /// Phase 5 of the terrain-first workflow (ticket 0085): cuts the
        /// level's authored terrain into the puzzle's blocks
        /// (AuthoredTerrainSlicer) with the CURRENT layout - which must be
        /// the solved, original one - as the reference solution. `layout`
        /// and `solver` must be the ones the terrain was authored with (the
        /// Terrain tab's TrackLayout); the fallback start height is stored as
        /// the puzzle's default so the validator chains the same heights.
        public static bool GenerateFromAuthored(LevelData level, TrackLayout layout, float fallbackStartHeight, out string report)
        {
            TerrainPuzzleData puzzle = level.TerrainPuzzle;
            TerrainAuthoringData data = level.TerrainAuthoring;
            puzzle.Settings.defaultStartHeight = fallbackStartHeight;
            TerrainPuzzleContext context = BuildContext(level);
            TerrainCellPipe[] pipes = ReadPipes(level);

            AuthoredTerrainSlicer.Result result = AuthoredTerrainSlicer.Slice(data, layout, context, pipes);
            if (!result.Success)
            {
                report = result.Error;
                return false;
            }

            float minTrackHeight = Mathf.Min(puzzle.Settings.minTrackHeight, result.LowestTrackLevel);
            puzzle.Assign(level.Width, level.Height, result.Blocks, result.Placement, minTrackHeight);
            puzzle.SetAuthoredSource(data.ComputeHeightsHash(), layout.Settings.NormalInclinationDegrees, layout.Settings.CellSize);

            int onPath = 0;
            foreach (TerrainBlockData block in result.Blocks)
            {
                if (block.OnOriginalPath) onPath++;
            }
            report = $"{result.Blocks.Count} Terrain-Blöcke aus dem modellierten Terrain geschnitten ({result.TrackCount} Strecke(n), {onPath} Blöcke auf der Strecke).";
            return true;
        }

        /// Why the stored terrain no longer matches the level's pipe layer,
        /// or null if it does (see TerrainPuzzleData.FindInconsistency).
        public static string FindInconsistency(LevelData level)
        {
            return level.TerrainPuzzle.FindInconsistency(level.Width, level.Height,
                i => i < level.Pipes.Count ? level.Pipes[i] : null,
                level.IsBlockedAt,
                level.GameMode == GameMode.FifteenPuzzle);
        }

        /// The terrain puzzle is switched on, generated and in step with the
        /// pipe layer - only then do runtime and tools use it.
        public static bool IsUsable(LevelData level) =>
            level != null && level.TerrainPuzzle.Enabled && FindInconsistency(level) == null;

        public static TerrainArrangementEvaluation Evaluate(LevelData level, int[] placement) =>
            TerrainCompatibilityValidator.Evaluate(level.TerrainPuzzle, BuildContext(level), placement);
    }
}
