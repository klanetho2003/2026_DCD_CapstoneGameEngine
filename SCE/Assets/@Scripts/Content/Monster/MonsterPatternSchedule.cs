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

    /// <summary>기획안의 동시 출현 개체를 한 웨이브에 두고 기존 맵의 마커 위치를 우선 사용한다.</summary>
    public static StageSpawnData BuildWave(int stageId, StageSpawnData authored, MapManager map)
    {
        var content = new StageSpawnData();
        var wave = new List<SpawnInfo>(2);
        content.Waves.Add(wave);
        if (stageId != 2)
            AppendSpawn(wave, SlimeId, authored, map);
        if (stageId != 1)
            AppendSpawn(wave, SnowmanId, authored, map);
        return content;
    }

    private static void AppendSpawn(List<SpawnInfo> wave, int id, StageSpawnData authored, MapManager map)
    {
        if (map.Area == null)
            return;
        Vector2Int? used = wave.Count > 0 ? wave[0].Cell : (Vector2Int?)null;
        Vector2Int? firstMarker = null;
        // 웨이브가 여러 개여도 라운드 시작 배치를 기준으로 삼는다.
        for (int i = 0; i < authored.Waves.Count; i++)
        {
            List<SpawnInfo> markers = authored.Waves[i];
            if (markers.Count == 0)
                continue;
            foreach (SpawnInfo marker in markers)
            {
                if (marker.ObjectType != EObjectType.Monster || marker.Cell == used)
                    continue;
                if (!firstMarker.HasValue || marker.DataId == id)
                    firstMarker = marker.Cell;
                if (marker.DataId == id)
                    break;
            }
            break;
        }

        Vector2Int? best = null;
        int bestScore = int.MinValue;
        foreach (Vector2Int cell in map.Area.Bounds.allPositionsWithin)
        {
            if (used == cell || !map.CanStartStep(cell, null))
                continue;
            int score = 0;
            if (firstMarker.HasValue)
                score = -Distance(cell, firstMarker.Value);
            else if (used.HasValue)
                score = Distance(cell, used.Value);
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
