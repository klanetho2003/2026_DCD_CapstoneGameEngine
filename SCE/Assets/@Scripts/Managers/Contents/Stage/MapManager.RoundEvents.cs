using System.Collections.Generic;
using UnityEngine;

public partial class MapManager
{
    private RoundEventGimmicks _roundEvents;
    internal RoundEventGimmicks RoundEvents => _roundEvents ??= new(this);

    internal void NotifyRoundEventArrival(CreatureMovement mover) => _roundEvents?.OnArrival(mover);

    internal bool TryFollowRoundYarn(MonsterBase monster, bool actionLocked) =>
        _roundEvents != null && _roundEvents.TryFollowYarn(monster, actionLocked);

    internal sealed class RoundEventGimmicks
    {
        private const int PlayerStepsPerYarn = 50;
        private const int AreaRadius = 2;
        private const int MeteorCount = 2;
        private const float MeteorInterval = 20f;
        private const float MeteorWarningSeconds = 3f;
        private const float MeteorFallSeconds = 0.35f;
        private const float MeteorStunSeconds = 2f;
        private const float ImpactFlashSeconds = 0.28f;

        private readonly MapManager _map;
        private readonly TileDistanceField _playerDistances = new();
        private readonly TileDistanceField _yarnDistances = new();
        private readonly List<Vector2Int> _candidates = new();
        private readonly HashSet<Vector2Int> _impactCells = new();
        private readonly List<SpriteRenderer> _meteorMarkers = new();
        private readonly List<(SpriteRenderer Marker, Vector3 Target)> _meteorDrops = new();
        private readonly List<CreatureMovement> _hitMovers = new();
        /// <summary>유성에 맞은 크리처를 맡길 라운드의 기절 추적기이며 Begin에서 StageManager가 넘긴다.</summary>
        private StunTracker _stuns;

        private bool _active;
        private int _playerSteps;
        private bool _hasYarn;
        private SpriteRenderer _yarnMarker;
        private float _duration;
        private float _nextMeteorAt;
        private bool _meteorWarned;
        private float _clearMeteorMarkersAt;

        public RoundEventGimmicks(MapManager map) => _map = map;

        /// <summary>라운드 시작 — 털실 · 유성을 켠다. 유성에 맞은 크리처는 stuns에 맡겨 기절시킨다.</summary>
        /// <param name="duration">라운드 길이(초)이며 이 시각을 넘는 유성은 예고하지 않는다.</param>
        /// <param name="stuns">StageManager가 라운드마다 두는 기절 추적기다.</param>
        public void Begin(float duration, StunTracker stuns)
        {
            Stop();
            _stuns = stuns;
            _duration = duration;
            _nextMeteorAt = MeteorInterval;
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

        public void OnArrival(CreatureMovement mover)
        {
            if (!_active || !_map.IsTerritoryOpen)
                return;

            bool isPlayer = mover == Managers.Object.PossessedTarget?.Movement;
            bool hadYarn = _hasYarn;
            if (hadYarn && mover.CurrentCell == _yarnDistances.Goal)
            {
                if (mover.Monster != null)
                    CaptureYarn();
                else if (isPlayer)
                    RemoveYarn();
            }

            if (isPlayer && ++_playerSteps % PlayerStepsPerYarn == 0 && !hadYarn)
                SpawnYarn(mover.CurrentCell);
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

            if (_clearMeteorMarkersAt > 0f && elapsed >= _clearMeteorMarkersAt)
                ClearMeteorMarkers();

            if (_meteorWarned && elapsed >= _nextMeteorAt)
            {
                LandMeteors(elapsed);
                _nextMeteorAt += MeteorInterval;
                _meteorWarned = false;
            }

            // 디버그에서 라운드 시간을 건너뛰어도 예고가 없었던 유성이 연속으로 떨어지지 않는다.
            while (_nextMeteorAt <= elapsed)
                _nextMeteorAt += MeteorInterval;
            if (!_meteorWarned && _nextMeteorAt <= _duration && elapsed >= _nextMeteorAt - MeteorWarningSeconds)
            {
                WarnMeteors();
                _meteorWarned = true;
            }
            if (_meteorWarned)
                UpdateMeteorDrops(elapsed);
        }

        private void SpawnYarn(Vector2Int playerCell)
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

            RectInt bounds = _map.Area.Bounds;
            var center = new Vector2Int(bounds.xMin + bounds.width / 2, bounds.yMin + bounds.height / 2);
            _candidates.Clear();
            for (int y = -AreaRadius; y <= AreaRadius; y++)
            for (int x = -AreaRadius; x <= AreaRadius; x++)
            {
                Vector2Int cell = center + new Vector2Int(x, y);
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

        private void CaptureYarn()
        {
            Vector2Int center = _yarnDistances.Goal;
            RemoveYarn();
            for (int y = -AreaRadius; y <= AreaRadius; y++)
            for (int x = -AreaRadius; x <= AreaRadius; x++)
            {
                Vector2Int cell = center + new Vector2Int(x, y);
                if (_map.IsTerrainCellWalkable(cell) && _map._territory.TryCapture(cell, TileOwner.Monster))
                    _map._view.SetTerritoryOwner(cell, TileOwner.Monster);
            }
        }

        private void RemoveYarn()
        {
            _hasYarn = false;
            DestroyMarker(_yarnMarker);
            _yarnMarker = null;
        }

        private void WarnMeteors()
        {
            ClearMeteorMarkers();
            if (_map.Area == null)
                return;
            _candidates.Clear();
            foreach (Vector2Int cell in _map.Area.Bounds.allPositionsWithin)
            {
                if (_map.IsTerrainCellWalkable(cell))
                    _candidates.Add(cell);
            }

            for (int i = 0; i < MeteorCount && _candidates.Count > 0; i++)
            {
                int index = Random.Range(0, _candidates.Count);
                Vector2Int center = _candidates[index];
                _candidates[index] = _candidates[_candidates.Count - 1];
                _candidates.RemoveAt(_candidates.Count - 1);
                SpriteRenderer drop = CreateMarker(center, MonsterPatternMark.Meteor, 8);
                if (drop != null)
                {
                    drop.enabled = false;
                    _meteorDrops.Add((drop, drop.transform.position));
                }
                for (int y = -AreaRadius; y <= AreaRadius; y++)
                for (int x = -AreaRadius; x <= AreaRadius; x++)
                {
                    if (Mathf.Abs(x) + Mathf.Abs(y) > AreaRadius)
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
        }

        private void UpdateMeteorDrops(float elapsed)
        {
            float secondsLeft = _nextMeteorAt - elapsed;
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
                    _stuns.Stun(creature, MeteorStunSeconds, elapsed);
            }
            _hitMovers.Clear();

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
