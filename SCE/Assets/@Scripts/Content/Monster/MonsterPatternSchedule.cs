using System.Collections.Generic;
using UnityEngine;
using static Define;

public enum MonsterPattern
{
    Basic, A, B
}

/// <summary>
/// 스폰 때 받은 라운드 패턴 시간표 — 라운드 시작 지연 동안 기본 구간에 머문 뒤, 시간표 한 줄을 차례로 따르고 되풀이한다.
/// 구간 부품은 트리의 노드 설정이라 로드 뒤 바뀌지 않아 복사하지 않고 가리킨다. 기본값은 시간표 없음 (늘 기본 구간)이다.
/// </summary>
public readonly struct MonsterPatternPlan
{
    private readonly MonsterPatternSegment[] _segments;
    private readonly float _startDelaySeconds;
    /// <summary>한 바퀴 (모든 구간 길이의 합)의 초다 — 0 이하면 되풀이하지 않는다.</summary>
    private readonly float _cycleSeconds;

    public bool IsScheduled => _segments != null && _segments.Length > 0;

    internal MonsterPatternPlan(MonsterPatternSegment[] segments, float startDelaySeconds)
    {
        _segments = segments;
        _startDelaySeconds = startDelaySeconds;
        _cycleSeconds = 0f;
        if (segments == null)
            return;
        for (int i = 0; i < segments.Length; i++)
            _cycleSeconds += segments[i].Seconds;
    }

    /// <summary>
    /// 라운드 경과 시간 elapsed의 구간 — 시작 지연 중에는 기본 구간이다.
    /// 지연을 뺀 경과 시간을 한 바퀴 길이로 나눈 나머지로 현재 구간을 찾는다. O(구간 수)
    /// </summary>
    public MonsterPattern At(float elapsed)
    {
        if (!IsScheduled || (_startDelaySeconds > 0f && elapsed < _startDelaySeconds))
            return MonsterPattern.Basic;

        double patternElapsed = (double)elapsed - _startDelaySeconds;
        double position = patternElapsed > 0.0 && _cycleSeconds > 0f ? patternElapsed % _cycleSeconds : patternElapsed;
        int last = _segments.Length - 1;
        float end = 0f;
        for (int i = 0; i < last; i++)
        {
            end += _segments[i].Seconds;
            if (position < end)
                return _segments[i].Slot;
        }
        return _segments[last].Slot;
    }

    /// <summary>
    /// 편집기 로그 — previousElapsed 뒤 elapsed까지 사이에 구간이 바뀌기 noticeSeconds 전을 지났는지 (바뀌는 때는 아직 오지 않았고 duration 전이다).
    /// elapsed + noticeSeconds를 넘지 않는 마지막 구간 경계를 본다 — 되풀이하므로 마지막 구간이 끝나 첫 구간으로 넘어가는 때도 경계다. 그 경계의 앞뒤 구간이 같으면 false. O(구간 수)
    /// </summary>
    /// <param name="changeAt">바뀌는 라운드 시각(초)이다.</param>
    /// <param name="from">바뀌기 전 구간이다.</param>
    /// <param name="to">바뀐 뒤 구간이다.</param>
    internal bool TryGetNoticedChange(double previousElapsed, double elapsed, float noticeSeconds, float duration,
        out float changeAt, out MonsterPattern from, out MonsterPattern to)
    {
        changeAt = 0f;
        from = to = MonsterPattern.Basic;
        if (!IsScheduled || _cycleSeconds <= 0f)
            return false;

        // 패턴 시작 기준으로 옮긴 뒤 horizon까지의 마지막 경계를 찾는다.
        double horizon = elapsed + noticeSeconds - _startDelaySeconds;
        if (horizon < 0.0)
            return false;
        double cycleStart = System.Math.Floor(horizon / _cycleSeconds) * _cycleSeconds;
        double position = horizon - cycleStart;
        // boundary는 찾은 경계 바로 앞 구간의 번호이며 -1이면 이 바퀴 안에는 position까지 경계가 없다.
        int boundary = -1;
        float end = 0f;
        float boundaryEnd = 0f;
        for (int i = 0; i < _segments.Length - 1; i++)
        {
            end += _segments[i].Seconds;
            if (end > position)
                break;
            boundary = i;
            boundaryEnd = end;
        }

        int last = _segments.Length - 1;
        double change;
        if (boundary >= 0)
        {
            change = cycleStart + boundaryEnd;
            from = _segments[boundary].Slot;
            to = _segments[boundary + 1].Slot;
        }
        else
        {
            // 바퀴 시작 직전은 이전 바퀴의 마지막 구간 또는 시작 지연의 기본 구간이다.
            if (cycleStart <= 0.0 && _startDelaySeconds <= 0f)
                return false;
            change = cycleStart;
            from = cycleStart > 0.0 ? _segments[last].Slot : MonsterPattern.Basic;
            to = _segments[0].Slot;
        }
        change += _startDelaySeconds;
        changeAt = (float)change;
        if (previousElapsed >= change - noticeSeconds || elapsed >= change || change >= duration)
            return false;
        return from != to;
    }
}

public static class MonsterPatternSchedule
{
    private const int ChangeNoticeSeconds = 5;

    /// <summary>편집기 로그 — 스폰한 몬스터가 받은 시간표를 트리마다 처음 것 하나씩, 트리 Id 차례 (Ordinal)로 plans에 둔다. 시간표가 없으면 두지 않는다. O(트리 수)</summary>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    internal static void NotePlanForLog(List<(string TreeId, MonsterPatternPlan Plan)> plans, string treeId, MonsterPatternPlan plan)
    {
        if (!plan.IsScheduled)
            return;
        int index = 0;
        while (index < plans.Count && string.CompareOrdinal(plans[index].TreeId, treeId) < 0)
            index++;
        if (index < plans.Count && plans[index].TreeId == treeId)
            return;
        plans.Insert(index, (treeId, plan));
    }

    /// <summary>
    /// 편집기 로그 — 구간이 바뀌기 ChangeNoticeSeconds 전을 지난 프레임에 "전환 N초 전 (M초 예정) | 트리 Id 앞 → 뒤"를 남긴다. 같은 때 바뀌는 트리는 한 줄에 " / "로 잇는다.
    /// O(트리 수² × 구간 수)
    /// </summary>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    internal static void LogUpcomingChange(List<(string TreeId, MonsterPatternPlan Plan)> plans, double previousElapsed,
        double elapsed, float duration)
    {
        for (int i = 0; i < plans.Count; i++)
        {
            if (!plans[i].Plan.TryGetNoticedChange(previousElapsed, elapsed, ChangeNoticeSeconds, duration, out float changeAt,
                    out MonsterPattern from, out MonsterPattern to)
                || ChangesAtBefore(plans, i, previousElapsed, elapsed, duration, changeAt))
                continue; // 바뀌지 않거나, 같은 때 바뀌는 앞 트리의 줄에 이미 적었다

            string changes = DescribeChange(plans[i].TreeId, from, to);
            for (int j = i + 1; j < plans.Count; j++)
            {
                if (plans[j].Plan.TryGetNoticedChange(previousElapsed, elapsed, ChangeNoticeSeconds, duration, out float otherAt,
                        out MonsterPattern otherFrom, out MonsterPattern otherTo) && otherAt == changeAt)
                    changes += " / " + DescribeChange(plans[j].TreeId, otherFrom, otherTo);
            }
            LogPrinter.Log($"[몬스터 패턴] 전환 {ChangeNoticeSeconds}초 전 ({changeAt}초 예정) | {changes}");
        }
    }

    /// <summary>index 앞의 트리 가운데 같은 프레임에 changeAt에 바뀐다고 알리는 것이 있는가. O(트리 수 × 구간 수)</summary>
    private static bool ChangesAtBefore(List<(string TreeId, MonsterPatternPlan Plan)> plans, int index,
        double previousElapsed, double elapsed, float duration, float changeAt)
    {
        for (int j = 0; j < index; j++)
        {
            if (plans[j].Plan.TryGetNoticedChange(previousElapsed, elapsed, ChangeNoticeSeconds, duration, out float otherAt,
                    out _, out _) && otherAt == changeAt)
                return true;
        }
        return false;
    }

    private static string DescribeChange(string treeId, MonsterPattern previous, MonsterPattern next)
    {
        string from = previous == MonsterPattern.Basic ? "기본" : previous.ToString();
        string to = next == MonsterPattern.Basic ? "기본" : next.ToString();
        return $"{treeId} {from} → {to}";
    }
}
