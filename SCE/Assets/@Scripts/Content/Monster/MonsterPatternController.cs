using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>라운드 시간표를 따르는 본체와 분열체의 이동을 공통 칸 이동기에 전달한다.</summary>
internal sealed class MonsterPatternController
{
    private const float TelegraphSeconds = 3f;
    private const float DashRecoverySeconds = 1f;
    private const float SnowStunSeconds = 5f;
    private const float SplitCooldownSeconds = 8f;
    private const float BasicStepPauseSeconds = 0.2f;
    private const float BlockedStepRetrySeconds = 0.2f;
    private const float SnowRetrySeconds = 0.25f;
    private const int SnowTargetSquareSize = 8;
    private const float SnowballSpeedMultiplier = 0.7f;
    private const int BlizzardTurnInterval = 10;
    private const int DashDistance = 7;
    private const float DashSpeedMultiplier = 3f;
    private const int CheckmateMaxCells = 4;
    private const int SplitTravelLimit = 15;
    private const int SplitCollisionLimit = 3;

    private enum ActionState
    {
        Idle, DashWarning, DashTravel, DashRecovery, SnowWarning, SnowTravel, SnowStun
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

    private MonsterPatternPlan _plan;
    private MonsterPattern _pattern;
    private ActionState _action;
    private float _readyAt;
    private float _nextPatrolAt;
    private float _lastTickAt;
    private float _splitReadyAt;
    private int _pocketTraversalVersion;
    private bool _patrolInProgress;
    private bool _isClone;
    private bool _isSplitBody;
    private Vector3 _fullScale;
    private int _splitCells;
    private int _splitCollisions;
    private int _blizzardCells;
    private Vector2Int _dashDirection;
    private int _dashRemaining;
    private bool _bouncedWithoutArrival;
    private int _snowIndex;

    public bool IsActive => _isClone || _plan.IsScheduled;
    public bool IsCheckmated { get; private set; }
    public bool CanBeLured => !IsSplitForm && _action != ActionState.SnowTravel;
    private float Elapsed => Managers.Stage.RoundElapsedSeconds;
    private bool IsSplitForm => _isClone || _isSplitBody;
    private bool IsSnowAttack => _plan.IsSnowman && _pattern == MonsterPattern.A;
    private bool IsDashPattern => !_plan.IsSnowman && _pattern == MonsterPattern.B;
    private bool IsBlizzard => _plan.IsSnowman && _pattern == MonsterPattern.B;
    private bool IsAtomic => _action == ActionState.DashWarning || _action == ActionState.DashTravel ||
        _action == ActionState.SnowWarning || _action == ActionState.SnowTravel || _action == ActionState.SnowStun;

    public MonsterPatternController(MonsterBase owner)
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
    }

    public void Configure(MonsterPatternPlan plan)
    {
        _plan = plan;
        _pocketTraversalVersion = -1;
    }

    public void ConfigureClone(Vector2Int facing)
    {
        _isClone = true;
        EnterSplitForm(facing);
    }

    private void EnterSplitForm(Vector2Int facing)
    {
        _splitCells = 1;
        _splitCollisions = 0;
        _fullScale = _owner.transform.localScale;
        _owner.transform.localScale = _fullScale * 0.5f;
        _stepper.SetFacing(facing);
        _nextPatrolAt = Elapsed + BasicStepPauseSeconds;
        _owner.Lure.Reset();
    }

    public void Reset()
    {
        if (!IsActive)
            return;
        RemoveClones();
        ClearSnowPath();
        _presentation.Reset();
        if (IsSplitForm)
            _owner.transform.localScale = _fullScale;

        _plan = default;
        _pattern = MonsterPattern.Basic;
        _action = ActionState.Idle;
        _readyAt = 0f;
        _nextPatrolAt = 0f;
        _lastTickAt = 0f;
        _splitReadyAt = 0f;
        _patrolInProgress = false;
        _isClone = false;
        _isSplitBody = false;
        _splitCells = 0;
        _splitCollisions = 0;
        _blizzardCells = 0;
        IsCheckmated = false;
    }

    public void Tick(bool actionLocked)
    {
        if (!_owner.Movement.HasCell)
            return;
        float elapsed = Elapsed;
        float deltaTime = elapsed - _lastTickAt;
        _lastTickAt = elapsed;
        UpdateCheckmate();
        if (!IsSplitForm && _escape.IsTraversalStale)
            _escape.Reset(keepRecentCycle: !_plan.IsSnowman);
        if (_stepper.TryConsumeCancelled())
            OnStepCancelled();
        if (!IsActive)
            return;

        if (_owner.Lure.IsEngaged && _owner.Lure.Tick(actionLocked))
            return;

        if (!IsSplitForm && !IsAtomic && !_stepper.IsAwaitingArrival)
            ApplyScheduledPattern();
        if (!IsSplitForm && !IsAtomic && _owner.Lure.Tick(actionLocked))
            return;
        _escape.TickPreparation(deltaTime);
        if (actionLocked || _stepper.IsAwaitingArrival || elapsed < _readyAt)
            return;

        switch (_action)
        {
            case ActionState.DashWarning:
                _presentation.HideArrows();
                _action = ActionState.DashTravel;
                goto case ActionState.DashTravel;
            case ActionState.DashTravel:
                StartDashStep();
                break;
            case ActionState.DashRecovery:
                BeginDashWarning();
                break;
            case ActionState.SnowWarning:
                _action = ActionState.SnowTravel;
                _presentation.SetSnowball(true);
                goto case ActionState.SnowTravel;
            case ActionState.SnowTravel:
                StartSnowStep();
                break;
            case ActionState.SnowStun:
                // 기절 시간이 끝나는 프레임에 새 예고를 내기 전에 현재 시간표를 확인한다.
                _action = ActionState.Idle;
                ApplyScheduledPattern();
                break;
            case ActionState.Idle:
                BeginPatternAction();
                break;
        }
    }

    public void OnCapture(Vector2Int cell)
    {
        if (_patrolInProgress && IsBlizzard)
            _map.LeavePatternSnow(cell);
    }

    private void ApplyScheduledPattern()
    {
        MonsterPattern currentSlot = _plan.At(Elapsed);
        if (_pattern == currentSlot)
            return;
        _pattern = currentSlot;
        _action = ActionState.Idle;
        _readyAt = Elapsed;
        _blizzardCells = 0;
        if (IsSnowAttack || IsDashPattern)
            _escape.Reset();
    }

    private void BeginPatternAction()
    {
        if (IsSnowAttack)
            BeginSnowWarning();
        else if (IsDashPattern)
            BeginDashWarning();
        else
            Patrol();
    }

    private void Patrol()
    {
        if (!IsBlizzard && Elapsed < _nextPatrolAt)
            return;

        Vector2Int cell = _stepper.CurrentCell;
        Vector2Int facing = _stepper.Facing;
        if (!IsSplitForm && !_plan.IsSnowman && _pattern == MonsterPattern.A && !IsCheckmated &&
            Elapsed >= _splitReadyAt && _map.TryGetBox(cell + facing, out _) && TrySplit(cell, facing))
            return;

        bool turnDuringBlizzard = IsBlizzard && _blizzardCells == BlizzardTurnInterval;
        if (!IsSplitForm && !turnDuringBlizzard && _escape.IsEscapeDue)
        {
            EscapeStep(cell);
            return;
        }

        if (IsSplitForm && _map.IsPatternObstacle(cell + facing) && CountSplitCollision())
            return;
        if (!TilePatrolRule.TryChooseDirection(cell, facing, _stepper.CanEnter, out Vector2Int direction,
            turnDuringBlizzard))
        {
            if (!IsSplitForm)
                _escape.NotePatrolBlocked(cell);
            _readyAt = Elapsed + BlockedStepRetrySeconds;
            return;
        }
        if (!_stepper.TryStartStep(direction, _patrolArrived))
        {
            _readyAt = Elapsed + BlockedStepRetrySeconds;
            return;
        }

        _patrolInProgress = true;
        if (!IsSplitForm)
        {
            if (turnDuringBlizzard && _escape.IsEscapeDue)
                _escape.Reset();
            _escape.NotePatrolDirection(cell, direction);
        }
    }

    private void EscapeStep(Vector2Int cell)
    {
        if (_escape.IsPreparationOver || _escape.IsTrapReleased)
            _escape.BeginEscape(cell);
        if (_escape.State == MonsterMovementState.Escaping &&
            _escape.TryGetEscapeDirection(cell, out Vector2Int direction))
            _patrolInProgress = _stepper.TryStartStep(direction, _patrolArrived);
    }

    private bool TrySplit(Vector2Int cell, Vector2Int facing)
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
                SpawnClone(cell + direction, direction);
        }
        if (_clones.Count > firstNewClone)
        {
            _isSplitBody = true;
            EnterSplitForm(bodyDirection);
            _splitReadyAt = Elapsed + SplitCooldownSeconds;
        }
        else
        {
            _stepper.SetFacing(bodyDirection);
            _nextPatrolAt = Elapsed + BasicStepPauseSeconds;
        }
        _escape.Reset();
        _owner.Movement.NotifySplitPlacement(cell);
        for (int i = firstNewClone; i < _clones.Count; i++)
            _clones[i].Monster.Movement.NotifySplitPlacement();
        return true;
    }

    private void SpawnClone(Vector2Int cell, Vector2Int direction)
    {
        MonsterBase clone = Managers.Object.Spawn<MonsterBase>(_owner.TemplateId, _map.CellCenterToWorld(cell));
        if (clone == null)
            return;
        if (!clone.Movement.HasCell)
        {
            Managers.Object.Despawn(clone);
            return;
        }
        clone.ConfigurePatternClone(direction);
        _clones.Add((clone, clone.SpawnSerial));
    }

    private void OnPatrolArrived()
    {
        _patrolInProgress = false;
        if (IsSplitForm)
        {
            if (++_splitCells >= SplitTravelLimit)
            {
                FinishSplitForm();
                if (_isClone || !IsActive)
                    return;
            }
        }
        else
            _escape.RecordArrival();

        if (IsBlizzard)
            _blizzardCells = _blizzardCells == BlizzardTurnInterval ? 1 : _blizzardCells + 1;
        else
            _nextPatrolAt = Elapsed + BasicStepPauseSeconds;
        _owner.UpdatePatterns();
    }

    private bool CountSplitCollision()
    {
        if (++_splitCollisions < SplitCollisionLimit)
            return false;
        FinishSplitForm();
        return true;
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

    private void RemoveClones()
    {
        foreach (var entry in _clones)
        {
            if (entry.Monster != null && entry.Monster.SpawnSerial == entry.Serial && entry.Monster.isActiveAndEnabled)
                Managers.Object.Despawn(entry.Monster);
        }
        _clones.Clear();
    }

    private void UpdateCheckmate()
    {
        if (_isClone || _pocketTraversalVersion == _map.TraversalVersion)
            return;
        _pocketTraversalVersion = _map.TraversalVersion;
        IsCheckmated = _paths.IsPocket(_stepper.CurrentCell, _map.IsPocketTerrain, CheckmateMaxCells);
        if (IsCheckmated)
            RemoveClones();
    }

    private void BeginDashWarning()
    {
        _dashDirection = _stepper.Facing;
        _dashRemaining = DashDistance;
        _bouncedWithoutArrival = false;
        _action = ActionState.DashWarning;
        _readyAt = Elapsed + TelegraphSeconds;
        _presentation.ShowDashArrow(_stepper.CurrentCell, _dashDirection);
    }

    private bool TryDashStep()
    {
        return _stepper.TryStartStep(_dashDirection, _dashArrived, DashSpeedMultiplier);
    }

    private void StartDashStep()
    {
        if (TryDashStep())
            return;
        Bounce();
    }

    private void Bounce()
    {
        if (_bouncedWithoutArrival)
        {
            EndDash();
            return;
        }
        _bouncedWithoutArrival = true;
        _dashDirection = -_dashDirection;
        // 양쪽 모두 막힌 경우에는 이동량을 소모하지 않고 이번 돌진을 끝낸다.
        if (!TryDashStep())
            EndDash();
    }

    private void OnDashArrived()
    {
        _bouncedWithoutArrival = false;
        if (--_dashRemaining == 0)
            EndDash();
        else
            _owner.UpdatePatterns();
    }

    private void EndDash()
    {
        _action = ActionState.DashRecovery;
        _readyAt = Elapsed + DashRecoverySeconds;
    }

    private void BeginSnowWarning()
    {
        Vector2Int start = _stepper.CurrentCell;
        if (!_paths.TryFindPathBeyondSquare(start, SnowTargetSquareSize,
            _isPlayerTerritory, _map.IsWalkableCell, _snowPath))
        {
            _readyAt = Elapsed + SnowRetrySeconds;
            return;
        }
        _snowIndex = 0;
        _action = ActionState.SnowWarning;
        _readyAt = Elapsed + TelegraphSeconds;
        _presentation.ShowSnowPath(start, _snowPath);
        CreatureMovement.CellEntering += OnPlayerEntered;
    }

    private void OnPlayerEntered(Vector2Int cell, CreatureMovement movement)
    {
        if (!movement.IsPlayerControlled || _snowPath.IndexOf(cell) < _snowIndex)
            return;
        _blockedSnowCells.Add(cell);
        if (_action == ActionState.SnowTravel && _snowPath[_snowIndex] == cell)
        {
            _stepper.Cancel();
            StunSnowman();
        }
    }

    private void StartSnowStep()
    {
        Vector2Int target = _snowPath[_snowIndex];
        if (_blockedSnowCells.Contains(target) ||
            !_stepper.TryStartStep(target - _stepper.CurrentCell, _snowArrived, SnowballSpeedMultiplier))
            StunSnowman();
    }

    private void OnSnowArrived()
    {
        if (++_snowIndex < _snowPath.Count)
        {
            _owner.UpdatePatterns();
            return;
        }
        _map.CaptureSnowballNeighbors(_stepper.CurrentCell);
        ClearSnowPath();
        _action = ActionState.Idle;
    }

    private void StunSnowman()
    {
        ClearSnowPath();
        _action = ActionState.SnowStun;
        _readyAt = Elapsed + SnowStunSeconds;
    }

    private void ClearSnowPath()
    {
        CreatureMovement.CellEntering -= OnPlayerEntered;
        _snowPath.Clear();
        _blockedSnowCells.Clear();
        _snowIndex = 0;
        _presentation.HideArrows();
        _presentation.SetSnowball(false);
    }

    private void OnStepCancelled()
    {
        _patrolInProgress = false;
        if (_action == ActionState.SnowTravel)
            StunSnowman();
        else if (_action == ActionState.DashTravel)
            Bounce();
        else if (_escape.State == MonsterMovementState.Escaping)
            _escape.BeginEscape(_stepper.CurrentCell);
        else if (IsSplitForm)
        {
            Vector2Int target = _stepper.CurrentCell + _stepper.StepDirection;
            if ((_map.IsPatternObstacle(target) || _map.ShouldYieldDestination(_owner.Movement, target)) &&
                !CountSplitCollision())
                _readyAt = Elapsed + BlockedStepRetrySeconds;
        }
    }
}
