using System.Collections.Generic;
using UnityEngine;

internal sealed class MonsterPatternPresentation
{
    private readonly MonsterBase _owner;
    private readonly MapManager _map;
    private readonly List<SpriteRenderer> _arrows = new();
    private SpriteRenderer _snowball;
    private SpriteRenderer[] _body;
    private bool[] _bodyWasEnabled;

    public MonsterPatternPresentation(MonsterBase owner, MapManager map)
    {
        _owner = owner;
        _map = map;
    }

    public void ShowDashArrow(Vector2Int origin, Vector2Int facing)
    {
        Vector2 position = _map.CellCenterToWorld(origin) + (Vector2)facing * _map.Grid.CellSize * 0.5f;
        ShowArrow(0, position, facing, new Color(1f, 0.42f, 0.23f), 1f);
    }

    public void ShowSnowPath(Vector2Int start, IReadOnlyList<Vector2Int> path)
    {
        Vector2Int previous = start;
        for (int i = 0; i < path.Count; i++)
        {
            Vector2Int cell = path[i];
            ShowArrow(i, _map.CellCenterToWorld(cell), cell - previous, new Color(0.45f, 0.9f, 1f), 0.8f);
            previous = cell;
        }
    }

    private void ShowArrow(int index, Vector2 position, Vector2 direction, Color tint, float size)
    {
        if (_map.PatternVisualRoot == null)
            return;
        if (index == _arrows.Count)
            _arrows.Add(MonsterPatternVisuals.Create(_map.PatternVisualRoot, MonsterPatternMark.Arrow, 4));
        SpriteRenderer arrow = _arrows[index];
        arrow.transform.position = position;
        arrow.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg);
        arrow.transform.localScale = Vector3.one * (_map.Grid.CellSize * size);
        arrow.color = tint;
        arrow.enabled = true;
    }

    public void HideArrows()
    {
        foreach (SpriteRenderer arrow in _arrows)
        {
            if (arrow != null)
                arrow.enabled = false;
        }
    }

    public void SetSnowball(bool visible)
    {
        if (_snowball == null)
        {
            if (!visible)
                return;
            _body = _owner.GetComponentsInChildren<SpriteRenderer>(false);
            _bodyWasEnabled = new bool[_body.Length];
            _snowball = MonsterPatternVisuals.Create(_owner.transform, MonsterPatternMark.Snowball, 2);
            _snowball.transform.localScale = Vector3.one * _map.Grid.CellSize;
            if (_body.Length > 0)
            {
                _snowball.sortingLayerID = _body[0].sortingLayerID;
                _snowball.sortingOrder = _body[0].sortingOrder;
            }
            _snowball.enabled = false;
        }
        if (visible == _snowball.enabled)
            return;

        for (int i = 0; i < _body.Length; i++)
        {
            if (_body[i] == null)
                continue;
            if (visible)
                _bodyWasEnabled[i] = _body[i].enabled;
            _body[i].enabled = !visible && _bodyWasEnabled[i];
        }
        _snowball.enabled = visible;
    }

    public void Reset()
    {
        SetSnowball(false);
        HideArrows();
        foreach (SpriteRenderer arrow in _arrows)
        {
            if (arrow == null)
                continue;
            if (Application.isPlaying)
                Object.Destroy(arrow.gameObject);
            else
                Object.DestroyImmediate(arrow.gameObject);
        }
        _arrows.Clear();
    }
}
