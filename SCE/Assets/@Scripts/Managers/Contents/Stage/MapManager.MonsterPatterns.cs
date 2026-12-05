using System.Collections.Generic;
using UnityEngine;

public partial class MapManager
{
    private readonly Dictionary<Vector2Int, (MonsterBase Owner, SpriteRenderer Marker)> _snow = new();
    private readonly List<Vector2Int> _snowToClear = new();

    internal Transform PatternVisualRoot => _view.RootTransform;

    // 움직이는 캐릭터나 박스의 목적지 예약으로 체크메이트를 선언하지 않는다.
    internal bool IsPocketTerrain(Vector2Int cell)
    {
        return IsTerrainCellWalkable(cell) && !TryGetBox(cell, out _);
    }

    internal bool IsPatternObstacle(Vector2Int cell)
    {
        return !IsWalkableCell(cell) ||
            (_occupants.TryGetValue(cell, out CreatureMovement occupant) &&
             occupant != null && occupant.CanOccupyCell && occupant.IsPlayerControlled);
    }

    internal void CaptureSnowballNeighbors(Vector2Int center)
    {
        for (int y = -1; y <= 1; y++)
        {
            for (int x = -1; x <= 1; x++)
            {
                Vector2Int cell = center + new Vector2Int(x, y);
                if (cell != center && IsTerrainCellWalkable(cell) && _territory.TryCapture(cell, TileOwner.Monster))
                    _view.SetTerritoryOwner(cell, TileOwner.Monster);
            }
        }
    }

    internal void LeavePatternSnow(Vector2Int cell, MonsterBase owner)
    {
        if (_snow.ContainsKey(cell))
            return;
        SpriteRenderer marker = null;
        if (PatternVisualRoot != null)
        {
            marker = MonsterPatternVisuals.Create(PatternVisualRoot, MonsterPatternMark.Snow, 1);
            marker.transform.position = CellCenterToWorld(cell);
            marker.transform.localScale = Vector3.one * _grid.CellSize;
        }
        _snow.Add(cell, (owner, marker));
    }

    private bool RemovePatternSnow(Vector2Int cell)
    {
        if (!_snow.Remove(cell, out var snow))
            return false;
        if (snow.Marker != null)
        {
            snow.Marker.enabled = false;
            if (Application.isPlaying)
                Object.Destroy(snow.Marker.gameObject);
            else
                Object.DestroyImmediate(snow.Marker.gameObject);
        }
        return true;
    }

    internal void ClearPatternSnow(MonsterBase owner = null)
    {
        _snowToClear.Clear();
        foreach (var entry in _snow)
        {
            if (owner == null || entry.Value.Owner == owner)
                _snowToClear.Add(entry.Key);
        }
        foreach (Vector2Int cell in _snowToClear)
            RemovePatternSnow(cell);
        _snowToClear.Clear();
    }
}
