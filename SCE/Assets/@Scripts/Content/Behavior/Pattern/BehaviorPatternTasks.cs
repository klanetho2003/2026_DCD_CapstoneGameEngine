using System;
using Newtonsoft.Json;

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
/// 돌진 — 이 가지가 이어지는 동안 돌진을 되풀이한다 (끝나지 않는다). 시선 방향에 telegraphSeconds초 화살표를 보인 뒤 cells칸을 speedMultiplier배 속도로 가고,
/// 막히면 한 번 반대로 튕긴다 (튕긴 뒤에도 막히면 끝). 끝나면 recoverySeconds 쉬고 다시 돌진한다. 시작할 때 순찰 순환 · 탈출 기록을 비운다.
/// 돌진 중에는 구간이 바뀌지 않는다 (패턴 구간은 돌진이 끝난 뒤 바뀐다). 매 평가 갱신한다. 끊기면 돌진이 끝날 때까지 미룬다
/// </summary>
[Serializable]
[BehaviorNode("PatternDash", "돌진", "예고 뒤 cells칸을 빠르게 돌진하고 회복 뒤 되풀이 — 끝나지 않는다", Category = "Pattern")]
public sealed class BehaviorPatternDashTask : BehaviorTask
{
    /// <summary>돌진할 칸 수</summary>
    [JsonProperty("cells")] public BehaviorInt Cells = new BehaviorInt(7);

    /// <summary>화살표를 보이는 예고 시간 (초)</summary>
    [JsonProperty("telegraphSeconds")] public BehaviorFloat TelegraphSeconds = new BehaviorFloat(1f);

    /// <summary>기본 칸 이동 속도에 곱할 배율 — 0보다 커야 한다</summary>
    [JsonProperty("speedMultiplier")] public BehaviorFloat SpeedMultiplier = new BehaviorFloat(3f);

    /// <summary>돌진이 끝난 뒤 다음 돌진까지 쉬는 시간 (초)</summary>
    [JsonProperty("recoverySeconds")] public BehaviorFloat RecoverySeconds = new BehaviorFloat(0.5f);

    public override void Compile(BehaviorCompileContext context)
    {
        context.Resolve(ref Cells, "cells");
        context.Resolve(ref TelegraphSeconds, "telegraphSeconds");
        context.Resolve(ref SpeedMultiplier, "speedMultiplier");
        context.Resolve(ref RecoverySeconds, "recoverySeconds");
        BehaviorPatternChecks.Positive(context, Cells, "cells");
        BehaviorPatternChecks.NotNegative(context, TelegraphSeconds, "telegraphSeconds");
        BehaviorPatternChecks.Positive(context, SpeedMultiplier, "speedMultiplier");
        BehaviorPatternChecks.NotNegative(context, RecoverySeconds, "recoverySeconds");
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
        if (actions.TickDash() && actions.IsReady())
            actions.BeginDash(Cells.Get(runner), TelegraphSeconds.Get(runner), SpeedMultiplier.Get(runner), RecoverySeconds.Get(runner));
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
/// 눈덩이 — 이 가지가 이어지는 동안 눈덩이를 되풀이한다 (끝나지 않는다). 지금 칸 둘레 squareSize칸 사각형 밖의 가장 가까운 플레이어 땅까지 길을 telegraphSeconds초 보이고,
/// 그동안 플레이어가 밟은 길 칸은 막는다. 예고가 끝나면 speedMultiplier배 속도로 굴러가며 막히면 stunSeconds초 기절한다 (기절이 끝난 프레임에는 시간표만 다시 본다).
/// 끝까지 가면 둘레 8칸을 몬스터 땅으로 만든다. 길이 없으면 retrySeconds 뒤에 다시 찾는다. 시작할 때 순찰 순환 · 탈출 기록을 비운다.
/// 눈덩이 중에는 구간이 바뀌지 않는다. 매 평가 갱신한다. 끊기면 눈덩이가 끝날 때까지 미룬다
/// </summary>
[Serializable]
[BehaviorNode("PatternSnowball", "눈덩이", "예고한 길로 플레이어 땅까지 굴러가 둘레를 칠하고 되풀이 — 막히면 기절. 끝나지 않는다", Category = "Pattern")]
public sealed class BehaviorPatternSnowballTask : BehaviorTask
{
    /// <summary>길의 끝을 찾지 않을 둘레 사각형의 한 변 칸 수</summary>
    [JsonProperty("squareSize")] public BehaviorInt SquareSize = new BehaviorInt(8);

    /// <summary>길을 보이는 예고 시간 (초)</summary>
    [JsonProperty("telegraphSeconds")] public BehaviorFloat TelegraphSeconds = new BehaviorFloat(3f);

    /// <summary>기본 칸 이동 속도에 곱할 배율 — 0보다 커야 한다</summary>
    [JsonProperty("speedMultiplier")] public BehaviorFloat SpeedMultiplier = new BehaviorFloat(0.7f);

    /// <summary>막혔을 때 기절하는 시간 (초)</summary>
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
