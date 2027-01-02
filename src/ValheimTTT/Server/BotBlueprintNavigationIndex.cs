using System;
using System.Collections.Generic;
using ValheimTTT.Arena;

namespace ValheimTTT.Server
{
    /// <summary>
    /// Pure-C# spatial-hashed blueprint navigation index for fixed ValheimTTT arenas.
    /// Evaluates walkable floor/stair support, doorway pass-throughs, solid wall collisions,
    /// and narrow-bridge/gangplank edge traversability (e.g. DrakkarSkyFleet ship decks)
    /// with zero Unity/Valheim runtime dependencies so bots and Draugr Thralls never clip
    /// walls or step off deck ledges in either live servers or net8.0 xUnit stress simulations.
    /// </summary>
    public sealed class BotBlueprintNavigationIndex
    {
        private const float CellSizeMeters = 4.0f;

        private static readonly Dictionary<string, (float HalfW, float HalfD)> SolidFloorHalfExtents =
            new Dictionary<string, (float, float)>(StringComparer.OrdinalIgnoreCase)
            {
                { "stone_floor_2x2", (1.05f, 1.05f) },
                { "stone_floor", (1.05f, 1.05f) },
                { "wood_floor", (1.05f, 1.05f) },
                { "wood_floor_1x1", (0.55f, 0.55f) },
                { "blackmarble_floor", (1.05f, 1.05f) },
                { "blackmarble_floor_large", (2.05f, 2.05f) },
                { "grausten_floor_2x2", (1.05f, 1.05f) },
                { "Piece_grausten_floor_2x2", (1.05f, 1.05f) },
                { "grausten_floor_4x4", (2.05f, 2.05f) },
                { "Piece_grausten_floor_4x4", (2.05f, 2.05f) },
                { "ashwood_floor", (1.05f, 1.05f) },
                { "iron_grate", (1.05f, 1.05f) },
                { "piece_icecube", (1.05f, 1.05f) }
            };

        private static readonly HashSet<string> DoorPrefabs =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "wood_door",
                "iron_gate",
                "darkwood_gate"
            };

        private static readonly string[] NonSolidWallKeywords =
        {
            "torch",
            "lantern",
            "banner",
            "sign",
            "stand",
            "arch",
            "door",
            "gate",
            "window",
            "shelf"
        };

        private readonly struct FloorTile
        {
            public readonly float X;
            public readonly float Y;
            public readonly float Z;
            public readonly float HalfW;
            public readonly float HalfD;

            public FloorTile(float x, float y, float z, float halfW, float halfD)
            {
                X = x;
                Y = y;
                Z = z;
                HalfW = halfW;
                HalfD = halfD;
            }
        }

        private readonly struct StairTile
        {
            public readonly float X;
            public readonly float Y;
            public readonly float Z;
            public readonly float FwdX;
            public readonly float FwdZ;

            public StairTile(float x, float y, float z, float fwdX, float fwdZ)
            {
                X = x;
                Y = y;
                Z = z;
                FwdX = fwdX;
                FwdZ = fwdZ;
            }
        }

        private readonly struct DoorTile
        {
            public readonly float X;
            public readonly float Y;
            public readonly float Z;
            public readonly float FwdX;
            public readonly float FwdZ;

            public DoorTile(float x, float y, float z, float fwdX, float fwdZ)
            {
                X = x;
                Y = y;
                Z = z;
                FwdX = fwdX;
                FwdZ = fwdZ;
            }
        }

        private readonly struct WallBox
        {
            public readonly float X;
            public readonly float Y;
            public readonly float Z;
            public readonly float HalfW;
            public readonly float HalfD;
            public readonly float Height;
            public readonly float RightX;
            public readonly float RightZ;
            public readonly float FwdX;
            public readonly float FwdZ;

            public WallBox(
                float x,
                float y,
                float z,
                float halfW,
                float halfD,
                float height,
                float rightX,
                float rightZ,
                float fwdX,
                float fwdZ)
            {
                X = x;
                Y = y;
                Z = z;
                HalfW = halfW;
                HalfD = halfD;
                Height = height;
                RightX = rightX;
                RightZ = rightZ;
                FwdX = fwdX;
                FwdZ = fwdZ;
            }
        }

        public readonly struct DivinerInspectionPoint
        {
            public readonly string TesterId;
            public readonly float StandX;
            public readonly float StandY;
            public readonly float StandZ;
            public readonly float LookAtX;
            public readonly float LookAtZ;

            public DivinerInspectionPoint(
                string testerId,
                float standX,
                float standY,
                float standZ,
                float lookAtX,
                float lookAtZ)
            {
                TesterId = testerId;
                StandX = standX;
                StandY = standY;
                StandZ = standZ;
                LookAtX = lookAtX;
                LookAtZ = lookAtZ;
            }
        }

        private readonly List<FloorTile> _floors = new List<FloorTile>(256);
        private readonly List<StairTile> _stairs = new List<StairTile>(32);
        private readonly List<DoorTile> _doors = new List<DoorTile>(16);
        private readonly List<WallBox> _walls = new List<WallBox>(256);
        private readonly List<DivinerInspectionPoint> _divinerInspectionPoints = new List<DivinerInspectionPoint>(4);

        private readonly Dictionary<long, List<int>> _floorCells = new Dictionary<long, List<int>>(256);
        private readonly Dictionary<long, List<int>> _stairCells = new Dictionary<long, List<int>>(64);
        private readonly Dictionary<long, List<int>> _wallCells = new Dictionary<long, List<int>>(256);
        private readonly HashSet<long> _floorGrid2m = new HashSet<long>();

        public string ArenaName { get; }
        public float OriginX { get; }
        public float OriginY { get; }
        public float OriginZ { get; }
        public int FloorCount => _floors.Count;
        public int StairCount => _stairs.Count;
        public int DoorCount => _doors.Count;
        public int WallCount => _walls.Count;
        public IReadOnlyList<DivinerInspectionPoint> DivinerInspectionPoints => _divinerInspectionPoints;

        private BotBlueprintNavigationIndex(string arenaName, float originX, float originY, float originZ)
        {
            ArenaName = arenaName;
            OriginX = originX;
            OriginY = originY;
            OriginZ = originZ;
        }

        public static BotBlueprintNavigationIndex Build(
            ArenaDefinition arena,
            float originX = 0f,
            float originY = 0f,
            float originZ = 0f)
        {
            if (arena == null)
            {
                throw new ArgumentNullException(nameof(arena));
            }

            var index = new BotBlueprintNavigationIndex(
                string.IsNullOrWhiteSpace(arena.Name) ? "FjordKeep" : arena.Name.Trim(),
                originX,
                originY,
                originZ);

            List<BlueprintPieceDef> pieces = arena.Pieces;
            for (int i = 0; i < pieces.Count; i++)
            {
                BlueprintPieceDef p = pieces[i];
                if (p == null || string.IsNullOrWhiteSpace(p.Prefab))
                {
                    continue;
                }

                string prefab = p.Prefab;
                float scaleX = Math.Max(0.1f, Math.Abs(p.ScaleX));
                float scaleY = Math.Max(0.1f, Math.Abs(p.ScaleY));
                float scaleZ = Math.Max(0.1f, Math.Abs(p.ScaleZ));

                double yaw = 2.0 * Math.Atan2(p.RotY, p.RotW);
                float cos = (float)Math.Cos(yaw);
                float sin = (float)Math.Sin(yaw);

                if (SolidFloorHalfExtents.TryGetValue(prefab, out (float HalfW, float HalfD) ext))
                {
                    float hw = ext.HalfW * scaleX;
                    float hd = ext.HalfD * scaleZ;
                    int idx = index._floors.Count;
                    index._floors.Add(new FloorTile(p.PosX, p.PosY, p.PosZ, hw, hd));
                    AddToCells(index._floorCells, p.PosX, p.PosZ, hw + 0.65f, hd + 0.65f, idx);

                    int gx = (int)Math.Round(p.PosX * 0.5f);
                    int gy = (int)Math.Round(p.PosY);
                    int gz = (int)Math.Round(p.PosZ * 0.5f);
                    index._floorGrid2m.Add(PackGrid3(gx, gy, gz));
                }

                if (prefab.IndexOf("stair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    prefab.IndexOf("ladder", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    int idx = index._stairs.Count;
                    index._stairs.Add(new StairTile(p.PosX, p.PosY, p.PosZ, sin, cos));
                    AddToCells(index._stairCells, p.PosX, p.PosZ, 1.85f, 1.85f, idx);
                }

                if (DoorPrefabs.Contains(prefab))
                {
                    index._doors.Add(new DoorTile(p.PosX, p.PosY, p.PosZ, sin, cos));
                }

                if (IsSolidWallPrefab(prefab))
                {
                    (float baseHw, float baseHd, float baseH) = GetWallDimensions(prefab);
                    float effHw = baseHw * scaleX;
                    float effHd = baseHd * scaleZ;
                    float effH = baseH * scaleY;
                    if (effH >= 1.25f)
                    {
                        int idx = index._walls.Count;
                        index._walls.Add(new WallBox(
                            p.PosX,
                            p.PosY,
                            p.PosZ,
                            effHw,
                            effHd,
                            effH,
                            rightX: cos,
                            rightZ: -sin,
                            fwdX: sin,
                            fwdZ: cos));
                        float bound = Math.Max(effHw, effHd) + 0.35f;
                        AddToCells(index._wallCells, p.PosX, p.PosZ, bound, bound, idx);
                    }
                }
            }

            index.PopulateDivinerInspectionPoints(arena);
            return index;
        }

        private void PopulateDivinerInspectionPoints(ArenaDefinition arena)
        {
            _divinerInspectionPoints.Clear();
            if (arena.Testers == null || arena.Testers.Count == 0)
            {
                return;
            }

            const float standOffMeters = 1.35f;
            float[] angleOffsetsDeg = { 0f, 35f, -35f, 70f, -70f, 110f, -110f, 145f, -145f, 180f };

            for (int i = 0; i < arena.Testers.Count; i++)
            {
                TesterEntityDef t = arena.Testers[i];
                (float ox, float oz) = SkyArenaManager.ComputeTesterAstrolabeLocalOffset(t.Yaw);
                float astroLocalX = t.X + ox;
                float astroLocalZ = t.Z + oz;
                float astroWorldX = OriginX + astroLocalX;
                float astroWorldZ = OriginZ + astroLocalZ;
                float worldY = OriginY + t.Y;

                float outLen = (float)Math.Sqrt(ox * ox + oz * oz);
                float baseDirX = outLen > 1e-4f ? (ox / outLen) : 1f;
                float baseDirZ = outLen > 1e-4f ? (oz / outLen) : 0f;
                float minTesterClearance = Math.Max(t.Radius + 0.25f, 2.55f);

                for (int a = 0; a < angleOffsetsDeg.Length; a++)
                {
                    (float dx, float dz) = TttGroundedBotNavMath.RotateHorizontalDirection(baseDirX, baseDirZ, angleOffsetsDeg[a]);
                    float candLocalX = astroLocalX + dx * standOffMeters;
                    float candLocalZ = astroLocalZ + dz * standOffMeters;

                    float distFromTesterSq = (candLocalX - t.X) * (candLocalX - t.X) + (candLocalZ - t.Z) * (candLocalZ - t.Z);
                    if (distFromTesterSq < minTesterClearance * minTesterClearance)
                    {
                        continue;
                    }

                    (float safeLocalX, float safeLocalZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(
                        ArenaName,
                        candLocalX,
                        candLocalZ);
                    float safeTesterDistSq = (safeLocalX - t.X) * (safeLocalX - t.X) + (safeLocalZ - t.Z) * (safeLocalZ - t.Z);
                    if (safeTesterDistSq < minTesterClearance * minTesterClearance)
                    {
                        continue;
                    }

                    float wx = OriginX + safeLocalX;
                    float wz = OriginZ + safeLocalZ;
                    if (HasWalkableSupport(wx, worldY, wz) && !HitsSolidWall(wx, worldY, wz))
                    {
                        _divinerInspectionPoints.Add(new DivinerInspectionPoint(
                            t.Id ?? string.Empty,
                            wx,
                            worldY,
                            wz,
                            astroWorldX,
                            astroWorldZ));
                        break;
                    }
                }
            }
        }

        public bool HasWalkableSupport(float worldX, float worldY, float worldZ, float padMeters = 0.35f)
        {
            return TryGetWalkableSupportY(worldX, worldY, worldZ, out _, padMeters);
        }

        public bool TryGetWalkableSupportY(
            float worldX,
            float worldY,
            float worldZ,
            out float supportWorldY,
            float padMeters = 0.35f)
        {
            float lx = worldX - OriginX;
            float ly = worldY - OriginY;
            float lz = worldZ - OriginZ;
            long cellKey = PackCell(ToCell(lx), ToCell(lz));

            bool found = false;
            float bestLocalY = float.NegativeInfinity;

            if (_floorCells.TryGetValue(cellKey, out List<int>? floorIndices))
            {
                for (int i = 0; i < floorIndices.Count; i++)
                {
                    FloorTile f = _floors[floorIndices[i]];
                    float dy = ly - f.Y;
                    if (dy >= -0.75f && dy <= 2.25f &&
                        Math.Abs(lx - f.X) <= f.HalfW + padMeters &&
                        Math.Abs(lz - f.Z) <= f.HalfD + padMeters)
                    {
                        float surfaceY = f.Y + 1.0f;
                        if (!found || surfaceY > bestLocalY)
                        {
                            bestLocalY = surfaceY;
                            found = true;
                        }
                    }
                }
            }

            if (_stairCells.TryGetValue(cellKey, out List<int>? stairIndices))
            {
                for (int i = 0; i < stairIndices.Count; i++)
                {
                    StairTile s = _stairs[stairIndices[i]];
                    float dy = ly - s.Y;
                    if (dy >= -1.0f && dy <= 3.2f &&
                        Math.Abs(lx - s.X) <= 1.65f &&
                        Math.Abs(lz - s.Z) <= 1.65f)
                    {
                        float surfaceY = s.Y + 1.0f;
                        if (!found || Math.Abs(surfaceY - ly) < Math.Abs(bestLocalY - ly))
                        {
                            bestLocalY = surfaceY;
                            found = true;
                        }
                    }
                }
            }

            supportWorldY = found ? (OriginY + bestLocalY) : worldY;
            return found;
        }

        public bool HitsSolidWall(float worldX, float worldY, float worldZ)
        {
            float lx = worldX - OriginX;
            float ly = worldY - OriginY;
            float lz = worldZ - OriginZ;
            long cellKey = PackCell(ToCell(lx), ToCell(lz));

            if (!_wallCells.TryGetValue(cellKey, out List<int>? wallIndices))
            {
                return false;
            }

            // Waypoint/spawn Y is ~floorY + 1.0m; Viking body spans [floorY + 0.15, floorY + 1.85] = [ly - 0.85, ly + 0.85].
            float bodyLo = ly - 0.85f;
            float bodyHi = ly + 0.85f;

            for (int i = 0; i < wallIndices.Count; i++)
            {
                WallBox w = _walls[wallIndices[i]];
                if (!(w.Y < bodyHi && (w.Y + w.Height) > bodyLo))
                {
                    continue;
                }

                float dx = lx - w.X;
                float dz = lz - w.Z;
                float da = Math.Abs(dx * w.RightX + dz * w.RightZ);
                float dp = Math.Abs(dx * w.FwdX + dz * w.FwdZ);
                if (da < w.HalfW - 0.10f && dp < w.HalfD + 0.15f)
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsEdgeTraversable(
            float x1,
            float y1,
            float z1,
            float x2,
            float y2,
            float z2)
        {
            float dx = x2 - x1;
            float dy = y2 - y1;
            float dz = z2 - z1;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
            int steps = Math.Max(4, (int)Math.Ceiling(dist / 1.0f));

            for (int k = 1; k < steps; k++)
            {
                float t = k / (float)steps;
                float sx = x1 + dx * t;
                float sy = y1 + dy * t;
                float sz = z1 + dz * t;

                if (!HasWalkableSupport(sx, sy, sz))
                {
                    return false;
                }

                if (HitsSolidWall(sx, sy, sz))
                {
                    return false;
                }
            }

            return true;
        }

        public void CollectNavigationWaypoints(
            ArenaDefinition arena,
            List<(float x, float y, float z)> dest,
            bool includeFloorJunctions = true)
        {
            if (arena == null || dest == null)
            {
                return;
            }

            string arenaName = string.IsNullOrWhiteSpace(arena.Name) ? ArenaName : arena.Name;

            for (int i = 0; i < arena.PlayerSpawns.Count; i++)
            {
                ArenaSpawnDef sp = arena.PlayerSpawns[i];
                (float safeX, float safeZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(arenaName, sp.X, sp.Z);
                dest.Add((OriginX + safeX, OriginY + sp.Y, OriginZ + safeZ));
            }

            for (int i = 0; i < arena.WeaponSpawns.Count; i++)
            {
                LootMarkerDef w = arena.WeaponSpawns[i];
                (float safeX, float safeZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(arenaName, w.X, w.Z);
                dest.Add((OriginX + safeX, OriginY + w.Y, OriginZ + safeZ));
            }

            for (int i = 0; i < arena.AmmoSpawns.Count; i++)
            {
                LootMarkerDef a = arena.AmmoSpawns[i];
                (float safeX, float safeZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(arenaName, a.X, a.Z);
                dest.Add((OriginX + safeX, OriginY + a.Y, OriginZ + safeZ));
            }

            for (int i = 0; i < arena.Testers.Count; i++)
            {
                TesterEntityDef t = arena.Testers[i];
                (float safeX, float safeZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(arenaName, t.X, t.Z);
                dest.Add((OriginX + safeX, OriginY + t.Y, OriginZ + safeZ));
            }

            // Doorway center + +/-1.8m vestibule nodes so Dijkstra threads every door cleanly without wall-grazing.
            for (int i = 0; i < _doors.Count; i++)
            {
                DoorTile d = _doors[i];
                dest.Add((OriginX + d.X, OriginY + d.Y + 1.0f, OriginZ + d.Z));
                for (int s = 0; s < 2; s++)
                {
                    float sign = s == 0 ? -1.8f : 1.8f;
                    float wx = OriginX + d.X + d.FwdX * sign;
                    float wy = OriginY + d.Y + 1.0f;
                    float wz = OriginZ + d.Z + d.FwdZ * sign;
                    if (HasWalkableSupport(wx, wy, wz) && !HitsSolidWall(wx, wy, wz))
                    {
                        dest.Add((wx, wy, wz));
                    }
                }
            }

            // Stair midpoint + foot/top landings so multi-story arenas connect cleanly across floors.
            for (int i = 0; i < _stairs.Count; i++)
            {
                StairTile st = _stairs[i];
                dest.Add((OriginX + st.X, OriginY + st.Y + 1.0f, OriginZ + st.Z));
                for (int s = 0; s < 2; s++)
                {
                    float sign = s == 0 ? -2.0f : 2.0f;
                    for (int dyStep = 1; dyStep <= 3; dyStep++)
                    {
                        float wx = OriginX + st.X + st.FwdX * sign;
                        float wy = OriginY + st.Y + dyStep;
                        float wz = OriginZ + st.Z + st.FwdZ * sign;
                        if (HasWalkableSupport(wx, wy, wz) && !HitsSolidWall(wx, wy, wz))
                        {
                            dest.Add((wx, wy, wz));
                            break;
                        }
                    }
                }
            }

            // 1.35m stand-off Runic Diviner inspection points beside each Tester astrolabe (outside Tester chamber).
            for (int i = 0; i < _divinerInspectionPoints.Count; i++)
            {
                DivinerInspectionPoint pt = _divinerInspectionPoints[i];
                dest.Add((pt.StandX, pt.StandY, pt.StandZ));
            }

            if (!includeFloorJunctions)
            {
                return;
            }

            // Compact narrow-bridge/corridor L-corners + sparse 8m grid so narrow gangplanks, catwalks, and
            // courtyard corridors always connect without adding excessive node count.
            var seenCornerBuckets = new HashSet<long>();
            var seenGridBuckets = new HashSet<long>();
            for (int i = 0; i < _floors.Count; i++)
            {
                FloorTile f = _floors[i];
                (float safeRelX, float safeRelZ) = FjordKeepCourtyardGeometry.PushClearOfCourtyardFixtures(arenaName, f.X, f.Z);
                float wx = OriginX + safeRelX;
                float wy = OriginY + f.Y + 1.0f;
                float wz = OriginZ + safeRelZ;
                if (HitsSolidWall(wx, wy, wz))
                {
                    continue;
                }

                int gx = (int)Math.Round(f.X * 0.5f);
                int gy = (int)Math.Round(f.Y);
                int gz = (int)Math.Round(f.Z * 0.5f);

                bool hasE = _floorGrid2m.Contains(PackGrid3(gx + 1, gy, gz));
                bool hasW = _floorGrid2m.Contains(PackGrid3(gx - 1, gy, gz));
                bool hasN = _floorGrid2m.Contains(PackGrid3(gx, gy, gz + 1));
                bool hasS = _floorGrid2m.Contains(PackGrid3(gx, gy, gz - 1));

                bool isCorner = (hasE != hasW) && (hasN != hasS);
                bool isBridgeTile = (!hasN && !hasS && (hasE || hasW)) || (!hasE && !hasW && (hasN || hasS));

                if (isCorner || isBridgeTile)
                {
                    long key = PackGrid3((int)Math.Round(f.X * 0.25f), gy, (int)Math.Round(f.Z * 0.25f));
                    if (seenCornerBuckets.Add(key))
                    {
                        dest.Add((wx, wy, wz));
                    }
                }
                else
                {
                    long key = PackGrid3((int)Math.Round(f.X * 0.125f), gy, (int)Math.Round(f.Z * 0.125f));
                    if (seenGridBuckets.Add(key))
                    {
                        dest.Add((wx, wy, wz));
                    }
                }
            }
        }

        private static bool IsSolidWallPrefab(string prefab)
        {
            if (prefab.Equals("blackmarble_2x2x2", StringComparison.OrdinalIgnoreCase) ||
                prefab.Equals("blackmarble_2x2x1", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (prefab.IndexOf("wall", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return false;
            }

            for (int i = 0; i < NonSolidWallKeywords.Length; i++)
            {
                if (prefab.IndexOf(NonSolidWallKeywords[i], StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;
                }
            }

            return true;
        }

        private static (float HalfW, float HalfD, float Height) GetWallDimensions(string prefab)
        {
            string p = prefab.ToLowerInvariant();
            if (p.Contains("4x2")) return (2.0f, 0.5f, 2.0f);
            if (p.Contains("2x2x2")) return (1.0f, 1.0f, 2.0f);
            if (p.Contains("2x2x1")) return (1.0f, 1.0f, 1.0f);
            if (p.Contains("2x2")) return (1.0f, 0.5f, 2.0f);
            if (p.Contains("2x1")) return (1.0f, 0.5f, 1.0f);
            if (p.Contains("1x1")) return (0.5f, 0.5f, 1.0f);
            if (p.Contains("4x0.5")) return (2.0f, 0.25f, 0.5f);
            if (p.Contains("wood_wall_half")) return (1.0f, 0.2f, 1.0f);
            if (p.Contains("wood_wall") || p.Contains("darkwood_wall") || p.Contains("ashwood_wall"))
            {
                return (1.0f, 0.2f, 2.0f);
            }

            return (1.0f, 0.5f, 2.0f);
        }

        private static void AddToCells(
            Dictionary<long, List<int>> map,
            float x,
            float z,
            float halfW,
            float halfD,
            int index)
        {
            int minCx = ToCell(x - halfW);
            int maxCx = ToCell(x + halfW);
            int minCz = ToCell(z - halfD);
            int maxCz = ToCell(z + halfD);

            for (int cx = minCx; cx <= maxCx; cx++)
            {
                for (int cz = minCz; cz <= maxCz; cz++)
                {
                    long key = PackCell(cx, cz);
                    if (!map.TryGetValue(key, out List<int>? list))
                    {
                        list = new List<int>(8);
                        map[key] = list;
                    }

                    list.Add(index);
                }
            }
        }

        private static int ToCell(float coord) => (int)Math.Floor(coord / CellSizeMeters);

        private static long PackCell(int cx, int cz) => ((long)cx << 32) | (uint)cz;

        private static long PackGrid3(int gx, int gy, int gz)
        {
            long a = (uint)(gx + 32768) & 0xFFFFFL;
            long b = (uint)(gy + 4096) & 0xFFFFFL;
            long c = (uint)(gz + 32768) & 0xFFFFFL;
            return (a << 40) | (b << 20) | c;
        }
    }
}
