using System;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// 패턴 순찰 — 이 가지가 이어지는 동안 한 칸씩 순찰한다 (끝나지 않는다 — 조건이 바뀌어 끊길 때까지).
/// pauseSeconds가 0보다 크면 한 칸 도착 · 분열 뒤 그만큼 쉬고 (0이면 쉬지 않는다), split이면 체크메이트가 아니고 쿨다운이 끝났을 때 앞 칸이 박스면 분열한다.
/// 탈출 차례면 탈출 한 칸, 아니면 정면 → 오른쪽 → 뒤 → 왼쪽 가운데 처음 들어갈 수 있는 칸으로 간다. 막히면 retrySeconds 뒤에 다시 정한다.
/// leaveSnow면 이 순찰이 점령하는 칸에 눈을 남긴다. 한 칸이 도착하면 같은 프레임에 다음 칸을 정한다 (MonsterPatternActions).
/// 매 평가 갱신한다 — 트리 설정 tickInterval이 0이어야 매 프레임 정한다. 끊기면 진행 중인 한 칸이 끝날 때까지 미룬다
/// </summary>
[Serializable]
[BehaviorNode("PatternPatrol", "패턴 순찰", "한 칸씩 순찰 — 도착 뒤 쉬기 · 분열 · 탈출 · 눈 남기기. 끝나지 않는다", Category = "Pattern")]
public sealed class BehaviorPatternPatrolTask : BehaviorTask
{
    /// <summary>한 칸 도착 · 분열 뒤 쉬는 시간 (초) — 0이면 쉬지 않는다</summary>
    [JsonProperty("pauseSeconds")] public BehaviorFloat PauseSeconds = new BehaviorFloat(0.2f);

    /// <summary>네 방향이 막혔거나 출발하지 못했을 때 다시 정하기까지의 시간 (초)</summary>
    [JsonProperty("retrySeconds")] public BehaviorFloat RetrySeconds = new BehaviorFloat(0.2f);

    /// <summary>이 순찰이 점령하는 칸에 눈을 남긴다 (플레이어가 두 번 밟아야 뺏는다)</summary>
    [JsonProperty("leaveSnow")] public bool LeaveSnow;

    /// <summary>앞 칸이 박스면 분열한다 — 체크메이트가 아니고 쿨다운이 끝났을 때</summary>
    [JsonProperty("split")] public bool Split;

    /// <summary>분열한 뒤 다시 분열하기까지의 시간 (초) — split일 때만 쓴다</summary>
    [JsonProperty("splitCooldownSeconds")] public BehaviorFloat SplitCooldownSeconds = new BehaviorFloat(8f);

    public override void Compile(BehaviorCompileContext context)
    {
        context.Resolve(ref PauseSeconds, "pauseSeconds");
        context.Resolve(ref RetrySeconds, "retrySeconds");
        context.Resolve(ref SplitCooldownSeconds, "splitCooldownSeconds");
        BehaviorPatternChecks.NotNegative(context, PauseSeconds, "pauseSeconds");
        BehaviorPatternChecks.NotNegative(context, RetrySeconds, "retrySeconds");
        BehaviorPatternChecks.NotNegative(context, SplitCooldownSeconds, "splitCooldownSeconds");
    }

    public override EBehaviorStatus OnStart(BehaviorTreeRunner runner)
    {
        return OnUpdate(runner);
    }

    public override EBehaviorStatus OnUpdate(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) == false)
            return EBehaviorStatus.Failure;
        if (actions.IsReady())
            actions.Patrol(PauseSeconds.Get(runner), RetrySeconds.Get(runner), LeaveSnow, Split, SplitCooldownSeconds.Get(runner));
        return EBehaviorStatus.Running;
    }

    public override EBehaviorAbortResult OnAbort(BehaviorTreeRunner runner)
    {
        return BehaviorPatternChecks.WaitForStep(runner);
    }

    public override EBehaviorAbortResult OnAbortUpdate(BehaviorTreeRunner runner)
    {
        return BehaviorPatternChecks.WaitForStep(runner);
    }

#if UNITY_EDITOR
    public override string UnusedFieldReason(string field, BehaviorBlackboardKey[] keys)
    {
        if (field == "splitCooldownSeconds" && Split == false && BehaviorPatternChecks.IsPlainValue(SplitCooldownSeconds))
            return "split을 켰을 때만 쓴다";
        return base.UnusedFieldReason(field, keys);
    }
#endif
}

/// <summary>
/// 분열 순찰 — 분열 상태 (반 크기)로 한 칸씩 순찰한다 (끝나지 않는다). 한 칸 도착 뒤 pauseSeconds 쉬고, 정면이 막힌 칸 (벽 · 박스 · 플레이어)이면 충돌로 센다.
/// 분열 상태로 travelCells칸을 가거나 collisionLimit번 부딪히면 분열을 끝낸다 — 분열체는 사라지고 본체는 원래 크기로 돌아간다. 막히면 retrySeconds 뒤에 다시 정한다.
/// 매 평가 갱신한다. 끊기면 진행 중인 한 칸이 끝날 때까지 미룬다
/// </summary>
[Serializable]
[BehaviorNode("PatternSplitPatrol", "분열 순찰", "분열 상태로 한 칸씩 순찰 — travelCells칸을 가거나 collisionLimit번 부딪히면 분열을 끝낸다", Category = "Pattern")]
public sealed class BehaviorPatternSplitPatrolTask : BehaviorTask
{
    /// <summary>한 칸 도착 뒤 쉬는 시간 (초) — 0이면 쉬지 않는다</summary>
    [JsonProperty("pauseSeconds")] public BehaviorFloat PauseSeconds = new BehaviorFloat(0.2f);

    /// <summary>네 방향이 막혔거나 출발하지 못했을 때 다시 정하기까지의 시간 (초)</summary>
    [JsonProperty("retrySeconds")] public BehaviorFloat RetrySeconds = new BehaviorFloat(0.2f);

    /// <summary>분열 상태로 갈 수 있는 칸 수 (분열한 칸 포함)</summary>
    [JsonProperty("travelCells")] public BehaviorInt TravelCells = new BehaviorInt(15);

    /// <summary>분열 상태로 견디는 충돌 횟수</summary>
    [JsonProperty("collisionLimit")] public BehaviorInt CollisionLimit = new BehaviorInt(3);

    public override void Compile(BehaviorCompileContext context)
    {
        context.Resolve(ref PauseSeconds, "pauseSeconds");
        context.Resolve(ref RetrySeconds, "retrySeconds");
        context.Resolve(ref TravelCells, "travelCells");
        context.Resolve(ref CollisionLimit, "collisionLimit");
        BehaviorPatternChecks.NotNegative(context, PauseSeconds, "pauseSeconds");
        BehaviorPatternChecks.NotNegative(context, RetrySeconds, "retrySeconds");
        BehaviorPatternChecks.Positive(context, TravelCells, "travelCells");
        BehaviorPatternChecks.Positive(context, CollisionLimit, "collisionLimit");
    }

    public override EBehaviorStatus OnStart(BehaviorTreeRunner runner)
    {
        return OnUpdate(runner);
    }

    public override EBehaviorStatus OnUpdate(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) == false)
            return EBehaviorStatus.Failure;
        if (actions.IsReady())
            actions.PatrolSplitForm(PauseSeconds.Get(runner), RetrySeconds.Get(runner), TravelCells.Get(runner), CollisionLimit.Get(runner));
        return EBehaviorStatus.Running;
    }

    public override EBehaviorAbortResult OnAbort(BehaviorTreeRunner runner)
    {
        return BehaviorPatternChecks.WaitForStep(runner);
    }

    public override EBehaviorAbortResult OnAbortUpdate(BehaviorTreeRunner runner)
    {
        return BehaviorPatternChecks.WaitForStep(runner);
    }
}

/// <summary>
/// 돌진 — 시간표 구간 하나에서 count번까지 돌진한다. 상하좌우의 막힌 칸 (벽 · 맵 밖 · 영역 밖 · 박스)을 피하는 방향으로 돌아서서 telegraphSeconds초 화살표를 보인 뒤 cells칸을 speedMultiplier배 속도로 가고,
/// 방향은 막힌 칸의 반대쪽 가운데 열린 쪽, 반대쪽도 모두 막혔으면 (통로) 열린 쪽을 앞 · 오른쪽 · 왼쪽 · 뒤 차례로 고르고, 막힌 칸이 없거나 네 면이 막혔으면 바라보는 방향이다 (MonsterPatternActions.ChooseDashDirection).
/// 막히면 방향을 바꾸지 않고 그 자리에서 끝난다 (남은 칸은 버린다). 끝나면 recoverySeconds 쉬고 다음 돌진을 한다.
/// 이번 구간의 count번째 돌진이 끝나면 성공하고, 이번 구간에 이미 count번 했으면 들어오자마자 실패한다 (Selector는 다음 가지로 넘어간다). count가 0이면 끝나지 않는다.
/// 돌진 수는 몸이 구간마다 센다 (MonsterPatternActions.DashesInSegment) — 다른 가지가 끼어들었다 돌아와도 이어서 세고, 같은 구간이 이어지면 하나로 본다.
/// 돌진을 시작하는 실행은 순찰 순환 · 탈출 기록을 비운다. 돌진 중에는 구간이 바뀌지 않는다 (패턴 구간은 돌진이 끝난 뒤 바뀐다). 매 평가 갱신한다. 끊기면 돌진이 끝날 때까지 미룬다.
/// 예고 · 돌진 중에 몬스터가 기절하면 (공 · 유인 · 유성 · 폭탄) 그 돌진을 멈추고 (돌진 수에는 센다), 회복 시간은 기절이 끝난 뒤부터 센다 (MonsterPatternActions.UpdateStun).
/// 칸 0: Int0 이번 실행에서 돌진을 시작했으면 1
/// </summary>
[Serializable]
[BehaviorNode("PatternDash", "돌진", "상하좌우의 벽 · 박스를 피하는 방향으로 예고 뒤 cells칸을 빠르게 돌진하고 (막히면 방향을 바꾸지 않고 그 자리에서 멈춘다) 회복 뒤 되풀이 — 막힌 칸이 없거나 네 면이 막혔으면 바라보는 방향. 구간마다 count번 하면 끝난다 (0이면 끝나지 않는다)", Category = "Pattern")]
public sealed class BehaviorPatternDashTask : BehaviorTask
{
    [Tooltip("돌진할 칸 수 — 1 이상. 막히면 방향을 바꾸지 않고 남은 칸은 버린다")]
    [JsonProperty("cells")] public BehaviorInt Cells = new BehaviorInt(7);

    [Tooltip("차징 시간 (초) — 돌진하기로 한 뒤 화살표를 보이며 제자리에서 기다리는 시간. 끝나면 출발한다 (기절 등으로 묶여 있으면 풀린 뒤). 0 이상")]
    [JsonProperty("telegraphSeconds")] public BehaviorFloat TelegraphSeconds = new BehaviorFloat(1f);

    [Tooltip("돌진 속도 배율 — 0보다 커야 한다. 1이면 이 몬스터의 평소 이동 속도 (MonsterData MoveSpeed, 칸/초)와 같다")]
    [JsonProperty("speedMultiplier")] public BehaviorFloat SpeedMultiplier = new BehaviorFloat(3f);

    [Tooltip("회복 시간 (초) — 돌진이 끝난 뒤 다음 행동 (다음 돌진 포함)을 시작하기까지 쉬는 시간. 0 이상")]
    [JsonProperty("recoverySeconds")] public BehaviorFloat RecoverySeconds = new BehaviorFloat(0.5f);

    [Tooltip("돌진 횟수 — 시간표 구간 하나에서 시작할 돌진 수. 다 하면 이 노드가 끝난다 (마지막 돌진이 끝나면 성공, 그 구간에 다시 들어오면 실패). 0이면 끝나지 않는다 (구간이 바뀔 때까지 되풀이)")]
    [JsonProperty("count")] public BehaviorInt Count = new BehaviorInt(3);

    public override int MemorySlotCount => 1;

    public override void Compile(BehaviorCompileContext context)
    {
        context.Resolve(ref Cells, "cells");
        context.Resolve(ref TelegraphSeconds, "telegraphSeconds");
        context.Resolve(ref SpeedMultiplier, "speedMultiplier");
        context.Resolve(ref RecoverySeconds, "recoverySeconds");
        context.Resolve(ref Count, "count");
        BehaviorPatternChecks.Positive(context, Cells, "cells");
        BehaviorPatternChecks.NotNegative(context, TelegraphSeconds, "telegraphSeconds");
        BehaviorPatternChecks.Positive(context, SpeedMultiplier, "speedMultiplier");
        BehaviorPatternChecks.NotNegative(context, RecoverySeconds, "recoverySeconds");
        BehaviorPatternChecks.NotNegative(context, Count, "count");
    }

    public override EBehaviorStatus OnStart(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) &&
            BehaviorPatternChecks.IsSegmentCountUsedUp(Count, runner, actions))
            return EBehaviorStatus.Failure;
        if (runner.Agent is IBehaviorPatternAgent agent && agent.UsesPatterns)
            agent.EscapeTracker.Reset();
        runner.Memory(this).Int0 = 0;
        return OnUpdate(runner);
    }

    /// <summary>돌진 중이면 기다리고, 이번 구간의 돌진 수를 다 썼으면 끝 (이번 실행에서 돌진했으면 성공), 아니면 지난 행동의 기다림이 끝났을 때 다음 돌진을 시작한다</summary>
    public override EBehaviorStatus OnUpdate(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) == false)
            return EBehaviorStatus.Failure;
        if (actions.TickDash() == false)
            return EBehaviorStatus.Running;
        ref BehaviorNodeMemory memory = ref runner.Memory(this);
        if (BehaviorPatternChecks.IsSegmentCountUsedUp(Count, runner, actions))
            return memory.Int0 == 1 ? EBehaviorStatus.Success : EBehaviorStatus.Failure;
        if (actions.IsReady())
        {
            actions.BeginDash(Cells.Get(runner), TelegraphSeconds.Get(runner), SpeedMultiplier.Get(runner), RecoverySeconds.Get(runner));
            memory.Int0 = 1;
        }
        return EBehaviorStatus.Running;
    }

    public override EBehaviorAbortResult OnAbort(BehaviorTreeRunner runner)
    {
        return BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) && actions.IsDashing
            ? EBehaviorAbortResult.Pending : EBehaviorAbortResult.Done;
    }

    public override EBehaviorAbortResult OnAbortUpdate(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) == false)
            return EBehaviorAbortResult.Done;
        return actions.TickDash() ? EBehaviorAbortResult.Done : EBehaviorAbortResult.Pending;
    }
}

/// <summary>
/// 박스 목표 돌진 — 시간표 구간 하나에서 count번까지 돌진한다 (돌진 수는 돌진 노드와 함께 몸이 구간마다 센다).
/// 돌진할 차례 (구간이 시작될 때 · 지난 돌진이 멈추고 cooldownSeconds가 지났을 때 가운데 늦은 때)가 되면 한 칸 움직일 차례에 예고를 시작한다 —
/// 바라보는 방향 일직선 boxMinCells~boxMaxCells칸에 박스가 보이면 그쪽, 아니면 돌진 노드와 같이 상하좌우의 막힌 칸 (벽 · 맵 밖 · 영역 밖 · 박스)을 피하는 방향으로 돌아선다.
/// telegraphSeconds초 동안 범위 칸과 예상 실점을 보이고 (박스가 밀리거나 땅 주인이 바뀌면 다시 센다), 가운데 줄을 speedMultiplier배 속도로 간다.
/// 들어간 칸과 그 양옆 sideCells칸은 들어가는 순간 몬스터 땅이 된다. 바로 앞이 박스 · 벽 · 맵 끝이면 부딪혀 돌진을 끝내고 stunSeconds 동안 공 · 유인과 같은 기절 상태가 되며 (맵에 알린다),
/// 다른 몬스터 등에 막히면 stiffSeconds 경직, cells칸을 다 가면 restSeconds 숨 고르기로 멈춘다.
/// 예고 · 돌진 · 멈춤 중에 몬스터가 기절하면 (공 · 유인 · 유성 · 폭탄) 그 돌진을 멈추고 (돌진 수에는 센다), 쿨다운은 기절이 끝난 뒤부터 센다 (멈춤 중이었으면 멈춤과 기절이 모두 끝난 뒤부터, MonsterPatternActions.UpdateStun).
/// 돌진 사이 (cooldownSeconds)에는 자리 찾기를 한다 — boxMinCells~boxMaxCells칸 앞 일직선에 벽 없이 박스가 보이는 칸이면 그 박스 쪽을 바라보고 제자리에서 기다리고, 아니면 그런 칸 가운데 가장 가까운 칸으로 한 칸 간다. 그런 칸이 없으면 순찰 한 칸.
/// 이번 구간의 count번째 돌진이 끝나면 성공하고, 이미 count번 했으면 들어오자마자 실패한다. count가 0이면 끝나지 않는다.
/// 돌진을 시작할 때 탈출 기록을 비운다. 예고 · 돌진 · 멈춤 중에는 구간이 바뀌지 않는다. 매 평가 갱신한다. 끊기면 돌진이 끝날 때까지 (순찰 · 자리 찾기 한 칸이면 그 칸이 끝날 때까지) 미룬다.
/// 칸 0: Int0 이번 실행에서 돌진을 시작했으면 1
/// </summary>
[Serializable]
[BehaviorNode("PatternBoxDash", "박스 목표 돌진", "cooldownSeconds마다 예고 뒤 돌진 — 바라보는 방향 일직선에 박스가 보이면 그쪽, 아니면 상하좌우의 벽 · 박스를 피하는 방향 (막힌 칸이 없거나 네 면이 막혔으면 바라보는 방향). 박스 · 벽에 부딪히면 기절 (기절하면 진행 중인 돌진은 멈춘다). 돌진 사이에는 박스가 일직선에 보이는 자리로 가서 그쪽을 보고 기다린다. 구간마다 count번 하면 끝난다 (0이면 끝나지 않는다)", Category = "Pattern")]
public sealed class BehaviorPatternBoxDashTask : BehaviorTask
{
    [Tooltip("돌진할 최대 칸 수 (가운데 줄 길이) — 1 이상. 벽 · 맵 끝 · 박스를 만나면 그 앞에서 멈춘다")]
    [JsonProperty("cells")] public BehaviorInt Cells = new BehaviorInt(8);

    [Tooltip("범위의 옆 폭 — 가운데 줄의 각 칸에서 좌우로 넓힐 칸 수 (2면 폭 5칸). 벽 · 박스를 만나면 그쪽으로 더 넓히지 않는다. 0 이상")]
    [JsonProperty("sideCells")] public BehaviorInt SideCells = new BehaviorInt(2);

    [Tooltip("예고 시간 (초) — 돌진 방향으로 돌아서서 제자리에서 그 범위와 예상 실점을 보이는 시간. 방향은 바뀌지 않고 취소되지 않는다. 0 이상")]
    [JsonProperty("telegraphSeconds")] public BehaviorFloat TelegraphSeconds = new BehaviorFloat(2.5f);

    [Tooltip("돌진 속도 배율 — 0보다 커야 한다. 1이면 이 몬스터의 평소 이동 속도 (MonsterData MoveSpeed, 칸/초)와 같다")]
    [JsonProperty("speedMultiplier")] public BehaviorFloat SpeedMultiplier = new BehaviorFloat(3f);

    [Tooltip("자리 찾기 — 박스까지의 가장 가까운 거리 (칸). 이 거리부터 boxMaxCells까지 일직선에 벽 없이 박스가 보이는 칸으로 간다. 1 이상, boxMaxCells 이하")]
    [JsonProperty("boxMinCells")] public BehaviorInt BoxMinCells = new BehaviorInt(5);

    [Tooltip("자리 찾기 — 박스까지의 가장 먼 거리 (칸). boxMinCells 이상, cells + 1 이하 (더 멀면 돌진이 박스에 닿지 못한다)")]
    [JsonProperty("boxMaxCells")] public BehaviorInt BoxMaxCells = new BehaviorInt(8);

    [Tooltip("바로 앞 박스 · 벽 · 맵 끝에 부딪혔을 때 기절하는 시간 (초) — 돌진을 끝내고 공 · 유인과 같은 기절 상태가 되어 그동안 움직이지 않는다. 쿨다운은 기절이 끝난 뒤부터 센다. 0이면 기절하지 않는다. 0 이상")]
    [JsonProperty("stunSeconds")] public BehaviorFloat StunSeconds = new BehaviorFloat(2f);

    [Tooltip("다른 몬스터 등에 막혔을 때 (출발하지 못했거나 한 칸이 도착 없이 끝남) 멈추는 시간 (초) — 0 이상")]
    [JsonProperty("stiffSeconds")] public BehaviorFloat StiffSeconds = new BehaviorFloat(0.75f);

    [Tooltip("cells칸을 다 갔을 때 숨 고르는 시간 (초) — 0 이상")]
    [JsonProperty("restSeconds")] public BehaviorFloat RestSeconds = new BehaviorFloat(0.5f);

    [Tooltip("돌진 사이 시간 (초) — 멈춤 (경직 · 숨 고르기)이나 기절이 끝나고 이만큼 지나면 다음 돌진. 그동안 자리 찾기 · 순찰한다. 구간이 시작될 때 이 시간이 지나 있으면 바로 첫 돌진. 0 이상")]
    [JsonProperty("cooldownSeconds")] public BehaviorFloat CooldownSeconds = new BehaviorFloat(6f);

    [Tooltip("돌진 횟수 — 시간표 구간 하나에서 시작할 돌진 수 (돌진 노드와 함께 센다). 다 하면 이 노드가 끝난다 (마지막 돌진이 끝나면 성공, 그 구간에 다시 들어오면 실패). 0이면 끝나지 않는다 (구간이 바뀔 때까지 되풀이)")]
    [JsonProperty("count")] public BehaviorInt Count = new BehaviorInt(3);

    [Tooltip("순찰 · 자리 찾기 한 칸 도착 뒤 쉬는 시간 (초) — 0이면 쉬지 않는다. 쉬는 동안에는 돌진도 시작하지 않는다")]
    [JsonProperty("pauseSeconds")] public BehaviorFloat PauseSeconds = new BehaviorFloat(0.2f);

    [Tooltip("순찰 · 자리 찾기 한 칸이 막혔을 때 다시 정하기까지의 시간 (초) — 0 이상")]
    [JsonProperty("retrySeconds")] public BehaviorFloat RetrySeconds = new BehaviorFloat(0.2f);

    public override int MemorySlotCount => 1;

    public override void Compile(BehaviorCompileContext context)
    {
        context.Resolve(ref Cells, "cells");
        context.Resolve(ref SideCells, "sideCells");
        context.Resolve(ref TelegraphSeconds, "telegraphSeconds");
        context.Resolve(ref SpeedMultiplier, "speedMultiplier");
        context.Resolve(ref BoxMinCells, "boxMinCells");
        context.Resolve(ref BoxMaxCells, "boxMaxCells");
        context.Resolve(ref StunSeconds, "stunSeconds");
        context.Resolve(ref StiffSeconds, "stiffSeconds");
        context.Resolve(ref RestSeconds, "restSeconds");
        context.Resolve(ref CooldownSeconds, "cooldownSeconds");
        context.Resolve(ref Count, "count");
        context.Resolve(ref PauseSeconds, "pauseSeconds");
        context.Resolve(ref RetrySeconds, "retrySeconds");
        BehaviorPatternChecks.Positive(context, Cells, "cells");
        BehaviorPatternChecks.NotNegative(context, SideCells, "sideCells");
        BehaviorPatternChecks.NotNegative(context, TelegraphSeconds, "telegraphSeconds");
        BehaviorPatternChecks.Positive(context, SpeedMultiplier, "speedMultiplier");
        BehaviorPatternChecks.Positive(context, BoxMinCells, "boxMinCells");
        BehaviorPatternChecks.Positive(context, BoxMaxCells, "boxMaxCells");
        BehaviorPatternChecks.NotNegative(context, StunSeconds, "stunSeconds");
        BehaviorPatternChecks.NotNegative(context, StiffSeconds, "stiffSeconds");
        BehaviorPatternChecks.NotNegative(context, RestSeconds, "restSeconds");
        BehaviorPatternChecks.NotNegative(context, CooldownSeconds, "cooldownSeconds");
        BehaviorPatternChecks.NotNegative(context, Count, "count");
        BehaviorPatternChecks.NotNegative(context, PauseSeconds, "pauseSeconds");
        BehaviorPatternChecks.NotNegative(context, RetrySeconds, "retrySeconds");
        if (BoxMinCells.UsesKey == false && BoxMaxCells.UsesKey == false && BoxMaxCells.Value < BoxMinCells.Value)
            context.Error("boxMaxCells", "boxMinCells 이상이어야 한다");
        if (Cells.UsesKey == false && BoxMaxCells.UsesKey == false && BoxMaxCells.Value > Cells.Value + 1)
            context.Error("boxMaxCells", "cells + 1 이하여야 한다 — 더 먼 박스에는 닿지 못한다");
    }

    public override EBehaviorStatus OnStart(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) &&
            BehaviorPatternChecks.IsSegmentCountUsedUp(Count, runner, actions))
            return EBehaviorStatus.Failure;
        runner.Memory(this).Int0 = 0;
        return OnUpdate(runner);
    }

    /// <summary>돌진 중이면 이어 가고, 이번 구간의 돌진 수를 다 썼으면 끝 (이번 실행에서 돌진했으면 성공). 아니면 한 칸 움직일 차례에 돌진할 차례면 돌진하고, 아니면 자리 찾기 · 순찰 가운데 하나를 한다</summary>
    public override EBehaviorStatus OnUpdate(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) == false)
            return EBehaviorStatus.Failure;
        if (actions.TickBoxDash() == false)
            return EBehaviorStatus.Running;
        ref BehaviorNodeMemory memory = ref runner.Memory(this);
        if (BehaviorPatternChecks.IsSegmentCountUsedUp(Count, runner, actions))
            return memory.Int0 == 1 ? EBehaviorStatus.Success : EBehaviorStatus.Failure;
        if (actions.IsReady() == false || actions.IsPatrolPausing(PauseSeconds.Get(runner)))
            return EBehaviorStatus.Running;

        MonsterBoxDashSettings settings = ReadSettings(runner);
        if (actions.IsBoxDashReady)
        {
            actions.BeginBoxDash(settings);
            memory.Int0 = 1;
            return EBehaviorStatus.Running;
        }
        if (actions.TrySeekBoxDashSpot(settings))
            return EBehaviorStatus.Running;
        actions.Patrol(settings.PauseSeconds, settings.RetrySeconds, false, false, 0f);
        return EBehaviorStatus.Running;
    }

    /// <summary>노드 값 (키면 Blackboard 값)을 한 번에 읽는다 — 키 값이 범위를 벗어나면 가장 가까운 쓸 수 있는 값으로 고친다 (MonsterBoxDashSettings)</summary>
    private MonsterBoxDashSettings ReadSettings(BehaviorTreeRunner runner)
    {
        return new MonsterBoxDashSettings(Cells.Get(runner), SideCells.Get(runner), BoxMinCells.Get(runner), BoxMaxCells.Get(runner),
            TelegraphSeconds.Get(runner), SpeedMultiplier.Get(runner), CooldownSeconds.Get(runner), StunSeconds.Get(runner),
            StiffSeconds.Get(runner), RestSeconds.Get(runner), PauseSeconds.Get(runner), RetrySeconds.Get(runner));
    }

    public override EBehaviorAbortResult OnAbort(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) && actions.IsBoxDashing)
            return EBehaviorAbortResult.Pending;
        return BehaviorPatternChecks.WaitForStep(runner);
    }

    public override EBehaviorAbortResult OnAbortUpdate(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) && actions.TickBoxDash() == false)
            return EBehaviorAbortResult.Pending;
        return BehaviorPatternChecks.WaitForStep(runner);
    }
}

/// <summary>
/// 눈덩이 — 이 가지가 이어지는 동안 눈덩이를 되풀이한다 (끝나지 않는다). 지금 칸 둘레 squareSize칸 사각형 밖의 가장 가까운 플레이어 땅까지 길을 telegraphSeconds초 보인다.
/// 예고가 끝나면 speedMultiplier배 속도로 굴러가며, 길의 다음 칸이 박스 · 벽이면 부딪혀 눈덩이를 끝내고 stunSeconds 동안 공 · 유인과 같은 기절 상태가 된다 (돌진과 같음, 맵에 알린다).
/// 다른 몬스터 등에 막히면 stunSeconds초 그 자리에 선다 (끝난 프레임에는 시간표만 다시 본다). 플레이어는 길을 막지 않는다.
/// 끝까지 가면 둘레 8칸을 몬스터 땅으로 만든다. 길이 없으면 retrySeconds 뒤에 다시 찾는다. 시작할 때 순찰 순환 · 탈출 기록을 비운다.
/// 눈덩이 중에는 구간이 바뀌지 않는다. 매 평가 갱신한다. 끊기면 눈덩이가 끝날 때까지 미룬다.
/// 예고 · 구르기 중에 몬스터가 기절하면 (공 · 유인 · 유성 · 폭탄) 그 눈덩이를 멈춘다 — 다른 몬스터 등에 막혀 서 있는 멈춤 (stunSeconds)은 그대로다 (MonsterPatternActions.UpdateStun)
/// </summary>
[Serializable]
[BehaviorNode("PatternSnowball", "눈덩이", "예고한 길로 플레이어 땅까지 굴러가 둘레를 칠하고 되풀이 — 길의 다음 칸이 박스 · 벽이면 부딪혀 기절 (돌진과 같음), 다른 몬스터 등에 막히면 그 자리에 선다. 끝나지 않는다", Category = "Pattern")]
public sealed class BehaviorPatternSnowballTask : BehaviorTask
{
    /// <summary>길의 끝을 찾지 않을 둘레 사각형의 한 변 칸 수</summary>
    [JsonProperty("squareSize")] public BehaviorInt SquareSize = new BehaviorInt(8);

    /// <summary>길을 보이는 예고 시간 (초)</summary>
    [JsonProperty("telegraphSeconds")] public BehaviorFloat TelegraphSeconds = new BehaviorFloat(3f);

    /// <summary>기본 칸 이동 속도에 곱할 배율 — 0보다 커야 한다</summary>
    [JsonProperty("speedMultiplier")] public BehaviorFloat SpeedMultiplier = new BehaviorFloat(0.7f);

    /// <summary>박스 · 벽에 부딪혀 기절하는 시간이자 다른 몬스터 등에 막혀 서 있는 시간 (초)</summary>
    [JsonProperty("stunSeconds")] public BehaviorFloat StunSeconds = new BehaviorFloat(5f);

    /// <summary>길이 없을 때 다시 찾기까지의 시간 (초)</summary>
    [JsonProperty("retrySeconds")] public BehaviorFloat RetrySeconds = new BehaviorFloat(0.25f);

    public override void Compile(BehaviorCompileContext context)
    {
        context.Resolve(ref SquareSize, "squareSize");
        context.Resolve(ref TelegraphSeconds, "telegraphSeconds");
        context.Resolve(ref SpeedMultiplier, "speedMultiplier");
        context.Resolve(ref StunSeconds, "stunSeconds");
        context.Resolve(ref RetrySeconds, "retrySeconds");
        BehaviorPatternChecks.Positive(context, SquareSize, "squareSize");
        BehaviorPatternChecks.NotNegative(context, TelegraphSeconds, "telegraphSeconds");
        BehaviorPatternChecks.Positive(context, SpeedMultiplier, "speedMultiplier");
        BehaviorPatternChecks.NotNegative(context, StunSeconds, "stunSeconds");
        BehaviorPatternChecks.NotNegative(context, RetrySeconds, "retrySeconds");
    }

    public override EBehaviorStatus OnStart(BehaviorTreeRunner runner)
    {
        if (runner.Agent is IBehaviorPatternAgent agent && agent.UsesPatterns)
            agent.EscapeTracker.Reset();
        return OnUpdate(runner);
    }

    public override EBehaviorStatus OnUpdate(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) == false)
            return EBehaviorStatus.Failure;
        if (actions.TickSnowball() && actions.IsReady())
            actions.BeginSnowball(SquareSize.Get(runner), TelegraphSeconds.Get(runner), SpeedMultiplier.Get(runner),
                StunSeconds.Get(runner), RetrySeconds.Get(runner));
        return EBehaviorStatus.Running;
    }

    public override EBehaviorAbortResult OnAbort(BehaviorTreeRunner runner)
    {
        return BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) && actions.IsSnowballing
            ? EBehaviorAbortResult.Pending : EBehaviorAbortResult.Done;
    }

    public override EBehaviorAbortResult OnAbortUpdate(BehaviorTreeRunner runner)
    {
        if (BehaviorPatternChecks.TryGetActions(runner, out MonsterPatternActions actions) == false)
            return EBehaviorAbortResult.Done;
        actions.TickSnowball();
        return actions.IsSnowballing ? EBehaviorAbortResult.Pending : EBehaviorAbortResult.Done;
    }
}

/// <summary>패턴 Task가 함께 쓰는 몸 찾기 · 끊기 · 값 검사</summary>
internal static class BehaviorPatternChecks
{
    /// <summary>몸이 패턴 몬스터면 그 패턴 동작 — 아니면 false</summary>
    public static bool TryGetActions(BehaviorTreeRunner runner, out MonsterPatternActions actions)
    {
        if (runner.Agent is IBehaviorPatternAgent agent && agent.UsesPatterns)
        {
            actions = agent.PatternActions;
            return true;
        }
        actions = null;
        return false;
    }

    /// <summary>이번 시간표 구간에 count번을 다 돌진했는가 (돌진 · 박스 목표 돌진) — count가 0이면 늘 false, 키 값이 음수면 한 번으로 본다</summary>
    public static bool IsSegmentCountUsedUp(BehaviorInt count, BehaviorTreeRunner runner, MonsterPatternActions actions)
    {
        int value = count.Get(runner);
        return value != 0 && actions.DashesInSegment >= Math.Max(value, 1);
    }

    /// <summary>순찰 Task의 끊기 — 진행 중인 한 칸이 끝날 때까지 미룬다 (도착 없이 끝난 한 칸은 몸의 패턴 갱신이 먼저 처리한다)</summary>
    public static EBehaviorAbortResult WaitForStep(BehaviorTreeRunner runner)
    {
        return runner.Agent is IBehaviorTileAgent agent && agent.Stepper.IsAwaitingArrival
            ? EBehaviorAbortResult.Pending : EBehaviorAbortResult.Done;
    }

    /// <summary>키를 쓰지 않는 값이면 0 이상이어야 한다</summary>
    public static void NotNegative(BehaviorCompileContext context, BehaviorFloat value, string field)
    {
        if (value.UsesKey == false && (value.Value >= 0f) == false)
            context.Error(field, "0 이상이어야 한다");
    }

    /// <summary>키를 쓰지 않는 값이면 0 이상이어야 한다</summary>
    public static void NotNegative(BehaviorCompileContext context, BehaviorInt value, string field)
    {
        if (value.UsesKey == false && value.Value < 0)
            context.Error(field, "0 이상이어야 한다");
    }

    /// <summary>키를 쓰지 않는 값이면 0보다 커야 한다</summary>
    public static void Positive(BehaviorCompileContext context, BehaviorFloat value, string field)
    {
        if (value.UsesKey == false && (value.Value > 0f) == false)
            context.Error(field, "0보다 커야 한다");
    }

    /// <summary>키를 쓰지 않는 값이면 1 이상이어야 한다</summary>
    public static void Positive(BehaviorCompileContext context, BehaviorInt value, string field)
    {
        if (value.UsesKey == false && value.Value < 1)
            context.Error(field, "1 이상이어야 한다");
    }

#if UNITY_EDITOR
    /// <summary>키를 쓰지 않는 유한한 값인가 — 세부 설정 패널이 쓰지 않는 칸을 잠가도 되는가 (키 · 저장할 수 없는 값은 고칠 수 있게 잠그지 않는다)</summary>
    public static bool IsPlainValue(BehaviorFloat value)
    {
        return value.UsesKey == false && float.IsNaN(value.Value) == false && float.IsInfinity(value.Value) == false;
    }
#endif
}
