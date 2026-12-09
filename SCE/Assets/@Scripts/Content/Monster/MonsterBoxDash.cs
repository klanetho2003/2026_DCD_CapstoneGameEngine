using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>박스 목표 돌진 노드의 값 — 행동 트리 노드가 갱신마다 넘긴다. 키 값이 범위를 벗어나면 가장 가까운 쓸 수 있는 값으로 고친다.</summary>
public readonly struct MonsterBoxDashSettings
{
    /// <summary>돌진할 최대 칸 수(가운데 줄 길이)다.</summary>
    public readonly int Cells;
    /// <summary>가운데 줄의 각 칸에서 좌우로 넓힐 칸 수다.</summary>
    public readonly int SideCells;
    /// <summary>박스 목표로 보는 박스까지의 가장 가까운 거리(칸)다.</summary>
    public readonly int BoxMinCells;
    /// <summary>박스 목표로 보는 박스까지의 가장 먼 거리(칸)다.</summary>
    public readonly int BoxMaxCells;
    /// <summary>박스 목표 돌진에 필요한 예상 실점(범위의 플레이어 땅 칸 수)이다.</summary>
    public readonly int BoxMinLoss;
    /// <summary>일반 점령 돌진에 필요한 예상 실점이다.</summary>
    public readonly int CaptureMinLoss;
    /// <summary>방향을 정한 뒤 제자리에서 범위와 예상 실점을 보이는 시간(초)이다.</summary>
    public readonly float TelegraphSeconds;
    /// <summary>기본 칸 이동 속도에 곱할 돌진 속도 배율이다.</summary>
    public readonly float SpeedMultiplier;
    /// <summary>준비된 뒤 이 시간(초)이 지나야 일반 점령 돌진을 본다.</summary>
    public readonly float CaptureAfterSeconds;
    /// <summary>돌진이 멈춘 뒤(기절 · 경직 · 숨 고르기 포함) 다음 돌진을 준비하기까지의 시간(초)이다.</summary>
    public readonly float CooldownSeconds;
    /// <summary>바로 앞 박스에 막혔을 때 기절하는 시간(초)이다.</summary>
    public readonly float StunSeconds;
    /// <summary>벽 · 맵 끝 · 다른 몬스터에 막혔을 때 멈추는 시간(초)이다.</summary>
    public readonly float StiffSeconds;
    /// <summary>Cells칸을 다 갔을 때 숨 고르는 시간(초)이다.</summary>
    public readonly float RestSeconds;
    /// <summary>순찰 · 자리 찾기 한 칸 도착 뒤 쉬는 시간(초)이다.</summary>
    public readonly float PauseSeconds;
    /// <summary>순찰 · 자리 찾기 한 칸이 막혔을 때 다시 정하기까지의 시간(초)이다.</summary>
    public readonly float RetrySeconds;

    public MonsterBoxDashSettings(int cells, int sideCells, int boxMinCells, int boxMaxCells, int boxMinLoss, int captureMinLoss,
        float telegraphSeconds, float speedMultiplier, float captureAfterSeconds, float cooldownSeconds,
        float stunSeconds, float stiffSeconds, float restSeconds, float pauseSeconds, float retrySeconds)
    {
        Cells = Math.Max(1, cells);
        SideCells = Math.Max(0, sideCells);
        BoxMinCells = Math.Max(1, boxMinCells);
        BoxMaxCells = Math.Max(BoxMinCells, boxMaxCells);
        BoxMinLoss = Math.Max(0, boxMinLoss);
        CaptureMinLoss = Math.Max(0, captureMinLoss);
        TelegraphSeconds = Math.Max(0f, telegraphSeconds);
        SpeedMultiplier = speedMultiplier > 0f ? speedMultiplier : 1f;
        CaptureAfterSeconds = Math.Max(0f, captureAfterSeconds);
        CooldownSeconds = Math.Max(0f, cooldownSeconds);
        StunSeconds = Math.Max(0f, stunSeconds);
        StiffSeconds = Math.Max(0f, stiffSeconds);
        RestSeconds = Math.Max(0f, restSeconds);
        PauseSeconds = Math.Max(0f, pauseSeconds);
        RetrySeconds = Math.Max(0f, retrySeconds);
    }
}

/// <summary>
/// 박스 목표 돌진의 범위 규칙 — 예고 표시 · 예상 실점 · 실제 점령이 모두 이 규칙을 쓴다.
/// 가운데 줄: origin 앞 칸부터 direction으로 최대 cells칸이며 벽 · 맵 끝 · 박스(밀려 가는 칸 포함)를 만나면 그 바로 앞에서 끝난다.
/// 옆: 가운데 줄의 각 칸에서 좌우로 sideCells칸씩이며 벽 · 박스를 만나면 그쪽으로는 더 넓히지 않는다. 캐릭터는 범위를 막지 않는다.
/// </summary>
internal static class MonsterDashRange
{
    /// <summary>가운데 줄이 끝난 이유 — 칸 수를 다 감 · 벽(맵 끝 · 영역 밖 포함) · 박스</summary>
    public enum EStop : byte
    {
        Full, Wall, Box
    }

    /// <summary>origin에서 direction으로 막히지 않고 이어진 칸 수(최대 maxCells)와 그다음 칸이 막힌 이유를 구한다. O(maxCells)</summary>
    /// <param name="map">벽 · 박스를 볼 맵이다.</param>
    /// <param name="origin">돌진을 시작하는 칸이다.</param>
    /// <param name="direction">상하좌우 한 칸 방향이다.</param>
    /// <param name="maxCells">볼 최대 칸 수다.</param>
    /// <param name="stop">maxCells칸 안에서 막혔으면 그 이유, 아니면 Full이다.</param>
    public static int CountOpen(MapManager map, Vector2Int origin, Vector2Int direction, int maxCells, out EStop stop)
    {
        for (int i = 1; i <= maxCells; i++)
        {
            EPatternCellBlock block = map.GetPatternBlock(origin + direction * i);
            if (block != EPatternCellBlock.None)
            {
                stop = block == EPatternCellBlock.Box ? EStop.Box : EStop.Wall;
                return i - 1;
            }
        }
        stop = EStop.Full;
        return maxCells;
    }

    /// <summary>origin에서 direction으로 maxCells칸 안에 처음 만나는 막힘이 박스면 그 박스까지의 거리(칸), 벽이 먼저거나 막힘이 없으면 0이다. O(maxCells)</summary>
    public static int BoxDistance(MapManager map, Vector2Int origin, Vector2Int direction, int maxCells)
    {
        int open = CountOpen(map, origin, direction, maxCells, out EStop stop);
        return stop == EStop.Box ? open + 1 : 0;
    }

    /// <summary>center의 좌우로 sideCells칸씩 넓힌 칸을 cells에 더한다 (center는 넣지 않는다). O(sideCells)</summary>
    /// <param name="map">벽 · 박스를 볼 맵이다.</param>
    /// <param name="center">가운데 줄의 칸이다.</param>
    /// <param name="direction">돌진 방향이다.</param>
    /// <param name="sideCells">한쪽으로 넓힐 칸 수다.</param>
    /// <param name="cells">넓힌 칸을 더할 목록이다.</param>
    public static void AddSides(MapManager map, Vector2Int center, Vector2Int direction, int sideCells, List<Vector2Int> cells)
    {
        Vector2Int right = TilePatrolRule.TurnRight(direction);
        AddSide(map, center, right, sideCells, cells);
        AddSide(map, center, -right, sideCells, cells);
    }

    private static void AddSide(MapManager map, Vector2Int center, Vector2Int step, int sideCells, List<Vector2Int> cells)
    {
        for (int i = 1; i <= sideCells; i++)
        {
            // cell은 center에서 step 쪽으로 i칸 떨어진 옆 칸이다.
            Vector2Int cell = center + step * i;
            if (map.GetPatternBlock(cell) != EPatternCellBlock.None)
                return;
            cells.Add(cell);
        }
    }

    /// <summary>범위 전체(가운데 줄 + 옆)를 range에 담고 그 가운데 플레이어 땅 칸 수(예상 실점)를 돌려준다. O(cells × sideCells)</summary>
    /// <param name="map">벽 · 박스 · 땅 주인을 볼 맵이다.</param>
    /// <param name="origin">돌진을 시작하는 칸이다.</param>
    /// <param name="direction">돌진 방향이다.</param>
    /// <param name="cells">가운데 줄의 최대 칸 수다.</param>
    /// <param name="sideCells">좌우로 넓힐 칸 수다.</param>
    /// <param name="range">범위 칸을 담을 목록이며 먼저 비운다.</param>
    public static int Collect(MapManager map, Vector2Int origin, Vector2Int direction, int cells, int sideCells, List<Vector2Int> range)
    {
        range.Clear();
        int length = CountOpen(map, origin, direction, cells, out _);
        for (int i = 1; i <= length; i++)
        {
            // center는 가운데 줄의 i번째 칸이다.
            Vector2Int center = origin + direction * i;
            range.Add(center);
            AddSides(map, center, direction, sideCells, range);
        }
        int loss = 0;
        for (int i = 0; i < range.Count; i++)
        {
            if (map.GetTileOwner(range[i]) == TileOwner.Player)
                loss++;
        }
        return loss;
    }
}
