using System.Collections.Generic;
using UnityEngine;

internal sealed class MonsterPatternPresentation
{
    private readonly MonsterBase _owner;
    private readonly MapManager _map;
    private readonly List<SpriteRenderer> _arrows = new();
    /// <summary>박스 목표 돌진의 예고 범위 칸 표시이며 다시 쓴다.</summary>
    private readonly List<SpriteRenderer> _rangeMarks = new();
    /// <summary>예고 범위 칸의 색이다 (돌진 화살표와 같은 주황).</summary>
    private static readonly Color DashRangeTint = new Color(1f, 0.42f, 0.23f, 0.75f);
    private SpriteRenderer _snowball;
    /// <summary>눈덩이 표시에 구르는 방향의 프레임을 넣는 몬스터의 컴포넌트이며 없으면 원래 눈덩이 그림만 보인다.</summary>
    private MonsterRollAnimation _roll;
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

    /// <summary>박스 목표 돌진의 예고 범위 칸을 보인다 — 칸 수가 줄면 남는 표시는 숨긴다.</summary>
    /// <param name="cells">보일 범위 칸이다.</param>
    public void ShowDashRange(IReadOnlyList<Vector2Int> cells)
    {
        if (_map.PatternVisualRoot == null)
            return;
        for (int i = 0; i < cells.Count; i++)
        {
            if (i == _rangeMarks.Count)
                _rangeMarks.Add(MonsterPatternVisuals.Create(_map.PatternVisualRoot, MonsterPatternMark.MeteorTile, 3));
            SpriteRenderer mark = _rangeMarks[i];
            mark.transform.position = _map.CellCenterToWorld(cells[i]);
            mark.transform.localScale = Vector3.one * _map.Grid.CellSize;
            mark.color = DashRangeTint;
            mark.enabled = true;
        }
        for (int i = cells.Count; i < _rangeMarks.Count; i++)
        {
            if (_rangeMarks[i] != null)
                _rangeMarks[i].enabled = false;
        }
    }

    /// <summary>박스 목표 돌진의 예고 범위 칸을 숨긴다.</summary>
    public void HideDashRange()
    {
        foreach (SpriteRenderer mark in _rangeMarks)
        {
            if (mark != null)
                mark.enabled = false;
        }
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

    /// <summary>
    /// 눈덩이 표시를 켜고 끈다 — 켜면 몸 그림을 숨기고 눈덩이 표시를 보이며, 끄면 몸 그림을 되돌린다.
    /// 몬스터에 구르는 그림 (MonsterRollAnimation)이 있으면 켜진 동안 구르는 방향의 프레임을 넣는다.
    /// </summary>
    /// <param name="visible">눈덩이 표시를 보일지 나타낸다.</param>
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
            _roll = _owner.GetComponent<MonsterRollAnimation>();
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
        if (_roll == null)
            return;
        if (visible)
            _roll.Play(_snowball, _owner.Stepper, _map.Grid.CellSize);
        else
            _roll.Stop();
    }

    public void Reset()
    {
        SetSnowball(false);
        HideArrows();
        DestroyMarks(_arrows);
        DestroyMarks(_rangeMarks);
    }

    /// <summary>만든 표시를 모두 없애고 목록을 비운다.</summary>
    private static void DestroyMarks(List<SpriteRenderer> marks)
    {
        foreach (SpriteRenderer mark in marks)
        {
            if (mark == null)
                continue;
            if (Application.isPlaying)
                Object.Destroy(mark.gameObject);
            else
                Object.DestroyImmediate(mark.gameObject);
        }
        marks.Clear();
    }
}
