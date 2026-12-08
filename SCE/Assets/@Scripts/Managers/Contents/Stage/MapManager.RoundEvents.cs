using System.Collections.Generic;
using UnityEngine;

public partial class MapManager
{
    private RoundEventGimmicks _roundEvents;
    internal RoundEventGimmicks RoundEvents => _roundEvents ??= new(this);

    internal void NotifyRoundEventArrival(CreatureMovement mover) => _roundEvents?.OnArrival(mover);

    internal bool TryFollowRoundYarn(MonsterBase monster, bool actionLocked) =>
        _roundEvents != null && _roundEvents.TryFollowYarn(monster, actionLocked);

    /// <summary>
    /// 라운드 기믹 — 털실 · 유성우. 규칙은 상호작용 효과(털실 · 유성우)가 켜고 끄며 (Push · Remove), 켠 주체마다 하나를 두고 가장 나중 규칙을 쓴다.
    /// 규칙이 없는 기믹은 일어나지 않는다. 차례는 규칙의 주기 부품이 정한다 — 시각 차례는 Tick, 걸음 차례는 플레이어 도착(OnArrival)에서 본다.
    /// StageManager가 라운드 시작에 Begin, Playing 동안 매 프레임 Tick을 부르고, 라운드 끝 · 라운드 전환 · 맵 정리에 MapManager가 Stop을 부른다.
    /// </summary>
    internal sealed class RoundEventGimmicks
    {
        private const float MeteorFallSeconds = 0.35f;
        private const float ImpactFlashSeconds = 0.28f;

        /// <summary>털실 규칙 하나 — 털실 효과가 켤 때 넘긴 부품이다.</summary>
        private readonly struct YarnRule
        {
            public readonly RoundEventPeriod Period;
            public readonly TileRange SpawnRange;
            public readonly TileRange CaptureRange;

            public YarnRule(RoundEventPeriod period, TileRange spawnRange, TileRange captureRange)
            {
                Period = period;
                SpawnRange = spawnRange;
                CaptureRange = captureRange;
            }
        }

        /// <summary>유성우 규칙 하나 — 유성우 효과가 켤 때 넘긴 부품과 값이다.</summary>
        private readonly struct MeteorRule
        {
            public readonly RoundEventPeriod Period;
            public readonly int Count;
            public readonly float WarningSeconds;
            public readonly TileRange ImpactRange;
            public readonly float StunSeconds;
            public readonly bool RandomPositions;
            public readonly IReadOnlyList<WorldPoint> Positions;

            public MeteorRule(RoundEventPeriod period, int count, float warningSeconds, TileRange impactRange, float stunSeconds,
                bool randomPositions, IReadOnlyList<WorldPoint> positions)
            {
                Period = period;
                Count = count;
                WarningSeconds = warningSeconds;
                ImpactRange = impactRange;
                StunSeconds = stunSeconds;
                RandomPositions = randomPositions;
                Positions = positions;
            }
        }

        private readonly MapManager _map;
        private readonly TileDistanceField _playerDistances = new();
        private readonly TileDistanceField _yarnDistances = new();
        private readonly List<Vector2Int> _candidates = new();
        private readonly HashSet<Vector2Int> _impactCells = new();
        private readonly List<SpriteRenderer> _meteorMarkers = new();
        private readonly List<(SpriteRenderer Marker, Vector3 Target)> _meteorDrops = new();
        private readonly List<CreatureMovement> _hitMovers = new();
        /// <summary>켜진 털실 규칙 — 켠 효과마다 하나이며 가장 나중 규칙을 쓴다.</summary>
        private readonly OverrideStack<YarnRule> _yarnRules = new(2);
        /// <summary>켜진 유성우 규칙 — 켠 효과마다 하나이며 가장 나중 규칙을 쓴다.</summary>
        private readonly OverrideStack<MeteorRule> _meteorRules = new(2);
        /// <summary>유성에 맞은 크리처를 맡길 라운드의 기절 추적기이며 Begin에서 StageManager가 넘긴다.</summary>
        private StunTracker _stuns;

        private bool _active;
        private int _playerSteps;
        private bool _hasYarn;
        private SpriteRenderer _yarnMarker;
        private float _duration;
        /// <summary>마지막 Tick의 라운드 진행 시간(초)이다 — 걸음 차례가 예고를 시작하는 시각이다.</summary>
        private float _now;
        /// <summary>다음 털실 차례(0부터)이다.</summary>
        private int _yarnTurn;
        /// <summary>아직 예고하지 않은 다음 유성우 차례(0부터)이다.</summary>
        private int _meteorTurn;
        private bool _meteorWarned;
        /// <summary>예고한 유성이 떨어지는 라운드 진행 시간(초)이다.</summary>
        private float _meteorLandAt;
        /// <summary>예고한 유성에 맞은 크리처의 기절 시간(초)이며 예고할 때의 규칙 값이다.</summary>
        private float _volleyStunSeconds;
        private float _clearMeteorMarkersAt;

        public RoundEventGimmicks(MapManager map) => _map = map;

        /// <summary>라운드 시작 — 켜진 규칙의 털실 · 유성우를 차례 0부터 센다. 유성에 맞은 크리처는 stuns에 맡겨 기절시킨다.</summary>
        /// <param name="duration">라운드 길이(초)이며 이 시각을 넘는 유성은 예고하지 않는다.</param>
        /// <param name="stuns">StageManager가 라운드마다 두는 기절 추적기다.</param>
        public void Begin(float duration, StunTracker stuns)
        {
            Stop();
            _stuns = stuns;
            _duration = duration;
            _now = 0f;
            _yarnTurn = 0;
            _meteorTurn = 0;
            _active = true;
        }

        public void Stop()
        {
            if (!_active)
                return;
            _active = false;
            _playerSteps = 0;
            _meteorWarned = false;
            RemoveYarn();
            ClearMeteorMarkers();
        }

        #region 규칙
        /// <summary>token이 끌 때까지 털실 규칙을 켠다. 쓰는 규칙이 바뀌면 지난 차례는 건너뛰고 다음 차례부터 센다.</summary>
        /// <param name="token">켜고 끄는 주체다 (같은 참조로 RemoveYarnRule을 부른다).</param>
        /// <param name="period">털실이 돌아오는 주기다.</param>
        /// <param name="spawnRange">털실 차례가 온 때 플레이어가 있는 칸 기준으로 털실을 놓는 범위다.</param>
        /// <param name="captureRange">털실 칸에 닿은 쪽(몬스터 · 플레이어)의 땅이 되는 털실 칸 기준 범위다.</param>
        public void PushYarnRule(object token, RoundEventPeriod period, TileRange spawnRange, TileRange captureRange)
        {
            object before = _yarnRules.TopToken;
            _yarnRules.Push(token, new YarnRule(period, spawnRange, captureRange));
            if (!ReferenceEquals(before, _yarnRules.TopToken))
                OnYarnRuleChanged();
        }

        /// <summary>token이 켠 털실 규칙을 끈다. 남은 규칙이 없으면 놓인 털실도 거둔다.</summary>
        /// <param name="token">PushYarnRule에 넘긴 주체다.</param>
        public void RemoveYarnRule(object token)
        {
            object before = _yarnRules.TopToken;
            if (_yarnRules.Remove(token) && !ReferenceEquals(before, _yarnRules.TopToken))
                OnYarnRuleChanged();
        }

        /// <summary>token이 끌 때까지 유성우 규칙을 켠다. 쓰는 규칙이 바뀌면 예고 중인 유성을 거두고 지난 차례는 건너뛴다.</summary>
        /// <param name="token">켜고 끄는 주체다 (같은 참조로 RemoveMeteorRule을 부른다).</param>
        /// <param name="period">유성우 주기다.</param>
        /// <param name="count">한 번에 떨어지는 유성 수다 — 무작위 위치일 때만 쓴다.</param>
        /// <param name="warningSeconds">떨어지기 전에 자리를 보여 주는 시간(초)이다.</param>
        /// <param name="impactRange">유성 하나가 떨어지는 칸 기준으로 영향을 주는 범위다.</param>
        /// <param name="stunSeconds">맞은 크리처의 기절 시간(초)이며 0이면 기절시키지 않는다.</param>
        /// <param name="randomPositions">참이면 차례마다 걸을 수 있는 칸 가운데 count곳을 무작위로, 거짓이면 positions가 든 칸마다 떨어진다.</param>
        /// <param name="positions">무작위 위치가 아닐 때 떨어지는 월드 좌표 목록이다.</param>
        public void PushMeteorRule(object token, RoundEventPeriod period, int count, float warningSeconds, TileRange impactRange, float stunSeconds,
            bool randomPositions, IReadOnlyList<WorldPoint> positions)
        {
            object before = _meteorRules.TopToken;
            _meteorRules.Push(token, new MeteorRule(period, count, warningSeconds, impactRange, stunSeconds, randomPositions, positions));
            if (!ReferenceEquals(before, _meteorRules.TopToken))
                OnMeteorRuleChanged();
        }

        /// <summary>token이 켠 유성우 규칙을 끈다.</summary>
        /// <param name="token">PushMeteorRule에 넘긴 주체다.</param>
        public void RemoveMeteorRule(object token)
        {
            object before = _meteorRules.TopToken;
            if (_meteorRules.Remove(token) && !ReferenceEquals(before, _meteorRules.TopToken))
                OnMeteorRuleChanged();
        }

        /// <summary>쓰는 털실 규칙이 바뀌었다 — 규칙이 없으면 털실을 거두고, 있으면 이미 지난 차례를 건너뛴다.</summary>
        private void OnYarnRuleChanged()
        {
            if (!_yarnRules.TryPeek(out YarnRule rule))
            {
                RemoveYarn();
                return;
            }
            _yarnTurn = FirstTurnFrom(rule.Period, _now, _playerSteps);
        }

        /// <summary>쓰는 유성우 규칙이 바뀌었다 — 예고 중인 유성을 거두고, 규칙이 있으면 이미 지난 차례를 건너뛴다.</summary>
        private void OnMeteorRuleChanged()
        {
            if (_meteorWarned)
            {
                ClearMeteorMarkers();
                _meteorWarned = false;
            }
            if (_meteorRules.TryPeek(out MeteorRule rule))
                _meteorTurn = FirstTurnFrom(rule.Period, _now, _playerSteps);
        }

        /// <summary>규칙을 켠 순간의 첫 차례 — 지금 시각보다 앞선 시각 차례, 이미 걸은 걸음 수까지의 걸음 차례는 지난 것으로 친다. O(건너뛴 차례 수)</summary>
        private static int FirstTurnFrom(RoundEventPeriod period, float now, int steps)
        {
            int turn = 0;
            while (period.SecondsOf(turn) < now || period.StepsOf(turn) <= steps)
                turn++;
            return turn;
        }

        /// <summary>차례를 쓴 뒤의 다음 차례 — 그 사이 지난 차례는 한 번으로 친다 (디버그로 시간을 건너뛰어도 한꺼번에 일어나지 않는다). O(건너뛴 차례 수)</summary>
        private static int NextTurn(RoundEventPeriod period, int turn, float now, int steps)
        {
            turn++;
            while (period.SecondsOf(turn) <= now || period.StepsOf(turn) <= steps)
                turn++;
            return turn;
        }
        #endregion

        public void OnArrival(CreatureMovement mover)
        {
            if (!_active || !_map.IsTerritoryOpen)
                return;

            bool isPlayer = mover == Managers.Object.PossessedTarget?.Movement;
            bool hadYarn = _hasYarn;
            if (hadYarn && mover.CurrentCell == _yarnDistances.Goal)
            {
                if (mover.Monster != null)
                    CaptureYarn(TileOwner.Monster);
                else if (isPlayer)
                    CaptureYarn(TileOwner.Player);
            }

            if (!isPlayer)
                return;
            _playerSteps++;

            // 걸음 주기의 차례 — 시각 주기는 StepsOf가 늘 int.MaxValue라 여기서 오지 않는다
            if (_yarnRules.TryPeek(out YarnRule yarn) && _playerSteps >= yarn.Period.StepsOf(_yarnTurn))
            {
                _yarnTurn = NextTurn(yarn.Period, _yarnTurn, _now, _playerSteps);
                if (!hadYarn)
                    SpawnYarn(yarn, mover.CurrentCell);
            }
            if (_meteorRules.TryPeek(out MeteorRule meteor) && _playerSteps >= meteor.Period.StepsOf(_meteorTurn))
            {
                _meteorTurn = NextTurn(meteor.Period, _meteorTurn, _now, _playerSteps);
                float landAt = _now + meteor.WarningSeconds;
                if (!_meteorWarned && landAt <= _duration) // 떨어지는 중이거나 라운드 안에 떨어지지 못하면 이 차례는 건너뛴다
                    WarnMeteors(meteor, landAt);
            }
        }

        public bool TryFollowYarn(MonsterBase monster, bool actionLocked)
        {
            if (!_hasYarn || !monster.Movement.HasCell)
                return false;

            MonsterTileStepper stepper = monster.Stepper;
            Vector2Int cell = stepper.CurrentCell;
            if (!_yarnDistances.TryGetDistance(_map, cell, out int distance) || distance == 0)
                return false;
            if (actionLocked || (stepper.IsAwaitingArrival && !stepper.TryConsumeCancelled()))
                return true;

            if (_yarnDistances.TryGetStep(_map, cell, stepper.CanEnter, out Vector2Int direction) &&
                stepper.TryStartStep(direction, null))
                monster.EscapeTracker.Reset();
            return true;
        }

        public void Tick(float elapsed)
        {
            if (!_active)
                return;
            _now = elapsed;

            if (_clearMeteorMarkersAt > 0f && elapsed >= _clearMeteorMarkersAt)
                ClearMeteorMarkers();

            TickYarn(elapsed);
            TickMeteors(elapsed);
        }

        /// <summary>시각 주기의 털실 차례 — 걸음 주기는 SecondsOf가 늘 PositiveInfinity라 여기서 오지 않는다. 털실이 이미 있으면 그 차례는 건너뛴다.</summary>
        private void TickYarn(float elapsed)
        {
            if (!_yarnRules.TryPeek(out YarnRule rule) || elapsed < rule.Period.SecondsOf(_yarnTurn))
                return;
            _yarnTurn = NextTurn(rule.Period, _yarnTurn, elapsed, _playerSteps);
            if (_hasYarn)
                return;

            CreatureMovement player = Managers.Object.PossessedTarget?.Movement;
            if (player != null && player.HasCell)
                SpawnYarn(rule, player.CurrentCell);
        }

        /// <summary>예고한 유성을 떨어뜨리고, 시각 주기면 다음 차례를 예고 시간만큼 앞서 예고한다.</summary>
        private void TickMeteors(float elapsed)
        {
            if (_meteorWarned && elapsed >= _meteorLandAt)
            {
                LandMeteors(elapsed);
                _meteorWarned = false;
            }

            if (!_meteorWarned && _meteorRules.TryPeek(out MeteorRule rule))
            {
                // 디버그에서 라운드 시간을 건너뛰어도 예고가 없었던 유성이 연속으로 떨어지지 않는다.
                while (rule.Period.SecondsOf(_meteorTurn) <= elapsed)
                    _meteorTurn++;
                float landAt = rule.Period.SecondsOf(_meteorTurn);
                if (landAt <= _duration && elapsed >= landAt - rule.WarningSeconds)
                {
                    _meteorTurn++;
                    WarnMeteors(rule, landAt);
                }
            }
            if (_meteorWarned)
                UpdateMeteorDrops(elapsed);
        }

        /// <summary>
        /// 털실을 놓는다 — 플레이어 칸 기준 놓는 범위 안에서 플레이어가 갈 수 있는 빈 칸 가운데 하나를 무작위로 고른다 (플레이어 칸 · 다른 캐릭터가 있거나 오는 중인 칸은 빠진다).
        /// 플레이어와 같은 연결 구역에 몬스터가 없거나 고를 칸이 없으면 놓지 않는다. O(격자 칸 수 + 캐릭터 수 + 범위 칸 수) — 플레이어 기준 거리 BFS 한 번
        /// </summary>
        /// <param name="rule">지금 쓰는 털실 규칙이다.</param>
        /// <param name="playerCell">털실 차례가 온 때 플레이어가 있는 칸이며 놓는 범위의 기준이다.</param>
        private void SpawnYarn(YarnRule rule, Vector2Int playerCell)
        {
            if (_map.Area == null)
                return;
            _playerDistances.SetGoal(playerCell);

            // 플레이어와 같은 연결 구역에 몬스터가 있어야 털실로 유도할 수 있다.
            bool hasReachableMonster = false;
            foreach (CreatureMovement mover in _map._occupants.Values)
            {
                if (mover != null && mover.Monster != null && mover.CanOccupyCell &&
                    _playerDistances.TryGetDistance(_map, mover.CurrentCell, out _))
                {
                    hasReachableMonster = true;
                    break;
                }
            }
            if (!hasReachableMonster)
                return;

            TileRange range = rule.SpawnRange;
            _candidates.Clear();
            for (int y = -range.Radius; y <= range.Radius; y++)
            for (int x = -range.Radius; x <= range.Radius; x++)
            {
                if (!range.Contains(x, y))
                    continue;
                Vector2Int cell = playerCell + new Vector2Int(x, y);
                if (_map.CanStartStep(cell, null) && _playerDistances.TryGetDistance(_map, cell, out _))
                    _candidates.Add(cell);
            }
            if (_candidates.Count == 0)
                return;

            Vector2Int target = _candidates[Random.Range(0, _candidates.Count)];
            _yarnDistances.SetGoal(target);
            _hasYarn = true;
            _yarnMarker = CreateMarker(target, MonsterPatternMark.Yarn, 7);
        }

        /// <summary>
        /// 털실 칸에 닿은 쪽(몬스터 · 플레이어)이 털실을 거두고 지금 규칙의 점령 범위를 자기 땅으로 만든다.
        /// 플레이어는 눈 칸을 한 번 밟은 것처럼 눈만 치운다 — 눈 칸은 두 번 밟아야 뺏는 규칙 (TryCaptureCell과 같다).
        /// </summary>
        /// <param name="owner">털실에 닿은 진영이다 — Monster 또는 Player.</param>
        private void CaptureYarn(TileOwner owner)
        {
            Vector2Int center = _yarnDistances.Goal;
            RemoveYarn();
            if (!_yarnRules.TryPeek(out YarnRule rule))
                return;

            TileRange range = rule.CaptureRange;
            for (int y = -range.Radius; y <= range.Radius; y++)
            for (int x = -range.Radius; x <= range.Radius; x++)
            {
                if (!range.Contains(x, y))
                    continue;
                Vector2Int cell = center + new Vector2Int(x, y);
                if (!_map.IsTerrainCellWalkable(cell))
                    continue;
                if (owner == TileOwner.Player && _map.RemovePatternSnow(cell))
                    continue;
                if (_map._territory.TryCapture(cell, owner))
                    _map._view.SetTerritoryOwner(cell, owner);
            }
        }

        private void RemoveYarn()
        {
            _hasYarn = false;
            DestroyMarker(_yarnMarker);
            _yarnMarker = null;
        }

        /// <summary>유성 자리를 정해 예고하고 landAt에 떨어지게 한다 — 무작위 위치면 걸을 수 있는 칸 가운데 rule.Count곳, 아니면 지정 위치가 든 칸마다 (WarnPlacedMeteors).</summary>
        /// <param name="rule">예고할 때 쓰는 유성우 규칙이다 — 자리 · 개수 · 범위 · 기절 시간.</param>
        /// <param name="landAt">유성이 떨어지는 라운드 진행 시간(초)이다.</param>
        private void WarnMeteors(MeteorRule rule, float landAt)
        {
            ClearMeteorMarkers();
            _meteorWarned = true;
            _meteorLandAt = landAt;
            _volleyStunSeconds = rule.StunSeconds;
            if (_map.Area == null)
                return;
            if (!rule.RandomPositions)
            {
                WarnPlacedMeteors(rule);
                return;
            }

            _candidates.Clear();
            foreach (Vector2Int cell in _map.Area.Bounds.allPositionsWithin)
            {
                if (_map.IsTerrainCellWalkable(cell))
                    _candidates.Add(cell);
            }

            for (int i = 0; i < rule.Count && _candidates.Count > 0; i++)
            {
                int index = Random.Range(0, _candidates.Count);
                Vector2Int center = _candidates[index];
                _candidates[index] = _candidates[_candidates.Count - 1];
                _candidates.RemoveAt(_candidates.Count - 1);
                WarnMeteorAt(center, rule.ImpactRange);
            }
        }

        /// <summary>
        /// 지정 위치 (월드 좌표)가 든 칸마다 유성을 예고한다 — 이번 라운드에 걸을 수 없는 칸 (벽 · 영역 밖 · 없앤 칸)이면 그 자리는 건너뛰고 (편집기 경고), 같은 칸은 한 번만.
        /// O(지정 수² + 지정 수 × 범위 칸 수) — 지정 수는 몇 곳이라 고른 칸은 목록으로 본다
        /// </summary>
        /// <param name="rule">지정 위치 · 영향 범위를 가진 유성우 규칙이다.</param>
        private void WarnPlacedMeteors(MeteorRule rule)
        {
            _candidates.Clear(); // 이번 차례에 고른 칸
            IReadOnlyList<WorldPoint> positions = rule.Positions;
            for (int i = 0; positions != null && i < positions.Count; i++)
            {
                WorldPoint point = positions[i];
                if (point == null)
                    continue;
                Vector2Int center = _map.WorldToCell(new Vector3(point.X, point.Y, 0f));
                if (!_map.IsTerrainCellWalkable(center))
                {
                    LogPrinter.LogWarning($"[유성우] 지정 위치 ({point.X}, {point.Y})의 칸 {center}가 이번 라운드에 걸을 수 있는 칸이 아님 — 그 자리는 건너뜀");
                    continue;
                }
                if (_candidates.Contains(center))
                    continue;
                _candidates.Add(center);
                WarnMeteorAt(center, rule.ImpactRange);
            }
        }

        /// <summary>center에 떨어질 유성 하나를 예고한다 — 떨어지는 표시 (떨어지기 직전까지 숨김)와 영향 범위 안의 걸을 수 있는 칸 표시를 만든다 (겹친 칸은 한 번).</summary>
        /// <param name="center">유성이 떨어지는 칸이다.</param>
        /// <param name="range">유성 하나가 영향을 주는 범위다.</param>
        private void WarnMeteorAt(Vector2Int center, TileRange range)
        {
            SpriteRenderer drop = CreateMarker(center, MonsterPatternMark.Meteor, 8);
            if (drop != null)
            {
                drop.enabled = false;
                _meteorDrops.Add((drop, drop.transform.position));
            }
            for (int y = -range.Radius; y <= range.Radius; y++)
            for (int x = -range.Radius; x <= range.Radius; x++)
            {
                if (!range.Contains(x, y))
                    continue;
                Vector2Int cell = center + new Vector2Int(x, y);
                if (!_map.IsTerrainCellWalkable(cell) || !_impactCells.Add(cell))
                    continue;
                SpriteRenderer marker = CreateMarker(cell, MonsterPatternMark.MeteorTile, 4);
                if (marker != null)
                {
                    marker.color = new Color(1f, 0.68f, 0.14f, 0.86f);
                    _meteorMarkers.Add(marker);
                }
            }
        }

        private void UpdateMeteorDrops(float elapsed)
        {
            float secondsLeft = _meteorLandAt - elapsed;
            if (secondsLeft > MeteorFallSeconds)
                return;
            Vector3 offset = new Vector3(1.3f, 3.2f) * (_map.Grid.CellSize * secondsLeft / MeteorFallSeconds);
            foreach (var drop in _meteorDrops)
            {
                if (drop.Marker == null)
                    continue;
                drop.Marker.enabled = true;
                drop.Marker.transform.position = drop.Target + offset;
            }
        }

        private void LandMeteors(float elapsed)
        {
            foreach (Vector2Int cell in _impactCells)
            {
                if (!_map.IsTerrainCellWalkable(cell))
                    continue;
                _map.RemovePatternSnow(cell);
                if (_map._territory.Remove(cell))
                    _map._view.SetTerritoryOwner(cell, TileOwner.Neutral);
            }

            if (_volleyStunSeconds > 0f)
            {
                CreatureMovement player = Managers.Object.PossessedTarget?.Movement;
                foreach (CreatureMovement mover in _map._occupants.Values)
                {
                    if (mover != null && mover.RB2D != null && mover.CanOccupyCell && (mover == player || mover.Monster != null) &&
                        _impactCells.Contains(_map.WorldToCell(mover.RB2D.position)))
                        _hitMovers.Add(mover);
                }
                foreach (CreatureMovement mover in _hitMovers)
                {
                    // creature는 기절시킬 조종 캐릭터 · 몬스터이며 이동과 같은 오브젝트에 있다.
                    if (mover.TryGetComponent(out CreatureBase creature))
                        _stuns.Stun(creature, _volleyStunSeconds, elapsed);
                }
                _hitMovers.Clear();
            }

            foreach (SpriteRenderer marker in _meteorMarkers)
            {
                if (marker != null)
                    marker.color = new Color(1f, 0.32f, 0.07f, 1f);
            }
            foreach (var drop in _meteorDrops)
                DestroyMarker(drop.Marker);
            _meteorDrops.Clear();
            _clearMeteorMarkersAt = elapsed + ImpactFlashSeconds;
        }

        private void ClearMeteorMarkers()
        {
            foreach (SpriteRenderer marker in _meteorMarkers)
                DestroyMarker(marker);
            _meteorMarkers.Clear();
            foreach (var drop in _meteorDrops)
                DestroyMarker(drop.Marker);
            _meteorDrops.Clear();
            _impactCells.Clear();
            _clearMeteorMarkersAt = 0f;
        }

        private SpriteRenderer CreateMarker(Vector2Int cell, MonsterPatternMark mark, int sortingOrder)
        {
            if (_map.PatternVisualRoot == null)
                return null;
            SpriteRenderer marker = MonsterPatternVisuals.Create(_map.PatternVisualRoot, mark, sortingOrder);
            marker.transform.position = _map.CellCenterToWorld(cell);
            marker.transform.localScale = Vector3.one * _map.Grid.CellSize;
            return marker;
        }

        private static void DestroyMarker(SpriteRenderer marker)
        {
            if (marker == null)
                return;
            marker.enabled = false;
            if (Application.isPlaying)
                Object.Destroy(marker.gameObject);
            else
                Object.DestroyImmediate(marker.gameObject);
        }
    }
}
