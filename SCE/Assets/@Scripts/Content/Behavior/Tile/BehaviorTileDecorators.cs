using System;
using Newtonsoft.Json;

/// <summary>
/// 탈출 차례 — 몸의 탈출 추적기에서 예고가 끝났거나 탈출 · 봉쇄 대기 중이다 (MonsterEscapeTracker.IsEscapeDue). 몸이 칸 이동 몸이 아니면 거짓.
/// LowerPriority로 지켜보면 예고가 끝나는 평가에 순찰 가지를 끊는다 (진행 중인 한 칸은 도착까지 미룬다)
/// </summary>
[Serializable]
[BehaviorNode("TileEscapeDue", "탈출 차례", "탈출 예고가 끝났거나 탈출 · 봉쇄 대기 중이다", Category = "Tile")]
public sealed class BehaviorTileEscapeDueDecorator : BehaviorDecorator
{
    protected override bool CalculateRawConditionValue(BehaviorTreeRunner runner)
    {
        var agent = runner.Agent as IBehaviorTileAgent;
        return agent != null && agent.EscapeTracker.IsEscapeDue;
    }
}

/// <summary>
/// 둘레가 몬스터 땅 — 지금 칸 둘레 squareSize칸 사각형 (지금 칸이 가운데, 짝수면 좌표가 작은 쪽에 한 칸 더)의 칸이 모두 갈 수 없는 칸이거나 몬스터 땅이다 (MonsterTerritorySeeker.IsSquareClaimed).
/// 갈 수 없는 칸 = 맵 벽 · 영역 밖 · 박스 (다른 캐릭터는 보지 않는다). 몸이 칸 이동 몸이 아니거나 키로 받은 squareSize가 1보다 작으면 거짓.
/// LowerPriority로 지켜보면 둘레가 다 찬 평가에 순찰 가지를 끊는다 (진행 중인 한 칸은 도착까지 미룬다). 지난 판정의 근거가 그대로면 O(1), 아니면 O(squareSize²)
/// </summary>
[Serializable]
[BehaviorNode("TileAreaClaimed", "둘레가 몬스터 땅", "지금 칸 둘레 squareSize칸 사각형이 모두 몬스터 땅이거나 갈 수 없는 칸이다", Category = "Tile")]
public sealed class BehaviorTileAreaClaimedDecorator : BehaviorDecorator
{
    /// <summary>확인할 둘레 사각형의 한 변 칸 수 — 1 이상 (5면 5x5)</summary>
    [JsonProperty("squareSize")] public BehaviorInt SquareSize = new BehaviorInt(5);

    public override void Compile(BehaviorCompileContext context)
    {
        context.Resolve(ref SquareSize, "squareSize");
        BehaviorPatternChecks.Positive(context, SquareSize, "squareSize");
    }

    protected override bool CalculateRawConditionValue(BehaviorTreeRunner runner)
    {
        var agent = runner.Agent as IBehaviorTileAgent;
        return agent != null && agent.TerritorySeeker.IsSquareClaimed(SquareSize.Get(runner));
    }
}
