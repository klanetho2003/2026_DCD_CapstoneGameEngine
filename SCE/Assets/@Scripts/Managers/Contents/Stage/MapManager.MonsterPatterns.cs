using System.Collections.Generic;
using UnityEngine;

/// <summary>몬스터 패턴이 칸을 볼 때 막힌 이유 — 캐릭터는 보지 않는다.</summary>
internal enum EPatternCellBlock : byte
{
    /// <summary>막히지 않았다.</summary>
    None,
    /// <summary>벽 · 맵 밖 · 라운드 영역 밖 · 외부 차단 칸이다.</summary>
    Wall,
    /// <summary>박스이거나 밀려 가는 박스가 도착할 칸이다.</summary>
    Box,
}

public partial class MapManager
{
    private readonly Dictionary<Vector2Int, SpriteRenderer> _snow = new();

    internal Transform PatternVisualRoot => _view.RootTransform;

    /// <summary>박스 목표 돌진의 예고가 시작되거나 예상 실점이 바뀔 때 알린다 — 인자 = 몬스터, 몬스터가 선 칸, 예상 실점(범위 안 플레이어 땅 칸 수). 예고가 끝나면 DashWarningEnded를 알린다.</summary>
    public event System.Action<MonsterBase, Vector2Int, int> DashWarningChanged;

    /// <summary>박스 목표 돌진의 예고가 끝났을 때(돌진 시작 · 몬스터 정리) 알린다 — 인자 = 몬스터.</summary>
    public event System.Action<MonsterBase> DashWarningEnded;

    /// <summary>박스 목표 돌진이 바로 앞 박스 · 벽 · 맵 끝에 부딪혀 기절했을 때 알린다 — 인자 = 몬스터, 멈춘 칸.</summary>
    public event System.Action<MonsterBase, Vector2Int> DashBumped;

    /// <summary>몬스터의 박스 목표 돌진 예고 · 예상 실점을 알린다.</summary>
    internal void NotifyDashWarning(MonsterBase monster, Vector2Int cell, int expectedLoss)
    {
        DashWarningChanged?.Invoke(monster, cell, expectedLoss);
    }

    /// <summary>몬스터의 박스 목표 돌진 예고가 끝났음을 알린다.</summary>
    internal void NotifyDashWarningEnded(MonsterBase monster)
    {
        DashWarningEnded?.Invoke(monster);
    }

    /// <summary>몬스터의 박스 목표 돌진이 부딪혀 멈췄음을 알린다.</summary>
    internal void NotifyDashBumped(MonsterBase monster, Vector2Int cell)
    {
        DashBumped?.Invoke(monster, cell);
    }

    /// <summary>패턴이 칸을 볼 때 막힌 이유 — 벽 · 맵 밖 · 영역 밖 · 외부 차단이면 Wall, 박스 · 박스 도착 예정이면 Box, 아니면 None이다. 캐릭터는 보지 않는다.</summary>
    /// <param name="cell">볼 칸이다.</param>
    internal EPatternCellBlock GetPatternBlock(Vector2Int cell)
    {
        if (!IsTerrainCellWalkable(cell))
            return EPatternCellBlock.Wall;
        return IsBoxCellAccessible(cell, null) ? EPatternCellBlock.None : EPatternCellBlock.Box;
    }

    /// <summary>몬스터 패턴이 칸 하나를 몬스터 땅으로 만든다 — 걸을 수 있는 칸이고 점령이 열려 있을 때만. 주인이 바뀌었으면 참.</summary>
    /// <param name="cell">몬스터 땅으로 만들 칸이다.</param>
    internal bool CapturePatternCell(Vector2Int cell)
    {
        if (!IsTerrainCellWalkable(cell) || !_territory.TryCapture(cell, TileOwner.Monster))
            return false;
        _view.SetTerritoryOwner(cell, TileOwner.Monster);
        return true;
    }

    // 움직이는 캐릭터나 박스의 목적지 예약으로 체크메이트를 선언하지 않는다.
    internal bool IsPocketTerrain(Vector2Int cell)
    {
        return IsTerrainCellWalkable(cell) && !TryGetBox(cell, out _);
    }

    internal bool IsPatternObstacle(Vector2Int cell)
    {
        return !IsWalkableCell(cell) ||
            (_occupants.TryGetValue((cell, true), out CreatureMovement occupant) &&
             occupant != null && occupant.CanOccupyCell && occupant.IsPlayerControlled);
    }

    internal void CaptureSnowballNeighbors(Vector2Int center)
    {
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                Vector2Int cell = center + new Vector2Int(x, y);
                if (cell != center)
                    CapturePatternCell(cell);
            }
        }
    }

    internal void LeavePatternSnow(Vector2Int cell)
    {
        if (_snow.ContainsKey(cell))
            return;
        SpriteRenderer marker = null;
        if (PatternVisualRoot != null)
        {
            marker = CreateSnowMarker();
            marker.transform.position = CellCenterToWorld(cell);
            marker.transform.localScale = Vector3.one * _grid.CellSize;
        }
        _snow.Add(cell, marker);
    }

    /// <summary>눈 프리팹 (SnowTile, PreLoad)의 무작위 무늬로 눈 그림을 만든다 — 프리팹이 없으면 예전 코드 그림을 쓴다.</summary>
    private SpriteRenderer CreateSnowMarker()
    {
        // prefab은 Addressable에서 미리 읽어 둔 눈 그림 프리팹이다.
        GameObject prefab = Managers.Resource.Load<GameObject>(SnowTilePrefabKey);
        if (prefab != null)
        {
            // view는 생길 때 눈 무늬를 무작위로 고른 그림이다.
            GameObject snow = Object.Instantiate(prefab, PatternVisualRoot);
            SnowTileView view = snow.GetComponent<SnowTileView>();
            if (view != null && view.Renderer != null && view.Renderer.gameObject == snow)
                return view.Renderer;
            Object.Destroy(snow);
        }
        return MonsterPatternVisuals.Create(PatternVisualRoot, MonsterPatternMark.Snow, 1);
    }

    /// <summary>눈 그림 프리팹의 Addressable 주소다 (PreLoad label).</summary>
    private const string SnowTilePrefabKey = "SnowTile";

    private bool RemovePatternSnow(Vector2Int cell)
    {
        if (!_snow.Remove(cell, out SpriteRenderer marker))
            return false;
        DestroySnowMarker(marker);
        return true;
    }

    private void ClearPatternSnow()
    {
        foreach (SpriteRenderer marker in _snow.Values)
            DestroySnowMarker(marker);
        _snow.Clear();
    }

    private static void DestroySnowMarker(SpriteRenderer marker)
    {
        if (marker == null)
            return;
        marker.enabled = false;
        if (Application.isPlaying)
            Object.Destroy(marker.gameObject);
        else
            Object.DestroyImmediate(marker.gameObject);
    }
}
