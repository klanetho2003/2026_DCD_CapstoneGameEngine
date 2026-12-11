using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 몬스터 한 마리의 패턴 동작 — 시간표 구간 반영 · 순찰과 탈출 한 칸 · 분열과 분열체 · 돌진 · 박스 목표 돌진 · 눈덩이 (기절 포함) · 체크메이트 판정, 그리고 그 표시. 몬스터마다 하나를 둔다.
/// 무엇을 할지는 행동 트리의 패턴 노드가 정하고, 다음 행동까지의 기다림 · 도착 뒤 쉬는 시간 · 분열 쿨다운은 여기서 몬스터마다 잰다. 시간은 라운드 경과 시간으로 잰다.
/// 한 칸 도착은 몬스터의 행동 갱신 (MonsterBase.ContinueBehavior)으로 같은 프레임에 다음 칸을 정한다.
/// 몬스터가 기절하면 (기절 태그) 진행 중인 돌진 · 박스 목표 돌진 · 눈덩이를 멈추고, 멈춘 돌진의 회복 · 박스 목표 돌진의 쿨다운은 기절이 끝난 뒤부터 센다 (UpdateStun).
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

    /// <summary>박스 목표 돌진의 단계 — 예고 · 돌진 · 멈춤 (기절 · 경직 · 숨 고르기)</summary>
    private enum BoxDashPhase : byte
    {
        None, Warning, Travel, Stop
    }

    /// <summary>돌진 방향을 고른 이유 — 편집기 로그에 쓴다.</summary>
    private enum EDashDirectionReason : byte
    {
        NoBlock,       // 상하좌우에 막힌 칸이 없어 바라보는 방향
        AllBlocked,    // 네 면이 모두 막혀 바라보는 방향
        AwayFromBlock, // 막힌 칸의 반대쪽
        OpenSide,      // 막힌 칸의 반대쪽도 모두 막혀 (통로) 열린 쪽
        AlignedBox,    // 바라보는 방향 일직선에 박스가 보여 그쪽 (박스 목표 돌진)
    }

    /// <summary>앞 · 오른쪽 · 왼쪽 · 뒤 차례로 볼 방향의 수다.</summary>
    private const int RELATIVE_DIRECTION_COUNT = 4;

    private readonly MonsterBase _owner;
    private readonly MapManager _map;
    private readonly MonsterTileStepper _stepper;
    private readonly MonsterEscapeTracker _escape;
    private readonly MonsterEscapePathfinder _paths = new();
    private readonly Func<Vector2Int, bool> _isPlayerTerritory;
    private readonly List<Vector2Int> _snowPath = new();
    private readonly List<(MonsterBase Monster, int Serial)> _clones = new();
    private readonly MonsterPatternPresentation _presentation;
    private readonly Action _patrolArrived;
    private readonly Action _dashArrived;
    private readonly Action _snowArrived;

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
    private float _dashReadyAt;
    private float _dashSpeedMultiplier;
    private float _dashRecoverySeconds;
    /// <summary>기절로 멈춘 돌진의 회복을 기절이 끝난 뒤에 셀지 나타낸다 (UpdateStun) — 구간이 바뀌면 (ApplySchedule) 지운다.</summary>
    private bool _dashRecoveryAfterStun;
    /// <summary>이번 시간표 구간에서 시작한 돌진 수다 — 구간이 바뀌면 (ApplySchedule) 0부터 센다. 돌진 · 박스 목표 돌진이 함께 쓴다.</summary>
    private int _dashesInSegment;

    private BoxDashPhase _boxDash;
    private Vector2Int _boxDashDirection;
    /// <summary>이번 박스 목표 돌진에서 도착한 칸 수다.</summary>
    private int _boxDashTraveled;
    /// <summary>예고 · 멈춤이 끝나는 라운드 시각이다.</summary>
    private float _boxDashPhaseEndsAt;
    /// <summary>다음 박스 목표 돌진을 할 수 있는 라운드 시각이다 — 돌진이 멈추고 (기절로 끝났으면 기절이 끝나고) 돌진 사이 시간(쿨다운)이 끝나는 때다.</summary>
    private float _boxDashReadyAt;
    /// <summary>기절로 끝난 박스 목표 돌진 (부딪혀 기절 포함)의 쿨다운을 기절이 끝난 뒤에 셀지 나타낸다 (UpdateStun) — 그동안 _boxDashReadyAt은 무한대다.</summary>
    private bool _boxDashCooldownAfterStun;
    /// <summary>기절로 끝난 박스 목표 돌진의 쿨다운을 셀 수 있는 가장 이른 라운드 시각이다 — 멈춤 (경직 · 숨 고르기) 중이었으면 그 멈춤이 끝나는 때, 아니면 기절한 때다.</summary>
    private float _boxDashCooldownFrom;
    /// <summary>예고 · 돌진 · 자리 찾기가 쓰는 노드 값이다 (시작할 때마다 받는다).</summary>
    private MonsterBoxDashSettings _boxDashSettings;
    /// <summary>예고 범위를 다시 볼지 가리는 땅 주인 · 지형 판 번호다.</summary>
    private int _boxDashTerritoryVersion;
    private int _boxDashTraversalVersion;
    /// <summary>지금 알린 예상 실점이며 예고를 보이지 않으면 -1이다.</summary>
    private int _boxDashShownLoss = -1;
    /// <summary>예고 범위 칸이다.</summary>
    private readonly List<Vector2Int> _boxDashRange = new();
    /// <summary>돌진으로 들어간 칸의 옆 칸을 점령할 때 쓰는 칸 목록이다.</summary>
    private readonly List<Vector2Int> _boxDashProbe = new();
    /// <summary>자리 찾기 길이다.</summary>
    private readonly List<Vector2Int> _boxDashPath = new();
    private readonly Func<Vector2Int, bool> _isBoxDashSpot;
    private readonly Func<Vector2Int, bool> _isOpenCell;
    private readonly Action _boxDashArrived;
    private readonly Action<Vector2Int, CreatureMovement> _boxDashEntered;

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
    /// <summary>박스 목표 돌진의 예고 · 돌진 · 멈춤 중인지 나타낸다.</summary>
    public bool IsBoxDashing => _boxDash != BoxDashPhase.None;
    /// <summary>박스 목표 돌진을 할 차례인지 — 지난 돌진이 멈추고 (기절로 끝났으면 기절이 끝나고) 돌진 사이 시간(쿨다운)이 지났다.</summary>
    public bool IsBoxDashReady => Now >= _boxDashReadyAt;
    /// <summary>돌진 · 박스 목표 돌진 · 눈덩이 중이라 시간표 구간이 바뀌지 않고 유인을 맡지 않는지 나타낸다.</summary>
    public bool IsAtomic => IsDashing || IsSnowballing || IsBoxDashing;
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
        _isBoxDashSpot = IsBoxDashSpot;
        _isOpenCell = _map.IsWalkableCell;
        _boxDashArrived = OnBoxDashArrived;
        _boxDashEntered = OnBoxDashEntered;
    }

    /// <summary>새 생애 · 풀 반환 · 사망 때 분열체를 거두고 구간 · 기다림 · 순찰 · 돌진 · 눈덩이 · 분열 상태와 표시를 처음으로 돌린다.</summary>
    public void Reset()
    {
        RemoveClones();
        ClearSnowPath();
        CreatureMovement.CellEntering -= _boxDashEntered;
        HideBoxDashWarning();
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
        _dashRecoveryAfterStun = false;
        _dashesInSegment = 0;
        _boxDash = BoxDashPhase.None;
        _boxDashReadyAt = 0f;
        _boxDashCooldownAfterStun = false;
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

    /// <summary>
    /// 기절 상태를 반영한다 — 기절 중이면 진행 중인 돌진 · 박스 목표 돌진 (예고 · 돌진 · 멈춤) · 눈덩이 (예고 · 구르기)를 멈추고 (StopPatternsByStun),
    /// 기절이 끝나면 멈춘 돌진의 회복 · 박스 목표 돌진의 쿨다운을 그때부터 센다 (박스 목표 돌진이 멈춤 중이었으면 멈춤과 기절이 모두 끝난 뒤부터). 몬스터의 패턴 갱신이 맨 앞에서 부른다. O(1)
    /// </summary>
    /// <param name="isStunned">몬스터에 기절 태그 (ECreatureTag.Stunned)가 붙어 있는지다.</param>
    public void UpdateStun(bool isStunned)
    {
        if (isStunned)
        {
            StopPatternsByStun();
            return;
        }
        if (_dashRecoveryAfterStun)
        {
            _dashRecoveryAfterStun = false;
            _readyAt = Now + _dashRecoverySeconds;
        }
        if (_boxDashCooldownAfterStun)
        {
            _boxDashCooldownAfterStun = false;
            _boxDashReadyAt = Mathf.Max(Now, _boxDashCooldownFrom) + _boxDashSettings.CooldownSeconds;
        }
    }

    /// <summary>
    /// 기절로 진행 중인 패턴을 멈춘다 — 돌진은 화살표를 숨기고 끝내 회복을 기절 뒤로 미루고, 박스 목표 돌진은 예고 표시를 숨기고 끝내 쿨다운을 기절 뒤로 미룬다 (멈춤 중이었으면 그 멈춤이 끝나기 전에는 세지 않는다).
    /// 눈덩이는 예고 · 구르기 중이면 길을 지우고 끝낸다 — 막혀서 서 있는 눈덩이 기절 (SnowPhase.Stun)은 그대로 둔다. 진행 중인 한 칸은 끝까지 가며 도착해도 아무것도 하지 않는다.
    /// </summary>
    private void StopPatternsByStun()
    {
        if (_dash != DashPhase.None)
        {
            _presentation.HideArrows();
            _dash = DashPhase.None;
            _dashRecoveryAfterStun = true;
            LogPatternStunned("돌진");
        }
        if (_boxDash != BoxDashPhase.None)
        {
            EndBoxDashByStun();
            LogPatternStunned("박스 목표 돌진");
        }
        if (_snow == SnowPhase.Warning || _snow == SnowPhase.Travel)
        {
            ClearSnowPath();
            _snow = SnowPhase.None;
            LogPatternStunned("눈덩이");
        }
    }

    /// <summary>편집기 로그 — 기절로 멈춘 패턴</summary>
    /// <param name="pattern">멈춘 패턴의 이름이다.</param>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private void LogPatternStunned(string pattern)
    {
        LogPrinter.Log($"[패턴] {_owner.name} 기절 — 진행 중이던 {pattern} 멈춤 ({_stepper.CurrentCell})");
    }

    /// <summary>시간표의 지금 구간을 따른다 — 구간이 바뀌었으면 막힘 재시도 · 돌진 회복 (기절이 끝난 뒤 셀 회복 포함) · 눈덩이 재시도 기다림을 지금으로 당기고, 구간의 돌진 수를 0부터 센다.</summary>
    public void ApplySchedule()
    {
        MonsterPattern slot = _owner.PatternPlan.At(Now);
        if (CurrentPattern == slot)
            return;
        CurrentPattern = slot;
        _readyAt = Now;
        _dashRecoveryAfterStun = false;
        _dashesInSegment = 0;
    }

    /// <summary>순찰 한 칸 도착 · 분열 뒤 쉬는 시간이 남았는지 — pauseSeconds가 0이면 쉬지 않는다.</summary>
    /// <param name="pauseSeconds">한 칸 도착 뒤 쉬는 시간(초)이다.</param>
    public bool IsPatrolPausing(float pauseSeconds)
    {
        return pauseSeconds > 0f && Now < _patrolReadyAt;
    }

    /// <summary>새 행동을 시작할 수 있는지 — 행동 잠금 (스킬 · 기절 · 강제 이동)이 아니고, 한 칸을 기다리지 않으며, 기다림이 끝났다.</summary>
    public bool IsReady()
    {
        return !_owner.HasActionLock && !_stepper.IsAwaitingArrival && Now >= _readyAt;
    }

    /// <summary>
    /// 도착 없이 끝난 한 칸 (양보 · 물리 정체)을 처리한다 — 눈덩이로 구르던 칸이면 기절하고, 돌진 칸이면 돌진을 끝내며 (StopBlockedDash), 박스 목표 돌진 칸이면 경직하고, 탈출 중이면 경로를 다시 찾는다.
    /// 분열 상태에서 막힌 칸 · 양보한 칸이면 충돌로 세고, 분열이 끝나지 않았으면 잠시 뒤에 다시 정한다.
    /// </summary>
    public void OnStepCancelled()
    {
        _stepLeavesSnow = false;
        if (_snow == SnowPhase.Travel)
            Stun();
        else if (_dash == DashPhase.Travel)
            StopBlockedDash();
        else if (_boxDash == BoxDashPhase.Travel)
            StopBoxDash(_boxDashSettings.StiffSeconds, "막힘");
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
        if (IsPatrolPausing(pauseSeconds))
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
        if (IsPatrolPausing(pauseSeconds))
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
    /// 돌진을 시작한다 — 상하좌우의 막힌 칸을 피하는 방향 (ChooseDashDirection)으로 돌아서서 telegraphSeconds초 동안 화살표를 보인 뒤 cells칸을 speedMultiplier배 속도로 간다.
    /// 막히면 방향을 바꾸지 않고 남은 칸과 상관없이 그 자리에서 끝낸다 (StopBlockedDash). 끝나면 recoverySeconds 뒤에 다음 행동을 시작할 수 있다.
    /// </summary>
    /// <param name="cells">갈 칸 수다.</param>
    /// <param name="telegraphSeconds">화살표를 보일 예고 시간(초)이다.</param>
    /// <param name="speedMultiplier">기본 칸 이동 속도에 곱할 배율이다.</param>
    /// <param name="recoverySeconds">돌진이 끝난 뒤 쉴 시간(초)이다.</param>
    public void BeginDash(int cells, float telegraphSeconds, float speedMultiplier, float recoverySeconds)
    {
        Vector2Int facingBefore = _stepper.Facing;
        _dashDirection = ChooseDashDirection(_stepper.CurrentCell, out EDashDirectionReason reason);
        _stepper.SetFacing(_dashDirection);
        _dashRemaining = cells;
        _dashSpeedMultiplier = speedMultiplier;
        _dashRecoverySeconds = recoverySeconds;
        _dash = DashPhase.Warning;
        _dashReadyAt = Now + telegraphSeconds;
        _dashesInSegment++;
        _presentation.ShowDashArrow(_stepper.CurrentCell, _dashDirection);
        LogDashBegin(reason, facingBefore);
    }

    /// <summary>돌진 갱신 — 예고가 끝났으면 화살표를 숨기고 한 칸 출발한다. 행동 잠금 · 이동 중 · 예고 중이면 기다린다 (기절이면 그 전에 UpdateStun이 돌진을 멈춘다). 돌진 중이 아니면 참.</summary>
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
        StopBlockedDash();
    }

    /// <summary>
    /// 돌진 중 막혔다 (출발 실패 · 도착 없이 끝난 한 칸) — 방향을 바꾸지 않고 남은 칸과 상관없이 이번 돌진을 끝낸다.
    /// 스킬 · 강제 이동 등 행동 잠금 중이면 끝내지 않는다 — 잠금이 풀린 뒤 돌진 갱신(TickDash)이 가던 방향으로 다시 출발해 본다. 기절이면 그 전에 UpdateStun이 돌진을 멈춘다.
    /// </summary>
    private void StopBlockedDash()
    {
        if (_owner.HasActionLock)
            return;
        EndDash();
    }

    /// <summary>돌진 한 칸 도착 — 칸을 다 갔으면 끝내고, 아니면 같은 프레임에 다음 칸을 정한다. 돌진 중이 아니면 (기절로 멈췄으면) 아무것도 하지 않는다.</summary>
    private void OnDashArrived()
    {
        if (_dash != DashPhase.Travel)
            return;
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

    /// <summary>편집기 로그 — 돌진의 방향 · 고른 이유 · 바라보던 방향</summary>
    /// <param name="reason">방향을 고른 이유다.</param>
    /// <param name="facingBefore">돌아서기 전에 바라보던 방향이다.</param>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private void LogDashBegin(EDashDirectionReason reason, Vector2Int facingBefore)
    {
        LogPrinter.Log($"[돌진] {_owner.name} 방향 {_dashDirection} ({DashDirectionReasonText(reason)} · 바라보던 방향 {facingBefore})");
    }
    #endregion

    #region 박스 목표 돌진
    /// <summary>
    /// 박스 목표 돌진의 예고를 시작한다 — 바라보는 방향 일직선 BoxMinCells~BoxMaxCells칸에 박스가 보이면 (자리 찾기) 그쪽으로,
    /// 아니면 상하좌우의 막힌 칸을 피하는 방향 (ChooseDashDirection)으로 돌아선다. 방향은 여기서 정하고 바뀌지 않는다. IsReady · IsBoxDashReady일 때 부른다.
    /// </summary>
    /// <param name="settings">박스 목표 돌진 노드의 값이다.</param>
    public void BeginBoxDash(in MonsterBoxDashSettings settings)
    {
        _boxDashSettings = settings;
        _boxDash = BoxDashPhase.Warning;
        Vector2Int origin = _stepper.CurrentCell;
        Vector2Int facingBefore = _stepper.Facing;
        EDashDirectionReason reason = EDashDirectionReason.AlignedBox;
        _boxDashDirection = IsAlignedBox(origin, facingBefore) ? facingBefore : ChooseDashDirection(origin, out reason);
        _stepper.SetFacing(_boxDashDirection);
        _boxDashPhaseEndsAt = Now + settings.TelegraphSeconds;
        _dashesInSegment++;
        _escape.Reset();
        RefreshBoxDashWarning(true);
        LogBoxDashBegin(reason, facingBefore);
        UISound.Play(Sfx.DashWarn); // 돌진 예고 시작
    }

    /// <summary>
    /// 돌진 사이의 자리 찾기 — 지금 칸에서 BoxMinCells~BoxMaxCells칸 앞 일직선에 박스가 보이면 그 박스 쪽을 바라보고 제자리에서 기다리며 참,
    /// 아니면 그런 칸 가운데 가장 가까운 칸으로 한 칸 간다 (길은 벽 · 박스를 피한다). 그런 칸이 없으면 거짓. 첫 칸이 막혀 출발하지 못하면 RetrySeconds 뒤에 다시 정하고 참.
    /// </summary>
    /// <param name="settings">박스 목표 돌진 노드의 값이다.</param>
    public bool TrySeekBoxDashSpot(in MonsterBoxDashSettings settings)
    {
        _boxDashSettings = settings;
        Vector2Int cell = _stepper.CurrentCell;
        if (TryFindAlignedBox(cell, out Vector2Int boxDirection))
        {
            if (_stepper.Facing != boxDirection)
            {
                _stepper.SetFacing(boxDirection);
                LogBoxDashSpot();
            }
            return true;
        }
        if (!_paths.TryFindPathToNearest(cell, _isBoxDashSpot, _isOpenCell, _boxDashPath))
            return false;
        if (!TryStartPatrolStep(_boxDashPath[0] - cell, settings.PauseSeconds, false))
            _readyAt = Now + settings.RetrySeconds;
        return true;
    }

    /// <summary>
    /// 박스 목표 돌진 갱신 — 예고 중이면 범위 · 예상 실점을 다시 보고 예고가 끝나면 돌진을 시작하고, 돌진 중이면 다음 칸을 가며, 멈춤이 끝나면 쿨다운을 세고 시간표를 다시 본다.
    /// 다음 행동을 이번 갱신에 시작해도 되면 참 — 박스 목표 돌진 중이거나 멈춤이 방금 끝났으면 거짓이다.
    /// </summary>
    public bool TickBoxDash()
    {
        switch (_boxDash)
        {
            case BoxDashPhase.Warning:
                RefreshBoxDashWarning(false);
                if (Now >= _boxDashPhaseEndsAt && !_owner.HasActionLock && !_stepper.IsAwaitingArrival)
                    BeginBoxDashTravel();
                break;
            case BoxDashPhase.Travel:
                if (!_owner.HasActionLock && !_stepper.IsAwaitingArrival)
                    StartBoxDashStep();
                break;
            case BoxDashPhase.Stop:
                if (Now < _boxDashPhaseEndsAt)
                    break;
                // 멈춤이 끝나는 프레임에는 다음 행동을 고르기 전에 현재 시간표만 확인한다.
                _boxDash = BoxDashPhase.None;
                _boxDashReadyAt = Now + _boxDashSettings.CooldownSeconds;
                ApplySchedule();
                return false;
        }
        return _boxDash == BoxDashPhase.None;
    }

    /// <summary>앞 · 오른쪽 · 왼쪽 · 뒤 차례의 index번째 방향이다.</summary>
    private static Vector2Int RelativeDirection(Vector2Int facing, int index)
    {
        Vector2Int right = TilePatrolRule.TurnRight(facing);
        return index switch
        {
            0 => facing,
            1 => right,
            2 => -right,
            _ => -facing,
        };
    }

    /// <summary>
    /// 돌진 방향을 고른다 — origin의 상하좌우 가운데 막힌 칸 (벽 · 맵 밖 · 영역 밖 · 박스)이 있으면 막힌 칸의 반대 방향 가운데 열린 쪽을,
    /// 반대 방향도 모두 막혔으면 (통로) 열린 방향 가운데 하나를 바라보는 방향에 가까운 차례 (앞 · 오른쪽 · 왼쪽 · 뒤)로 고른다.
    /// 막힌 칸이 없거나 네 면이 모두 막혔으면 바라보는 방향이다. 캐릭터는 막힌 칸으로 보지 않는다. O(4)
    /// </summary>
    /// <param name="origin">돌진을 시작할 칸이다.</param>
    /// <param name="reason">고른 이유이며 편집기 로그에 쓴다.</param>
    private Vector2Int ChooseDashDirection(Vector2Int origin, out EDashDirectionReason reason)
    {
        Vector2Int facing = _stepper.Facing;
        // blocked의 i번째 비트는 앞 · 오른쪽 · 왼쪽 · 뒤 차례의 i번째 방향 칸이 막혔는지다.
        int blocked = 0;
        for (int i = 0; i < RELATIVE_DIRECTION_COUNT; i++)
        {
            if (_map.GetPatternBlock(origin + RelativeDirection(facing, i)) != EPatternCellBlock.None)
                blocked |= 1 << i;
        }
        if (blocked == 0)
        {
            reason = EDashDirectionReason.NoBlock;
            return facing;
        }
        // i번째 방향의 반대는 RELATIVE_DIRECTION_COUNT - 1 - i번째다 (앞 ↔ 뒤, 오른쪽 ↔ 왼쪽).
        for (int i = 0; i < RELATIVE_DIRECTION_COUNT; i++)
        {
            if ((blocked & (1 << i)) == 0 && (blocked & (1 << (RELATIVE_DIRECTION_COUNT - 1 - i))) != 0)
            {
                reason = EDashDirectionReason.AwayFromBlock;
                return RelativeDirection(facing, i);
            }
        }
        for (int i = 0; i < RELATIVE_DIRECTION_COUNT; i++)
        {
            if ((blocked & (1 << i)) == 0)
            {
                reason = EDashDirectionReason.OpenSide;
                return RelativeDirection(facing, i);
            }
        }
        // 네 면이 모두 막혔다.
        reason = EDashDirectionReason.AllBlocked;
        return facing;
    }

    /// <summary>origin에서 direction으로 BoxMinCells~BoxMaxCells칸 앞에 벽 없이 박스가 보이는지 — 자리 찾기 (TryFindAlignedBox)와 같은 판정이다. O(BoxMaxCells)</summary>
    private bool IsAlignedBox(Vector2Int origin, Vector2Int direction)
    {
        return MonsterDashRange.BoxDistance(_map, origin, direction, _boxDashSettings.BoxMaxCells) >= _boxDashSettings.BoxMinCells;
    }

    /// <summary>origin에서 앞 · 오른쪽 · 왼쪽 · 뒤 가운데 BoxMinCells~BoxMaxCells칸 앞에 벽 없이 박스가 있는 방향을 고른다 — 박스가 가까운 쪽, 같으면 앞 · 오른쪽 · 왼쪽 · 뒤 차례. O(4 × BoxMaxCells)</summary>
    private bool TryFindAlignedBox(Vector2Int origin, out Vector2Int direction)
    {
        direction = default;
        int bestDistance = int.MaxValue;
        for (int i = 0; i < RELATIVE_DIRECTION_COUNT; i++)
        {
            Vector2Int candidate = RelativeDirection(_stepper.Facing, i);
            // distance는 이 방향으로 처음 만나는 박스까지의 거리이며 벽이 먼저거나 박스가 없으면 0이다.
            int distance = MonsterDashRange.BoxDistance(_map, origin, candidate, _boxDashSettings.BoxMaxCells);
            if (distance < _boxDashSettings.BoxMinCells || distance >= bestDistance)
                continue;
            bestDistance = distance;
            direction = candidate;
        }
        return bestDistance != int.MaxValue;
    }

    /// <summary>자리 찾기의 목적지 — 이 칸에서 BoxMinCells~BoxMaxCells칸 앞 일직선에 박스가 보인다.</summary>
    private bool IsBoxDashSpot(Vector2Int cell)
    {
        return TryFindAlignedBox(cell, out _);
    }

    /// <summary>예고 범위와 예상 실점을 다시 계산해 보인다 — 박스 · 벽 배치나 땅 주인이 바뀌었을 때만 (force면 늘). 실점이 바뀌었으면 알린다.</summary>
    private void RefreshBoxDashWarning(bool force)
    {
        if (!force && _boxDashTerritoryVersion == _map.TerritoryVersion && _boxDashTraversalVersion == _map.TraversalVersion)
            return;
        _boxDashTerritoryVersion = _map.TerritoryVersion;
        _boxDashTraversalVersion = _map.TraversalVersion;
        Vector2Int origin = _stepper.CurrentCell;
        int loss = MonsterDashRange.Collect(_map, origin, _boxDashDirection, _boxDashSettings.Cells, _boxDashSettings.SideCells, _boxDashRange);
        _presentation.ShowDashRange(_boxDashRange);
        _presentation.ShowDashArrow(origin, _boxDashDirection);
        if (loss == _boxDashShownLoss)
            return;
        _boxDashShownLoss = loss;
        _map.NotifyDashWarning(_owner, origin, loss);
    }

    /// <summary>예고 범위 · 화살표를 숨기고, 예상 실점을 알렸으면 예고가 끝났음을 알린다.</summary>
    private void HideBoxDashWarning()
    {
        _presentation.HideDashRange();
        _presentation.HideArrows();
        if (_boxDashShownLoss < 0)
            return;
        _boxDashShownLoss = -1;
        _map.NotifyDashWarningEnded(_owner);
    }

    private void BeginBoxDashTravel()
    {
        HideBoxDashWarning();
        _boxDash = BoxDashPhase.Travel;
        _boxDashTraveled = 0;
        CreatureMovement.CellEntering += _boxDashEntered;
        UISound.Play(Sfx.DashGo); // 예고가 끝나고 출발
        StartBoxDashStep();
    }

    /// <summary>다음 한 칸을 간다 — Cells칸을 다 갔으면 숨 고르기, 바로 앞이 박스 · 벽 · 맵 끝이면 부딪혀 기절, 출발하지 못하면 (다른 몬스터 등) 경직한다.</summary>
    private void StartBoxDashStep()
    {
        if (_boxDashTraveled >= _boxDashSettings.Cells)
        {
            StopBoxDash(_boxDashSettings.RestSeconds, "다 감");
            return;
        }
        switch (_map.GetPatternBlock(_stepper.CurrentCell + _boxDashDirection))
        {
            case EPatternCellBlock.Box:
                BumpBoxDash("박스");
                return;
            case EPatternCellBlock.Wall:
                BumpBoxDash("벽");
                return;
        }
        if (!_stepper.TryStartStep(_boxDashDirection, _boxDashArrived, _boxDashSettings.SpeedMultiplier))
            StopBoxDash(_boxDashSettings.StiffSeconds, "막힘");
    }

    /// <summary>박스 목표 돌진 한 칸 도착 — 간 칸 수를 세고 같은 프레임에 다음 칸을 정한다. 돌진 중이 아니면 (기절로 끝났으면) 아무것도 하지 않는다.</summary>
    private void OnBoxDashArrived()
    {
        if (_boxDash != BoxDashPhase.Travel)
            return;
        _boxDashTraveled++;
        _owner.ContinueBehavior();
    }

    /// <summary>돌진으로 칸에 들어간 순간 그 칸의 좌우 옆 칸을 몬스터 땅으로 만든다 — 들어간 칸은 몬스터의 이동이 점령한다.</summary>
    private void OnBoxDashEntered(Vector2Int cell, CreatureMovement movement)
    {
        if (movement != _owner.Movement || _boxDash != BoxDashPhase.Travel)
            return;
        _boxDashProbe.Clear();
        MonsterDashRange.AddSides(_map, cell, _boxDashDirection, _boxDashSettings.SideCells, _boxDashProbe);
        for (int i = 0; i < _boxDashProbe.Count; i++)
            _map.CapturePatternCell(_boxDashProbe[i]);
    }

    /// <summary>돌진을 멈추고 seconds초 동안 서 있는다 (경직 · 숨 고르기 · 기절 시간이 0인 부딪힘) — 끝나면 쿨다운을 센다 (TickBoxDash).</summary>
    private void StopBoxDash(float seconds, string reason)
    {
        CreatureMovement.CellEntering -= _boxDashEntered;
        _boxDash = BoxDashPhase.Stop;
        _boxDashPhaseEndsAt = Now + seconds;
        LogBoxDashStop(reason, seconds);
    }

    /// <summary>기절로 박스 목표 돌진을 끝낸다 — 칸 진입 구독을 풀고 예고 표시를 숨기며, 쿨다운은 기절이 끝난 뒤부터 센다 (UpdateStun, 멈춤 중이었으면 멈춤과 기절이 모두 끝난 뒤부터).</summary>
    private void EndBoxDashByStun()
    {
        CreatureMovement.CellEntering -= _boxDashEntered;
        HideBoxDashWarning();
        _boxDashCooldownFrom = _boxDash == BoxDashPhase.Stop ? _boxDashPhaseEndsAt : Now;
        _boxDash = BoxDashPhase.None;
        _boxDashReadyAt = float.PositiveInfinity;
        _boxDashCooldownAfterStun = true;
    }

    /// <summary>
    /// 바로 앞 박스 · 벽 · 맵 끝에 부딪혔다 — 돌진을 끝내고 StunSeconds 동안 공 · 유인과 같은 기절 상태 (기절 태그)가 된다. 쿨다운은 기절이 끝난 뒤부터 센다.
    /// 소리는 부딪힘 소리만 낸다 (공용 기절음은 내지 않는다). StunSeconds가 0이면 기절하지 않고 바로 쿨다운을 센다. 부딪혔음을 맵에 알린다.
    /// </summary>
    /// <param name="reason">편집기 로그에 남길 부딪힌 것이다.</param>
    private void BumpBoxDash(string reason)
    {
        float stunSeconds = _boxDashSettings.StunSeconds;
        if (stunSeconds > 0f)
        {
            LogBoxDashStop(reason, stunSeconds);
            EndBoxDashByStun();
            Managers.Stage.Stun(_owner, stunSeconds, playSound: false);
        }
        else
            StopBoxDash(0f, reason);
        _map.NotifyDashBumped(_owner, _stepper.CurrentCell);
        UISound.Play(reason == "박스" ? Sfx.DashCrash : Sfx.Hit); // 박스에 막힘 = 쾅, 벽 · 맵 끝 = 부딪힘
    }

    /// <summary>편집기 로그 — 예고를 시작한 돌진의 방향 · 고른 이유 · 바라보던 방향 · 예상 실점</summary>
    /// <param name="reason">방향을 고른 이유다.</param>
    /// <param name="facingBefore">돌아서기 전에 바라보던 방향이다.</param>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private void LogBoxDashBegin(EDashDirectionReason reason, Vector2Int facingBefore)
    {
        LogPrinter.Log($"[박스 돌진] {_owner.name} 방향 {_boxDashDirection} ({DashDirectionReasonText(reason)} · 바라보던 방향 {facingBefore}) | 예상 실점 {_boxDashShownLoss}");
    }

    /// <summary>편집기 로그에 쓸, 돌진 방향을 고른 이유의 글이다.</summary>
    private static string DashDirectionReasonText(EDashDirectionReason reason)
    {
        return reason switch
        {
            EDashDirectionReason.AlignedBox => "박스가 보임",
            EDashDirectionReason.AwayFromBlock => "막힌 칸의 반대쪽",
            EDashDirectionReason.OpenSide => "반대쪽도 막혀 열린 쪽",
            EDashDirectionReason.AllBlocked => "네 면이 막혀 바라보는 방향",
            _ => "막힌 칸 없음",
        };
    }

    /// <summary>편집기 로그 — 자리 찾기로 일직선에 박스가 보이는 칸에 닿아 그 박스 쪽으로 돌아섰다</summary>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private void LogBoxDashSpot()
    {
        LogPrinter.Log($"[박스 돌진] {_owner.name} 자리 찾기: {_stepper.CurrentCell}에서 박스 쪽 {_stepper.Facing}을 보고 기다림");
    }

    /// <summary>편집기 로그 — 돌진이 멈춘 이유 · 간 칸 수 · 멈춘 시간</summary>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private void LogBoxDashStop(string reason, float seconds)
    {
        LogPrinter.Log($"[박스 돌진] {_owner.name} 멈춤: {reason} | {_boxDashTraveled}칸 | {seconds}초");
    }
    #endregion

    #region 눈덩이
    /// <summary>
    /// 눈덩이를 시작한다 — 지금 칸 둘레 squareSize칸 사각형 밖의 가장 가까운 플레이어 땅까지 길을 찾아 telegraphSeconds초 동안 화살표로 보인다.
    /// 예고가 끝나면 speedMultiplier배 속도로 굴러가며, 한 칸 갈 때마다 길의 다음 칸을 본다 — 박스 · 벽이면 부딪혀 눈덩이를 끝내고 stunSeconds 동안 기절하고 (BumpSnowball, 돌진의 부딪힘과 같음),
    /// 다른 몬스터 등에 막혀 출발하지 못하면 stunSeconds초 그 자리에 선다 (Stun). 플레이어는 길을 막지 않는다. 끝까지 가면 둘레 8칸을 몬스터 땅으로 만든다.
    /// 길이 없으면 retrySeconds 뒤에 다시 찾는다.
    /// </summary>
    /// <param name="squareSize">길의 끝을 찾지 않을 둘레 사각형의 한 변 칸 수다.</param>
    /// <param name="telegraphSeconds">길을 보일 예고 시간(초)이다.</param>
    /// <param name="speedMultiplier">기본 칸 이동 속도에 곱할 배율이다.</param>
    /// <param name="stunSeconds">박스 · 벽에 부딪혀 기절하는 시간이자 다른 몬스터 등에 막혀 서 있는 시간(초)이다.</param>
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
        UISound.Play(Sfx.DashWarn); // 눈덩이 예고 시작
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
                UISound.Play(Sfx.DashGo); // 예고가 끝나고 굴러가기 시작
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

    /// <summary>길의 다음 칸으로 한 칸 굴러간다 — 그 칸이 박스 · 벽이면 부딪혀 기절하고 (BumpSnowball), 다른 몬스터 등에 막혀 출발하지 못하면 그 자리에 선다 (Stun).</summary>
    private void StartSnowStep()
    {
        Vector2Int target = _snowPath[_snowIndex];
        switch (_map.GetPatternBlock(target))
        {
            case EPatternCellBlock.Box:
                BumpSnowball("박스");
                return;
            case EPatternCellBlock.Wall:
                BumpSnowball("벽");
                return;
        }
        if (!_stepper.TryStartStep(target - _stepper.CurrentCell, _snowArrived, _snowSpeedMultiplier))
            Stun();
    }

    /// <summary>
    /// 길의 다음 칸이 박스 · 벽이다 — 눈덩이를 끝내고 stunSeconds 동안 공 · 유인과 같은 기절 상태 (기절 태그)가 된다 (돌진의 부딪힘과 같음, 0이면 기절하지 않는다).
    /// 부딪혔음을 맵에 알린다. 소리는 눈덩이가 막힌 소리만 낸다 (공용 기절음은 내지 않는다).
    /// </summary>
    /// <param name="reason">편집기 로그에 남길 부딪힌 것이다.</param>
    private void BumpSnowball(string reason)
    {
        LogSnowballBump(reason);
        ClearSnowPath();
        _snow = SnowPhase.None;
        if (_snowStunSeconds > 0f)
            Managers.Stage.Stun(_owner, _snowStunSeconds, playSound: false);
        _map.NotifyDashBumped(_owner, _stepper.CurrentCell);
        UISound.Play(Sfx.DashCrash); // 눈덩이가 박스 · 벽에 부딪혀 기절
    }

    /// <summary>편집기 로그 — 눈덩이가 부딪힌 것 · 간 칸 수 · 기절 시간</summary>
    /// <param name="reason">부딪힌 것이다.</param>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private void LogSnowballBump(string reason)
    {
        LogPrinter.Log($"[눈덩이] {_owner.name} 부딪힘: {reason} | {_snowIndex}칸 | {_snowStunSeconds}초 기절 ({_stepper.CurrentCell})");
    }

    /// <summary>눈덩이 한 칸 도착 — 길이 남았으면 같은 프레임에 다음 칸을 정하고, 끝까지 갔으면 둘레 8칸을 몬스터 땅으로 만든다. 구르는 중이 아니면 (기절로 멈췄으면) 아무것도 하지 않는다.</summary>
    private void OnSnowArrived()
    {
        if (_snow != SnowPhase.Travel)
            return;
        if (++_snowIndex < _snowPath.Count)
        {
            _owner.ContinueBehavior();
            return;
        }
        _map.CaptureSnowballNeighbors(_stepper.CurrentCell);
        ClearSnowPath();
        _snow = SnowPhase.None;
    }

    /// <summary>다른 몬스터 등에 막혔다 (출발 실패 · 도착 없이 끝난 한 칸) — 길을 지우고 stunSeconds초 그 자리에 선다. 기절 태그가 아니라 눈덩이 안의 멈춤이다.</summary>
    private void Stun()
    {
        ClearSnowPath();
        _snow = SnowPhase.Stun;
        _snowReadyAt = Now + _snowStunSeconds;
        UISound.Play(Sfx.DashCrash); // 눈덩이가 막혀 기절
    }

    private void ClearSnowPath()
    {
        _snowPath.Clear();
        _snowIndex = 0;
        _presentation.HideArrows();
        _presentation.SetSnowball(false);
    }
    #endregion
}
