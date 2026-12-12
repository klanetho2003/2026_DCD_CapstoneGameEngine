using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using UnityEngine;

/// <summary>
/// 라운드 기믹(털실 · 유성우 · 가속)의 주기 부품 — 몇 번째 차례가 언제 돌아오는지만 정하고 상태는 갖지 않는다 (효과 복제본이 함께 쓴다).
/// 차례는 라운드 시작부터 0, 1, 2…로 센다. 시각으로 정하는 부품은 SecondsOf, 플레이어 걸음 수로 정하는 부품은 StepsOf만 답하고 다른 쪽은 '오지 않음'을 돌려준다 —
/// 기믹은 두 값을 모두 보므로 부품 종류를 묻지 않는다. 새 주기 종류는 이 형식을 이어받아 InteractionNodeCatalog에 등록한다.
/// </summary>
[Serializable]
public abstract class RoundEventPeriod
{
    /// <summary>turn번째(0부터) 차례가 돌아오는 라운드 진행 시간(초)이다. 시각으로 정하지 않는 주기면 PositiveInfinity.</summary>
    public virtual float SecondsOf(int turn) => float.PositiveInfinity;

    /// <summary>turn번째(0부터) 차례가 돌아오는 플레이어 걸음 수(라운드 시작부터 도착한 칸 수)다. 걸음으로 정하지 않는 주기면 int.MaxValue.</summary>
    public virtual int StepsOf(int turn) => int.MaxValue;

    /// <summary>값을 검사해 잘못된 것을 errors에 더한다 — 효과의 로드 훅이 부른다.</summary>
    /// <param name="where">오류 문장 앞에 붙일 위치다.</param>
    /// <param name="errors">오류를 더할 목록이다.</param>
    public abstract void Validate(string where, List<string> errors);
}

/// <summary>라운드 진행 시간으로 정하는 주기 — firstSeconds초에 처음, 그 뒤 everySeconds초마다 돌아온다.</summary>
[Serializable]
[InteractionNode("Seconds", "초 주기", "라운드 시작 뒤 firstSeconds초에 처음, 그 뒤 everySeconds초마다 돌아온다 (라운드 진행 시간 기준 — 시작 연출 동안은 흐르지 않는다)")]
public sealed class SecondsPeriod : RoundEventPeriod
{
    [Tooltip("처음 돌아오는 라운드 진행 시간 (초) — 0 이상")]
    [JsonProperty("firstSeconds"), Min(0f)]
    public float FirstSeconds = 20f;

    [Tooltip("그 뒤 다시 돌아오는 간격 (초) — 0보다 커야 한다")]
    [JsonProperty("everySeconds"), Min(0.01f)]
    public float EverySeconds = 20f;

    public override float SecondsOf(int turn)
    {
        if (turn > 0 && EverySeconds <= 0f)
            return float.PositiveInfinity; // 간격이 없으면 첫 차례 하나뿐이다
        return FirstSeconds + turn * EverySeconds;
    }

    public override void Validate(string where, List<string> errors)
    {
        if (FirstSeconds < 0f)
            errors.Add($"{where}: firstSeconds는 0 이상 (현재 {FirstSeconds})");
        if (EverySeconds <= 0f)
            errors.Add($"{where}: everySeconds는 0보다 커야 함 (현재 {EverySeconds})");
    }
}

/// <summary>플레이어 걸음 수로 정하는 주기 — 라운드 시작부터 firstSteps칸째 도착했을 때 처음, 그 뒤 everySteps칸마다 돌아온다.</summary>
[Serializable]
[InteractionNode("PlayerSteps", "걸음 주기", "라운드 시작부터 플레이어가 firstSteps칸째 도착했을 때 처음, 그 뒤 everySteps칸마다 돌아온다 (점령이 열려 있는 동안의 도착만 센다)")]
public sealed class PlayerStepsPeriod : RoundEventPeriod
{
    [Tooltip("처음 돌아오는 걸음 수 (칸) — 1 이상")]
    [JsonProperty("firstSteps"), Min(1)]
    public int FirstSteps = 50;

    [Tooltip("그 뒤 다시 돌아오는 걸음 수 간격 (칸) — 1 이상")]
    [JsonProperty("everySteps"), Min(1)]
    public int EverySteps = 50;

    public override int StepsOf(int turn)
    {
        if (turn > 0 && EverySteps <= 0)
            return int.MaxValue; // 간격이 없으면 첫 차례 하나뿐이다
        long steps = FirstSteps + (long)turn * EverySteps;
        return steps >= int.MaxValue ? int.MaxValue : (int)steps;
    }

    public override void Validate(string where, List<string> errors)
    {
        if (FirstSteps < 1)
            errors.Add($"{where}: firstSteps는 1 이상 (현재 {FirstSteps})");
        if (EverySteps < 1)
            errors.Add($"{where}: everySteps는 1 이상 (현재 {EverySteps})");
    }
}

/// <summary>
/// 월드 좌표 한 점 — 라운드 기믹이 이 점이 든 칸을 고른다 (MapManager.WorldToCell). 맵 루트는 원점 · 무회전으로 스폰되므로 Stage Prefab에서 본 좌표 그대로다.
/// 노드 칸에 Unity 구조체를 두지 않는 규칙대로 x · y를 따로 둔다.
/// </summary>
[Serializable]
public sealed class WorldPoint
{
    [Tooltip("월드 X 좌표")]
    [JsonProperty("x")]
    public float X;

    [Tooltip("월드 Y 좌표")]
    [JsonProperty("y")]
    public float Y;

    /// <summary>값을 검사해 잘못된 것을 errors에 더한다 — 효과의 로드 훅이 부른다.</summary>
    /// <param name="where">오류 문장 앞에 붙일 위치다.</param>
    /// <param name="errors">오류를 더할 목록이다.</param>
    public void Validate(string where, List<string> errors)
    {
        if (float.IsNaN(X) || float.IsInfinity(X) || float.IsNaN(Y) || float.IsInfinity(Y))
            errors.Add($"{where}: x · y는 유한한 수 (현재 {X}, {Y})");
    }
}

/// <summary>
/// 공이 생기는 자리 하나 — 월드 좌표 (이 점이 든 칸의 가운데에 놓는다)와 그 자리의 생성 주기다. 공 효과 (RoundBall)의 지정 위치 목록이 쓴다.
/// 처음 공은 효과의 생성 주기 시작 (startSeconds)부터 firstSeconds초에, 그 뒤 공은 이 자리의 공이 사라진 때부터 everySeconds초 뒤에 놓는다.
/// 목록 칸 안에서도 바로 고칠 수 있게 종류를 고르지 않는 초 주기로 둔다.
/// 노드 칸에 Unity 구조체를 두지 않는 규칙대로 x · y를 따로 둔다.
/// </summary>
[Serializable]
public sealed class BallSpawnPoint
{
    [Tooltip("월드 X 좌표")]
    [JsonProperty("x")]
    public float X;

    [Tooltip("월드 Y 좌표")]
    [JsonProperty("y")]
    public float Y;

    [Tooltip("이 자리의 생성 주기 — 처음은 생성 주기 시작 (startSeconds) 뒤 firstSeconds초에, 그 뒤는 이 자리의 공이 사라진 때부터 everySeconds초 뒤에 공을 놓는다 (그때 칸이 비어 있지 않으면 빌 때 바로)")]
    [JsonProperty("period")]
    public SecondsPeriod Period = new SecondsPeriod { FirstSeconds = 7f, EverySeconds = 7f };

    /// <summary>값을 검사해 잘못된 것을 errors에 더한다 — 효과의 로드 훅이 부른다.</summary>
    /// <param name="where">오류 문장 앞에 붙일 위치다.</param>
    /// <param name="errors">오류를 더할 목록이다.</param>
    public void Validate(string where, List<string> errors)
    {
        if (float.IsNaN(X) || float.IsInfinity(X) || float.IsNaN(Y) || float.IsInfinity(Y))
            errors.Add($"{where}: x · y는 유한한 수 (현재 {X}, {Y})");
        RoundEventRuleChecks.Period(Period, $"{where}.period", errors);
    }
}

/// <summary>타일 범위의 모양이다.</summary>
public enum ETileRangeShape
{
    [InspectorName("사각형")] Square = 0,  // 가로 · 세로 · 대각선 모두 반지름까지 — 반지름 2면 5x5
    [InspectorName("마름모")] Diamond = 1, // 가로 거리 + 세로 거리가 반지름까지 — 반지름 2면 13칸
}

/// <summary>기준 칸 둘레의 타일 범위 부품 — 반지름과 모양.</summary>
[Serializable]
public sealed class TileRange
{
    [Tooltip("기준 칸에서 몇 칸까지인가 — 0이면 기준 칸 하나")]
    [JsonProperty("radius"), Min(0)]
    public int Radius = 2;

    [Tooltip("사각형: 가로 · 세로 · 대각선 모두 반지름까지 ((2×반지름+1)² 칸) / 마름모: 가로 거리 + 세로 거리가 반지름까지")]
    [JsonProperty("shape"), JsonConverter(typeof(StringEnumConverter))]
    public ETileRangeShape Shape = ETileRangeShape.Square;

    /// <summary>기준 칸에서 (dx, dy)만큼 떨어진 칸이 범위 안인지 나타낸다. dx · dy는 -Radius ~ Radius로 돌 때 쓴다.</summary>
    public bool Contains(int dx, int dy)
    {
        int x = Mathf.Abs(dx);
        int y = Mathf.Abs(dy);
        return Shape == ETileRangeShape.Diamond ? x + y <= Radius : Mathf.Max(x, y) <= Radius;
    }

    /// <summary>값을 검사해 잘못된 것을 errors에 더한다 — 효과의 로드 훅이 부른다.</summary>
    /// <param name="where">오류 문장 앞에 붙일 위치다.</param>
    /// <param name="errors">오류를 더할 목록이다.</param>
    public void Validate(string where, List<string> errors)
    {
        if (Radius < 0)
            errors.Add($"{where}: radius는 0 이상 (현재 {Radius})");
        if (Enum.IsDefined(typeof(ETileRangeShape), Shape) == false)
            errors.Add($"{where}: shape가 Square · Diamond가 아님 (현재 {(int)Shape})");
    }
}
