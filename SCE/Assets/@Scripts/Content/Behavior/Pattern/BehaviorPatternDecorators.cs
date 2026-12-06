using System;
using System.Text;
using Newtonsoft.Json;

/// <summary>패턴 몬스터의 종류 — 라운드 패턴 시간표 (MonsterPatternSchedule)가 종류마다 다르다</summary>
public enum MonsterPatternKind : byte
{
    Slime,
    Snowman,
}

/// <summary>
/// 패턴 몬스터 — 몸이 라운드 패턴 시간표를 받았거나 분열체다 (IBehaviorPatternAgent.UsesPatterns). 패턴 몸이 아니면 거짓.
/// 한 생애 동안 바뀌지 않아 지켜볼 필요가 없다. O(1)
/// </summary>
[Serializable]
[BehaviorNode("PatternActive", "패턴 몬스터", "라운드 패턴 시간표를 받았거나 분열체다", Category = "Pattern")]
public sealed class BehaviorPatternActiveDecorator : BehaviorDecorator
{
    protected override bool CalculateRawConditionValue(BehaviorTreeRunner runner)
    {
        return runner.Agent is IBehaviorPatternAgent agent && agent.UsesPatterns;
    }
}

/// <summary>패턴 종류 — 몸이 받은 시간표가 kind의 것이다 (분열체는 슬라임). 패턴 몬스터가 아니면 거짓. 한 생애 동안 바뀌지 않는다. O(1)</summary>
[Serializable]
[BehaviorNode("PatternKind", "패턴 종류", "라운드 패턴 시간표가 kind (Slime · Snowman)의 것이다", Category = "Pattern")]
public sealed class BehaviorPatternKindDecorator : BehaviorDecorator
{
    /// <summary>참이 되는 종류</summary>
    [JsonProperty("kind")] public MonsterPatternKind Kind = MonsterPatternKind.Slime;

    public override void Compile(BehaviorCompileContext context)
    {
        if (Enum.IsDefined(typeof(MonsterPatternKind), Kind) == false)
            context.Error("kind", $"모르는 값 {(int)Kind}");
    }

    protected override bool CalculateRawConditionValue(BehaviorTreeRunner runner)
    {
        if (runner.Agent is IBehaviorPatternAgent agent && agent.UsesPatterns)
            return (agent.PatternPlan.IsSnowman ? MonsterPatternKind.Snowman : MonsterPatternKind.Slime) == Kind;
        return false;
    }
}

/// <summary>
/// 패턴 구간 — 몸이 지금 따르는 시간표 구간 (MonsterPatternActions.CurrentPattern)이 slot이다. 구간은 분열 · 돌진 · 눈덩이 · 한 칸 이동이 끝난 뒤에 시간표를 따라 바뀐다.
/// 패턴 몬스터가 아니면 늘 기본 구간이다. Self · Both로 지켜보면 구간이 바뀌는 평가에 그 가지를 끊고, LowerPriority · Both로 지켜보면 구간이 되는 평가에 그 가지로 넘어간다. O(1)
/// </summary>
[Serializable]
[BehaviorNode("PatternSlot", "패턴 구간", "지금 따르는 라운드 시간표 구간이 slot이다 (Basic = 기본 · A · B)", Category = "Pattern")]
public sealed class BehaviorPatternSlotDecorator : BehaviorDecorator
{
    /// <summary>참이 되는 구간</summary>
    [JsonProperty("slot")] public MonsterPattern Slot = MonsterPattern.Basic;

    public override void Compile(BehaviorCompileContext context)
    {
        if (Enum.IsDefined(typeof(MonsterPattern), Slot) == false)
            context.Error("slot", $"모르는 값 {(int)Slot}");
    }

    protected override bool CalculateRawConditionValue(BehaviorTreeRunner runner)
    {
        return Current(runner) == Slot;
    }

    /// <summary>몸이 지금 따르는 구간 — 패턴 몬스터가 아니면 기본 구간이다. O(1)</summary>
    internal static MonsterPattern Current(BehaviorTreeRunner runner)
    {
        return runner.Agent is IBehaviorPatternAgent agent && agent.UsesPatterns
            ? agent.PatternActions.CurrentPattern : MonsterPattern.Basic;
    }

#if UNITY_EDITOR
    public override void DescribeRuntimeValues(BehaviorTreeRunner runner, bool active, StringBuilder text)
    {
        MonsterPattern current = Current(runner);
        text.Append("지금 ").Append(current == MonsterPattern.Basic ? "기본" : current.ToString());
    }
#endif
}

/// <summary>
/// 분열 상태 — 분열체이거나 분열한 본체라 반 크기로 순찰한다. 패턴 몬스터가 아니면 거짓.
/// Self · Both로 지켜보면 분열이 끝나는 평가에 그 가지를 끊고, LowerPriority · Both로 지켜보면 분열한 다음 평가에 그 가지로 넘어간다. O(1)
/// </summary>
[Serializable]
[BehaviorNode("PatternSplitForm", "분열 상태", "분열체이거나 분열한 본체다", Category = "Pattern")]
public sealed class BehaviorPatternSplitFormDecorator : BehaviorDecorator
{
    protected override bool CalculateRawConditionValue(BehaviorTreeRunner runner)
    {
        return runner.Agent is IBehaviorPatternAgent agent && agent.UsesPatterns && agent.PatternActions.IsSplitForm;
    }
}
