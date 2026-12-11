using System;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Scripting;
using static Define;

/// <summary>패턴 구간 부품 하나 — 이 구간 동안 따르는 패턴 구간과 그 길이 (초)</summary>
[Serializable]
[Preserve] // JSON 읽기만 만드는 형식 — 빌드의 코드 줄이기에서 생성자가 지워지지 않게
[JsonObject(MemberSerialization.OptIn)]
public sealed class MonsterPatternSegment
{
    [Tooltip("이 구간 동안 따르는 패턴 구간 — 기본 (Basic) · A · B. 트리의 '패턴 구간' 조건이 이 값을 본다")]
    [JsonProperty("slot")] public MonsterPattern Slot = MonsterPattern.Basic;

    [Tooltip("구간 길이 (초) — 0보다 큰 유한한 수")]
    [JsonProperty("seconds")] public float Seconds = 10f;
}

/// <summary>시간표 한 줄 — Stage · 라운드 하나가 시작 지연 뒤에 차례로 따르고, 다 지나면 처음부터 되풀이하는 구간 부품 목록</summary>
[Serializable]
[Preserve]
[JsonObject(MemberSerialization.OptIn)]
public sealed class MonsterPatternTimetable
{
    [Tooltip("Stage 목록 (StageCatalog)의 StageId")]
    [JsonProperty("stageId")] public int StageId = 1;

    [Tooltip("라운드 (A · B · C)")]
    [JsonProperty("round")] public ERound Round = ERound.A;

    [Tooltip("시작 지연 뒤에 차례로 따르는 구간 부품 — 모두 지나면 처음 구간부터 되풀이한다 (라운드가 끝날 때까지)")]
    [JsonProperty("segments")] public MonsterPatternSegment[] Segments = Array.Empty<MonsterPatternSegment>();
}

/// <summary>
/// 패턴 시간표 — 이 트리를 쓰는 패턴 몬스터가 스폰 때 받는 라운드 시간표의 목록. 지금 Stage · 라운드가 같은 줄을 받는다 (FindPlan).
/// 받을 줄이 없는 몬스터는 패턴 몬스터가 아니다 (분열체는 시간표 없이 패턴 몬스터). 조건이 아니라 늘 통과한다 — 붙은 가지의 흐름을 바꾸지 않는다. 트리에 하나만 둔다.
/// 탈출 기록의 최근 순환 남기기 (KeepsRecentCycle)도 이 트리를 쓰는 패턴 몬스터의 규칙으로 여기에 둔다.
/// 받은 시간표는 줄의 구간 부품을 복사하지 않고 가리킨다 — 노드 설정은 로드 뒤 바뀌지 않는다. O(1)
/// </summary>
[Serializable]
[BehaviorNode("PatternSchedule", "패턴 시간표", "Stage · 라운드마다 구간 부품 목록 — 시작 지연 뒤에 그 줄을 차례로 따르고, 다 지나면 처음부터 되풀이한다. 조건이 아니라 늘 통과한다. 트리에 하나만", Category = "Pattern")]
public sealed class BehaviorPatternScheduleDecorator : BehaviorDecorator
{
    [Tooltip("최근 순환 남기기 — 맵 배치가 바뀌어 탈출 기록을 비울 때 최근 순환 기록을 남긴다 (분열 상태가 아닌 패턴 몬스터 · 분열체 포함). 슬라임은 켬, 눈사람은 끔")]
    [JsonProperty("keepRecentCycle")] public bool KeepRecentCycle = true;

    [Min(0f)]
    [Tooltip("시작 지연 (초) — 매 라운드 시작 후 이 시간 동안 기본 구간에 머문다. 첫 바퀴를 시작할 때 한 번만 적용한다")]
    [JsonProperty("startDelaySeconds")] public float StartDelaySeconds;

    [Tooltip("시간표 줄 — Stage · 라운드가 같은 줄은 하나만. 줄이 없는 Stage · 라운드의 몬스터는 패턴 몬스터가 아니다")]
    [JsonProperty("timetables")] public MonsterPatternTimetable[] Timetables = Array.Empty<MonsterPatternTimetable>();

    /// <summary>조건이 아니라 지켜볼 것이 없다 — None만</summary>
    public override bool AllowsAbortMode(EBehaviorAbortMode mode)
    {
        return mode == EBehaviorAbortMode.None;
    }

    /// <summary>조건이 아니라 뒤집을 결과가 없다</summary>
    public override bool AllowsInverse => false;

    /// <summary>트리에 하나만인지, 시작 지연과 각 줄의 값이 올바른지, Stage · 라운드가 겹치지 않는지 본다. O(줄 수² + 구간 수)</summary>
    public override void Compile(BehaviorCompileContext context)
    {
        if (context.TryClaimSingle(this, out string firstPath) == false)
            context.Error($"트리에 패턴 시간표는 하나만 둔다 — 먼저 있는 곳: {firstPath}");
        if ((StartDelaySeconds >= 0f) == false || float.IsInfinity(StartDelaySeconds))
            context.Error("startDelaySeconds", $"시작 지연은 0 이상의 유한한 수여야 한다 ({StartDelaySeconds})");
        if (Timetables == null)
            context.Error("timetables", "비어 있음 (null)");
        else
        {
            for (int i = 0; i < Timetables.Length; i++)
                CheckRow(i, context);
        }
    }

    /// <summary>index번 줄 — 비었거나, 라운드가 쓸 수 없는 값이거나, 앞 줄과 Stage · 라운드가 겹치거나, 구간 부품이 없거나 쓸 수 없는 값이면 에러</summary>
    private void CheckRow(int index, BehaviorCompileContext context)
    {
        MonsterPatternTimetable row = Timetables[index];
        if (row == null)
        {
            context.Error("timetables", $"{index}번 줄이 비어 있음 (null)");
            return;
        }

        string where = $"{index}번 줄 (Stage {row.StageId} · {row.Round})";
        if (Enum.IsDefined(typeof(ERound), row.Round) == false)
            context.Error("timetables", $"{where}: 모르는 라운드 {(int)row.Round}");
        for (int j = 0; j < index; j++)
        {
            MonsterPatternTimetable earlier = Timetables[j];
            if (earlier != null && earlier.StageId == row.StageId && earlier.Round == row.Round)
            {
                context.Error("timetables", $"{where}: {j}번 줄과 Stage · 라운드가 같다 — 한 줄만 둔다");
                break;
            }
        }

        if (row.Segments == null || row.Segments.Length == 0)
        {
            context.Error("timetables", $"{where}: 구간 부품이 없음");
            return;
        }
        for (int s = 0; s < row.Segments.Length; s++)
        {
            MonsterPatternSegment segment = row.Segments[s];
            if (segment == null)
            {
                context.Error("timetables", $"{where}: {s}번 구간이 비어 있음 (null)");
                continue;
            }
            if (Enum.IsDefined(typeof(MonsterPattern), segment.Slot) == false)
                context.Error("timetables", $"{where}: {s}번 구간의 모르는 slot {(int)segment.Slot}");
            if ((segment.Seconds > 0f) == false || float.IsInfinity(segment.Seconds))
                context.Error("timetables", $"{where}: {s}번 구간의 seconds는 0보다 큰 유한한 수여야 한다 ({segment.Seconds})");
        }
    }

    /// <summary>
    /// 몬스터가 스폰 때 받는 시간표 — tree의 패턴 시간표에서 stageId · round 줄의 구간 부품 목록.
    /// 트리 · 시간표 노드 · 그 줄이 없으면 기본값 (시간표 없음). 컴파일된 트리라 노드는 하나, 줄은 겹치지 않는다. O(보조 노드 수 + 줄 수)
    /// </summary>
    /// <param name="tree">몬스터가 쓰는 트리 정의이며 null일 수 있다.</param>
    /// <param name="stageId">지금 Stage의 StageId다.</param>
    /// <param name="round">지금 라운드다.</param>
    public static MonsterPatternPlan FindPlan(BehaviorTreeDefinition tree, int stageId, ERound round)
    {
        BehaviorPatternScheduleDecorator schedule = Find(tree);
        return schedule != null ? schedule.PlanFor(stageId, round) : default;
    }

    /// <summary>
    /// 맵 배치가 바뀌어 탈출 기록을 비울 때 최근 순환 기록을 남기는가 — tree의 패턴 시간표 설정. 트리 · 시간표 노드가 없으면 남긴다 (기본값). O(보조 노드 수)
    /// </summary>
    /// <param name="tree">몬스터가 쓰는 트리 정의이며 null일 수 있다.</param>
    public static bool KeepsRecentCycle(BehaviorTreeDefinition tree)
    {
        BehaviorPatternScheduleDecorator schedule = Find(tree);
        return schedule == null || schedule.KeepRecentCycle;
    }

    /// <summary>tree의 패턴 시간표 노드 — 없으면 null. O(보조 노드 수)</summary>
    private static BehaviorPatternScheduleDecorator Find(BehaviorTreeDefinition tree)
    {
        if (tree == null)
            return null;
        for (int i = 0; i < tree.AuxiliaryNodeCount; i++)
        {
            if (tree.GetAuxiliaryNode(i) is BehaviorPatternScheduleDecorator schedule)
                return schedule;
        }
        return null;
    }

    /// <summary>stageId · round 줄의 시간표 — 없으면 기본값. O(줄 수)</summary>
    private MonsterPatternPlan PlanFor(int stageId, ERound round)
    {
        for (int i = 0; i < Timetables.Length; i++)
        {
            MonsterPatternTimetable row = Timetables[i];
            if (row.StageId == stageId && row.Round == round)
                return new MonsterPatternPlan(row.Segments, StartDelaySeconds);
        }
        return default;
    }
}
