using System;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// 순찰 한 칸 — 정면 → 오른쪽 → 뒤 → 왼쪽 가운데 처음 들어갈 수 있는 칸으로 한 칸 간다 (TilePatrolRule · MonsterTileStepper — 속도는 플레이어의 실제 속도).
/// 선점까지 마친 도착이면 성공, 네 방향이 다 막혔거나 출발하지 못했거나 도착 없이 끝나면 (양보 · 물리 정체 · 라운드 정지) 실패.
/// trackLoops면 도착을 탈출 추적기에 기록하고, 순찰 단계에서 같은 순환을 세 번 완주하거나 네 방향이 막히면 탈출 예고를 시작한다 (TileEscapeDue · TileEscapeStep과 함께 쓴다).
/// 도착을 바로 알도록 매 프레임 갱신한다. 끊기면 진행 중인 한 칸이 끝날 때까지 미룬다 (칸 사이에서 멈추지 않는다)
/// </summary>
[Serializable]
[BehaviorNode("TilePatrolStep", "순찰 한 칸", "정면 → 오른쪽 → 뒤 → 왼쪽 중 처음 들어갈 수 있는 칸으로 한 칸 — 도착하면 성공", Category = "Tile")]
public sealed class BehaviorTilePatrolStepTask : BehaviorTask
{
    /// <summary>도착을 탈출 추적기에 기록하고 세 바퀴 순환 · 완전 봉쇄면 탈출 예고를 시작한다</summary>
    [JsonProperty("trackLoops")] public bool TrackLoops;

    public override bool UpdateEveryFrame => true;

    public override EBehaviorStatus OnStart(BehaviorTreeRunner runner)
    {
        var agent = runner.Agent as IBehaviorTileAgent;
        if (agent == null)
            return EBehaviorStatus.Failure;

        MonsterTileStepper stepper = agent.Stepper;
        MonsterEscapeTracker tracker = TrackLoops ? agent.EscapeTracker : null;
        Vector2Int cell = stepper.CurrentCell;
        if (TilePatrolRule.TryChooseDirection(cell, stepper.Facing, stepper.CanEnter, out Vector2Int direction) == false)
        {
            tracker?.NotePatrolBlocked(cell);
            return EBehaviorStatus.Failure; // 네 방향이 다 막힘 — 트리가 다음 평가에 다시
        }
        tracker?.NotePatrolDirection(cell, direction);
        if (stepper.TryStartStep(direction, tracker?.RecordArrivalCallback) == false)
            return EBehaviorStatus.Failure;
        runner.MarkMoveIssued();
        return EBehaviorStatus.Running;
    }

    public override EBehaviorStatus OnUpdate(BehaviorTreeRunner runner)
    {
        var agent = runner.Agent as IBehaviorTileAgent;
        if (agent == null)
            return EBehaviorStatus.Failure;

        MonsterTileStepper stepper = agent.Stepper;
        if (stepper.IsAwaitingArrival)
            return stepper.TryConsumeCancelled() ? EBehaviorStatus.Failure : EBehaviorStatus.Running;
        return stepper.LastStepArrived ? EBehaviorStatus.Success : EBehaviorStatus.Failure;
    }

    public override EBehaviorAbortResult OnAbort(BehaviorTreeRunner runner)
    {
        return BehaviorTileStepAbort.Update(runner);
    }

    public override EBehaviorAbortResult OnAbortUpdate(BehaviorTreeRunner runner)
    {
        return BehaviorTileStepAbort.Update(runner);
    }
}

/// <summary>스폰 방향으로 한 칸씩 간다. 칸 0의 Int0은 도착 대기, Float0은 다음 이동 시각이다.</summary>
[Serializable]
[BehaviorNode("TileForwardStep", "직진 한 칸", "스폰 방향으로 한 칸씩 전진한다. 기절하거나 앞이 막힌 차례는 건너뛴다.", Category = "Tile")]
public sealed class BehaviorTileForwardStepTask : BehaviorTask
{
    [Tooltip("한 칸 도착이나 건너뛴 차례부터 다음 이동까지의 시간(초)")]
    [JsonProperty("intervalSeconds"), Min(0.01f)] public float IntervalSeconds = 4f;

    public override int MemorySlotCount => 1;
    public override bool UpdateEveryFrame => true;
    public override bool UpdateWhileActionLocked => true;

    public override void Compile(BehaviorCompileContext context)
    {
        if (!(IntervalSeconds > 0f) || float.IsInfinity(IntervalSeconds))
            context.Error("intervalSeconds", "0보다 큰 유한한 초여야 한다");
    }

    public override EBehaviorStatus OnStart(BehaviorTreeRunner runner)
    {
        // 유인에서 돌아오면 유인 이동의 도착을 이 노드의 도착으로 보지 않는다.
        runner.Memory(this).Int0 = 0;
        return OnUpdate(runner);
    }

    public override EBehaviorStatus OnUpdate(BehaviorTreeRunner runner)
    {
        if (runner.Agent is not IBehaviorTileAgent agent)
            return EBehaviorStatus.Failure;

        MonsterTileStepper stepper = agent.Stepper;
        ref BehaviorNodeMemory memory = ref runner.Memory(this);
        if (memory.Int0 != 0)
        {
            if (stepper.IsAwaitingArrival && !stepper.TryConsumeCancelled())
                return EBehaviorStatus.Running;

            memory.Int0 = 0;
            if (stepper.LastStepArrived)
                memory.Float0 = runner.Now + IntervalSeconds;
        }

        if (runner.Now < memory.Float0)
            return EBehaviorStatus.Running;

        // 시간이 되면 차례부터 넘긴다. 기절이 풀려도 이 차례를 다시 실행하지 않는다.
        memory.Float0 = runner.Now + IntervalSeconds;
        if (runner.Agent.IsActionLocked)
            return EBehaviorStatus.Running;

        Vector2Int direction = MonsterTileStepper.InitialFacing;
        stepper.SetFacing(direction);
        if (stepper.CanEnter(stepper.CurrentCell + direction) && stepper.TryStartStep(direction, null))
        {
            memory.Int0 = 1;
            runner.MarkMoveIssued();
        }
        return EBehaviorStatus.Running;
    }

    public override EBehaviorAbortResult OnAbort(BehaviorTreeRunner runner) => BehaviorTileStepAbort.Update(runner);

    public override EBehaviorAbortResult OnAbortUpdate(BehaviorTreeRunner runner) => BehaviorTileStepAbort.Update(runner);
}

/// <summary>
/// 탈출 한 칸 — 예고가 끝났으면 BFS로 기록 밖 가장 가까운 칸까지의 경로를 찾아 (MonsterEscapeTracker) 그 경로로 한 칸 간다.
/// 경로가 없으면 다른 캐릭터의 선점이 바뀔 때까지 제자리에서 기다리고 (워프 없음), 다음 칸이 막혔거나 도착 없이 끝나면 경로를 다시 찾는다.
/// 선점까지 마친 도착이면 성공 (기록 밖에 닿았으면 추적기는 순찰 단계로), 탈출할 차례가 아니면 (순찰 · 예고 중) 실패.
/// 매 프레임 갱신한다. 끊기면 진행 중인 한 칸이 끝날 때까지 미룬다. 칸 0: Int0 = 이번 실행에서 한 칸을 출발했으면 1
/// </summary>
[Serializable]
[BehaviorNode("TileEscapeStep", "탈출 한 칸", "BFS로 기록 밖 가장 가까운 칸을 향해 한 칸 — 도착하면 성공, 길이 없으면 기다린다", Category = "Tile")]
public sealed class BehaviorTileEscapeStepTask : BehaviorTask
{
    public override int MemorySlotCount => 1;

    public override bool UpdateEveryFrame => true;

    public override EBehaviorStatus OnStart(BehaviorTreeRunner runner)
    {
        runner.Memory(this).Int0 = 0;
        return Advance(runner);
    }

    public override EBehaviorStatus OnUpdate(BehaviorTreeRunner runner)
    {
        return Advance(runner);
    }

    public override EBehaviorAbortResult OnAbort(BehaviorTreeRunner runner)
    {
        return BehaviorTileStepAbort.Update(runner);
    }

    public override EBehaviorAbortResult OnAbortUpdate(BehaviorTreeRunner runner)
    {
        return BehaviorTileStepAbort.Update(runner);
    }

    /// <summary>출발한 한 칸의 결과를 보고, 없으면 탈출 단계에 맞춰 경로를 찾거나 기다리거나 다음 칸으로 출발한다</summary>
    private EBehaviorStatus Advance(BehaviorTreeRunner runner)
    {
        var agent = runner.Agent as IBehaviorTileAgent;
        if (agent == null)
            return EBehaviorStatus.Failure;

        MonsterTileStepper stepper = agent.Stepper;
        MonsterEscapeTracker tracker = agent.EscapeTracker;
        ref BehaviorNodeMemory memory = ref runner.Memory(this);
        if (memory.Int0 == 1)
        {
            if (stepper.IsAwaitingArrival)
            {
                if (stepper.TryConsumeCancelled() == false)
                    return EBehaviorStatus.Running;
                memory.Int0 = 0;
                if (tracker.State == MonsterMovementState.Escaping)
                    tracker.BeginEscape(stepper.CurrentCell); // 양보 · 물리 정체로 도착 없이 끝남 — 경로를 다시 찾는다
                return EBehaviorStatus.Running;
            }
            if (stepper.LastStepArrived)
                return EBehaviorStatus.Success;
            memory.Int0 = 0; // 라운드 정지 · 배치 변경이 한 칸을 되돌렸다 — 다시 정한다
        }

        Vector2Int cell = stepper.CurrentCell;
        if (tracker.IsPreparationOver || tracker.IsTrapReleased)
            tracker.BeginEscape(cell);
        if (tracker.State == MonsterMovementState.Trapped)
            return EBehaviorStatus.Running; // 길이 없음 — 다른 캐릭터의 선점이 바뀔 때까지 제자리
        if (tracker.State != MonsterMovementState.Escaping)
            return EBehaviorStatus.Failure; // 탈출할 차례가 아니다 (순찰 · 예고 중)
        if (tracker.TryGetEscapeDirection(cell, out Vector2Int direction) == false)
            return EBehaviorStatus.Running; // 경로를 다시 찾았다 — 다음 프레임에 출발
        if (stepper.TryStartStep(direction, tracker.RecordArrivalCallback) == false)
            return EBehaviorStatus.Running;
        memory.Int0 = 1;
        runner.MarkMoveIssued();
        return EBehaviorStatus.Running;
    }
}

/// <summary>
/// 몬스터 땅 밖으로 — 가장 가까운, 몬스터 땅이 아닌 갈 수 있는 칸까지 한 칸씩 간다 (MonsterTerritorySeeker — 길은 다른 캐릭터의 선점까지 보는 BFS로 찾고, 그대로 쓸 수 있는 동안은 다시 찾지 않는다).
/// 시작할 때마다 길을 새로 찾고, 한 칸이 도착하면 다음 평가에 다음 한 칸을 정한다 (순찰 · 탈출과 같은 걸음).
/// 몬스터 땅이 아닌 칸에 도착하면 성공 (그 칸은 도착하며 몬스터 땅이 된다), 갈 수 있는 몬스터 땅 밖 칸이 없으면 실패. 도착 없이 끝난 한 칸은 다음 평가에 다시 정한다.
/// 실행마다 첫 한 칸을 출발할 때 순찰 순환 · 탈출 기록을 비운다 (자리를 옮기므로 지난 순환은 쓰지 않는다).
/// 매 프레임 갱신한다. 끊기면 진행 중인 한 칸이 끝날 때까지 미룬다. 칸 0: Int0 = 한 칸을 출발해 도착을 기다리면 1, Int1 = 표시 (1: 그 한 칸의 도착 칸이 목적지, 2: 이번 실행에서 순찰 기록을 비웠다)
/// </summary>
[Serializable]
[BehaviorNode("TileSeekOpenCell", "몬스터 땅 밖으로", "BFS로 몬스터 땅이 아닌 가장 가까운 칸까지 한 칸씩 — 닿으면 성공, 갈 수 있는 칸이 없으면 실패", Category = "Tile")]
public sealed class BehaviorTileSeekOpenCellTask : BehaviorTask
{
    private const int GoalStepFlag = 1;       // 칸 0 Int1 — 진행 중인 한 칸의 도착 칸이 목적지
    private const int TrackerClearedFlag = 2; // 칸 0 Int1 — 이번 실행에서 순찰 기록 · 탈출 단계를 비웠다

    public override int MemorySlotCount => 1;

    public override bool UpdateEveryFrame => true;

    public override EBehaviorStatus OnStart(BehaviorTreeRunner runner)
    {
        var agent = runner.Agent as IBehaviorTileAgent;
        if (agent == null)
            return EBehaviorStatus.Failure;

        ref BehaviorNodeMemory memory = ref runner.Memory(this);
        memory.Int0 = 0;
        memory.Int1 = 0;
        agent.TerritorySeeker.BeginSeek();
        return Advance(runner, agent);
    }

    public override EBehaviorStatus OnUpdate(BehaviorTreeRunner runner)
    {
        var agent = runner.Agent as IBehaviorTileAgent;
        return agent != null ? Advance(runner, agent) : EBehaviorStatus.Failure;
    }

    public override EBehaviorAbortResult OnAbort(BehaviorTreeRunner runner)
    {
        return BehaviorTileStepAbort.Update(runner);
    }

    public override EBehaviorAbortResult OnAbortUpdate(BehaviorTreeRunner runner)
    {
        return BehaviorTileStepAbort.Update(runner);
    }

    /// <summary>출발한 한 칸의 결과를 보고, 목적지에 닿았으면 성공, 가는 중이면 그대로, 아니면 다음 한 칸을 정해 출발한다</summary>
    private EBehaviorStatus Advance(BehaviorTreeRunner runner, IBehaviorTileAgent agent)
    {
        MonsterTileStepper stepper = agent.Stepper;
        ref BehaviorNodeMemory memory = ref runner.Memory(this);
        if (memory.Int0 == 1)
        {
            if (stepper.IsAwaitingArrival)
            {
                if (stepper.TryConsumeCancelled() == false)
                    return EBehaviorStatus.Running; // 가는 중 — 다음 한 칸은 도착한 뒤 정한다
                memory.Int0 = 0; // 양보 · 물리 정체로 도착 없이 끝남 — 다음 평가에 다시 정한다
                return EBehaviorStatus.Running;
            }
            if (stepper.LastStepArrived)
            {
                if ((memory.Int1 & GoalStepFlag) != 0)
                    return EBehaviorStatus.Success;
                memory.Int0 = 0;
                return EBehaviorStatus.Running; // 길 중간 칸에 닿았다 — 순찰 · 탈출과 같은 걸음으로 다음 평가에 다음 한 칸을 정한다
            }
            memory.Int0 = 0; // 라운드 정지 · 배치 변경이 한 칸을 되돌렸다 — 다시 정한다
        }

        if (agent.TerritorySeeker.TryGetNextStep(out Vector2Int direction, out bool reachesGoal) == false)
            return EBehaviorStatus.Failure; // 갈 수 있는 몬스터 땅 밖 칸이 없다
        if (stepper.TryStartStep(direction, null) == false)
            return EBehaviorStatus.Running; // 지금은 출발할 수 없다 — 다음 프레임에 같은 길로 다시
        if ((memory.Int1 & TrackerClearedFlag) == 0)
            agent.EscapeTracker.Reset();
        memory.Int0 = 1;
        memory.Int1 = TrackerClearedFlag | (reachesGoal ? GoalStepFlag : 0);
        runner.MarkMoveIssued();
        return EBehaviorStatus.Running;
    }
}

/// <summary>칸 이동 Task의 끊기 — 진행 중인 한 칸이 도착하거나 도착 없이 끝날 때까지 미룬다 (칸 사이에서 멈추거나 칸 중앙으로 되돌아가지 않는다)</summary>
internal static class BehaviorTileStepAbort
{
    public static EBehaviorAbortResult Update(BehaviorTreeRunner runner)
    {
        var agent = runner.Agent as IBehaviorTileAgent;
        if (agent == null || agent.Stepper.IsAwaitingArrival == false)
            return EBehaviorAbortResult.Done;
        return agent.Stepper.TryConsumeCancelled() ? EBehaviorAbortResult.Done : EBehaviorAbortResult.Pending;
    }
}
