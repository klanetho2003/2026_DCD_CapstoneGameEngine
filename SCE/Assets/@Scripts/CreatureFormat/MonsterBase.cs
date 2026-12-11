using Data;
using System;
using UnityEngine;
using static Define;

/// <summary>몬스터 데이터와 전투 처리를 관리하고 행동 트리로 칸 이동과 라운드 패턴을 실행한다.</summary>
public class MonsterBase : CombatCreature, IMovable, IBehaviorPatternAgent
{
    /// <summary>행동 트리가 새 행동을 시작하지 않는 동안의 태그다.</summary>
    private const ECreatureTag ACTION_LOCK_TAGS = ECreatureTag.UsingSkill | ECreatureTag.Stunned | ECreatureTag.ForceMoving;

    /// <summary>패턴 몬스터가 체크메이트로 보는 막힌 주머니의 최대 칸 수다.</summary>
    private const int CHECKMATE_POCKET_CELLS = 4;

    /// <summary>MonsterData.BehaviorTreeId가 비어 있을 때 쓰는 연속 순찰과 탈출의 기본 트리 Id(트리 JSON의 Addressable 주소)다.</summary>
    public const string DEFAULT_BEHAVIOR_TREE_ID = "Monster_TileDefault";

    /// <summary>
    /// 몬스터 칸 이동의 기본 속도 배율이다 — 1이면 MonsterData MoveSpeed (칸/초) 그대로 간다. 실제 속도 = MoveSpeed × 이 값 × 패턴 배율 (MonsterTileStepper).
    /// 플레이어 쪽 속도 (빙의 대상의 MoveSpeed · Villager 기본 배율 · 가속)와 따로 둔다.
    /// </summary>
    public const float DEFAULT_MOVE_SPEED_WEIGHT = 1f;

    /// <summary>현재 몬스터의 템플릿에서 읽은 전용 데이터다.</summary>
    public MonsterData Data { get; private set; }

    /// <summary>정지 중에도 유지되는 한 칸 출발기의 시선 방향이며 초기 방향은 오른쪽이다.</summary>
    public override Vector2 LookDirection => Stepper != null
        ? (Vector2)Stepper.Facing : Vector2.right;

    /// <summary>몬스터 애니메이션이며 프리팹에 없으면 Init이 이동 애니메이션 (MonsterAnim)을 붙인다.</summary>
    public override BaseCreatureAnim CreatureAnim => GetComponent<BaseCreatureAnim>();

    /// <summary>이번 스폰의 행동 트리(MonsterData.BehaviorTreeId, 비어 있으면 기본 트리)를 매 프레임 갱신하는 실행기다.</summary>
    public BehaviorTreeRunner BehaviorRunner { get; private set; }

    /// <summary>이번 스폰이 쓰는 트리 Id이며 MonsterData.BehaviorTreeId, 비어 있으면 기본 트리 Id다. 행동 트리 편집기가 쓰는 몬스터를 찾을 때 읽는다.</summary>
    public string BehaviorTreeId { get; private set; }

    /// <summary>이번 스폰의 행동 트리 정의이며 읽기에 실패하면 null이고 몬스터는 가만히 있는다.</summary>
    private BehaviorTreeDefinition _behaviorTree;

    /// <summary>실행기를 묶은 생애의 스폰 번호이며 다르면 새 생애로 다시 묶는다.</summary>
    private int _lifeSerial;

    /// <summary>라운드 진행 중에만 흐르는 행동 트리 시계(초)이며 라운드 정지 중에는 기다리기도 멈춘다. 패턴 몬스터는 라운드 경과 시간을 쓴다.</summary>
    private float _behaviorClock;

    /// <summary>패턴 몬스터의 트리를 갱신하는 중인지 나타내며 갱신 안에서 다시 갱신하지 않게 한다.</summary>
    private bool _updatingBehavior;

    /// <summary>타일 중앙 사이의 실제 이동을 담당하는 공통 컴포넌트다.</summary>
    public CreatureMovement Movement { get; private set; }

    /// <summary>한 칸 출발과 도착 결과, 정지 중 시선을 관리하며 행동 트리의 칸 이동 노드가 쓴다.</summary>
    public MonsterTileStepper Stepper { get; private set; }

    /// <summary>성공한 도착 기록과 세 바퀴 순환 뒤의 탈출 단계를 관리하며 행동 트리의 칸 이동 노드가 쓴다.</summary>
    public MonsterEscapeTracker EscapeTracker { get; private set; }

    /// <summary>둘레가 몬스터 땅인지 판정하고 가장 가까운 몬스터 땅 밖 칸까지의 길을 한 칸씩 내주며 행동 트리의 칸 이동 노드가 쓴다.</summary>
    public MonsterTerritorySeeker TerritorySeeker { get; private set; }

    /// <summary>켜진 유인 객체를 향해 가는 동안 행동 트리 대신 한 칸씩 이동시키며 유인 객체(GridLure)가 대상을 정한다.</summary>
    public MonsterLureFollower Lure { get; private set; }

    /// <summary>시간표 구간 반영 · 순찰 · 분열 · 돌진 · 눈덩이 · 체크메이트를 실행하는 이 몬스터의 패턴 동작이며 처음 쓸 때 만든다.</summary>
    public MonsterPatternActions PatternActions => _patternActions ??= new MonsterPatternActions(this);
    private MonsterPatternActions _patternActions;

    /// <summary>스폰 때 자기 트리의 패턴 시간표에서 받은 이번 Stage · 라운드의 시간표이며 없으면 기본값(늘 기본 구간)이다.</summary>
    public MonsterPatternPlan PatternPlan { get; private set; }

    /// <summary>라운드 패턴 시간표를 받았거나 분열체라 행동 트리의 패턴 가지를 따르는지 나타낸다.</summary>
    public bool UsesPatterns => PatternPlan.IsScheduled || (_patternActions != null && _patternActions.IsClone);

    /// <summary>유인 객체를 밟아 끌 수 있는지 나타낸다 — 분열 상태 · 눈덩이로 구르는 중에는 끄지 못한다.</summary>
    public bool CanBeLured => _patternActions == null || _patternActions.CanBeLured;

    /// <summary>패턴 몬스터가 작은 막힌 주머니에 갇혔는지 나타낸다.</summary>
    public bool IsCheckmated => _patternActions != null && _patternActions.IsCheckmated;

    /// <summary>스킬 · 기절 · 강제 이동 중이라 새 행동을 시작하지 않는지 나타내며 유인 이동과 패턴 동작이 읽는다.</summary>
    internal bool HasActionLock => HasTag(ACTION_LOCK_TAGS);

    /// <summary>몬스터의 이동 속도 스탯에서 읽은 기본 월드 이동 속도다.</summary>
    public float MoveSpeed { get { return GetStatValue(EStatType.MoveSpeed).Value; } }

    /// <summary>공통 이동 컴포넌트가 기록하는 몬스터의 실제 이동 방향이다.</summary>
    public Vector2 CacheMoveDirection { get; set; }

    /// <summary>기본 캐릭터와 이동 컴포넌트를 초기화하고 탈출 예고 표시와 이동 애니메이션 (MonsterAnim — 칸 이동에 맞춰 Idle · Locomotion)을 연결한다.</summary>
    public override bool Init()
    {
        if (base.Init() == false)
            return false;

        Movement = GetComponent<CreatureMovement>();
        if (Movement == null)
            Movement = gameObject.AddComponent<CreatureMovement>();
        Stepper = new MonsterTileStepper(this);
        EscapeTracker = new MonsterEscapeTracker(Stepper);
        TerritorySeeker = new MonsterTerritorySeeker(Stepper);
        Lure = new MonsterLureFollower(this);
        BehaviorRunner = new BehaviorTreeRunner(this, BehaviorGameWorld.Instance);
        if (GetComponent<MonsterEscapeIndicator>() == null)
            gameObject.AddComponent<MonsterEscapeIndicator>();
        // anim은 칸 이동에 맞춰 Idle · Locomotion을 고르는 애니메이션이며 프리팹에 없으면 붙인다.
        BaseCreatureAnim anim = GetComponent<BaseCreatureAnim>();
        if (anim == null)
            anim = gameObject.AddComponent<MonsterAnim>();
        anim.SetInfo(this);

        return true;
    }

    /// <summary>템플릿 데이터와 이동 소유자를 연결하고 새 생애의 오른쪽 순찰과 행동 트리를 준비한다.</summary>
    /// <param name="objectID">몬스터를 구성할 템플릿 데이터의 식별자다.</param>
    public override void SetInfo(int objectID)
    {
        base.SetInfo(objectID);

        Data = GetCreatureData<MonsterData>();
        Movement.SetInfo(this);
        ResetTileMovement();

        BehaviorTreeId = Data != null && !string.IsNullOrEmpty(Data.BehaviorTreeId)
            ? Data.BehaviorTreeId : DEFAULT_BEHAVIOR_TREE_ID;
        _behaviorTree = Managers.Behavior.GetDefinition(BehaviorTreeId);
        if (_behaviorTree == null)
            BehaviorRunner.Unbind();
        BehaviorRunner.Start();
    }

    /// <summary>초기화한 몬스터의 행동 트리와 예고 타이머를 게임 시간에 맞춰 갱신한다.</summary>
    private void Update()
    {
        if (_behaviorTree != null)
            UpdateBehavior();
    }

    /// <summary>패턴 동작의 한 칸이 도착했을 때 같은 프레임에 다음 칸을 정하도록 행동을 한 번 더 갱신한다. 트리 갱신 중이면 하지 않는다.</summary>
    internal void ContinueBehavior()
    {
        if (_behaviorTree != null && UsesPatterns && !_updatingBehavior)
            UpdateBehavior();
    }

    /// <summary>스폰 때 이번 Stage · 라운드의 시간표를 자기 트리의 패턴 시간표에서 받는다 — 시간표가 있으면 패턴 몬스터가 되고 다음 갱신에서 체크메이트를 다시 본다.</summary>
    /// <param name="stageId">지금 Stage의 StageId다.</param>
    /// <param name="round">지금 라운드다.</param>
    public void ConfigurePatterns(int stageId, ERound round)
    {
        PatternPlan = BehaviorPatternScheduleDecorator.FindPlan(_behaviorTree, stageId, round);
        if (PatternPlan.IsScheduled)
            PatternActions.InvalidateCheckmate();
    }

    /// <summary>이 몬스터가 칸을 점령했을 때 눈보라 순찰 중이면 그 칸에 눈을 남긴다.</summary>
    /// <param name="cell">점령한 칸이다.</param>
    internal void OnPatternCapture(Vector2Int cell) => _patternActions?.OnCapture(cell);

    /// <summary>풀 반환 시 이전 생애의 순환 기록과 경로, 카운트다운을 비운다.</summary>
    private void OnDisable()
    {
        ResetTileMovement();
    }

    /// <summary>새 생애나 풀 반환, 사망 시 유인 대상과 탈출 기록, 몬스터 땅 밖 찾기의 길과 기억, 한 칸 출발 상태를 비우고 시선을 오른쪽으로 되돌린다.</summary>
    private void ResetTileMovement()
    {
        PatternPlan = default;
        _patternActions?.Reset();
        Lure?.Reset();
        EscapeTracker?.Reset();
        TerritorySeeker?.Reset();
        Stepper?.Reset(true);
    }

    #region Combat Creature
    /// <summary>요청한 공격 주체가 몬스터를 공격할 수 있는 Villager인지 확인한다.</summary>
    /// <param name="objType">공격 주체의 오브젝트 종류다.</param>
    public override bool IsValidTarget(EObjectType objType)
    {
        return objType == EObjectType.Villager;
    }

    /// <summary>현재는 별도 보정 없이 전달된 원본 피해량을 최종 피해량으로 반환한다.</summary>
    /// <param name="damageInfo">원본 피해량과 공격 정보가 담긴 데이터다.</param>
    protected override float CalculateFinalDamage(DamageInfo damageInfo)
    {
        return damageInfo.Amount;
    }

    /// <summary>피해 적용 후 추가 반응을 구현할 확장 지점이며 현재는 추가 처리가 없다.</summary>
    /// <param name="damageInfo">이번 피해의 원본 공격 정보다.</param>
    /// <param name="finalDamage">이번에 실제로 적용한 최종 피해량이다.</param>
    protected override void OnAfterDamageApplied(DamageInfo damageInfo, float finalDamage)
    {
        //throw new System.NotImplementedException();
    }

    /// <summary>몬스터 사망을 기록하며 후속 사망 연출이나 디스폰 처리를 연결할 지점이다.</summary>
    protected override void OnDie()
    {
        Movement.CancelToCurrentCell();
        ResetTileMovement();
        BehaviorRunner.Stop();
        LogPrinter.Log($"[MonsterBase] {Data.prefabName} Died");
        Managers.Object.Despawn(this);
    }
    #endregion

    #region Movable

    /// <summary>몬스터의 방향 입력을 공통 타일 이동 컴포넌트에 전달한다.</summary>
    /// <param name="direction">다음 한 칸 이동에 사용할 방향이며 0이면 연속 이동을 멈춘다.</param>
    /// <param name="speedWeight">다음 한 칸 이동에 적용할 기본 속도의 배율이다.</param>
    public void Move(Vector2 direction, float speedWeight = 1)
    {
        Movement.Move(direction, speedWeight);
    }

    /// <summary>몬스터의 인접 타일 목적지와 완료 콜백을 공통 이동 컴포넌트에 전달한다.</summary>
    /// <param name="destination">이동할 인접 타일에 포함되는 월드 좌표다.</param>
    /// <param name="speedWeight">이번 한 칸 이동에 적용할 기본 속도의 배율이다.</param>
    /// <param name="onComplete">목적지에 실제로 도착한 뒤 실행할 콜백이다.</param>
    public void ForceMoveTo(Vector2 destination, float speedWeight = 1, Action onComplete = null)
    {
        Movement.ForceMoveTo(destination, speedWeight, onComplete);
    }

    /// <summary>지정 시간 동안 강제 이동하는 확장 지점이며 아직 구현되지 않았다.</summary>
    /// <param name="direction">강제 이동에 사용할 방향이다.</param>
    /// <param name="duration">강제 이동을 유지할 시간이다.</param>
    /// <param name="speedWeight">강제 이동에 적용할 기본 속도의 배율이다.</param>
    /// <param name="onComplete">강제 이동 완료 후 실행할 콜백이다.</param>
    public void ForceMoveFor(Vector2 direction, float duration, float speedWeight = 1, Action onComplete = null)
    {
        throw new NotImplementedException();
    }

    /// <summary>강제 이동 중단을 구현할 확장 지점이며 아직 구현되지 않았다.</summary>
    /// <param name="onComplete">강제 이동 중단 후 실행할 콜백이다.</param>
    public void StopForceMove(Action onComplete = null)
    {
        throw new NotImplementedException();
    }
    #endregion

    #region 행동 트리 (IBehaviorTileAgent)
    /// <summary>
    /// 사망이나 라운드 정지 중에는 진행 중인 한 칸을 칸 중앙으로 되돌리고 트리 시계와 예고 시간을 멈춘다. 새 생애면 실행기를 묶는다.
    /// 패턴 몬스터는 패턴 갱신 (UpdatePatternBehavior)을 하고, 그 밖은 맵 배치가 바뀌면 탈출 기록을 비운 뒤, 켜진 유인 객체를 따라가는 중이면 트리 대신 유인 이동을, 아니면 예고 시간과 트리를 갱신한다.
    /// </summary>
    private void UpdateBehavior()
    {
        if (IsDead || Managers.Stage.Phase != EStagePhase.Playing)
        {
            Stepper.Cancel();
            return;
        }
        if (_lifeSerial != SpawnSerial)
        {
            // 스폰 번호는 SetInfo 뒤에 매겨지므로 첫 갱신에서 이 생애의 처음 상태로 묶는다.
            _lifeSerial = SpawnSerial;
            BehaviorRunner.Bind(_behaviorTree);
        }
        if (UsesPatterns)
        {
            UpdatePatternBehavior();
            return;
        }
        if (EscapeTracker.IsTraversalStale)
        {
            // 맵의 정적 배치가 바뀌면 진행 중인 한 칸을 칸 중앙으로 되돌리고 탈출 기록을 비운다 (시선은 그대로).
            Stepper.Cancel();
            EscapeTracker.Reset();
        }
        if (Lure.Tick(HasActionLock))
            return; // 유인 이동 중 — 행동 트리 시계 · 탈출 예고 시간은 멈춘다
        EscapeTracker.TickPreparation(Time.deltaTime);
        _behaviorClock += Time.deltaTime;
        BehaviorRunner.Tick(_behaviorClock);
    }

    /// <summary>
    /// 패턴 몬스터의 갱신 — 칸이 없으면 쉰다. 기절 상태를 반영하고 (기절하면 진행 중인 돌진 · 박스 목표 돌진 · 눈덩이를 멈춘다), 체크메이트를 다시 보고, 분열 상태가 아니면 맵 배치가 바뀐 탈출 기록을 비우며 (최근 순환을 남길지는 트리의 패턴 시간표 설정), 도착 없이 끝난 한 칸을 처리한다.
    /// 유인 이동 중이면 트리 대신 유인 이동을 한다. 분열 · 돌진 · 눈덩이 중이 아니면 (한 칸을 기다리지 않을 때) 시간표의 지금 구간을 따르고 켜진 유인을 맡을지 본 뒤,
    /// 탈출 예고 시간을 줄이고 트리를 라운드 시계로 갱신한다.
    /// </summary>
    private void UpdatePatternBehavior()
    {
        if (!Movement.HasCell)
            return;
        MonsterPatternActions patterns = PatternActions;
        float deltaTime = patterns.BeginTick();
        patterns.UpdateStun(HasTag(ECreatureTag.Stunned));
        patterns.UpdateCheckmate(CHECKMATE_POCKET_CELLS);
        if (!patterns.IsSplitForm && EscapeTracker.IsTraversalStale)
            EscapeTracker.Reset(keepRecentCycle: BehaviorPatternScheduleDecorator.KeepsRecentCycle(_behaviorTree));
        if (Stepper.TryConsumeCancelled())
            patterns.OnStepCancelled();
        if (!UsesPatterns)
            return; // 분열체가 충돌 한도에 닿아 사라졌다

        bool actionLocked = HasActionLock;
        if (Lure.IsEngaged && Lure.Tick(actionLocked))
            return; // 유인 이동 중 — 트리 · 탈출 예고 시간은 멈춘다
        bool canChange = !patterns.IsSplitForm && !patterns.IsAtomic;
        if (canChange && !Stepper.IsAwaitingArrival)
            patterns.ApplySchedule();
        if (canChange && Lure.Tick(actionLocked))
            return;
        EscapeTracker.TickPreparation(deltaTime);
        // 트리 갱신 안에서 출발한 한 칸이 곧바로 도착을 알려도 실행기를 다시 부르지 않는다 (ContinueBehavior).
        _updatingBehavior = true;
        BehaviorRunner.Tick(Managers.Stage.RoundElapsedSeconds);
        _updatingBehavior = false;
    }

    /// <summary>행동 트리 노드가 읽는 몬스터의 월드 위치다.</summary>
    Vector2 IBehaviorAgent.Position => transform.position;

    /// <summary>
    /// 스킬, 기절, 강제 이동 중에는 행동 트리가 새 행동을 시작하지 않는다.
    /// 패턴 몬스터는 잠금을 패턴 동작이 처리해 실행기는 잠금을 보지 않는다 — 기절하면 진행 중인 돌진 · 박스 목표 돌진 · 눈덩이를 멈추고 (MonsterPatternActions.UpdateStun), 잠금 중에도 구간과 가지는 바뀌고, 새 한 칸만 출발하지 않으며, 진행 중인 한 칸은 끝까지 간다.
    /// </summary>
    bool IBehaviorAgent.IsActionLocked => !UsesPatterns && HasActionLock;

    /// <summary>행동 트리가 이동을 멈출 때 진행 중인 한 칸을 취소하고 선점한 칸 중앙에 정렬한다.</summary>
    void IBehaviorAgent.StopMoving()
    {
        Stepper.Cancel();
    }

    /// <summary>몬스터 데이터에서 읽는 Blackboard 처음 값 출처가 아직 없어 항상 거짓이다.</summary>
    /// <param name="seed">Blackboard 키가 밝힌 처음 값 출처다.</param>
    /// <param name="value">찾지 못하면 0이다.</param>
    bool IBehaviorAgent.TryGetIntSeed(string seed, out int value)
    {
        value = 0;
        return false;
    }

#if UNITY_EDITOR
    /// <summary>
    /// 편집기 — Play 중 저장한 트리를 다시 읽었을 때 (BehaviorManager.ReloadTree가 몬스터마다 부른다). 이 몬스터의 트리 Id(BehaviorTreeId)가 treeId면 이번 스폰의 트리를 새 정의로 바꾸고,
    /// 생애를 시작했으면 실행기를 다시 묶는다 (노드 칸 · Blackboard 처음 값 · 루트부터 — 새 생애의 묶기와 같다, 탈출 기록 · 시선은 그대로). 실행기가 실행 중이었으면 진행 중인 한 칸을 칸 중앙으로 되돌리고,
    /// 멈춰 있던 실행기 (죽음)는 멈춘 채 둔다. 바꿨으면 true. O(칸 수 + 키 수)
    /// </summary>
    /// <param name="treeId">다시 읽은 트리 Id다.</param>
    /// <param name="definition">이 몬스터의 트리 Id로 찾은 새 정의다.</param>
    public bool ReloadBehaviorTree(string treeId, BehaviorTreeDefinition definition)
    {
        if (definition == null || !string.Equals(BehaviorTreeId, treeId, StringComparison.Ordinal))
            return false;
        _behaviorTree = definition;
        if (_lifeSerial != SpawnSerial)
            return true; // 첫 갱신이 새 정의로 묶는다
        bool stopped = BehaviorRunner.IsStopped;
        if (!stopped)
            Stepper.Cancel();
        BehaviorRunner.Bind(definition);
        if (stopped)
            BehaviorRunner.Stop();
        return true;
    }
#endif
    #endregion
}
