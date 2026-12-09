using System.Collections.Generic;
using UnityEngine;
using static Define;

public enum MonsterPattern
{
    Basic, A, B
}

/// <summary>
/// 스폰 때 받은 라운드 패턴 시간표 — 트리의 패턴 시간표 (BehaviorPatternScheduleDecorator) 한 줄의 구간 부품 목록을 라운드 시작부터 차례로 따르고, 다 지나면 처음 구간부터 되풀이한다.
/// 구간 부품은 트리의 노드 설정이라 로드 뒤 바뀌지 않아 복사하지 않고 가리킨다. 기본값은 시간표 없음 (늘 기본 구간)이다.
/// </summary>
public readonly struct MonsterPatternPlan
{
    private readonly MonsterPatternSegment[] _segments;
    /// <summary>한 바퀴 (모든 구간 길이의 합)의 초다 — 0 이하면 되풀이하지 않는다.</summary>
    private readonly float _cycleSeconds;

    public bool IsScheduled => _segments != null && _segments.Length > 0;

    internal MonsterPatternPlan(MonsterPatternSegment[] segments)
    {
        _segments = segments;
        _cycleSeconds = 0f;
        if (segments == null)
            return;
        for (int i = 0; i < segments.Length; i++)
            _cycleSeconds += segments[i].Seconds;
    }

    /// <summary>
    /// 라운드 경과 시간 elapsed의 구간 — 한 바퀴 안의 위치 (elapsed를 한 바퀴 길이로 나눈 나머지)에서 앞 구간부터 길이를 더해 그 끝 전인 첫 구간이다.
    /// 0 전이면 첫 구간이다. O(구간 수)
    /// </summary>
    public MonsterPattern At(float elapsed)
    {
        if (!IsScheduled)
            return MonsterPattern.Basic;

        // 행동이 길어져도 라운드 시계의 현재 구간을 읽는다 — 다 지나면 처음 구간부터 되풀이한다.
        float position = elapsed > 0f && _cycleSeconds > 0f ? elapsed % _cycleSeconds : elapsed;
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

        // horizon까지의 마지막 경계를 horizon이 든 바퀴 안에서 찾는다.
        double horizon = elapsed + noticeSeconds;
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
            // 이 바퀴의 첫 경계 전 — 앞 바퀴의 마지막 구간이 끝나는 때 (첫 바퀴면 경계가 없다)
            if (cycleStart <= 0.0)
                return false;
            change = cycleStart;
            from = _segments[last].Slot;
            to = _segments[0].Slot;
        }
        changeAt = (float)change;
        if (previousElapsed >= change - noticeSeconds || elapsed >= change || change >= duration)
            return false;
        return from != to;
    }
}

public static class MonsterPatternSchedule
{
    public const int SlimeId = 200;
    public const int SnowmanId = 300;
    private const int ChangeNoticeSeconds = 5;

    public static bool HasStage(int stageId) => stageId >= 1 && stageId <= 3;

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

    /// <summary>
    /// 기획안의 동시 출현 구성을 한 웨이브에 두고, 라운드 시작 배치(맵에서 마커가 있는 첫 웨이브)의 몬스터 마커 하나에 한 마리씩 놓는다.
    /// 1) 구성 종류마다 마커를 하나씩 고른다 — 그 종류로 칠한 마커, 없으면 남은 첫 마커. 남은 마커가 없는 종류는 다른 몬스터와 가장 먼 빈 칸에 둔다.
    /// 2) 남은 마커에도 한 마리씩 둔다 — 마커의 종류가 구성에 있으면 그 종류, 없으면 구성의 첫 종류.
    /// 마커 칸이 차 있으면 스폰할 때 CreatureSpawnHelper가 가장 가까운 빈 칸으로 옮긴다. O(마커 수 × 구성 종류 수 + 영역 칸 수)
    /// </summary>
    public static StageSpawnData BuildWave(int stageId, StageSpawnData authored, MapManager map)
    {
        var content = new StageSpawnData();
        List<SpawnInfo> markers = FirstMarkers(authored);
        var wave = new List<SpawnInfo>(Mathf.Max(markers != null ? markers.Count : 0, 2));
        content.Waves.Add(wave);
        if (map.Area == null)
            return content;

        // taken[i]는 i번 마커에 이미 한 마리를 놓았는지다.
        bool[] taken = markers != null ? new bool[markers.Count] : null;
        if (IsInComposition(stageId, SlimeId))
            AppendSpawn(wave, SlimeId, markers, taken, map);
        if (IsInComposition(stageId, SnowmanId))
            AppendSpawn(wave, SnowmanId, markers, taken, map);
        if (markers == null)
            return content;

        // firstKind는 구성에 없는 종류로 칠한 마커에 줄 종류다.
        int firstKind = IsInComposition(stageId, SlimeId) ? SlimeId : SnowmanId;
        for (int i = 0; i < markers.Count; i++)
        {
            SpawnInfo marker = markers[i];
            if (taken[i] || marker.ObjectType != EObjectType.Monster)
                continue;
            int kind = IsInComposition(stageId, marker.DataId) ? marker.DataId : firstKind;
            wave.Add(new SpawnInfo(EObjectType.Monster, kind, marker.Cell));
        }
        return content;
    }

    /// <summary>그 스테이지의 기획안 출현 구성에 있는 종류인지 나타낸다 — 1: 슬라임, 2: 눈사람, 3: 슬라임 · 눈사람.</summary>
    private static bool IsInComposition(int stageId, int monsterId)
    {
        return (monsterId == SlimeId && stageId != 2) || (monsterId == SnowmanId && stageId != 1);
    }

    /// <summary>라운드 시작 배치 — 맵에 저장된 웨이브 가운데 마커가 있는 첫 웨이브다. 없으면 null이다.</summary>
    private static List<SpawnInfo> FirstMarkers(StageSpawnData authored)
    {
        for (int i = 0; i < authored.Waves.Count; i++)
        {
            if (authored.Waves[i].Count > 0)
                return authored.Waves[i];
        }
        return null;
    }

    /// <summary>한 종류를 한 마리 놓는다 — 그 종류로 칠한 마커, 없으면 남은 첫 마커. 남은 마커가 없으면 다른 몬스터와 가장 먼 빈 칸이다.</summary>
    /// <param name="markers">라운드 시작 배치의 마커이며 null일 수 있다.</param>
    /// <param name="taken">마커마다 이미 한 마리를 놓았는지이며 고른 마커를 표시한다.</param>
    private static void AppendSpawn(List<SpawnInfo> wave, int id, List<SpawnInfo> markers, bool[] taken, MapManager map)
    {
        // pick은 고른 마커의 번호이며 -1이면 남은 마커가 없다.
        int pick = -1;
        for (int i = 0; markers != null && i < markers.Count; i++)
        {
            if (taken[i] || markers[i].ObjectType != EObjectType.Monster)
                continue;
            if (pick < 0 || markers[i].DataId == id)
                pick = i;
            if (markers[i].DataId == id)
                break;
        }
        if (pick >= 0)
        {
            taken[pick] = true;
            wave.Add(new SpawnInfo(EObjectType.Monster, id, markers[pick].Cell));
            return;
        }

        Vector2Int? used = wave.Count > 0 ? wave[0].Cell : (Vector2Int?)null;
        Vector2Int? best = null;
        int bestScore = int.MinValue;
        foreach (Vector2Int cell in map.Area.Bounds.allPositionsWithin)
        {
            if (used == cell || !map.CanStartStep(cell, null))
                continue;
            int score = used.HasValue ? Distance(cell, used.Value) : 0;
            if (score <= bestScore)
                continue;
            best = cell;
            bestScore = score;
        }
        if (best.HasValue)
            wave.Add(new SpawnInfo(EObjectType.Monster, id, best.Value));
        else
            LogPrinter.LogWarning($"[Round] 패턴 몬스터 {id}를 시작할 빈 칸 없음");
    }

    private static int Distance(Vector2Int a, Vector2Int b)
    {
        return Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);
    }
}
