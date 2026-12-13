using System.Collections.Generic;
using UnityEngine;

public partial class MapManager
{
    /// <summary>
    /// 공 기믹의 다음 공까지 남은 초(올림)가 바뀌었다 — 지정 위치마다 다음 공 시각이 정해질 때 (생성 주기 시작 · 그 자리의 공이 사라질 때) 한 번, 그 뒤 1초마다 그 칸에 알린다. 인자 = 지정 칸, 남은 초 (1 이상).
    /// UI(MapFeedbackPresenter)가 듣고 그 칸에 띄운다. 생성 주기가 시작된 뒤 라운드가 끝나기 전에 생길 공만 알리고, 그 자리의 공이 있는 동안은 알리지 않는다.
    /// </summary>
    public event System.Action<Vector2Int, int> BallCountdownChanged;

    private void NotifyBallCountdown(Vector2Int cell, int secondsLeft) =>
        BallCountdownChanged?.Invoke(cell, secondsLeft);

    internal sealed partial class RoundEventGimmicks
    {
        /// <summary>갱신 한 번에 공 하나가 처리하는 차례 수의 상한이다 — 디버그로 시간을 건너뛰면 넘는 차례는 버리고 지금부터 센다.</summary>
        private const int MaxBallSlotsPerTick = 32;
        /// <summary>공의 차례 하나의 최소 길이(초)다 — 속도가 아주 커도 한 프레임에 차례가 끝없이 돌지 않게 한다.</summary>
        private const float MinBallSlotSeconds = 0.001f;
        /// <summary>공 프리팹의 Addressable 주소다 (PreLoad label) — 놓인 공마다 띄운다 (BallView).</summary>
        private const string BallItemPrefabKey = "BallItem";
        /// <summary>공 접시 프리팹의 Addressable 주소다 (PreLoad label) — 생성 주기가 시작되면 지정 칸마다 띄운다 (BallTrayView).</summary>
        private const string BallTrayPrefabKey = "BallTray";

        /// <summary>공 규칙 하나 — 공 효과가 켤 때 넘긴 부품과 값이다.</summary>
        private readonly struct BallRule
        {
            /// <summary>라운드 시작 뒤 생성 주기를 시작하는 시각(초)이며 지정 위치마다의 주기는 이때부터 센다.</summary>
            public readonly float StartSeconds;
            /// <summary>공이 생기는 지정 위치 목록 — 월드 좌표 (좌표가 든 칸에 놓는다)와 그 자리의 생성 주기다.</summary>
            public readonly IReadOnlyList<BallSpawnPoint> Positions;
            /// <summary>멈춘 공 칸에 도착한 플레이어가 방금 간 한 칸의 속도에 곱해 굴러가는 속도로 쓰는 배율이다.</summary>
            public readonly float SpeedMultiplier;
            /// <summary>굴러가는 공과 같은 칸이 된 플레이어가 움직이지 못하는 시간(초)이다.</summary>
            public readonly float PlayerStunSeconds;
            /// <summary>굴러가는 공과 같은 칸이 된 몬스터가 움직이지 못하는 시간(초)이다 — 그 뒤 공은 사라진다.</summary>
            public readonly float MonsterStunSeconds;
            /// <summary>찬 공이 굴러가기 시작한 때부터 사라질 때까지의 시간(초)이다.</summary>
            public readonly float RollSeconds;

            public BallRule(float startSeconds, IReadOnlyList<BallSpawnPoint> positions, float speedMultiplier,
                float playerStunSeconds, float monsterStunSeconds, float rollSeconds)
            {
                StartSeconds = startSeconds;
                Positions = positions;
                SpeedMultiplier = speedMultiplier;
                PlayerStunSeconds = playerStunSeconds;
                MonsterStunSeconds = monsterStunSeconds;
                RollSeconds = rollSeconds;
            }
        }

        /// <summary>
        /// 지정 위치 하나의 생성 상태 — 그 자리가 놓은 공이 아직 있는지, 다음 공을 놓을 시각, 남은 초를 마지막으로 알린 시각 · 초다.
        /// 다음 공은 처음에는 생성 주기 시작 + firstSeconds, 그 뒤에는 그 자리의 공이 사라진 때 + everySeconds에 놓고, 그때 칸이 비어 있지 않으면 빌 때 바로 놓는다.
        /// </summary>
        private struct BallSpawnState
        {
            /// <summary>이 자리가 놓은 공이 아직 있는지 (멈춤 · 굴러감) 나타낸다 — 있는 동안은 다음 공을 놓지 않고 남은 초도 알리지 않는다.</summary>
            public bool HasBall;
            /// <summary>다음 공을 놓을 라운드 진행 시간(초)이다 — 지나면 칸이 빌 때 바로 놓는다. 놓지 않으면 PositiveInfinity다.</summary>
            public float NextAt;
            /// <summary>칸이 비기를 기다린다고 이미 기록했는지 나타낸다 — 기다리는 동안 한 번만 남긴다.</summary>
            public bool WaitLogged;
            /// <summary>남은 초를 마지막으로 알린 때의 NextAt이며 아직 알리지 않았으면 NaN이다.</summary>
            public float CountdownAt;
            /// <summary>마지막으로 알린 남은 초다.</summary>
            public int CountdownSeconds;
        }

        /// <summary>
        /// 놓인 공 하나 — 멈춤(idle)이면 Cell에 머물고, 굴러감(move)이면 차례마다 Direction으로 한 칸 가거나 (앞 칸이 박스면) 제자리에서 오른쪽으로 꺾는다.
        /// 벽 · 맵 끝 · 영역 밖은 그대로 지나가고 (맵 밖으로도 간다), 찬 때부터 규칙의 굴러가는 시간이 지나면 사라진다. 차례 하나의 길이는 칸 한 변 ÷ 속도다.
        /// 굴러가는 중에 몬스터와 같은 칸이 되면 몬스터를 기절시키고 사라진다 — 멈춘 공은 몬스터와 같은 칸이어도 그대로다. 거둔 공은 풀에 두고 다시 쓴다.
        /// </summary>
        private sealed class Ball
        {
            /// <summary>공 그림이며 프리팹을 찾지 못했으면 null이다 (공은 표시 없이 동작한다).</summary>
            public BallView View;
            /// <summary>공이 있는 칸이다 — 굴러가는 중이면 마지막으로 도착한 칸이며, 다음 칸에 도착할 때까지 이 칸이다.</summary>
            public Vector2Int Cell;
            /// <summary>이 공을 놓은 지정 위치의 차례(0부터)다 — 사라질 때 그 자리의 다음 공 시각을 정한다. 지정 위치가 놓지 않았거나 생성 주기가 다시 시작되었으면 -1이다.</summary>
            public int Origin = -1;
            /// <summary>굴러가다 사라질 라운드 진행 시간(초)이다 — 찬 때 + 규칙의 굴러가는 시간이며 멈춘 공은 PositiveInfinity다.</summary>
            public float ExpiresAt = float.PositiveInfinity;
            /// <summary>굴러가는 중(move)인지 나타낸다. 거짓이면 멈춤(idle)이다.</summary>
            public bool IsRolling;
            /// <summary>굴러가는 한 칸 방향이다.</summary>
            public Vector2Int Direction;
            /// <summary>굴러가는 속도(월드 단위/초)다.</summary>
            public float Speed;
            /// <summary>지금 차례에 한 칸 가는 중인지 나타낸다 — 거짓이면 이 차례는 꺾기이며 제자리다.</summary>
            public bool IsStepping;
            /// <summary>지금 차례를 시작한 라운드 진행 시간(초)이다.</summary>
            public float SlotStartedAt;
            /// <summary>차례 하나의 길이(초)다.</summary>
            public float SlotSeconds;
            /// <summary>찬 뒤 굴러간 칸 수다 — 한 칸 도착할 때마다 1씩 늘며 굴러가는 그림의 프레임을 정한다 (BallView.ShowRolling).</summary>
            public float CellsRolled;
            /// <summary>공이 지금 칸에 있는 동안 이미 기절시킨 이동 주체다 — 다음 칸에 도착하면 비운다.</summary>
            public readonly List<CreatureMovement> Hit = new();
        }

        /// <summary>켜진 공 규칙 — 켠 효과마다 하나이며 가장 나중 규칙을 쓴다.</summary>
        private readonly OverrideStack<BallRule> _ballRules = new(2);
        /// <summary>놓인 공 (멈춤 · 굴러감)이다.</summary>
        private readonly List<Ball> _balls = new();
        /// <summary>현재 라운드에 배치된 고정 반사용 박스의 칸이다.</summary>
        private readonly HashSet<Vector2Int> _ballReflectorCells = new();
        /// <summary>거둔 공이며 다음에 놓을 때 다시 쓴다.</summary>
        private readonly Stack<Ball> _ballPool = new();
        /// <summary>지정 위치마다의 생성 상태 — 쓰는 규칙의 지정 위치와 같은 차례이며 생성 주기가 시작될 때 다시 정한다.</summary>
        private readonly List<BallSpawnState> _ballSpawnStates = new();
        /// <summary>이번 갱신에 굴러가는 공이 도착한 칸이다 — 공을 모두 갱신한 뒤 그 칸의 버튼을 플레이어가 밟은 것처럼 누른다 (PressButtonsUnderBalls).</summary>
        private readonly List<Vector2Int> _ballArrivedCells = new();
        /// <summary>칸 트리거를 버튼 보유자 (GridButton)에만 뿌리는 거름이다 — 공이 도착한 칸에서는 버튼만 누르고 다른 칸 상호작용 (발판 · 유인 등)은 부르지 않는다. 한 번만 만든다.</summary>
        private static readonly System.Predicate<InteractionComponent> s_isButtonHolder = holder => holder.TryGetComponent(out GridButton _);
        /// <summary>생성 주기가 시작되었는지 — 라운드 시간이 규칙의 시작 시각에 닿거나, 그 시각이 지난 뒤 규칙이 켜지면 참이다.</summary>
        private bool _ballCycleStarted;
        /// <summary>지정 칸의 접시 — 생성 주기가 시작될 때 이번 라운드에 걸을 수 있는 지정 칸마다 (같은 칸은 하나) 띄우고, 그 칸에 멈춘 공이 있으면 공이 든 접시를 보인다 (RefreshIdleBallVisuals).</summary>
        private readonly Dictionary<Vector2Int, BallTrayView> _ballTrays = new();
        /// <summary>공 프리팹을 찾지 못했다는 에러를 이미 남겼는지 나타낸다 — 공을 모두 거둘 때 (ClearBalls) 지운다.</summary>
        private bool _ballItemErrorLogged;
        /// <summary>접시 프리팹을 찾지 못했다는 에러를 이미 남겼는지 나타낸다 — 공을 모두 거둘 때 (ClearBalls) 지운다.</summary>
        private bool _ballTrayErrorLogged;

        #region 규칙
        /// <summary>token이 끌 때까지 공 규칙을 켠다. 쓰는 규칙이 바뀌면 생성 주기를 다시 정한다 (OnBallRuleChanged).</summary>
        /// <param name="token">켜고 끄는 주체다 (같은 참조로 RemoveBallRule을 부른다).</param>
        /// <param name="startSeconds">라운드 시작 뒤 생성 주기를 시작하는 시각(초)이다.</param>
        /// <param name="positions">공이 생기는 지정 위치 목록 — 월드 좌표 (좌표가 든 칸에 놓는다)와 그 자리의 생성 주기다 (처음 공은 생성 주기가 시작된 때부터, 그 뒤 공은 그 자리의 공이 사라진 때부터 센다).</param>
        /// <param name="speedMultiplier">멈춘 공 칸에 도착한 플레이어가 방금 간 한 칸의 속도에 곱해 굴러가는 속도로 쓰는 배율이다.</param>
        /// <param name="playerStunSeconds">굴러가는 공과 같은 칸이 된 플레이어가 움직이지 못하는 시간(초)이다.</param>
        /// <param name="monsterStunSeconds">굴러가는 공과 같은 칸이 된 몬스터가 움직이지 못하는 시간(초)이다 — 그 뒤 공은 사라진다.</param>
        /// <param name="rollSeconds">찬 공이 굴러가기 시작한 때부터 사라질 때까지의 시간(초)이다.</param>
        public void PushBallRule(object token, float startSeconds, IReadOnlyList<BallSpawnPoint> positions,
            float speedMultiplier, float playerStunSeconds, float monsterStunSeconds, float rollSeconds)
        {
            object before = _ballRules.TopToken;
            _ballRules.Push(token, new BallRule(startSeconds, positions, speedMultiplier, playerStunSeconds, monsterStunSeconds, rollSeconds));
            if (!ReferenceEquals(before, _ballRules.TopToken))
                OnBallRuleChanged();
        }

        /// <summary>token이 켠 공 규칙을 끈다. 남은 규칙이 없으면 놓인 공을 모두 거둔다.</summary>
        /// <param name="token">PushBallRule에 넘긴 주체다.</param>
        public void RemoveBallRule(object token)
        {
            object before = _ballRules.TopToken;
            if (_ballRules.Remove(token) && !ReferenceEquals(before, _ballRules.TopToken))
                OnBallRuleChanged();
        }

        /// <summary>
        /// 쓰는 공 규칙이 바뀌었다 — 규칙이 없으면 공을 모두 거둔다. 규칙의 시작 시각 전이면 지난 규칙의 접시를 거두고 라운드 시간이 그 시각에 닿을 때 생성 주기를 시작하며,
        /// 시작 시각이 지났으면 지금 시작한다 (지정 위치마다 처음 공은 이미 지난 차례를 건너뛴 다음 차례에 놓는다).
        /// </summary>
        private void OnBallRuleChanged()
        {
            if (!_ballRules.TryPeek(out BallRule rule))
            {
                ClearBalls();
                return;
            }
            if (_now <= rule.StartSeconds)
            {
                _ballCycleStarted = false;
                ClearBallTrays();
                RefreshIdleBallVisuals();
            }
            else
                StartBallCycle(rule, _now - rule.StartSeconds);
        }

        /// <summary>
        /// 생성 주기를 지금 시작한다 — 지정 위치마다 처음 공을 놓을 시각을 정한다: 생성 주기가 시작된 때부터 skipBefore초 전에 온 차례는 건너뛴 첫 차례다 (막 시작하면 0이라 firstSeconds).
        /// 놓여 있던 공은 새 주기의 자리와 잇지 않는다 (사라져도 새 주기의 시각을 바꾸지 않는다). 같은 칸을 가리키는 지정 위치가 여럿이면 처음 것만 쓴다 (편집기 경고).
        /// 이번 라운드에 걸을 수 있는 지정 칸마다 접시를 새로 띄운다 (지난 접시는 거둔다). O(지정 수² + 건너뛴 차례 수 + 공 수)
        /// </summary>
        /// <param name="rule">지금 쓰는 공 규칙이다.</param>
        /// <param name="skipBefore">생성 주기가 시작된 때부터 이미 지난 시간(초)이다.</param>
        private void StartBallCycle(BallRule rule, float skipBefore)
        {
            _ballCycleStarted = true;
            RefreshBallReflectorCells();
            _ballSpawnStates.Clear();
            ClearBallTrays();
            for (int i = 0; i < _balls.Count; i++)
                _balls[i].Origin = -1;
            IReadOnlyList<BallSpawnPoint> positions = rule.Positions;
            for (int i = 0; positions != null && i < positions.Count; i++)
            {
                // period는 이 지정 위치의 생성 주기이며 로드 검사를 거쳐 비어 있지 않다.
                SecondsPeriod period = positions[i]?.Period;
                // firstAt은 이 자리의 처음 공을 놓을 라운드 진행 시간(초)이다.
                float firstAt = period != null ? rule.StartSeconds + period.SecondsOf(FirstTurnFrom(period, skipBefore, 0)) : float.PositiveInfinity;
                _ballSpawnStates.Add(new BallSpawnState { NextAt = firstAt, CountdownAt = float.NaN });
                if (positions[i] == null)
                    continue;
                if (!TryGetBallSpawnCell(positions, i, out Vector2Int cell))
                    LogPrinter.LogWarning($"[공] 지정 위치 ({positions[i].X}, {positions[i].Y})의 칸 {cell}을 앞 지정 위치가 이미 가리킴 — 처음 지정 위치만 씀");
                else if (_map.IsTerrainCellWalkable(cell))
                    AddBallTray(cell);
            }
            RefreshIdleBallVisuals();
        }

        /// <summary>현재 맵의 활성 반사용 박스를 공의 격자 좌표에 등록한다. 바닥은 필요 없다.</summary>
        private void RefreshBallReflectorCells()
        {
            _ballReflectorCells.Clear();
            Transform root = _map._view.RootTransform;
            if (root == null)
                return;

            foreach (BallReflector reflector in root.GetComponentsInChildren<BallReflector>())
            {
                if (reflector.isActiveAndEnabled)
                    _ballReflectorCells.Add(_map.WorldToCell(reflector.transform.position));
            }
        }

        /// <summary>cell에 빈 접시를 띄운다 — 프리팹을 찾지 못하면 띄우지 않는다 (멈춘 공은 공 그림으로 보인다).</summary>
        /// <param name="cell">접시를 띄울 지정 칸이다.</param>
        private void AddBallTray(Vector2Int cell)
        {
            BallTrayView tray = CreateBallVisual<BallTrayView>(BallTrayPrefabKey, cell, ref _ballTrayErrorLogged);
            if (tray == null)
                return;
            tray.SetFull(false);
            _ballTrays[cell] = tray;
        }

        /// <summary>index번째 지정 위치가 든 칸 — 같은 칸을 가리키는 앞 지정 위치가 있으면 거짓 (같은 칸은 처음 지정 위치만 쓴다). O(index)</summary>
        /// <param name="positions">지정 위치 목록이다.</param>
        /// <param name="index">볼 지정 위치의 차례다.</param>
        /// <param name="cell">그 지정 위치가 든 칸이다.</param>
        private bool TryGetBallSpawnCell(IReadOnlyList<BallSpawnPoint> positions, int index, out Vector2Int cell)
        {
            cell = _map.WorldToCell(new Vector3(positions[index].X, positions[index].Y, 0f));
            for (int j = 0; j < index; j++)
            {
                BallSpawnPoint before = positions[j];
                if (before != null && _map.WorldToCell(new Vector3(before.X, before.Y, 0f)) == cell)
                    return false;
            }
            return true;
        }
        #endregion

        /// <summary>
        /// 몬스터가 서 있는 칸의 굴러가는 공을 거둔 뒤 (MeetMonstersOnBalls), 생성 주기 시작 · 지정 위치마다의 공 놓기 · 남은 초 알림 · 굴러가는 공을 갱신하고,
        /// 이번 갱신에 굴러가는 공이 도착한 칸의 버튼을 누른다 (PressButtonsUnderBalls).
        /// </summary>
        /// <param name="elapsed">라운드 진행 시간(초)이다.</param>
        private void TickBalls(float elapsed)
        {
            MeetMonstersOnBalls();
            if (_ballRules.TryPeek(out BallRule rule))
            {
                if (!_ballCycleStarted && elapsed >= rule.StartSeconds)
                    StartBallCycle(rule, 0f);
                if (_ballCycleStarted)
                {
                    SpawnDueBalls(rule, elapsed);
                    UpdateBallCountdowns(rule, elapsed);
                }
            }

            // 거꾸로 돈다 — 사라진 공 자리에는 이미 갱신한 맨 뒤 공이 온다.
            for (int i = _balls.Count - 1; i >= 0; i--)
            {
                if (_balls[i].IsRolling)
                    RollBall(i, elapsed);
            }
            PressButtonsUnderBalls();
        }

        /// <summary>
        /// 지정 위치마다 그 자리의 공이 없고 다음 공 시각이 지났으면 칸이 비어 있을 때 공을 놓는다 (CanPlaceBallAt) — 비어 있지 않으면 빌 때까지 매 갱신 다시 보고 빌 때 바로 놓는다 (기다리는 동안 기록은 한 번).
        /// 같은 칸을 가리키는 뒤 지정 위치는 건너뛴다. O(지정 수² + 지정 수 × (캐릭터 수 + 공 수)) — 지정 수는 몇 곳이다
        /// </summary>
        /// <param name="rule">지금 쓰는 공 규칙이다.</param>
        /// <param name="elapsed">라운드 진행 시간(초)이다.</param>
        private void SpawnDueBalls(BallRule rule, float elapsed)
        {
            IReadOnlyList<BallSpawnPoint> positions = rule.Positions;
            for (int i = 0; positions != null && i < positions.Count && i < _ballSpawnStates.Count; i++)
            {
                BallSpawnPoint point = positions[i];
                if (point == null || point.Period == null || !TryGetBallSpawnCell(positions, i, out Vector2Int cell))
                    continue;
                BallSpawnState state = _ballSpawnStates[i];
                if (state.HasBall || elapsed < state.NextAt || _map.Area == null)
                    continue;
                if (CanPlaceBallAt(point, cell, !state.WaitLogged))
                {
                    state.HasBall = true;
                    PlaceBall(cell, i);
                }
                state.WaitLogged = !state.HasBall;
                _ballSpawnStates[i] = state;
            }
        }

        /// <summary>
        /// 지정 위치마다 다음 공까지 남은 초(올림)가 바뀌었으면 그 칸에 알린다 — 다음 공 시각이 정해질 때 (생성 주기 시작 · 그 자리의 공이 사라질 때)부터 1초마다 하나씩 줄어든다 (7초 간격이면 7, 6 … 1).
        /// 그 자리의 공이 있는 동안, 같은 칸을 가리키는 뒤 지정 위치, 그 라운드에 걸을 수 없는 칸, 다른 공이 있는 칸, 라운드가 끝나기 전에 생기지 못하는 공은 알리지 않는다.
        /// 시각이 지나 칸이 비기를 기다리는 동안도 알리지 않는다. O(지정 수² + 지정 수 × 공 수)
        /// </summary>
        /// <param name="rule">지금 쓰는 공 규칙이다.</param>
        /// <param name="elapsed">라운드 진행 시간(초)이다.</param>
        private void UpdateBallCountdowns(BallRule rule, float elapsed)
        {
            IReadOnlyList<BallSpawnPoint> positions = rule.Positions;
            for (int i = 0; positions != null && i < positions.Count && i < _ballSpawnStates.Count; i++)
            {
                BallSpawnPoint point = positions[i];
                if (point == null || point.Period == null || !TryGetBallSpawnCell(positions, i, out Vector2Int cell))
                    continue;
                BallSpawnState state = _ballSpawnStates[i];
                if (state.HasBall || float.IsInfinity(state.NextAt) || state.NextAt > _duration)
                    continue;
                int secondsLeft = Mathf.CeilToInt(state.NextAt - elapsed);
                if (secondsLeft < 1 || (state.CountdownAt == state.NextAt && secondsLeft == state.CountdownSeconds))
                    continue;
                state.CountdownAt = state.NextAt;
                state.CountdownSeconds = secondsLeft;
                _ballSpawnStates[i] = state;
                if (_map.IsTerrainCellWalkable(cell) && !IsBallCell(cell))
                    _map.NotifyBallCountdown(cell, secondsLeft);
            }
        }

        /// <summary>
        /// 지정 칸에 지금 공을 놓을 수 있는지 — 이번 라운드에 걸을 수 있고, 공 · 박스 · 캐릭터 · 털실 · 가속 아이템 · 붓 · 예고 중인 유성 범위가 없어야 한다 (IsFreeItemCell).
        /// log가 참이면 놓지 못하는 까닭을 남긴다 — 벽 · 영역 밖이면 편집기 경고, 부서진 발판 칸이면 기록, 비어 있지 않으면 기록. O(캐릭터 수 + 공 수)
        /// </summary>
        /// <param name="point">공을 놓을 지정 위치다.</param>
        /// <param name="cell">지정 위치가 든 칸이다.</param>
        /// <param name="log">놓지 못하는 까닭을 남길지 나타낸다 — 칸이 비기를 기다리기 시작할 때만 참이다.</param>
        private bool CanPlaceBallAt(BallSpawnPoint point, Vector2Int cell, bool log)
        {
            if (!_map.IsTerrainCellWalkable(cell))
            {
                if (log && _map._blockedCells.Contains(cell))
                    LogPrinter.Log($"[공] 지정 칸 {cell}의 발판이 부서짐 — 이번 라운드에는 놓지 않음");
                else if (log)
                    LogPrinter.LogWarning($"[공] 지정 위치 ({point.X}, {point.Y})의 칸 {cell}이 이번 라운드에 걸을 수 있는 칸이 아님 — 그 자리는 건너뜀");
                return false;
            }
            if (IsFreeItemCell(cell))
                return true;
            if (log)
                LogPrinter.Log($"[공] 지정 칸 {cell}이 비어 있지 않음 (공 · 박스 · 캐릭터 · 털실 · 가속 아이템 · 붓 · 유성 예고) — 비면 바로 놓음");
            return false;
        }

        /// <summary>cell 가운데에 멈춘 공을 하나 놓는다 — 거둔 공이 있으면 다시 쓴다.</summary>
        /// <param name="cell">공을 놓을 칸이다.</param>
        /// <param name="origin">공을 놓은 지정 위치의 차례(0부터)다.</param>
        private void PlaceBall(Vector2Int cell, int origin)
        {
            Ball ball = _ballPool.Count > 0 ? _ballPool.Pop() : new Ball();
            ball.Cell = cell;
            ball.Origin = origin;
            ball.IsRolling = false;
            ball.IsStepping = false;
            ball.Direction = Vector2Int.zero;
            ball.Speed = 0f;
            ball.ExpiresAt = float.PositiveInfinity;
            ball.CellsRolled = 0f;
            ball.Hit.Clear();
            ball.View = CreateBallVisual<BallView>(BallItemPrefabKey, cell, ref _ballItemErrorLogged);
            _balls.Add(ball);
            RefreshIdleBallVisuals();
            UISound.Play(Sfx.BallSpawn); // 여러 개가 한꺼번에 생겨도 한 번만 난다 (UISound 같은 소리 0.03초)
            LogPrinter.Log($"[공] 생김 {ball.Cell}");
        }

        /// <summary>공이 있는 칸인지 — 어느 공이든 그 칸에 있으면 참 (IsOnCell). O(공 수)</summary>
        /// <param name="cell">볼 칸이다.</param>
        private bool IsBallCell(Vector2Int cell)
        {
            for (int i = 0; i < _balls.Count; i++)
            {
                if (IsOnCell(_balls[i], cell))
                    return true;
            }
            return false;
        }

        /// <summary>공이 cell에 있는지 — 멈춘 공의 칸, 굴러가는 공이 지금 있는 칸과 한 칸 가는 중이면 들어갈 칸. O(1)</summary>
        /// <param name="ball">볼 공이다.</param>
        /// <param name="cell">볼 칸이다.</param>
        private static bool IsOnCell(Ball ball, Vector2Int cell) =>
            ball.Cell == cell || (ball.IsRolling && ball.IsStepping && ball.Cell + ball.Direction == cell);

        /// <summary>
        /// 플레이어 · 몬스터가 한 칸을 걸어 도착했다. 몬스터면 그 칸의 굴러가는 공이 몬스터를 기절시키고 사라지며, 멈춘 공은 그대로다 (MeetMonster).
        /// 플레이어면 그 칸의 멈춘 공을 그 이동 방향으로 찬다 (속도는 방금 간 한 칸의 속도 × 규칙의 배율, 규칙의 굴러가는 시간 뒤 사라진다 — 그 칸에 몬스터가 서 있으면 그 몬스터가 맞고 공은 사라진다).
        /// 그 칸에서 떠나온 칸 쪽으로 굴러가는 중인 공이면 서로 마주 보고 지나친 것이라 기절하고, 제자리에서 꺾는 중인 공 칸이면 아무 일도 없다.
        /// 공이 칸에 들어갈 때의 닿음은 ArriveBall이 본다. O(공 수)
        /// </summary>
        /// <param name="mover">방금 도착한 이동 주체다.</param>
        /// <param name="isPlayer">mover가 지금 조종하는 플레이어인지 나타낸다.</param>
        /// <param name="fromCell">떠나온 칸이다.</param>
        /// <param name="stepSpeed">방금 간 한 칸의 속도(월드 단위/초)다.</param>
        private void TouchBalls(CreatureMovement mover, bool isPlayer, Vector2Int fromCell, float stepSpeed)
        {
            if (_balls.Count == 0)
                return;
            Vector2Int cell = mover.CurrentCell;
            if (!isPlayer)
            {
                if (mover.Monster != null)
                    MeetMonster(cell, mover);
                return;
            }
            Vector2Int direction = cell - fromCell;
            for (int i = _balls.Count - 1; i >= 0; i--)
            {
                Ball ball = _balls[i];
                if (ball.Cell != cell)
                    continue;
                if (ball.IsRolling)
                {
                    if (ball.IsStepping && ball.Direction == -direction)
                        HitByBall(ball, mover, isPlayer);
                }
                else if (Mathf.Abs(direction.x) + Mathf.Abs(direction.y) == 1 && stepSpeed > 0f &&
                    _ballRules.TryPeek(out BallRule rule))
                {
                    KickBall(i, mover, direction, stepSpeed * rule.SpeedMultiplier, rule.RollSeconds);
                }
            }
        }

        /// <summary>몬스터가 cell에 있다 — 그 칸의 굴러가는 공은 몬스터를 기절시키고 사라진다. 멈춘 공은 차지도 거두지도 않는다 (공은 굴러갈 때만 몬스터에 닿는다). O(공 수)</summary>
        /// <param name="cell">몬스터가 도착했거나 서 있는 칸이다.</param>
        /// <param name="monster">그 칸의 몬스터의 이동 주체다.</param>
        private void MeetMonster(Vector2Int cell, CreatureMovement monster)
        {
            // 거꾸로 돈다 — 사라진 공 자리에는 이미 본 맨 뒤 공이 온다.
            for (int i = _balls.Count - 1; i >= 0; i--)
            {
                Ball ball = _balls[i];
                if (ball.Cell != cell || !ball.IsRolling)
                    continue;
                HitByBall(ball, monster, false);
                LogPrinter.Log($"[공] 사라짐 {ball.Cell} — 몬스터와 같은 칸");
                DespawnBall(i, _now);
            }
        }

        /// <summary>
        /// 걸어서 도착하지 않고 굴러가는 공 칸에 놓인 몬스터 (스폰 · 분열 · 옮겨 놓기)도 같은 칸이 된 것으로 본다 — 몬스터가 서 있는 칸마다 MeetMonster를 부른다.
        /// 걸어서 도착한 몬스터는 도착할 때 이미 봤으므로 보통은 아무 일도 없고, 멈춘 공은 그대로 둔다. O(캐릭터 수 × 공 수)
        /// </summary>
        private void MeetMonstersOnBalls()
        {
            if (_balls.Count == 0)
                return;
            foreach (CreatureMovement mover in _map._occupants.Values)
            {
                if (mover != null && mover.CanOccupyCell && mover.Monster != null)
                    MeetMonster(mover.CurrentCell, mover);
            }
        }

        /// <summary>
        /// 멈춘 공을 찬다 — 굴러감으로 바꾸고 첫 차례를 지금 시작하며, 지금부터 rollSeconds 뒤를 사라질 시각으로 정한다. 공이 떠난 접시는 빈 접시가 되고 공은 굴러가는 그림이 된다.
        /// 공 칸에 몬스터가 서 있으면 (멈춘 공 위에 있던 몬스터) 굴러가기 시작한 공과 같은 칸이 되므로 그 몬스터가 맞고 공은 사라진다 (HitMonstersOnBall).
        /// </summary>
        /// <param name="index">찰 공의 목록 위치다.</param>
        /// <param name="kicker">공 칸에 도착한 플레이어의 이동 주체다.</param>
        /// <param name="direction">kicker가 방금 간 한 칸 방향이며 굴러가는 방향이다.</param>
        /// <param name="speed">굴러가는 속도(월드 단위/초)이며 0보다 크다.</param>
        /// <param name="rollSeconds">굴러가기 시작한 때부터 사라질 때까지의 시간(초)이며 0보다 크다.</param>
        private void KickBall(int index, CreatureMovement kicker, Vector2Int direction, float speed, float rollSeconds)
        {
            Ball ball = _balls[index];
            ball.IsRolling = true;
            ball.Direction = direction;
            ball.Speed = speed;
            ball.ExpiresAt = _now + rollSeconds;
            ball.Hit.Clear();
            UISound.Play(Sfx.BallKick);
            LogPrinter.Log($"[공] {kicker.name}가 참 {ball.Cell} → {direction} | {speed:0.##}칸/초");
            RefreshIdleBallVisuals();
            if (HitMonstersOnBall(index, kicker))
                return;
            BeginBallSlot(ball, _now);
            PlaceBallView(ball, _now);
        }

        /// <summary>
        /// 방금 찬 공 칸에 서 있는 (떠나는 중 포함) 몬스터를 기절시키고 공을 거둔다 — 거뒀으면 참. 그 칸으로 오는 중인 몬스터는 도착할 때 MeetMonster가 본다. O(캐릭터 수)
        /// </summary>
        /// <param name="index">방금 찬 공의 목록 위치다.</param>
        /// <param name="kicker">공을 찬 플레이어의 이동 주체이며 맞지 않는다.</param>
        private bool HitMonstersOnBall(int index, CreatureMovement kicker)
        {
            Ball ball = _balls[index];
            foreach (CreatureMovement mover in _map._occupants.Values)
            {
                if (mover != null && mover != kicker && mover.CanOccupyCell && mover.Monster != null && mover.CurrentCell == ball.Cell)
                    _hitMovers.Add(mover);
            }
            if (_hitMovers.Count == 0)
                return false;
            foreach (CreatureMovement mover in _hitMovers)
                HitByBall(ball, mover, false);
            _hitMovers.Clear();
            LogPrinter.Log($"[공] 사라짐 {ball.Cell} — 몬스터와 같은 칸");
            DespawnBall(index, _now);
            return true;
        }

        /// <summary>
        /// 굴러가는 공을 elapsed까지 진행한다 — 끝난 차례마다 (한 칸 갔으면 도착 처리 후) 다음 차례를 그 끝 시각에 시작하고, 표시를 지금 위치로 옮긴다.
        /// 사라질 시각 (찬 때 + 굴러가는 시간)이 지났으면 그 시각까지만 진행하고 그 시각에 사라진다. 도착한 칸에서 몬스터와 같은 칸이 되면 그 도착 시각에 사라진다.
        /// O(이번 갱신에 끝난 차례 수 × 캐릭터 수)
        /// </summary>
        /// <param name="index">진행할 공의 목록 위치다.</param>
        /// <param name="elapsed">라운드 진행 시간(초)이다.</param>
        private void RollBall(int index, float elapsed)
        {
            Ball ball = _balls[index];
            // until은 이번 갱신에 차례를 진행할 끝 시각이며 사라질 시각을 넘지 않는다.
            float until = Mathf.Min(elapsed, ball.ExpiresAt);
            int slots = 0;
            while (until >= ball.SlotStartedAt + ball.SlotSeconds)
            {
                // endAt은 끝난 차례의 끝 시각이다.
                float endAt = ball.SlotStartedAt + ball.SlotSeconds;
                if (ball.IsStepping && !ArriveBall(ball))
                {
                    DespawnBall(index, endAt); // 몬스터와 같은 칸이 되어 사라진다
                    return;
                }
                // 차례가 너무 많이 밀렸으면 (디버그 시간 건너뛰기) 나머지는 버리고 until부터 센다.
                BeginBallSlot(ball, ++slots < MaxBallSlotsPerTick ? endAt : until);
            }
            if (elapsed >= ball.ExpiresAt)
            {
                LogPrinter.Log($"[공] 사라짐 {ball.Cell} — 굴러가는 시간이 끝남");
                DespawnBall(index, ball.ExpiresAt);
                return;
            }
            PlaceBallView(ball, elapsed);
        }

        /// <summary>
        /// 굴러가는 공의 다음 차례를 at에 시작한다 — 앞 칸에 일반 박스 (도착 예정 칸 포함)나 고정 반사용 박스가 있으면 제자리에서 오른쪽으로 꺾는다.
        /// 반사할 박스가 없으면 벽 · 맵 끝 · 영역 밖 · 없앤 칸을 그대로 지나간다 (맵 밖으로도 간다). 캐릭터도 막지 않는다.
        /// </summary>
        /// <param name="ball">굴러가는 공이다.</param>
        /// <param name="at">차례를 시작하는 라운드 진행 시간(초)이다.</param>
        private void BeginBallSlot(Ball ball, float at)
        {
            Vector2Int next = ball.Cell + ball.Direction;
            bool reflects = _ballReflectorCells.Contains(next) || _map.GetPatternBlock(next) == EPatternCellBlock.Box;
            ball.IsStepping = !reflects;
            if (!ball.IsStepping)
                ball.Direction = TilePatrolRule.TurnRight(ball.Direction);
            ball.SlotStartedAt = at;
            ball.SlotSeconds = Mathf.Max(MinBallSlotSeconds, _map.Grid.CellSize / ball.Speed);
        }

        /// <summary>
        /// 굴러가는 공이 다음 칸에 도착했다 — 그 칸을 버튼을 누를 칸으로 적어 두고 (PressButtonsUnderBalls가 이번 갱신 끝에 누른다),
        /// 털실 칸이면 플레이어가 밟은 것처럼 털실을 거두고 점령 범위를 플레이어 땅으로 만든다 (CaptureYarn — 점령이 열려 있을 때).
        /// 그 칸에 서 있거나 (떠나는 중 포함) 그 칸으로 오는 중인 플레이어 · 몬스터를 기절시킨다.
        /// 플레이어는 공 뒤에서 같은 방향으로 따라 들어오는 중이면 빼므로, 찬 플레이어가 계속 걸어도 자기 공에 맞지 않는다 (몬스터는 따라 들어오는 중이어도 닿는다).
        /// 몬스터와 같은 칸이 되었으면 거짓을 돌려준다 — 부르는 쪽이 공을 거둔다.
        /// 굴러간 칸 수를 하나 늘린다 (굴러가는 그림의 프레임). O(캐릭터 수)
        /// </summary>
        /// <param name="ball">도착한 굴러가는 공이다.</param>
        private bool ArriveBall(Ball ball)
        {
            ball.Cell += ball.Direction;
            ball.IsStepping = false;
            ball.Hit.Clear();
            ball.CellsRolled += 1f;
            _ballArrivedCells.Add(ball.Cell);
            if (_hasYarn && ball.Cell == _yarnDistances.Goal && _map.IsTerritoryOpen)
            {
                LogPrinter.Log($"[털실] 공이 닿음 {ball.Cell} — 플레이어 땅");
                CaptureYarn(TileOwner.Player);
            }

            CreatureMovement player = Managers.Object.PossessedTarget?.Movement;
            foreach (CreatureMovement mover in _map._occupants.Values)
            {
                if (mover == null || !mover.CanOccupyCell)
                    continue;
                // isMonster는 조종 중인 플레이어가 아닌 몬스터인지다 — 플레이어도 몬스터도 아니면 닿지 않는다.
                bool isMonster = mover != player && mover.Monster != null;
                if (mover != player && !isMonster)
                    continue;
                if (mover.CurrentCell == ball.Cell || (mover.IsMoving && !mover.IsReturning && mover.TargetCell == ball.Cell &&
                    (isMonster || mover.TargetCell - mover.CurrentCell != ball.Direction)))
                    _hitMovers.Add(mover);
            }
            // metMonster는 이번 칸에서 몬스터와 같은 칸이 되었는지다.
            bool metMonster = false;
            foreach (CreatureMovement mover in _hitMovers)
            {
                HitByBall(ball, mover, mover == player);
                metMonster |= mover != player;
            }
            _hitMovers.Clear();
            if (metMonster)
                LogPrinter.Log($"[공] 사라짐 {ball.Cell} — 몬스터와 같은 칸");
            return !metMonster;
        }

        /// <summary>
        /// 이번 갱신에 굴러가는 공이 도착한 칸의 버튼을 지금 조종하는 플레이어가 그 칸에 들어간 것처럼 누른다 — 그 칸의 버튼 보유자 (GridButton)에만 TileEnter를 뿌려
        /// 버튼의 조건 · 효과 (눌림 상태 · 플레이어 종류 · 스테이지 라운드 → 누르기 · 유인 켜기)가 그대로 돈다. 다른 칸 상호작용 (발판 · 유인 등)은 부르지 않는다.
        /// 공을 모두 갱신한 뒤에 누르므로 효과가 공 목록을 바꿔도 갱신 중인 목록이 어긋나지 않는다. 조종하는 플레이어가 없으면 누르지 않는다. O(도착 수) — 버튼이 없는 칸은 사전 조회 한 번
        /// </summary>
        private void PressButtonsUnderBalls()
        {
            if (_ballArrivedCells.Count == 0)
                return;
            // player는 버튼을 밟은 것으로 넘길 조종 중인 플레이어다.
            CreatureBase player = Managers.Object.PossessedTarget;
            InteractionManager interaction = Managers.Interaction;
            for (int i = 0; player != null && interaction != null && _active && i < _ballArrivedCells.Count; i++)
                interaction.RaiseCellTrigger(Define.ETriggerType.TileEnter, _ballArrivedCells[i], player, s_isButtonHolder);
            _ballArrivedCells.Clear();
        }

        /// <summary>굴러가는 공이 플레이어 · 몬스터를 기절시킨다 — 공이 지금 칸에 있는 동안 같은 주체는 한 번만. 기절 시간은 지금 규칙의 플레이어 · 몬스터 값이다.</summary>
        /// <param name="ball">닿은 굴러가는 공이다.</param>
        /// <param name="mover">공과 같은 칸이 된 이동 주체다.</param>
        /// <param name="isPlayer">mover가 지금 조종하는 플레이어인지 나타낸다.</param>
        private void HitByBall(Ball ball, CreatureMovement mover, bool isPlayer)
        {
            if (ball.Hit.Contains(mover))
                return;
            ball.Hit.Add(mover);
            if (!_ballRules.TryPeek(out BallRule rule))
                return;
            float seconds = isPlayer ? rule.PlayerStunSeconds : rule.MonsterStunSeconds;
            // creature는 기절시킬 조종 캐릭터 · 몬스터이며 이동과 같은 오브젝트에 있다.
            if (seconds > 0f && mover.TryGetComponent(out CreatureBase creature))
            {
                _stuns.Stun(creature, seconds, _now);
                LogPrinter.Log($"[공] {mover.name} 맞음 {ball.Cell} | {seconds:0.##}초 기절");
            }
        }

        /// <summary>굴러가는 공 그림을 지금 위치로 옮기고 굴러가는 방향의 프레임을 보인다 — 한 칸 가는 중이면 두 칸 가운데 사이를 차례 진행만큼, 꺾는 차례면 제자리다.</summary>
        /// <param name="ball">옮길 굴러가는 공이다.</param>
        /// <param name="elapsed">라운드 진행 시간(초)이다.</param>
        private void PlaceBallView(Ball ball, float elapsed)
        {
            if (ball.View == null)
                return;
            Vector2 position = _map.CellCenterToWorld(ball.Cell);
            // progress는 지금 한 칸에서 간 비율이며 꺾는 차례면 0이다.
            float progress = 0f;
            if (ball.IsStepping)
            {
                progress = Mathf.Clamp01((elapsed - ball.SlotStartedAt) / ball.SlotSeconds);
                position += (_map.CellCenterToWorld(ball.Cell + ball.Direction) - position) * progress;
            }
            ball.View.transform.position = position;
            ball.View.ShowRolling(ball.Direction, ball.CellsRolled + progress);
        }

        /// <summary>
        /// 멈춘 공 그림과 접시를 맞춘다 — 접시 칸에 멈춘 공이 있으면 공이 든 접시를 보이고 그 공 그림은 숨기며 (접시가 공을 그린다), 없으면 빈 접시다.
        /// 접시가 없는 칸의 멈춘 공은 멈춘 공 그림을 보인다. 공을 놓거나 차거나 거둘 때, 접시가 바뀔 때 부른다. O(접시 수 + 공 수)
        /// </summary>
        private void RefreshIdleBallVisuals()
        {
            foreach (BallTrayView tray in _ballTrays.Values)
            {
                if (tray != null)
                    tray.SetFull(false);
            }
            for (int i = 0; i < _balls.Count; i++)
            {
                Ball ball = _balls[i];
                if (ball.IsRolling)
                    continue;
                // onTray는 이 멈춘 공이 접시 칸에 있는지다.
                bool onTray = _ballTrays.TryGetValue(ball.Cell, out BallTrayView tray) && tray != null;
                if (onTray)
                    tray.SetFull(true);
                if (ball.View != null)
                    ball.View.ShowIdle(!onTray);
            }
        }

        /// <summary>
        /// 공 · 접시 프리팹을 칸 가운데에 띄우고 그 T 컴포넌트를 돌려준다 (패턴 표시 루트 아래).
        /// 프리팹이나 컴포넌트를 찾지 못하면 null이고, 에러는 공을 모두 거둘 때까지 프리팹마다 한 번만 남긴다 — 공은 표시 없이 그대로 동작한다.
        /// </summary>
        /// <param name="prefabKey">띄울 프리팹의 Addressable 주소다.</param>
        /// <param name="cell">띄울 칸이다.</param>
        /// <param name="errorLogged">이 프리팹을 찾지 못했다는 에러를 이미 남겼는지이며 남기면 참이 된다.</param>
        private T CreateBallVisual<T>(string prefabKey, Vector2Int cell, ref bool errorLogged) where T : Component
        {
            if (_map.PatternVisualRoot == null)
                return null;
            GameObject instance = Managers.Resource.Instantiate(prefabKey, _map.PatternVisualRoot);
            if (instance != null && instance.TryGetComponent(out T visual))
            {
                instance.transform.position = _map.CellCenterToWorld(cell);
                instance.transform.localScale = Vector3.one * _map.Grid.CellSize;
                return visual;
            }
            DestroyBallVisual(instance);
            if (!errorLogged)
                LogPrinter.LogError($"[공] 프리팹 '{prefabKey}' 또는 그 {typeof(T).Name} 컴포넌트를 찾지 못함 — Addressable 주소 · PreLoad label 확인. 공은 표시 없이 동작한다");
            errorLogged = true;
            return null;
        }

        /// <summary>공 · 접시 그림 하나를 없앤다.</summary>
        /// <param name="instance">없앨 그림의 오브젝트이며 null이면 아무것도 하지 않는다.</param>
        private static void DestroyBallVisual(GameObject instance)
        {
            if (instance == null)
                return;
            instance.SetActive(false);
            if (Application.isPlaying)
                Object.Destroy(instance);
            else
                Object.DestroyImmediate(instance);
        }

        /// <summary>접시를 모두 거둔다 — 생성 주기를 다시 시작할 때 · 공을 모두 거둘 때.</summary>
        private void ClearBallTrays()
        {
            foreach (BallTrayView tray in _ballTrays.Values)
            {
                if (tray != null)
                    DestroyBallVisual(tray.gameObject);
            }
            _ballTrays.Clear();
        }

        /// <summary>공 하나를 거둔다 — 그림을 없애고 맨 뒤 공을 그 자리로 옮긴 뒤 풀에 둔다. 멈춘 공이었으면 그 칸의 접시를 빈 접시로 맞춘다. O(1) — 멈춘 공이면 O(접시 수 + 공 수)</summary>
        /// <param name="index">거둘 공의 목록 위치다.</param>
        private void RemoveBall(int index)
        {
            Ball ball = _balls[index];
            // wasIdle은 거둘 공이 멈춘 공이었는지다 — 그 칸의 접시를 다시 맞춘다.
            bool wasIdle = !ball.IsRolling;
            if (ball.View != null)
                DestroyBallVisual(ball.View.gameObject);
            ball.View = null;
            ball.Hit.Clear();
            int last = _balls.Count - 1;
            _balls[index] = _balls[last];
            _balls.RemoveAt(last);
            _ballPool.Push(ball);
            if (wasIdle)
                RefreshIdleBallVisuals();
        }

        /// <summary>칸이 이번 라운드의 타일 데이터에서 빠졌다 — 그 칸에 있는 공 (IsOnCell — 굴러가며 그 칸을 나가거나 들어가는 중인 공 포함)과 그 칸의 접시를 거둔다. O(공 수)</summary>
        /// <param name="cell">빠진 칸이다.</param>
        private void RemoveBallsAt(Vector2Int cell)
        {
            if (_ballTrays.Remove(cell, out BallTrayView tray) && tray != null)
            {
                DestroyBallVisual(tray.gameObject);
                LogPrinter.Log($"[공] 접시 사라짐 {cell} — 발판이 부서짐");
            }
            // 거꾸로 돈다 — 사라진 공 자리에는 이미 본 맨 뒤 공이 온다.
            for (int i = _balls.Count - 1; i >= 0; i--)
            {
                Ball ball = _balls[i];
                if (!IsOnCell(ball, cell))
                    continue;
                LogPrinter.Log($"[공] 사라짐 {ball.Cell} — 발판 {cell}이 부서짐");
                DespawnBall(i, _now);
            }
        }

        /// <summary>
        /// 공 하나가 사라진다 — 거두고 (RemoveBall), 지정 위치가 놓은 공이면 그 자리의 다음 공 시각을 사라진 때부터 그 자리의 간격 (everySeconds) 뒤로 정한다. O(1)
        /// </summary>
        /// <param name="index">사라질 공의 목록 위치다.</param>
        /// <param name="at">공이 사라진 라운드 진행 시간(초)이다.</param>
        private void DespawnBall(int index, float at)
        {
            // origin은 사라지는 공을 놓은 지정 위치의 차례다.
            int origin = _balls[index].Origin;
            RemoveBall(index);
            if (!_ballCycleStarted || origin < 0 || origin >= _ballSpawnStates.Count || !_ballRules.TryPeek(out BallRule rule))
                return;
            // period는 그 지정 위치의 생성 주기이며 로드 검사를 거쳐 비어 있지 않다.
            SecondsPeriod period = rule.Positions != null && origin < rule.Positions.Count ? rule.Positions[origin]?.Period : null;
            BallSpawnState state = _ballSpawnStates[origin];
            state.HasBall = false;
            state.NextAt = period != null ? at + period.EverySeconds : float.PositiveInfinity;
            _ballSpawnStates[origin] = state;
        }

        /// <summary>놓인 공과 접시를 모두 거둔다 — 라운드 끝 · 전환 · 맵 정리, 공 규칙이 모두 꺼질 때 (다음 공 시각은 생성 주기를 다시 시작할 때 정한다). O(공 수 × (접시 수 + 공 수))</summary>
        private void ClearBalls()
        {
            _ballReflectorCells.Clear();
            ClearBallTrays();
            for (int i = _balls.Count - 1; i >= 0; i--)
                RemoveBall(i);
            _ballItemErrorLogged = false;
            _ballTrayErrorLogged = false;
        }
    }
}
