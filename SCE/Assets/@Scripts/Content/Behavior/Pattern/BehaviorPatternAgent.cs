/// <summary>
/// 패턴 몸 — 패턴 노드가 실행기의 몸 (runner.Agent)에 묻는 창구. 게임은 MonsterBase.
/// 몸이 이 창구가 아니거나 패턴 몬스터가 아니면 패턴 조건은 거짓 (패턴 구간은 기본 구간)이고 패턴 Task는 실패한다.
/// </summary>
public interface IBehaviorPatternAgent : IBehaviorTileAgent
{
    /// <summary>스폰 때 자기 트리의 패턴 시간표에서 받은 이번 Stage · 라운드의 시간표 — 없으면 기본값 (늘 기본 구간)</summary>
    MonsterPatternPlan PatternPlan { get; }

    /// <summary>패턴 몬스터인가 — 시간표를 받았거나 분열체다. 한 생애 동안 바뀌지 않는다</summary>
    bool UsesPatterns { get; }

    /// <summary>지금 따르는 구간 · 순찰 · 분열 · 돌진 · 눈덩이와 그 기다림 (몬스터마다 하나, 처음 쓸 때 만든다 — UsesPatterns일 때만 묻는다)</summary>
    MonsterPatternActions PatternActions { get; }
}
