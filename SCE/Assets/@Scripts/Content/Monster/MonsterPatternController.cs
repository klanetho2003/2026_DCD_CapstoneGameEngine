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
    private const float PatrolPauseSeconds = 0.5f;
    private const float SnowRetrySeconds = 0.25f;
    private const int DashDistance = 7;
    private const float DashSpeedMultiplier = 3f;
    private const int CheckmateMaxCells = 4;
    private const int CloneTravelLimit = 15;
    private const int CloneCollisionLimit = 3;

    private enum ActionState
    {
        Idle, DashWarning, DashTravel, DashRecovery, SnowWarning, SnowTravel, SnowStun
    }

    private readonly MonsterBase _owner;
    private readonly MapManager _map;
    private readonly MonsterTileStepper _stepper;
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
    private float _splitReadyAt;
    private int _pocketTraversalVersion;
    private bool _patrolInProgress;
    private bool _isClone;
    private Vector3 _fullScale;
    private int _cloneCells;
    private int _cloneCollisions;
    private Vector2Int _dashDirection;
    private int _dashRemaining;
    private bool _bouncedWithoutArrival;
    private int _snowIndex;

    public bool IsActive => _isClone || _plan.IsScheduled;
    public bool IsCheckmated { get; private set; }
    public bool CanBeLured => !_isClone && _action != ActionState.SnowTravel;
    private float Elapsed => Managers.Stage.RoundElapsedSeconds;
    private bool IsAtomic => _action == ActionState.DashWarning || _action == ActionState.DashTravel ||
        _action == ActionState.SnowWarning || _action == ActionState.SnowTravel || _action == ActionState.SnowStun;

    public MonsterPatternController(MonsterBase owner)
    {
        _owner = owner;
        _map = Managers.Map;
        _stepper = owner.Stepper;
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
        _cloneCells = 1;
        _fullScale = _owner.transform.localScale;
        _owner.transform.localScale = _fullScale * 0.5f;
        _stepper.SetFacing(facing);
    }

    public void Reset()
    {
        if (!IsActive)
            return;
        RemoveClones();
        _map.ClearPatternSnow(_owner);
        ClearSnowPath();
        _presentation.Reset();
        if (_isClone)
            _owner.transform.localScale = _fullScale;

        _plan = default;
        _pattern = MonsterPattern.Basic;
        _action = ActionState.Idle;
        _readyAt = 0f;
        _splitReadyAt = 0f;
        _patrolInProgress = false;
        _isClone = false;
        _cloneCells = 0;
        _cloneCollisions = 0;
        IsCheckmated = false;
    }

    public void Tick(bool actionLocked)
    {
        if (!_owner.Movement.HasCell)
            return;
        UpdateCheckmate();
        if (_stepper.TryConsumeCancelled())
            OnStepCancelled();
        if (!IsActive)
            return;

        if (_owner.Lure.IsEngaged && _owner.Lure.Tick(actionLocked))
            return;

        if (!IsAtomic && !_stepper.IsAwaitingArrival)
            ApplyScheduledPattern();
        if (!IsAtomic && !_isClone && _owner.Lure.Tick(actionLocked))
            return;
        if (actionLocked || _stepper.IsAwaitingArrival || Elapsed < _readyAt)
            return;

        switch (_action)
        {
            case ActionState.DashWarning:
                _presentation.HideArrows();
                _action = ActionState.DashTravel;
                StartDashStep();
                break;
            case ActionState.DashRecovery:
                BeginDashWarning();
                break;
            case ActionState.SnowWarning:
                _action = ActionState.SnowTravel;
                _presentation.SetSnowball(true);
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
        if (_patrolInProgress && _plan.IsSnowman && _pattern == MonsterPattern.B)
            _map.LeavePatternSnow(cell, _owner);
    }

    private void ApplyScheduledPattern()
    {
        MonsterPattern currentSlot = _plan.At(Elapsed);
        if (_pattern == currentSlot)
            return;
        if (_plan.IsSnowman && _pattern == MonsterPattern.B)
            _map.ClearPatternSnow(_owner);
        _pattern = currentSlot;
        _action = ActionState.Idle;
        _readyAt = Elapsed;
    }

    private void BeginPatternAction()
    {
        if (_plan.IsSnowman && _pattern == MonsterPattern.A)
            BeginSnowWarning();
        else if (!_plan.IsSnowman && _pattern == MonsterPattern.B)
            BeginDashWarning();
        else
            Patrol();
    }

    private void Patrol()
    {
        Vector2Int cell = _stepper.CurrentCell;
        Vector2Int facing = _stepper.Facing;
        if (_isClone && _map.IsPatternObstacle(cell + facing) && CountCloneCollision())
            return;
        if (!TilePatrolRule.TryChooseDirection(cell, facing, _stepper.CanEnter, out Vector2Int direction) ||
            !_stepper.TryStartStep(direction, _patrolArrived))
        {
            _readyAt = Elapsed + PatrolPauseSeconds;
            return;
        }

        _patrolInProgress = true;
        if (!_isClone && !_plan.IsSnowman && _pattern == MonsterPattern.A && !IsCheckmated &&
            Elapsed >= _splitReadyAt && _map.TryGetBox(cell + facing, out _))
            Split(cell, facing, direction);
    }

    private void Split(Vector2Int cell, Vector2Int facing, Vector2Int bodyDirection)
    {
        _clones.RemoveAll(entry => entry.Monster == null || entry.Monster.SpawnSerial != entry.Serial ||
            !entry.Monster.isActiveAndEnabled);
        Vector2Int right = TilePatrolRule.TurnRight(facing);
        bool appeared = SpawnClone(cell, right, bodyDirection);
        appeared |= SpawnClone(cell, -right, bodyDirection);
        appeared |= SpawnClone(cell, -facing, bodyDirection);
        if (appeared)
            _splitReadyAt = Elapsed + SplitCooldownSeconds;
    }

    private bool SpawnClone(Vector2Int origin, Vector2Int direction, Vector2Int bodyDirection)
    {
        Vector2Int cell = origin + direction;
        if (direction == bodyDirection || !_stepper.CanEnter(cell))
            return false;
        MonsterBase clone = Managers.Object.Spawn<MonsterBase>(_owner.TemplateId, _map.CellCenterToWorld(cell));
        if (clone == null)
            return false;
        if (!clone.Movement.HasCell)
        {
            Managers.Object.Despawn(clone);
            return false;
        }
        clone.ConfigurePatternClone(direction);
        _clones.Add((clone, clone.SpawnSerial));
        return true;
    }

    private void OnPatrolArrived()
    {
        _patrolInProgress = false;
        _readyAt = Elapsed + PatrolPauseSeconds;
        if (_isClone && ++_cloneCells >= CloneTravelLimit)
            Managers.Object.Despawn(_owner);
    }

    private bool CountCloneCollision()
    {
        if (++_cloneCollisions < CloneCollisionLimit)
            return false;
        Managers.Object.Despawn(_owner);
        return true;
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
            StartDashStep();
    }

    private void EndDash()
    {
        _action = ActionState.DashRecovery;
        _readyAt = Elapsed + DashRecoverySeconds;
    }

    private void BeginSnowWarning()
    {
        Vector2Int start = _stepper.CurrentCell;
        if (!_paths.TryFindNearestPath(start, _isPlayerTerritory, _map.IsWalkableCell, _snowPath))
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
            !_stepper.TryStartStep(target - _stepper.CurrentCell, _snowArrived))
            StunSnowman();
    }

    private void OnSnowArrived()
    {
        if (++_snowIndex < _snowPath.Count)
        {
            StartSnowStep();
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
        else if (_isClone && _map.IsPatternObstacle(_stepper.CurrentCell + _stepper.StepDirection))
        {
            if (!CountCloneCollision())
                _readyAt = Elapsed + PatrolPauseSeconds;
        }
    }
}
