using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 몬스터 한 마리의 패턴 동작 — 시간표 구간 반영 · 순찰과 탈출 한 칸 · 분열과 분열체 · 돌진 · 눈덩이 (기절 포함) · 체크메이트 판정, 그리고 그 표시. 몬스터마다 하나를 둔다.
/// 무엇을 할지는 행동 트리의 패턴 노드가 정하고, 다음 행동까지의 기다림 · 도착 뒤 쉬는 시간 · 분열 쿨다운은 여기서 몬스터마다 잰다. 시간은 라운드 경과 시간으로 잰다.
/// 한 칸 도착은 몬스터의 행동 갱신 (MonsterBase.ContinueBehavior)으로 같은 프레임에 다음 칸을 정한다.
/// </summary>
public sealed class MonsterPatternActions
{
    private enum DashPhase : byte
    {
        None, Warning, Travel
    }

    private enum SnowPhase : byte
    {
        None, Warning, Travel, Stun
    }

    private readonly MonsterBase _owner;
    private readonly MapManager _map;
    private readonly MonsterTileStepper _stepper;
    private readonly MonsterEscapeTracker _escape;
    private readonly MonsterEscapePathfinder _paths = new();
    private readonly Func<Vector2Int, bool> _isPlayerTerritory;
    private readonly List<Vector2Int> _snowPath = new();
    private readonly HashSet<Vector2Int> _blockedSnowCells = new();
    private readonly List<(MonsterBase Monster, int Serial)> _clones = new();
    private readonly MonsterPatternPresentation _presentation;
    private readonly Action _patrolArrived;
    private readonly Action _dashArrived;
    private readonly Action _snowArrived;
    private readonly Action<Vector2Int, CreatureMovement> _playerEntered;

    /// <summary>다음 행동을 시작할 수 있는 라운드 시각이다 — 막힘 재시도 · 돌진 회복 · 눈덩이 재시도가 미루고, 구간이 바뀌면 지금으로 당긴다.</summary>
    private float _readyAt;
    /// <summary>순찰 한 칸 도착 · 분열 뒤 쉬는 시간이 끝나는 라운드 시각이다.</summary>
    private float _patrolReadyAt;
    /// <summary>분열 쿨다운이 끝나는 라운드 시각이다.</summary>
    private float _splitReadyAt;
    /// <summary>지난 갱신의 라운드 시각이다.</summary>
    private float _lastTickAt;

    /// <summary>진행 중인 순찰 · 탈출 한 칸이 점령하는 칸에 눈을 남기는지 나타낸다.</summary>
    private bool _stepLeavesSnow;
    /// <summary>진행 중인 순찰 · 탈출 한 칸이 도착한 뒤 쉴 시간(초)이며 0이면 쉬는 시간을 바꾸지 않는다.</summary>
    private float _stepPauseSeconds;
    /// <summary>분열 상태로 갈 수 있는 칸 수다.</summary>
    private int _splitTravelLimit;
    /// <summary>분열 상태로 견디는 충돌 횟수다.</summary>
    private int _splitCollisionLimit;
    /// <summary>분열 상태의 한 칸이 막혔을 때 다시 정하기까지의 시간(초)이다.</summary>
    private float _splitRetrySeconds;

    private DashPhase _dash;
    private Vector2Int _dashDirection;
    private int _dashRemaining;
    private bool _bouncedWithoutArrival;
    private float _dashReadyAt;
    private float _dashSpeedMultiplier;
    private float _dashRecoverySeconds;
    /// <summary>이번 시간표 구간에서 시작한 돌진 수다 — 구간이 바뀌면 (ApplySchedule) 0부터 센다.</summary>
    private int _dashesInSegment;

    private SnowPhase _snow;
    private int _snowIndex;
    private float _snowReadyAt;
    private float _snowSpeedMultiplier;
    private float _snowStunSeconds;

    private bool _isClone;
    private bool _isSplitBody;
    private Vector3 _fullScale;
    private int _splitCells;
    private int _splitCollisions;
    private int _pocketTraversalVersion = -1;

    /// <summary>몬스터가 지금 따르는 시간표 구간이다 — 분열 · 돌진 · 눈덩이 · 한 칸 이동이 끝난 뒤에 시간표의 구간으로 바뀐다 (ApplySchedule).</summary>
    public MonsterPattern CurrentPattern { get; private set; }
    /// <summary>본체가 만든 분열체인지 나타낸다.</summary>
    public bool IsClone => _isClone;
    /// <summary>분열체이거나 분열한 본체라 반 크기로 순찰하는 중인지 나타낸다.</summary>
    public bool IsSplitForm => _isClone || _isSplitBody;
    /// <summary>마지막 판정에서 작은 막힌 주머니에 갇혔는지 나타낸다.</summary>
    public bool IsCheckmated { get; private set; }
    /// <summary>돌진 예고나 돌진 이동 중인지 나타낸다.</summary>
    public bool IsDashing => _dash != DashPhase.None;
    /// <summary>이번 시간표 구간에서 시작한 돌진 수다 — 돌진 노드가 구간마다 정한 횟수를 넘지 않게 본다.</summary>
    public int DashesInSegment => _dashesInSegment;
    /// <summary>눈덩이 예고 · 구르기 · 기절 중인지 나타낸다.</summary>
    public bool IsSnowballing => _snow != SnowPhase.None;
    /// <summary>돌진 · 눈덩이 중이라 시간표 구간이 바뀌지 않고 유인을 맡지 않는지 나타낸다.</summary>
    public bool IsAtomic => IsDashing || IsSnowballing;
    /// <summary>유인 객체를 밟아 끌 수 있는지 나타낸다 — 분열 상태 · 눈덩이로 구르는 중에는 끄지 못한다.</summary>
    public bool CanBeLured => !IsSplitForm && _snow != SnowPhase.Travel;

    /// <summary>기다림 · 회복 · 쿨다운을 재는 라운드 경과 시간이다.</summary>
    private static float Now => Managers.Stage.RoundElapsedSeconds;

    /// <summary>몬스터의 출발기 · 탈출 기록과 맵을 연결하고 도착 콜백을 한 번 만든다.</summary>
    /// <param name="owner">패턴 동작을 실행할 몬스터다.</param>
    public MonsterPatternActions(MonsterBase owner)
    {
        _owner = owner;
        _map = Managers.Map;
        _stepper = owner.Stepper;
        _escape = owner.EscapeTracker;
        _presentation = new MonsterPatternPresentation(owner, _map);
        _isPlayerTerritory = cell => _map.GetTileOwner(cell) == TileOwner.Player;
        _patrolArrived = OnPatrolArrived;
        _dashArrived = OnDashArrived;
        _snowArrived = OnSnowArrived;
        _playerEntered = OnPlayerEntered;
    }

    /// <summary>새 생애 · 풀 반환 · 사망 때 분열체를 거두고 구간 · 기다림 · 순찰 · 돌진 · 눈덩이 · 분열 상태와 표시를 처음으로 돌린다.</summary>
    public void Reset()
    {
        RemoveClones();
        ClearSnowPath();
        _presentation.Reset();
        if (IsSplitForm)
            _owner.transform.localScale = _fullScale;

        CurrentPattern = MonsterPattern.Basic;
        _readyAt = 0f;
        _patrolReadyAt = 0f;
        _splitReadyAt = 0f;
        _lastTickAt = 0f;
        _stepLeavesSnow = false;
        _dash = DashPhase.None;
        _dashesInSegment = 0;
        _snow = SnowPhase.None;
        _isClone = false;
        _isSplitBody = false;
        _splitCells = 0;
        _splitCollisions = 0;
        IsCheckmated = false;
        _pocketTraversalVersion = -1;
    }

    #region 갱신
    /// <summary>한 번의 갱신을 시작하고 지난 갱신 뒤 흐른 라운드 시간(초)을 돌려준다.</summary>
    public float BeginTick()
    {
        float now = Now;
        float deltaTime = now - _lastTickAt;
        _lastTickAt = now;
        return deltaTime;
    }

    /// <summary>시간표의 지금 구간을 따른다 — 구간이 바뀌었으면 막힘 재시도 · 돌진 회복 · 눈덩이 재시도 기다림을 지금으로 당기고, 구간의 돌진 수를 0부터 센다.</summary>
    public void ApplySchedule()
    {
        MonsterPattern slot = _owner.PatternPlan.At(Now);
        if (CurrentPattern == slot)
            return;
        CurrentPattern = slot;
        _readyAt = Now;
        _dashesInSegment = 0;
    }

    /// <summary>새 행동을 시작할 수 있는지 — 행동 잠금 (스킬 · 기절 · 강제 이동)이 아니고, 한 칸을 기다리지 않으며, 기다림이 끝났다.</summary>
    public bool IsReady()
    {
        return !_owner.HasActionLock && !_stepper.IsAwaitingArrival && Now >= _readyAt;
    }

    /// <summary>
    /// 도착 없이 끝난 한 칸 (양보 · 물리 정체)을 처리한다 — 눈덩이로 구르던 칸이면 기절하고, 돌진 칸이면 오른쪽으로 돌아 남은 돌진을 이어 가며 (Bounce), 탈출 중이면 경로를 다시 찾는다.
    /// 분열 상태에서 막힌 칸 · 양보한 칸이면 충돌로 세고, 분열이 끝나지 않았으면 잠시 뒤에 다시 정한다.
    /// </summary>
    public void OnStepCancelled()
    {
        _stepLeavesSnow = false;
        if (_snow == SnowPhase.Travel)
            Stun();
        else if (_dash == DashPhase.Travel)
            Bounce();
        else if (_escape.State == MonsterMovementState.Escaping)
            _escape.BeginEscape(_stepper.CurrentCell);
        else if (IsSplitForm)
        {
            Vector2Int target = _stepper.CurrentCell + _stepper.StepDirection;
            if ((_map.IsPatternObstacle(target) || _map.ShouldYieldDestination(_owner.Movement, target)) &&
                !CountSplitCollision(_splitCollisionLimit))
                _readyAt = Now + _splitRetrySeconds;
        }
    }

    /// <summary>눈을 남기는 순찰 한 칸 (눈보라)이 칸을 점령하면 그 칸에 눈을 남긴다.</summary>
    /// <param name="cell">이 몬스터가 점령한 칸이다.</param>
    public void OnCapture(Vector2Int cell)
    {
        if (_stepLeavesSnow)
            _map.LeavePatternSnow(cell);
    }
    #endregion

    #region 체크메이트
    /// <summary>다음 판정 때 지금 칸을 다시 보게 한다 (새 시간표를 받을 때).</summary>
    public void InvalidateCheckmate()
    {
        _pocketTraversalVersion = -1;
    }

    /// <summary>정적 배치가 바뀌었으면 지금 칸이 pocketMaxCells칸 이하의 막힌 주머니인지 다시 보고, 체크메이트면 분열체를 거둔다. 분열체는 보지 않는다.</summary>
    /// <param name="pocketMaxCells">체크메이트로 볼 주머니의 최대 칸 수다.</param>
    public void UpdateCheckmate(int pocketMaxCells)
    {
        if (_isClone || _pocketTraversalVersion == _map.TraversalVersion)
            return;
        _pocketTraversalVersion = _map.TraversalVersion;
        IsCheckmated = _paths.IsPocket(_stepper.CurrentCell, _map.IsPocketTerrain, pocketMaxCells);
        if (IsCheckmated)
            RemoveClones();
    }
    #endregion

    #region 순찰
    /// <summary>
    /// 순찰 한 칸을 정한다. pauseSeconds가 0보다 크면 한 칸 도착 · 분열 뒤 그만큼 쉬고 (0이면 쉬지 않는다), split이면 체크메이트가 아니고 쿨다운이 끝났을 때 앞 칸이 박스면 분열한다.
    /// 탈출 차례면 탈출 한 칸, 아니면 정면 → 오른쪽 → 뒤 → 왼쪽 가운데 처음 들어갈 수 있는 칸으로 간다. 네 방향이 막혔거나 출발하지 못하면 retrySeconds 뒤에 다시 정한다.
    /// leaveSnow면 이 한 칸이 점령하는 칸에 눈을 남긴다. IsReady일 때 부른다.
    /// </summary>
    /// <param name="pauseSeconds">한 칸 도착 · 분열 뒤 쉴 시간(초)이다.</param>
    /// <param name="retrySeconds">막혔을 때 다시 정하기까지의 시간(초)이다.</param>
    /// <param name="leaveSnow">점령하는 칸에 눈을 남길지다.</param>
    /// <param name="split">앞 칸이 박스일 때 분열할지다.</param>
    /// <param name="splitCooldownSeconds">분열한 뒤 다시 분열하기까지의 시간(초)이다.</param>
    public void Patrol(float pauseSeconds, float retrySeconds, bool leaveSnow, bool split, float splitCooldownSeconds)
    {
        if (pauseSeconds > 0f && Now < _patrolReadyAt)
            return;

        Vector2Int cell = _stepper.CurrentCell;
        Vector2Int facing = _stepper.Facing;
        if (split && !IsCheckmated && Now >= _splitReadyAt && _map.TryGetBox(cell + facing, out _) &&
            TrySplit(cell, facing, pauseSeconds, splitCooldownSeconds))
            return;

        if (_escape.IsEscapeDue)
        {
            EscapeStep(cell, pauseSeconds, leaveSnow);
            return;
        }

        if (!TilePatrolRule.TryChooseDirection(cell, facing, _stepper.CanEnter, out Vector2Int direction))
        {
            _escape.NotePatrolBlocked(cell);
            _readyAt = Now + retrySeconds;
            return;
        }
        if (!TryStartPatrolStep(direction, pauseSeconds, leaveSnow))
        {
            _readyAt = Now + retrySeconds;
            return;
        }
        _escape.NotePatrolDirection(cell, direction);
    }

    /// <summary>
    /// 분열 상태의 순찰 한 칸을 정한다. pauseSeconds가 0보다 크면 한 칸 도착 뒤 그만큼 쉬고, 정면이 막힌 칸 (벽 · 박스 · 플레이어)이면 충돌로 센다.
    /// 분열 상태로 travelLimit칸을 가거나 collisionLimit번 부딪히면 분열을 끝낸다 (분열체는 사라진다). 네 방향이 막혔거나 출발하지 못하면 retrySeconds 뒤에 다시 정한다. IsReady일 때 부른다.
    /// </summary>
    /// <param name="pauseSeconds">한 칸 도착 뒤 쉴 시간(초)이다.</param>
    /// <param name="retrySeconds">막혔을 때 다시 정하기까지의 시간(초)이다.</param>
    /// <param name="travelLimit">분열 상태로 갈 수 있는 칸 수다.</param>
    /// <param name="collisionLimit">분열 상태로 견디는 충돌 횟수다.</param>
    public void PatrolSplitForm(float pauseSeconds, float retrySeconds, int travelLimit, int collisionLimit)
    {
        if (pauseSeconds > 0f && Now < _patrolReadyAt)
            return;

        _splitTravelLimit = travelLimit;
        _splitCollisionLimit = collisionLimit;
        _splitRetrySeconds = retrySeconds;
        Vector2Int cell = _stepper.CurrentCell;
        Vector2Int facing = _stepper.Facing;
        if (_map.IsPatternObstacle(cell + facing) && CountSplitCollision(collisionLimit))
            return;
        if (!TilePatrolRule.TryChooseDirection(cell, facing, _stepper.CanEnter, out Vector2Int direction) ||
            !TryStartPatrolStep(direction, pauseSeconds, false))
            _readyAt = Now + retrySeconds;
    }

    /// <summary>탈출 예고가 끝났거나 봉쇄가 풀렸으면 경로를 찾고, 탈출 중이면 경로의 다음 칸으로 한 칸 간다.</summary>
    private void EscapeStep(Vector2Int cell, float pauseSeconds, bool leaveSnow)
    {
        if (_escape.IsPreparationOver || _escape.IsTrapReleased)
            _escape.BeginEscape(cell);
        if (_escape.State == MonsterMovementState.Escaping &&
            _escape.TryGetEscapeDirection(cell, out Vector2Int direction))
            TryStartPatrolStep(direction, pauseSeconds, leaveSnow);
    }

    /// <summary>순찰 · 탈출 한 칸을 출발하고 도착 뒤 쉴 시간 · 눈 남기기를 기억한다.</summary>
    private bool TryStartPatrolStep(Vector2Int direction, float pauseSeconds, bool leaveSnow)
    {
        _stepPauseSeconds = pauseSeconds;
        bool started = _stepper.TryStartStep(direction, _patrolArrived);
        _stepLeavesSnow = started && leaveSnow;
        return started;
    }

    /// <summary>순찰 · 탈출 한 칸의 도착 — 분열 상태면 간 칸을 세고 (분열체가 사라졌으면 멈춘다), 아니면 탈출 기록에 남긴 뒤 쉬는 시간을 정하고 다음 칸을 정한다.</summary>
    private void OnPatrolArrived()
    {
        _stepLeavesSnow = false;
        if (IsSplitForm)
        {
            if (NoteSplitArrival(_splitTravelLimit) && (_isClone || !_owner.UsesPatterns))
                return;
        }
        else
            _escape.RecordArrival();

        if (_stepPauseSeconds > 0f)
            _patrolReadyAt = Now + _stepPauseSeconds;
        _owner.ContinueBehavior();
    }
    #endregion

    #region 분열
    /// <summary>본체가 만든 분열체로 시작한다 — 크기를 반으로 줄이고 facing을 보며 유인 대상을 비운 뒤 pauseSeconds 쉰다.</summary>
    /// <param name="facing">분열체가 처음 볼 방향이다.</param>
    /// <param name="pauseSeconds">첫 한 칸 전에 쉴 시간(초)이다.</param>
    public void ConfigureClone(Vector2Int facing, float pauseSeconds)
    {
        _isClone = true;
        EnterSplitForm(facing);
        _patrolReadyAt = Now + pauseSeconds;
    }

    /// <summary>
    /// 앞 칸 박스 앞에서 나뉜다 — 오른쪽 · 왼쪽 · 뒤 가운데 들어갈 수 있는 칸이 둘 이상이면 본체는 그중 한 칸 (최근 순환 밖 우선, 무작위)으로 옮기고 나머지 칸에 분열체를 둔다.
    /// 분열체를 하나도 두지 못하면 본체는 옮긴 방향을 보기만 한다. 옮겼으면 본체 · 분열체 모두 pauseSeconds 쉬고, 분열했으면 cooldownSeconds 동안 다시 분열하지 않는다.
    /// 칸이 모자라거나 본체를 옮기지 못하면 거짓.
    /// </summary>
    private bool TrySplit(Vector2Int cell, Vector2Int facing, float pauseSeconds, float cooldownSeconds)
    {
        Vector2Int right = TilePatrolRule.TurnRight(facing);
        var directions = new List<Vector2Int>(3);
        foreach (Vector2Int direction in new[] { right, -right, -facing })
        {
            if (_stepper.CanEnter(cell + direction))
                directions.Add(direction);
        }
        if (directions.Count < 2)
            return false;

        var outsideCycle = new List<Vector2Int>(directions.Count);
        foreach (Vector2Int direction in directions)
        {
            if (_escape.IsOutsideRecentCycle(cell + direction))
                outsideCycle.Add(direction);
        }
        List<Vector2Int> bodyCandidates = outsideCycle.Count > 0 ? outsideCycle : directions;
        Vector2Int bodyDirection = bodyCandidates[UnityEngine.Random.Range(0, bodyCandidates.Count)];
        if (!_owner.Movement.TryPlaceAt(_map.CellCenterToWorld(cell + bodyDirection)))
            return false;

        _clones.RemoveAll(entry => entry.Monster == null || entry.Monster.SpawnSerial != entry.Serial ||
            !entry.Monster.isActiveAndEnabled);
        int firstNewClone = _clones.Count;
        foreach (Vector2Int direction in directions)
        {
            if (direction != bodyDirection)
                SpawnClone(cell + direction, direction, pauseSeconds);
        }
        if (_clones.Count > firstNewClone)
        {
            _isSplitBody = true;
            EnterSplitForm(bodyDirection);
            _splitReadyAt = Now + cooldownSeconds;
        }
        else
            _stepper.SetFacing(bodyDirection);
        _patrolReadyAt = Now + pauseSeconds;
        _escape.Reset();
        _owner.Movement.NotifySplitPlacement(cell);
        for (int i = firstNewClone; i < _clones.Count; i++)
            _clones[i].Monster.Movement.NotifySplitPlacement();
        return true;
    }

    /// <summary>분열 상태로 한 칸 도착했음을 센다 — travelLimit칸이면 분열을 끝낸다 (분열체는 사라진다). 끝냈으면 참.</summary>
    private bool NoteSplitArrival(int travelLimit)
    {
        if (++_splitCells < travelLimit)
            return false;
        FinishSplitForm();
        return true;
    }

    /// <summary>분열 상태에서 막힌 칸에 부딪혔음을 센다 — collisionLimit번이면 분열을 끝낸다 (분열체는 사라진다). 끝냈으면 참.</summary>
    private bool CountSplitCollision(int collisionLimit)
    {
        if (++_splitCollisions < collisionLimit)
            return false;
        FinishSplitForm();
        return true;
    }

    private void EnterSplitForm(Vector2Int facing)
    {
        _splitCells = 1;
        _splitCollisions = 0;
        _fullScale = _owner.transform.localScale;
        _owner.transform.localScale = _fullScale * 0.5f;
        _stepper.SetFacing(facing);
        _owner.Lure.Reset();
    }

    private void FinishSplitForm()
    {
        if (_isClone)
        {
            Managers.Object.Despawn(_owner);
            return;
        }
        _isSplitBody = false;
        _owner.transform.localScale = _fullScale;
    }

    private void SpawnClone(Vector2Int cell, Vector2Int direction, float pauseSeconds)
    {
        MonsterBase clone = Managers.Object.Spawn<MonsterBase>(_owner.TemplateId, _map.CellCenterToWorld(cell));
        if (clone == null)
            return;
        if (!clone.Movement.HasCell)
        {
            Managers.Object.Despawn(clone);
            return;
        }
        clone.PatternActions.ConfigureClone(direction, pauseSeconds);
        _clones.Add((clone, clone.SpawnSerial));
    }

    private void RemoveClones()
    {
        foreach (var entry in _clones)
        {
            if (entry.Monster != null && entry.Monster.SpawnSerial == entry.Serial && entry.Monster.isActiveAndEnabled)
                Managers.Object.Despawn(entry.Monster);
        }
        _clones.Clear();
    }
    #endregion

    #region 돌진
    /// <summary>
    /// 돌진을 시작한다 — 지금 시선 방향에 telegraphSeconds초 동안 화살표를 보인 뒤 cells칸을 speedMultiplier배 속도로 간다.
    /// 막히면 바라보는 방향에서 오른쪽으로 90도씩 돌며 (오른쪽 → 뒤 → 왼쪽) 처음 갈 수 있는 방향으로 남은 칸을 이어 간다 (Bounce).
    /// 세 방향이 모두 막혔거나, 돈 뒤 한 칸도 도착하지 못하고 또 막히면 남은 칸과 상관없이 끝낸다. 끝나면 recoverySeconds 뒤에 다음 행동을 시작할 수 있다.
    /// </summary>
    /// <param name="cells">갈 칸 수다.</param>
    /// <param name="telegraphSeconds">화살표를 보일 예고 시간(초)이다.</param>
    /// <param name="speedMultiplier">기본 칸 이동 속도에 곱할 배율이다.</param>
    /// <param name="recoverySeconds">돌진이 끝난 뒤 쉴 시간(초)이다.</param>
    public void BeginDash(int cells, float telegraphSeconds, float speedMultiplier, float recoverySeconds)
    {
        _dashDirection = _stepper.Facing;
        _dashRemaining = cells;
        _bouncedWithoutArrival = false;
        _dashSpeedMultiplier = speedMultiplier;
        _dashRecoverySeconds = recoverySeconds;
        _dash = DashPhase.Warning;
        _dashReadyAt = Now + telegraphSeconds;
        _dashesInSegment++;
        _presentation.ShowDashArrow(_stepper.CurrentCell, _dashDirection);
    }

    /// <summary>돌진 갱신 — 예고가 끝났으면 화살표를 숨기고 한 칸 출발한다. 행동 잠금 · 이동 중 · 예고 중이면 기다린다. 돌진 중이 아니면 참.</summary>
    public bool TickDash()
    {
        if (_dash != DashPhase.None && !_owner.HasActionLock && !_stepper.IsAwaitingArrival && Now >= _dashReadyAt)
        {
            if (_dash == DashPhase.Warning)
            {
                _presentation.HideArrows();
                _dash = DashPhase.Travel;
            }
            StartDashStep();
        }
        return _dash == DashPhase.None;
    }

    private bool TryDashStep()
    {
        return _stepper.TryStartStep(_dashDirection, _dashArrived, _dashSpeedMultiplier);
    }

    private void StartDashStep()
    {
        if (TryDashStep())
            return;
        Bounce();
    }

    /// <summary>
    /// 돌진 중 막혔을 때 (출발 실패 · 도착 없이 끝난 한 칸) 바라보는 방향에서 오른쪽으로 90도씩 돌며 (오른쪽 → 뒤 → 왼쪽) 처음 출발할 수 있는 방향으로 남은 칸을 이어 간다.
    /// 세 방향이 모두 막혔거나, 돈 뒤 한 칸도 도착하지 못하고 또 막히면 남은 칸과 상관없이 끝낸다.
    /// 기절 등 행동 잠금 중이면 돌지 않는다 — 잠금이 풀린 뒤 돌진 갱신(TickDash)이 가던 방향부터 다시 판단한다.
    /// </summary>
    private void Bounce()
    {
        if (_owner.HasActionLock)
            return;
        if (_bouncedWithoutArrival)
        {
            EndDash();
            return;
        }

        _bouncedWithoutArrival = true;
        // direction은 바라보는 방향에서 오른쪽으로 한 번씩 돌려 볼 방향이다.
        Vector2Int direction = _stepper.Facing;
        for (int turn = 0; turn < 3; turn++)
        {
            direction = TilePatrolRule.TurnRight(direction);
            _dashDirection = direction;
            if (TryDashStep())
                return;
        }

        // 세 방향이 모두 막히면 이동량을 소모하지 않고 이번 돌진을 끝낸다.
        EndDash();
    }

    private void OnDashArrived()
    {
        _bouncedWithoutArrival = false;
        if (--_dashRemaining == 0)
            EndDash();
        else
            _owner.ContinueBehavior();
    }

    private void EndDash()
    {
        _dash = DashPhase.None;
        _readyAt = Now + _dashRecoverySeconds;
    }
    #endregion

    #region 눈덩이
    /// <summary>
    /// 눈덩이를 시작한다 — 지금 칸 둘레 squareSize칸 사각형 밖의 가장 가까운 플레이어 땅까지 길을 찾아 telegraphSeconds초 동안 화살표로 보이고, 그동안 플레이어가 밟은 길 칸은 막는다.
    /// 예고가 끝나면 speedMultiplier배 속도로 굴러가며, 막힌 칸이나 출발 실패를 만나면 stunSeconds초 기절한다. 끝까지 가면 둘레 8칸을 몬스터 땅으로 만든다.
    /// 길이 없으면 retrySeconds 뒤에 다시 찾는다.
    /// </summary>
    /// <param name="squareSize">길의 끝을 찾지 않을 둘레 사각형의 한 변 칸 수다.</param>
    /// <param name="telegraphSeconds">길을 보일 예고 시간(초)이다.</param>
    /// <param name="speedMultiplier">기본 칸 이동 속도에 곱할 배율이다.</param>
    /// <param name="stunSeconds">막혔을 때 기절할 시간(초)이다.</param>
    /// <param name="retrySeconds">길이 없을 때 다시 찾기까지의 시간(초)이다.</param>
    public void BeginSnowball(int squareSize, float telegraphSeconds, float speedMultiplier, float stunSeconds, float retrySeconds)
    {
        Vector2Int start = _stepper.CurrentCell;
        if (!_paths.TryFindPathBeyondSquare(start, squareSize,
            _isPlayerTerritory, _map.IsWalkableCell, _snowPath))
        {
            _readyAt = Now + retrySeconds;
            return;
        }
        _snowIndex = 0;
        _snowSpeedMultiplier = speedMultiplier;
        _snowStunSeconds = stunSeconds;
        _snow = SnowPhase.Warning;
        _snowReadyAt = Now + telegraphSeconds;
        _presentation.ShowSnowPath(start, _snowPath);
        CreatureMovement.CellEntering += _playerEntered;
    }

    /// <summary>
    /// 눈덩이 갱신 — 예고가 끝났으면 눈덩이로 바꿔 한 칸 굴러가고, 기절 시간이 끝났으면 시간표를 다시 본다. 행동 잠금 · 이동 중 · 예고 · 기절 중이면 기다린다.
    /// 다음 행동을 이번 갱신에 시작해도 되면 참 — 눈덩이 중이거나 기절이 방금 끝났으면 거짓이다.
    /// </summary>
    public bool TickSnowball()
    {
        if (_snow == SnowPhase.None)
            return true;
        if (_owner.HasActionLock || _stepper.IsAwaitingArrival || Now < _snowReadyAt)
            return false;
        switch (_snow)
        {
            case SnowPhase.Warning:
                _snow = SnowPhase.Travel;
                _presentation.SetSnowball(true);
                StartSnowStep();
                break;
            case SnowPhase.Travel:
                StartSnowStep();
                break;
            case SnowPhase.Stun:
                // 기절 시간이 끝나는 프레임에는 새 예고를 내기 전에 현재 시간표만 확인한다.
                _snow = SnowPhase.None;
                ApplySchedule();
                break;
        }
        return false;
    }

    private void OnPlayerEntered(Vector2Int cell, CreatureMovement movement)
    {
        if (!movement.IsPlayerControlled || _snowPath.IndexOf(cell) < _snowIndex)
            return;
        _blockedSnowCells.Add(cell);
        if (_snow == SnowPhase.Travel && _snowPath[_snowIndex] == cell)
        {
            _stepper.Cancel();
            Stun();
        }
    }

    private void StartSnowStep()
    {
        Vector2Int target = _snowPath[_snowIndex];
        if (_blockedSnowCells.Contains(target) ||
            !_stepper.TryStartStep(target - _stepper.CurrentCell, _snowArrived, _snowSpeedMultiplier))
            Stun();
    }

    private void OnSnowArrived()
    {
        if (++_snowIndex < _snowPath.Count)
        {
            _owner.ContinueBehavior();
            return;
        }
        _map.CaptureSnowballNeighbors(_stepper.CurrentCell);
        ClearSnowPath();
        _snow = SnowPhase.None;
    }

    private void Stun()
    {
        ClearSnowPath();
        _snow = SnowPhase.Stun;
        _snowReadyAt = Now + _snowStunSeconds;
    }

    private void ClearSnowPath()
    {
        CreatureMovement.CellEntering -= _playerEntered;
        _snowPath.Clear();
        _blockedSnowCells.Clear();
        _snowIndex = 0;
        _presentation.HideArrows();
        _presentation.SetSnowball(false);
    }
    #endregion
}
