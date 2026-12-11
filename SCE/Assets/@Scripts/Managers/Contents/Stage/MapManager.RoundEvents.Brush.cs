using System.Collections.Generic;
using UnityEngine;

public partial class MapManager
{
    internal sealed partial class RoundEventGimmicks
    {
        /// <summary>붓 아이템 프리팹의 Addressable 주소다 (PreLoad label) — 붓이 놓인 칸에 띄운다.</summary>
        private const string BrushItemPrefabKey = "BrushItem";
        /// <summary>붓 궤적 프리팹의 Addressable 주소다 (PreLoad label) — 붓이 켜진 동안 지나간 칸마다 띄운다.</summary>
        private const string BrushTrailPrefabKey = "BrushTrail";
        /// <summary>궤적 안쪽 채우기의 바깥 찾기가 넘어가는 상하좌우 방향이다.</summary>
        private static readonly Vector2Int[] BrushFillDirections = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };

        /// <summary>붓 규칙 하나 — 붓 효과가 켤 때 넘긴 값이다.</summary>
        private readonly struct BrushRule
        {
            /// <summary>라운드 시작 뒤 처음 붓을 놓는 시각(초)이다.</summary>
            public readonly float StartSeconds;
            /// <summary>붓이 꺼진 뒤 (지속 시간이 끝나거나 궤적 안을 채운 뒤) 새 붓을 놓기까지의 시간(초)이다.</summary>
            public readonly float RespawnSeconds;
            /// <summary>붓을 주운 뒤 켜져 있는 시간(초)이다.</summary>
            public readonly float DurationSeconds;
            /// <summary>붓을 주운 순간의 속도 배율이며 지속 시간 동안 1까지 줄어든다.</summary>
            public readonly float SpeedMultiplier;

            public BrushRule(float startSeconds, float respawnSeconds, float durationSeconds, float speedMultiplier)
            {
                StartSeconds = startSeconds;
                RespawnSeconds = respawnSeconds;
                DurationSeconds = durationSeconds;
                SpeedMultiplier = speedMultiplier;
            }
        }

        /// <summary>켜진 붓 규칙 — 켠 효과마다 하나이며 가장 나중 규칙을 쓴다.</summary>
        private readonly OverrideStack<BrushRule> _brushRules = new(2);
        /// <summary>붓 궤적 칸 — 붓이 켜진 동안 플레이어가 지나간 칸이다 (주운 칸부터).</summary>
        private readonly HashSet<Vector2Int> _brushTrailCells = new();
        /// <summary>궤적 칸마다 띄운 궤적 표시다 (칸 → 표시) — 붓이 꺼지면 모두, 칸이 빠지면 (부서지는 발판) 그 칸 것을 거둔다.</summary>
        private readonly Dictionary<Vector2Int, GameObject> _brushTrailMarkers = new();
        /// <summary>궤적 안쪽 채우기에서 바깥으로 닿은 칸이다 — 재사용한다.</summary>
        private readonly HashSet<Vector2Int> _brushOutside = new();
        /// <summary>궤적 안쪽 채우기의 바깥 찾기 차례다 — 재사용한다.</summary>
        private readonly Queue<Vector2Int> _brushFillQueue = new();
        private bool _hasBrushItem;
        /// <summary>놓인 붓의 칸이다.</summary>
        private Vector2Int _brushItemCell;
        private GameObject _brushItemMarker;
        /// <summary>새 붓을 놓는 라운드 진행 시간(초)이다 — 음수면 아직 정하지 않았으므로 규칙의 처음 시각 (StartSeconds)을 쓴다.</summary>
        private float _brushSpawnAt = -1f;
        /// <summary>붓이 켜진 플레이어 이동 주체다 — 붓이 꺼져 있으면 null이다.</summary>
        private CreatureMovement _brushMover;
        /// <summary>붓을 주운 라운드 진행 시간(초)이다.</summary>
        private float _brushStartedAt;
        /// <summary>붓이 꺼지는 라운드 진행 시간(초)이다.</summary>
        private float _brushEndsAt;
        /// <summary>붓 지속 시간(초)이며 주울 때의 규칙 값이다.</summary>
        private float _brushDuration;
        /// <summary>주운 순간의 속도 배율이며 주울 때의 규칙 값이다.</summary>
        private float _brushStartMultiplier;
        /// <summary>지금 붓 속도 배율이다 — 붓이 꺼져 있으면 1이다 (ApplyPlayerSpeed가 가속 배율과 곱한다).</summary>
        private float _brushMultiplier = 1f;
        /// <summary>붓 프리팹을 못 찾아 에러를 남겼는지다 — 라운드마다 한 번만 남긴다.</summary>
        private bool _brushPrefabErrorLogged;

        /// <summary>token이 끌 때까지 붓 규칙을 켠다. 놓인 붓 · 켜진 붓은 그대로 두고, 다음 붓부터 새 규칙의 값을 쓴다.</summary>
        /// <param name="token">켜고 끄는 주체다 (같은 참조로 RemoveBrushRule을 부른다).</param>
        /// <param name="startSeconds">라운드 시작 뒤 처음 붓을 놓는 시각(초)이다.</param>
        /// <param name="respawnSeconds">붓이 꺼진 뒤 새 붓을 놓기까지의 시간(초)이다.</param>
        /// <param name="durationSeconds">붓을 주운 뒤 켜져 있는 시간(초)이다.</param>
        /// <param name="speedMultiplier">붓을 주운 순간의 속도 배율이며 지속 시간 동안 1까지 줄어든다.</param>
        public void PushBrushRule(object token, float startSeconds, float respawnSeconds, float durationSeconds, float speedMultiplier)
        {
            _brushRules.Push(token, new BrushRule(startSeconds, respawnSeconds, durationSeconds, speedMultiplier));
        }

        /// <summary>token이 켠 붓 규칙을 끈다. 남은 규칙이 없으면 놓인 붓 · 켜진 붓 (궤적)을 거둔다.</summary>
        /// <param name="token">PushBrushRule에 넘긴 주체다.</param>
        public void RemoveBrushRule(object token)
        {
            if (_brushRules.Remove(token) && !_brushRules.TryPeek(out _))
                ClearBrush();
        }

        /// <summary>붓을 모두 거둔다 — 라운드 끝 · 규칙이 모두 꺼질 때. 놓인 붓 · 궤적을 거두고 속도를 알리지 않고 되돌리며, 다음 붓은 규칙의 처음 시각부터 센다.</summary>
        private void ClearBrush()
        {
            RemoveBrushItem();
            EndBrush(false);
            _brushSpawnAt = -1f;
            _brushPrefabErrorLogged = false;
        }

        /// <summary>
        /// 붓을 지금 시각으로 갱신한다 — 켜진 붓은 지속 시간이 끝났거나 이동 주체가 꺼졌으면 끄고 (궤적을 거두고 다시 나오는 시간을 센다),
        /// 아니면 속도 배율을 가속과 같은 지수 곡선 모양으로 줄여 맞춘다 (처음엔 천천히, 끝으로 갈수록 빠르게 — 다음 한 칸부터 적용).
        /// 붓이 놓여 있지도 켜져 있지도 않으면 차례가 왔을 때 하나를 놓는다. O(1) — 붓을 놓을 때만 SpawnBrushItem
        /// </summary>
        /// <param name="elapsed">라운드 진행 시간(초)이다.</param>
        private void TickBrush(float elapsed)
        {
            if (_brushMover != null)
            {
                if (elapsed >= _brushEndsAt || !_brushMover.isActiveAndEnabled)
                    EndBrush(true);
                else
                {
                    // progress는 지속 시간의 진행이다 (0 ~ 1).
                    float progress = (elapsed - _brushStartedAt) / _brushDuration;
                    _brushMultiplier = 1f + (_brushStartMultiplier - 1f) * (1f - SpeedBoostCurve(progress));
                    ApplyPlayerSpeed(_brushMover);
                }
            }
            if (_hasBrushItem || _brushMover != null || !_brushRules.TryPeek(out BrushRule rule))
                return;
            if (elapsed < (_brushSpawnAt < 0f ? rule.StartSeconds : _brushSpawnAt))
                return;
            CreatureMovement player = Managers.Object.PossessedTarget?.Movement;
            if (player != null && player.HasCell)
                SpawnBrushItem(player.CurrentCell);
        }

        /// <summary>
        /// 붓을 놓는다 — 라운드 영역에서 플레이어가 걸어서 갈 수 있는 빈 칸 (IsFreeItemCell) 가운데 하나를 무작위로 고른다 (플레이어 칸은 빠진다).
        /// 고를 칸이 없으면 놓지 않고 다음 Tick에 다시 본다. O(격자 칸 수 × (캐릭터 수 + 공 수)) — 플레이어 기준 거리 BFS 한 번
        /// </summary>
        /// <param name="playerCell">붓 차례가 온 때 플레이어가 있는 칸이며 걸어서 갈 수 있는지의 기준이다.</param>
        private void SpawnBrushItem(Vector2Int playerCell)
        {
            if (_map.Area == null)
                return;
            _playerDistances.SetGoal(playerCell);
            _candidates.Clear();
            for (int y = 0; y < _map.Grid.Height; y++)
            for (int x = 0; x < _map.Grid.Width; x++)
            {
                Vector2Int cell = new Vector2Int(x, y);
                if (IsFreeItemCell(cell) && _playerDistances.TryGetDistance(_map, cell, out _))
                    _candidates.Add(cell);
            }
            if (_candidates.Count == 0)
                return;

            _brushItemCell = _candidates[Random.Range(0, _candidates.Count)];
            _hasBrushItem = true;
            _brushItemMarker = CreateBrushMarker(BrushItemPrefabKey, _brushItemCell);
            UISound.Play(Sfx.GimmickSpawn); // 기믹 등장
        }

        /// <summary>
        /// 플레이어가 한 칸을 걸어 도착했다 — 붓이 켜져 있으면 궤적을 늘리고, 이미 궤적인 칸을 다시 밟았으면 궤적과 그 안쪽을 플레이어 땅으로 만든 뒤 붓을 끈다.
        /// 붓이 꺼져 있고 붓이 놓인 칸이면 붓을 줍는다.
        /// </summary>
        /// <param name="player">방금 도착한 플레이어 이동 주체다.</param>
        private void TouchBrush(CreatureMovement player)
        {
            Vector2Int cell = player.CurrentCell;
            if (_brushMover == player)
            {
                if (_brushTrailCells.Contains(cell))
                {
                    FillBrushTrail();
                    EndBrush(true);
                }
                else
                    AddBrushTrail(cell);
                return;
            }
            if (_hasBrushItem && cell == _brushItemCell)
                PickUpBrush(player);
        }

        /// <summary>
        /// 플레이어가 붓을 줍는다 — 붓을 거두고 지금 규칙의 지속 시간 동안 켠다. 속도 배율은 규칙의 배율에서 시작해 1까지 줄어들고 (TickBrush),
        /// 주운 칸이 궤적의 첫 칸이 된다.
        /// </summary>
        /// <param name="player">붓 칸에 도착한 플레이어 이동 주체다.</param>
        private void PickUpBrush(CreatureMovement player)
        {
            RemoveBrushItem();
            UISound.Play(Sfx.GimmickTake); // 기믹 줍기
            if (!_brushRules.TryPeek(out BrushRule rule))
                return;
            EndBrush(false); // 다른 이동 주체의 붓이 남아 있으면 끈다 (빙의가 바뀐 경우)
            _brushMover = player;
            _brushStartedAt = _now;
            _brushEndsAt = _now + rule.DurationSeconds;
            _brushDuration = rule.DurationSeconds;
            _brushStartMultiplier = rule.SpeedMultiplier;
            _brushMultiplier = rule.SpeedMultiplier;
            ApplyPlayerSpeed(player);
            AddBrushTrail(player.CurrentCell);
        }

        /// <summary>칸을 궤적에 넣고 그 칸에 궤적 표시를 띄운다. 이미 궤적인 칸이면 아무 일도 없다.</summary>
        /// <param name="cell">궤적에 넣을 칸이다.</param>
        private void AddBrushTrail(Vector2Int cell)
        {
            if (!_brushTrailCells.Add(cell))
                return;
            GameObject marker = CreateBrushMarker(BrushTrailPrefabKey, cell);
            if (marker != null)
                _brushTrailMarkers[cell] = marker;
        }

        /// <summary>
        /// 궤적과 그 안쪽을 모두 플레이어 땅으로 만든다 — 궤적을 둘러싼 범위보다 한 칸 넓은 상자의 테두리에서 시작해, 궤적 칸을 지나지 않고 상하좌우로 닿는 칸이 바깥이다.
        /// 상자 안에서 바깥이 아닌 칸 (궤적 칸과 그 안쪽)을 잡는다. 벽 · 영역 밖 칸은 바깥 찾기에서는 지나가고 잡지는 않으며, 눈 칸은 눈만 치운다 (털실과 같다). O(상자 칸 수)
        /// </summary>
        private void FillBrushTrail()
        {
            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (Vector2Int cell in _brushTrailCells)
            {
                minX = Mathf.Min(minX, cell.x - 1);
                maxX = Mathf.Max(maxX, cell.x + 1);
                minY = Mathf.Min(minY, cell.y - 1);
                maxY = Mathf.Max(maxY, cell.y + 1);
            }
            _brushOutside.Clear();
            _brushFillQueue.Clear();
            for (int x = minX; x <= maxX; x++)
            {
                MarkBrushOutside(new Vector2Int(x, minY));
                MarkBrushOutside(new Vector2Int(x, maxY));
            }
            for (int y = minY + 1; y < maxY; y++)
            {
                MarkBrushOutside(new Vector2Int(minX, y));
                MarkBrushOutside(new Vector2Int(maxX, y));
            }
            while (_brushFillQueue.Count > 0)
            {
                Vector2Int cell = _brushFillQueue.Dequeue();
                for (int i = 0; i < BrushFillDirections.Length; i++)
                {
                    Vector2Int next = cell + BrushFillDirections[i];
                    if (next.x > minX && next.x < maxX && next.y > minY && next.y < maxY && !_brushTrailCells.Contains(next))
                        MarkBrushOutside(next);
                }
            }

            for (int y = minY + 1; y < maxY; y++)
            for (int x = minX + 1; x < maxX; x++)
            {
                Vector2Int cell = new Vector2Int(x, y);
                if (_brushOutside.Contains(cell) || !_map.IsTerrainCellWalkable(cell) || _map.RemovePatternSnow(cell))
                    continue;
                if (_map._territory.TryCapture(cell, TileOwner.Player))
                    _map._view.SetTerritoryOwner(cell, TileOwner.Player);
            }
            UISound.Play(Sfx.PlayerMass); // 여러 칸이 한꺼번에 내 땅이 됨
        }

        /// <summary>칸을 바깥으로 표시하고 처음 표시한 칸이면 바깥 찾기 차례에 넣는다.</summary>
        /// <param name="cell">바깥인 칸이다.</param>
        private void MarkBrushOutside(Vector2Int cell)
        {
            if (_brushOutside.Add(cell))
                _brushFillQueue.Enqueue(cell);
        }

        /// <summary>
        /// 붓을 끈다 — 궤적 표시를 모두 거두고 속도를 알리지 않고 되돌린다 (가속 중이면 가속만 남는다).
        /// respawn이면 지금부터 규칙의 다시 나오는 시간 뒤에 새 붓을 놓는다. O(궤적 칸 수)
        /// </summary>
        /// <param name="respawn">지속 시간이 끝나거나 궤적 안을 채워 끈 것인지다 — 라운드 끝 · 규칙이 꺼져 끈 것은 거짓이다.</param>
        private void EndBrush(bool respawn)
        {
            CreatureMovement mover = _brushMover;
            _brushMover = null;
            _brushMultiplier = 1f;
            ApplyPlayerSpeed(mover);
            foreach (GameObject marker in _brushTrailMarkers.Values)
                DestroyBrushMarker(marker);
            _brushTrailMarkers.Clear();
            _brushTrailCells.Clear();
            if (respawn && _brushRules.TryPeek(out BrushRule rule))
                _brushSpawnAt = _now + rule.RespawnSeconds;
        }

        private void RemoveBrushItem()
        {
            _hasBrushItem = false;
            DestroyBrushMarker(_brushItemMarker);
            _brushItemMarker = null;
        }

        /// <summary>
        /// 칸이 이번 라운드의 타일 데이터에서 빠졌다 (부서지는 발판) — 그 칸의 붓 (줍기 전)을 거두고 지금부터 규칙의 다시 나오는 시간 뒤에 새 붓을 놓으며 (붓이 꺼질 때와 같다),
        /// 그 칸이 궤적이면 궤적에서 빼고 표시를 거둔다 — 그 칸을 지나던 고리는 끊긴다 (안쪽 채우기에서 그 칸은 바깥으로 통한다). 켜진 붓 · 속도는 그대로다. O(1)
        /// </summary>
        /// <param name="cell">빠진 칸이다.</param>
        private void RemoveBrushAt(Vector2Int cell)
        {
            if (_hasBrushItem && _brushItemCell == cell)
            {
                RemoveBrushItem();
                if (_brushRules.TryPeek(out BrushRule rule))
                    _brushSpawnAt = _now + rule.RespawnSeconds;
                LogPrinter.Log($"[붓] 사라짐 {cell} — 발판이 부서짐");
            }
            if (_brushTrailCells.Remove(cell))
            {
                if (_brushTrailMarkers.Remove(cell, out GameObject marker))
                    DestroyBrushMarker(marker);
                LogPrinter.Log($"[붓] 궤적 빠짐 {cell} — 발판이 부서짐");
            }
        }

        /// <summary>붓 프리팹을 칸 가운데에 띄운다 (패턴 표시 루트 아래). 프리팹을 못 찾으면 null이고 에러는 라운드마다 한 번만 남긴다 — 붓은 표시 없이 그대로 동작한다.</summary>
        /// <param name="prefabKey">띄울 프리팹의 Addressable 주소다.</param>
        /// <param name="cell">띄울 칸이다.</param>
        private GameObject CreateBrushMarker(string prefabKey, Vector2Int cell)
        {
            if (_map.PatternVisualRoot == null)
                return null;
            GameObject marker = Managers.Resource.Instantiate(prefabKey, _map.PatternVisualRoot);
            if (marker == null)
            {
                if (!_brushPrefabErrorLogged)
                    LogPrinter.LogError($"[붓] 프리팹 '{prefabKey}'를 찾지 못함 — Addressable 주소 · PreLoad label 확인. 붓은 표시 없이 동작한다");
                _brushPrefabErrorLogged = true;
                return null;
            }
            marker.transform.position = _map.CellCenterToWorld(cell);
            marker.transform.localScale = Vector3.one * _map.Grid.CellSize;
            return marker;
        }

        private static void DestroyBrushMarker(GameObject marker)
        {
            if (marker == null)
                return;
            marker.SetActive(false);
            if (Application.isPlaying)
                Object.Destroy(marker);
            else
                Object.DestroyImmediate(marker);
        }
    }
}
