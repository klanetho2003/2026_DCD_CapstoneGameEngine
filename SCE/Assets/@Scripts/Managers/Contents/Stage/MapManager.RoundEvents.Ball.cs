using System.Collections.Generic;
using UnityEngine;

public partial class MapManager
{
    /// <summary>
    /// 공 기믹의 다음 공까지 남은 초(올림)가 바뀌었다 — 지정 위치마다 차례가 시작될 때 한 번, 그 뒤 1초마다 그 칸에 알린다. 인자 = 지정 칸, 남은 초 (1 이상).
    /// UI(MapFeedbackPresenter)가 듣고 그 칸에 띄운다. 생성 주기가 시작된 뒤 라운드가 끝나기 전에 생길 공만 알린다.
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

            public BallRule(float startSeconds, IReadOnlyList<BallSpawnPoint> positions, float speedMultiplier,
                float playerStunSeconds, float monsterStunSeconds)
            {
                StartSeconds = startSeconds;
                Positions = positions;
                SpeedMultiplier = speedMultiplier;
                PlayerStunSeconds = playerStunSeconds;
                MonsterStunSeconds = monsterStunSeconds;
            }
        }

        /// <summary>지정 위치 하나의 생성 차례 — 다음 공 차례와 남은 초를 마지막으로 알린 차례 · 초다.</summary>
        private struct BallSpawnTurn
        {
            /// <summary>다음 공 차례(0부터)다.</summary>
            public int Turn;
            /// <summary>남은 초를 마지막으로 알린 공 차례이며 아직 알리지 않았으면 -1이다.</summary>
            public int CountdownTurn;
            /// <summary>마지막으로 알린 남은 초다.</summary>
            public int CountdownSeconds;
        }

        /// <summary>
        /// 놓인 공 하나 — 멈춤(idle)이면 Cell에 머물고, 굴러감(move)이면 차례마다 Direction으로 한 칸 가거나 (앞 칸이 박스면) 제자리에서 오른쪽으로 꺾는다.
        /// 차례 하나의 길이는 칸 한 변 ÷ 속도다. 굴러가는 중에 몬스터와 같은 칸이 되면 몬스터를 기절시키고 사라진다 — 멈춘 공은 몬스터와 같은 칸이어도 그대로다. 거둔 공은 풀에 두고 다시 쓴다.
        /// </summary>
        private sealed class Ball
        {
            public SpriteRenderer Marker;
            /// <summary>공이 있는 칸이다 — 굴러가는 중이면 마지막으로 도착한 칸이며, 다음 칸에 도착할 때까지 이 칸이다.</summary>
            public Vector2Int Cell;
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
            /// <summary>표시를 돌린 4분의 1바퀴 수다 — 한 칸 굴러갈 때마다 하나씩 돈다.</summary>
            public int QuarterTurns;
            /// <summary>공이 지금 칸에 있는 동안 이미 기절시킨 이동 주체다 — 다음 칸에 도착하면 비운다.</summary>
            public readonly List<CreatureMovement> Hit = new();
        }

        /// <summary>켜진 공 규칙 — 켠 효과마다 하나이며 가장 나중 규칙을 쓴다.</summary>
        private readonly OverrideStack<BallRule> _ballRules = new(2);
        /// <summary>놓인 공 (멈춤 · 굴러감)이다.</summary>
        private readonly List<Ball> _balls = new();
        /// <summary>거둔 공이며 다음에 놓을 때 다시 쓴다.</summary>
        private readonly Stack<Ball> _ballPool = new();
        /// <summary>지정 위치마다의 생성 차례 — 쓰는 규칙의 지정 위치와 같은 차례이며 생성 주기가 시작될 때 다시 센다.</summary>
        private readonly List<BallSpawnTurn> _ballSpawnTurns = new();
        /// <summary>생성 주기가 시작되었는지 — 라운드 시간이 규칙의 시작 시각에 닿거나, 그 시각이 지난 뒤 규칙이 켜지면 참이다.</summary>
        private bool _ballCycleStarted;

        #region 규칙
        /// <summary>token이 끌 때까지 공 규칙을 켠다. 쓰는 규칙이 바뀌면 생성 주기를 다시 정한다 (OnBallRuleChanged).</summary>
        /// <param name="token">켜고 끄는 주체다 (같은 참조로 RemoveBallRule을 부른다).</param>
        /// <param name="startSeconds">라운드 시작 뒤 생성 주기를 시작하는 시각(초)이다.</param>
        /// <param name="positions">공이 생기는 지정 위치 목록 — 월드 좌표 (좌표가 든 칸에 놓는다)와 그 자리의 생성 주기이며 주기는 생성 주기가 시작된 때부터 센다.</param>
        /// <param name="speedMultiplier">멈춘 공 칸에 도착한 플레이어가 방금 간 한 칸의 속도에 곱해 굴러가는 속도로 쓰는 배율이다.</param>
        /// <param name="playerStunSeconds">굴러가는 공과 같은 칸이 된 플레이어가 움직이지 못하는 시간(초)이다.</param>
        /// <param name="monsterStunSeconds">굴러가는 공과 같은 칸이 된 몬스터가 움직이지 못하는 시간(초)이다 — 그 뒤 공은 사라진다.</param>
        public void PushBallRule(object token, float startSeconds, IReadOnlyList<BallSpawnPoint> positions,
            float speedMultiplier, float playerStunSeconds, float monsterStunSeconds)
        {
            object before = _ballRules.TopToken;
            _ballRules.Push(token, new BallRule(startSeconds, positions, speedMultiplier, playerStunSeconds, monsterStunSeconds));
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
        /// 쓰는 공 규칙이 바뀌었다 — 규칙이 없으면 공을 모두 거둔다. 규칙의 시작 시각 전이면 라운드 시간이 그 시각에 닿을 때 지정 위치마다 차례 0부터 세고,
        /// 시작 시각이 지났으면 지금 생성 주기를 시작한다 (지정 위치마다 이미 지난 차례는 건너뛴다).
        /// </summary>
        private void OnBallRuleChanged()
        {
            if (!_ballRules.TryPeek(out BallRule rule))
            {
                ClearBalls();
                return;
            }
            if (_now <= rule.StartSeconds)
                _ballCycleStarted = false;
            else
                StartBallCycle(rule, _now - rule.StartSeconds);
        }

        /// <summary>
        /// 생성 주기를 지금 시작한다 — 지정 위치마다 생성 주기가 시작된 때부터 skipBefore초 전에 온 차례는 건너뛰고 센다 (막 시작하면 0이라 차례 0부터).
        /// 같은 칸을 가리키는 지정 위치가 여럿이면 처음 것만 쓴다 (편집기 경고). O(지정 수² + 건너뛴 차례 수)
        /// </summary>
        /// <param name="rule">지금 쓰는 공 규칙이다.</param>
        /// <param name="skipBefore">생성 주기가 시작된 때부터 이미 지난 시간(초)이다.</param>
        private void StartBallCycle(BallRule rule, float skipBefore)
        {
            _ballCycleStarted = true;
            _ballSpawnTurns.Clear();
            IReadOnlyList<BallSpawnPoint> positions = rule.Positions;
            for (int i = 0; positions != null && i < positions.Count; i++)
            {
                // period는 이 지정 위치의 생성 주기이며 로드 검사를 거쳐 비어 있지 않다.
                SecondsPeriod period = positions[i]?.Period;
                _ballSpawnTurns.Add(new BallSpawnTurn { Turn = period != null ? FirstTurnFrom(period, skipBefore, 0) : 0, CountdownTurn = -1 });
                if (positions[i] != null && !TryGetBallSpawnCell(positions, i, out Vector2Int cell))
                    LogPrinter.LogWarning($"[공] 지정 위치 ({positions[i].X}, {positions[i].Y})의 칸 {cell}을 앞 지정 위치가 이미 가리킴 — 처음 지정 위치만 씀");
            }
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
        /// 몬스터가 서 있는 칸의 굴러가는 공을 거둔 뒤 (MeetMonstersOnBalls), 생성 주기 시작 · 지정 위치마다의 공 차례 · 남은 초 알림 · 굴러가는 공을 갱신한다. 차례는 생성 주기가 시작된 때부터의 시간으로 센다.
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
                    // cycleElapsed는 생성 주기가 시작된 때부터의 시간(초)이다.
                    float cycleElapsed = elapsed - rule.StartSeconds;
                    SpawnDueBalls(rule, cycleElapsed);
                    UpdateBallCountdowns(rule, cycleElapsed);
                }
            }

            // 거꾸로 돈다 — 사라진 공 자리에는 이미 갱신한 맨 뒤 공이 온다.
            for (int i = _balls.Count - 1; i >= 0; i--)
            {
                if (_balls[i].IsRolling)
                    RollBall(i, elapsed);
            }
        }

        /// <summary>
        /// 지정 위치마다 그 자리의 생성 차례가 왔으면 차례를 넘기고 공을 놓는다 (SpawnBallAt). 같은 칸을 가리키는 뒤 지정 위치는 건너뛴다.
        /// O(지정 수² + 지정 수 × (캐릭터 수 + 공 수)) — 지정 수는 몇 곳이다
        /// </summary>
        /// <param name="rule">지금 쓰는 공 규칙이다.</param>
        /// <param name="cycleElapsed">생성 주기가 시작된 때부터의 시간(초)이다.</param>
        private void SpawnDueBalls(BallRule rule, float cycleElapsed)
        {
            IReadOnlyList<BallSpawnPoint> positions = rule.Positions;
            for (int i = 0; positions != null && i < positions.Count && i < _ballSpawnTurns.Count; i++)
            {
                BallSpawnPoint point = positions[i];
                if (point == null || point.Period == null || !TryGetBallSpawnCell(positions, i, out Vector2Int cell))
                    continue;
                BallSpawnTurn turn = _ballSpawnTurns[i];
                if (cycleElapsed < point.Period.SecondsOf(turn.Turn))
                    continue;
                turn.Turn = NextTurn(point.Period, turn.Turn, cycleElapsed, 0);
                _ballSpawnTurns[i] = turn;
                if (_map.Area != null)
                    SpawnBallAt(point, cell);
            }
        }

        /// <summary>
        /// 지정 위치마다 다음 공까지 남은 초(올림)가 바뀌었으면 그 칸에 알린다 — 차례가 시작될 때 주기의 초부터 1초마다 하나씩 줄어든다 (7초 주기면 7, 6 … 1).
        /// 같은 칸을 가리키는 뒤 지정 위치, 그 라운드에 걸을 수 없는 칸, 이미 공이 있는 칸 (또 놓지 않는 칸), 라운드가 끝나기 전에 생기지 못하는 차례는 알리지 않는다.
        /// O(지정 수² + 지정 수 × 공 수)
        /// </summary>
        /// <param name="rule">지금 쓰는 공 규칙이다.</param>
        /// <param name="cycleElapsed">생성 주기가 시작된 때부터의 시간(초)이다.</param>
        private void UpdateBallCountdowns(BallRule rule, float cycleElapsed)
        {
            IReadOnlyList<BallSpawnPoint> positions = rule.Positions;
            for (int i = 0; positions != null && i < positions.Count && i < _ballSpawnTurns.Count; i++)
            {
                BallSpawnPoint point = positions[i];
                if (point == null || point.Period == null || !TryGetBallSpawnCell(positions, i, out Vector2Int cell))
                    continue;
                BallSpawnTurn turn = _ballSpawnTurns[i];
                float spawnAt = point.Period.SecondsOf(turn.Turn);
                if (float.IsInfinity(spawnAt) || rule.StartSeconds + spawnAt > _duration)
                    continue;
                int secondsLeft = Mathf.CeilToInt(spawnAt - cycleElapsed);
                if (secondsLeft < 1 || (turn.Turn == turn.CountdownTurn && secondsLeft == turn.CountdownSeconds))
                    continue;
                turn.CountdownTurn = turn.Turn;
                turn.CountdownSeconds = secondsLeft;
                _ballSpawnTurns[i] = turn;
                if (_map.IsTerrainCellWalkable(cell) && !IsBallCell(cell))
                    _map.NotifyBallCountdown(cell, secondsLeft);
            }
        }

        /// <summary>
        /// 지정 위치 하나에 이번 차례의 공을 놓는다 — 칸 가운데에 맞춘다. 그 칸에 공이 있으면 또 놓지 않고,
        /// 박스 · 캐릭터 · 털실 · 가속 아이템 · 예고 중인 유성 범위면 이번 차례는 건너뛴다 (IsFreeItemCell).
        /// 이번 라운드에 걸을 수 없는 칸이면 건너뛴다 — 벽 · 영역 밖이면 편집기 경고, 부서진 발판 칸이면 기록만 남긴다. O(캐릭터 수 + 공 수)
        /// </summary>
        /// <param name="point">공을 놓을 지정 위치다.</param>
        /// <param name="cell">지정 위치가 든 칸이다.</param>
        private void SpawnBallAt(BallSpawnPoint point, Vector2Int cell)
        {
            if (!_map.IsTerrainCellWalkable(cell))
            {
                if (_map._blockedCells.Contains(cell))
                    LogPrinter.Log($"[공] 지정 칸 {cell}의 발판이 부서짐 — 이번 라운드에는 놓지 않음");
                else
                    LogPrinter.LogWarning($"[공] 지정 위치 ({point.X}, {point.Y})의 칸 {cell}이 이번 라운드에 걸을 수 있는 칸이 아님 — 그 자리는 건너뜀");
                return;
            }
            if (IsBallCell(cell))
                return; // 같은 칸에 공이 있으면 또 놓지 않는다
            if (!IsFreeItemCell(cell))
            {
                LogPrinter.Log($"[공] 지정 칸 {cell}이 비어 있지 않음 (박스 · 캐릭터 · 털실 · 가속 아이템 · 유성 예고) — 이번 차례는 건너뜀");
                return;
            }
            PlaceBall(cell);
        }

        /// <summary>cell 가운데에 멈춘 공을 하나 놓는다 — 거둔 공이 있으면 다시 쓴다.</summary>
        /// <param name="cell">공을 놓을 칸이다.</param>
        private void PlaceBall(Vector2Int cell)
        {
            Ball ball = _ballPool.Count > 0 ? _ballPool.Pop() : new Ball();
            ball.Cell = cell;
            ball.IsRolling = false;
            ball.IsStepping = false;
            ball.Direction = Vector2Int.zero;
            ball.Speed = 0f;
            ball.QuarterTurns = 0;
            ball.Hit.Clear();
            ball.Marker = CreateMarker(ball.Cell, MonsterPatternMark.Ball, 7);
            _balls.Add(ball);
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
        /// 플레이어면 그 칸의 멈춘 공을 그 이동 방향으로 찬다 (속도는 방금 간 한 칸의 속도 × 규칙의 배율 — 그 칸에 몬스터가 서 있으면 그 몬스터가 맞고 공은 사라진다).
        /// 그 칸에서 떠나온 칸 쪽으로 굴러가는 중인 공이면 서로 마주 보고 지나친 것이라 기절한다.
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
                    KickBall(i, mover, direction, stepSpeed * rule.SpeedMultiplier);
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
                RemoveBall(i);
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
        /// 멈춘 공을 찬다 — 굴러감으로 바꾸고 첫 차례를 지금 시작한다 (앞 칸이 벽이면 바로 사라진다).
        /// 공 칸에 몬스터가 서 있으면 (멈춘 공 위에 있던 몬스터) 굴러가기 시작한 공과 같은 칸이 되므로 그 몬스터가 맞고 공은 사라진다 (HitMonstersOnBall).
        /// </summary>
        /// <param name="index">찰 공의 목록 위치다.</param>
        /// <param name="kicker">공 칸에 도착한 플레이어의 이동 주체다.</param>
        /// <param name="direction">kicker가 방금 간 한 칸 방향이며 굴러가는 방향이다.</param>
        /// <param name="speed">굴러가는 속도(월드 단위/초)이며 0보다 크다.</param>
        private void KickBall(int index, CreatureMovement kicker, Vector2Int direction, float speed)
        {
            Ball ball = _balls[index];
            ball.IsRolling = true;
            ball.Direction = direction;
            ball.Speed = speed;
            ball.Hit.Clear();
            UISound.Play(Sfx.BallKick);
            LogPrinter.Log($"[공] {kicker.name}가 참 {ball.Cell} → {direction} | {speed:0.##}칸/초");
            if (HitMonstersOnBall(index, kicker))
                return;
            BeginBallSlot(index, _now);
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
            RemoveBall(index);
            return true;
        }

        /// <summary>
        /// 굴러가는 공을 elapsed까지 진행한다 — 끝난 차례마다 (한 칸 갔으면 도착 처리 후) 다음 차례를 그 끝 시각에 시작하고, 표시를 지금 위치로 옮긴다.
        /// 도착한 칸에서 몬스터와 같은 칸이 되면 거둔다. O(이번 갱신에 끝난 차례 수 × 캐릭터 수)
        /// </summary>
        /// <param name="index">진행할 공의 목록 위치다.</param>
        /// <param name="elapsed">라운드 진행 시간(초)이다.</param>
        private void RollBall(int index, float elapsed)
        {
            Ball ball = _balls[index];
            int slots = 0;
            while (elapsed >= ball.SlotStartedAt + ball.SlotSeconds)
            {
                if (ball.IsStepping && !ArriveBall(ball))
                {
                    RemoveBall(index); // 몬스터와 같은 칸이 되어 사라진다
                    return;
                }
                // 차례가 너무 많이 밀렸으면 (디버그 시간 건너뛰기) 나머지는 버리고 지금부터 센다.
                float startAt = ++slots < MaxBallSlotsPerTick ? ball.SlotStartedAt + ball.SlotSeconds : elapsed;
                if (!BeginBallSlot(index, startAt))
                    return;
            }
            PlaceBallMarker(ball, elapsed);
        }

        /// <summary>
        /// 굴러가는 공의 다음 차례를 at에 시작한다 — 앞 칸이 벽 · 맵 끝 · 영역 밖 · 없앤 칸이면 사라지고, 박스 (밀려 가는 박스가 도착할 칸 포함)면 이 차례는 제자리에서 오른쪽으로 꺾고,
        /// 아니면 한 칸 간다 (캐릭터는 막지 않는다). 사라졌으면 거짓.
        /// </summary>
        /// <param name="index">공의 목록 위치다.</param>
        /// <param name="at">차례를 시작하는 라운드 진행 시간(초)이다.</param>
        private bool BeginBallSlot(int index, float at)
        {
            Ball ball = _balls[index];
            Vector2Int next = ball.Cell + ball.Direction;
            switch (_map.GetPatternBlock(next))
            {
                case EPatternCellBlock.Wall:
                    LogPrinter.Log($"[공] 사라짐 {ball.Cell} — 앞 칸 {next}이 벽");
                    RemoveBall(index);
                    return false;
                case EPatternCellBlock.Box:
                    ball.Direction = TilePatrolRule.TurnRight(ball.Direction);
                    ball.IsStepping = false;
                    break;
                default:
                    ball.IsStepping = true;
                    break;
            }
            ball.SlotStartedAt = at;
            ball.SlotSeconds = Mathf.Max(MinBallSlotSeconds, _map.Grid.CellSize / ball.Speed);
            return true;
        }

        /// <summary>
        /// 굴러가는 공이 다음 칸에 도착했다 — 그 칸에 서 있거나 (떠나는 중 포함) 그 칸으로 오는 중인 플레이어 · 몬스터를 기절시킨다.
        /// 플레이어는 공 뒤에서 같은 방향으로 따라 들어오는 중이면 빼므로, 찬 플레이어가 계속 걸어도 자기 공에 맞지 않는다 (몬스터는 따라 들어오는 중이어도 닿는다).
        /// 몬스터와 같은 칸이 되었으면 거짓을 돌려준다 — 부르는 쪽이 공을 거둔다.
        /// 표시는 굴러가는 방향 쪽으로 4분의 1바퀴 돈다 (오른쪽 · 아래면 시계 방향). O(캐릭터 수)
        /// </summary>
        /// <param name="ball">도착한 굴러가는 공이다.</param>
        private bool ArriveBall(Ball ball)
        {
            ball.Cell += ball.Direction;
            ball.IsStepping = false;
            ball.Hit.Clear();
            ball.QuarterTurns += ball.Direction.x > 0 || ball.Direction.y < 0 ? -1 : 1;
            if (ball.Marker != null)
                ball.Marker.transform.localRotation = Quaternion.Euler(0f, 0f, 90f * (ball.QuarterTurns % 4));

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

        /// <summary>공 표시를 지금 위치로 옮긴다 — 한 칸 가는 중이면 두 칸 가운데 사이를 차례 진행만큼.</summary>
        /// <param name="ball">옮길 공이다.</param>
        /// <param name="elapsed">라운드 진행 시간(초)이다.</param>
        private void PlaceBallMarker(Ball ball, float elapsed)
        {
            if (ball.Marker == null)
                return;
            Vector2 position = _map.CellCenterToWorld(ball.Cell);
            if (ball.IsStepping)
            {
                float progress = Mathf.Clamp01((elapsed - ball.SlotStartedAt) / ball.SlotSeconds);
                position += (_map.CellCenterToWorld(ball.Cell + ball.Direction) - position) * progress;
            }
            ball.Marker.transform.position = position;
        }

        /// <summary>공 하나를 거둔다 — 표시를 없애고 맨 뒤 공을 그 자리로 옮긴 뒤 풀에 둔다. O(1)</summary>
        /// <param name="index">거둘 공의 목록 위치다.</param>
        private void RemoveBall(int index)
        {
            Ball ball = _balls[index];
            DestroyMarker(ball.Marker);
            ball.Marker = null;
            ball.Hit.Clear();
            int last = _balls.Count - 1;
            _balls[index] = _balls[last];
            _balls.RemoveAt(last);
            _ballPool.Push(ball);
        }

        /// <summary>칸이 이번 라운드의 타일 데이터에서 빠졌다 — 그 칸에 있는 공 (IsOnCell — 굴러가며 그 칸을 나가거나 들어가는 중인 공 포함)을 거둔다. O(공 수)</summary>
        /// <param name="cell">빠진 칸이다.</param>
        private void RemoveBallsAt(Vector2Int cell)
        {
            // 거꾸로 돈다 — 사라진 공 자리에는 이미 본 맨 뒤 공이 온다.
            for (int i = _balls.Count - 1; i >= 0; i--)
            {
                Ball ball = _balls[i];
                if (!IsOnCell(ball, cell))
                    continue;
                LogPrinter.Log($"[공] 사라짐 {ball.Cell} — 발판 {cell}이 부서짐");
                RemoveBall(i);
            }
        }

        /// <summary>놓인 공을 모두 거둔다 — 라운드 끝 · 전환 · 맵 정리, 공 규칙이 모두 꺼질 때. O(공 수)</summary>
        private void ClearBalls()
        {
            for (int i = _balls.Count - 1; i >= 0; i--)
                RemoveBall(i);
        }
    }
}
