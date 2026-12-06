using System.Collections.Generic;
using UnityEngine;
using static Define;

public enum MonsterPattern
{
    Basic, A, B
}

public readonly struct MonsterPatternPlan
{
    private readonly string _sequence;
    private readonly int _period;

    public bool IsSnowman { get; }
    public bool IsScheduled => !string.IsNullOrEmpty(_sequence);

    internal MonsterPatternPlan(string sequence, int period, bool isSnowman)
    {
        _sequence = sequence;
        _period = period;
        IsSnowman = isSnowman;
    }

    public MonsterPattern At(float elapsed)
    {
        if (!IsScheduled)
            return MonsterPattern.Basic;

        // 행동이 길어져도 라운드 시계의 현재 구간을 읽는다.
        int slot = Mathf.Clamp(Mathf.FloorToInt(elapsed / _period), 0, _sequence.Length - 1);
        return _sequence[slot] switch
        {
            'A' => MonsterPattern.A,
            'B' => MonsterPattern.B,
            _ => MonsterPattern.Basic
        };
    }
}

public static class MonsterPatternSchedule
{
    public const int SlimeId = 200;
    public const int SnowmanId = 300;
    private const int ChangeNoticeSeconds = 5;

    private static readonly int[] Periods = { 15, 12, 10 };
    private static readonly string[] Single = { "-A-B", "-AB-A", "-B-A-A" };
    private static readonly string[] MixedSlime = { "B-AB", "BA-BA", "BAB-AB" };
    private static readonly string[] MixedSnowman = { "BA-A", "BA-AB", "BAB-AB" };

    public static bool HasStage(int stageId) => stageId >= 1 && stageId <= 3;

    public static MonsterPatternPlan GetPlan(int stageId, ERound round, int monsterId)
    {
        int index = (int)round;
        bool snowman = monsterId == SnowmanId;
        if (!HasStage(stageId) || (uint)index >= Periods.Length ||
            (monsterId != SlimeId && !snowman) || (stageId == 1 && snowman) ||
            (stageId == 2 && !snowman))
            return default;

        string[] sequence = stageId != 3 ? Single : snowman ? MixedSnowman : MixedSlime;
        return new MonsterPatternPlan(sequence[index], Periods[index], snowman);
    }

    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    internal static void LogUpcomingChange(int stageId, ERound round, double previousElapsed,
        double elapsed, float duration)
    {
        int roundIndex = (int)round;
        if (!HasStage(stageId) || (uint)roundIndex >= Periods.Length)
            return;

        int period = Periods[roundIndex];
        int changeAt = (int)((elapsed + ChangeNoticeSeconds) / period) * period;
        int noticeAt = changeAt - ChangeNoticeSeconds;
        if (previousElapsed >= noticeAt || elapsed >= changeAt || changeAt >= duration)
            return;

        string slime = DescribeChange(GetPlan(stageId, round, SlimeId), "슬라임 고양이", changeAt - period, changeAt);
        string snowman = DescribeChange(GetPlan(stageId, round, SnowmanId), "눈사람 고양이", changeAt - period, changeAt);
        if (slime == null && snowman == null)
            return;

        string changes = slime == null || snowman == null ? slime ?? snowman : $"{slime} / {snowman}";
        LogPrinter.Log($"[몬스터 패턴] 전환 {ChangeNoticeSeconds}초 전 ({changeAt}초 예정) | {changes}");
    }

    private static string DescribeChange(MonsterPatternPlan plan, string name, int previousSlot, int nextSlot)
    {
        MonsterPattern previous = plan.At(previousSlot);
        MonsterPattern next = plan.At(nextSlot);
        if (previous == next)
            return null;

        string from = previous == MonsterPattern.Basic ? "기본" : previous.ToString();
        string to = next == MonsterPattern.Basic ? "기본" : next.ToString();
        return $"{name} {from} → {to}";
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
