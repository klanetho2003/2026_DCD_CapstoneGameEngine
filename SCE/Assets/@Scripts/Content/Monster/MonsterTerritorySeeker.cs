using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 몬스터 땅 밖 찾기 — 지금 칸 둘레 사각형이 모두 몬스터 땅이거나 갈 수 없는 칸인지 판정하고, 가장 가까운 열린 칸까지의 길을 한 칸씩 내준다.
/// 열린 칸 = 몬스터 땅이 아니고 (중립 · 플레이어 땅) 맵 벽 · 영역 밖 · 박스로 막히지 않은 칸이다 (MapManager.IsWalkableCell — 다른 캐릭터는 보지 않는다).
/// 행동 트리의 TileAreaClaimed · TileSeekOpenCell이 쓰도록 몬스터마다 하나를 둔다 (MonsterBase).
/// 지난 판정 · 길 · 길 없음을 근거와 함께 기억해 근거가 그대로면 다시 계산하지 않는다 — 근거는 지금 칸, 땅 주인 · 지형 판 번호 (MapManager.TerritoryVersion · TraversalVersion), 선점 판 번호 (OccupancyVersion)다.
/// BFS 작업 공간은 모든 몬스터가 함께 쓴다 (평가는 한 스레드라 겹치지 않는다). 할당은 길 목록이 처음 자랄 때뿐이다.
/// </summary>
public sealed class MonsterTerritorySeeker
{
    /// <summary>길 없음의 근거 — 다른 캐릭터와 상관없이 닿을 열린 칸이 없는지, 다른 캐릭터에 막혔는지 가른다.</summary>
    private enum ENoPath : byte
    {
        None,        // 기억 없음
        Unreachable, // 다른 캐릭터를 무시해도 닿을 열린 칸이 없다 — 땅 주인 · 지형이 바뀔 때까지 그대로
        Blocked,     // 다른 캐릭터에 막혔다 — 선점 · 지금 칸 · 땅 주인 · 지형이 바뀔 때까지 그대로
    }

    /// <summary>모든 몬스터가 함께 쓰는 BFS 작업 공간이다.</summary>
    private static readonly MonsterEscapePathfinder s_search = new();

    /// <summary>BFS 목적지 판정 — 열린 칸인가.</summary>
    private static readonly Func<Vector2Int, bool> s_isOpenCell = cell => IsOpenCell(Managers.Map, cell);

    /// <summary>다른 캐릭터를 보지 않는 통행 판정 — 길 없음이 다른 캐릭터 때문인지 가린다.</summary>
    private static readonly Func<Vector2Int, bool> s_isWalkable = cell => Managers.Map.IsWalkableCell(cell);

    /// <summary>지금 칸과 다른 캐릭터의 선점까지 보는 통행 조회를 제공하는 같은 몬스터의 출발기다.</summary>
    private readonly MonsterTileStepper _stepper;

    /// <summary>출발 칸을 뺀 이동 순서의 길이며 마지막 칸이 목적지다.</summary>
    private readonly List<Vector2Int> _path = new();

    /// <summary>길을 찾은 출발 칸이다.</summary>
    private Vector2Int _pathStart;

    /// <summary>다음에 들어갈 길 칸 차례이며 길 칸 수 이상이면 쓸 길이 없다.</summary>
    private int _pathIndex;

    /// <summary>길을 찾은 때의 지형 판 번호다.</summary>
    private int _pathTraversalVersion;

    /// <summary>지난 둘레 판정의 사각형 크기이며 0이면 기억이 없다.</summary>
    private int _squareSize;

    /// <summary>지난 둘레 판정이며 참이면 사각형이 모두 찼다.</summary>
    private bool _squareClaimed;

    /// <summary>지난 둘레 판정의 근거 칸 — 찼으면 가운데 칸, 아니면 찾은 열린 칸이다.</summary>
    private Vector2Int _squareCell;

    /// <summary>지난 둘레 판정 · 확인 때의 칸 상태 판 번호다.</summary>
    private int _squareVersion;

    /// <summary>지난 길 찾기 실패의 근거 종류다.</summary>
    private ENoPath _noPath;

    /// <summary>길 찾기 실패 때의 칸 상태 판 번호다.</summary>
    private int _noPathVersion;

    /// <summary>길 찾기 실패 때의 선점 판 번호다 (Blocked만 본다).</summary>
    private int _noPathOccupancy;

    /// <summary>길 찾기 실패 때의 지금 칸이다 (Blocked만 본다).</summary>
    private Vector2Int _noPathCell;

    /// <summary>다른 캐릭터를 무시하면 닿는 열린 칸을 지난번에 찾았는가 (Blocked 판정의 증인이 있는가).</summary>
    private bool _hasStaticOpenCell;

    /// <summary>다른 캐릭터를 무시하면 닿는 것으로 지난번에 찾은 열린 칸이다.</summary>
    private Vector2Int _staticOpenCell;

    /// <summary>그 열린 칸을 찾은 때의 지형 판 번호다.</summary>
    private int _staticOpenTraversalVersion;

    /// <summary>지금 칸과 통행 조회를 제공할 출발기를 연결한다.</summary>
    /// <param name="stepper">같은 몬스터의 출발기다.</param>
    public MonsterTerritorySeeker(MonsterTileStepper stepper)
    {
        _stepper = stepper;
    }

    /// <summary>새 생애 · 풀 반환 · 사망 시 길과 모든 기억을 비운다 (자리가 바뀌면 길 없음 기억의 근거가 사라진다).</summary>
    public void Reset()
    {
        _path.Clear();
        _pathIndex = 0;
        _squareSize = 0;
        _noPath = ENoPath.None;
        _hasStaticOpenCell = false;
    }

    /// <summary>새 찾기를 시작한다 — 지난 길을 버려 첫 한 칸을 지금 칸에서 가장 가까운 열린 칸으로 다시 찾게 한다. 길 없음 기억은 그대로 쓴다.</summary>
    public void BeginSeek()
    {
        _path.Clear();
        _pathIndex = 0;
    }

    /// <summary>
    /// 지금 칸 둘레 squareSize칸 사각형 (지금 칸이 가운데, 짝수면 좌표가 작은 쪽에 한 칸 더)의 칸이 모두 몬스터 땅이거나 갈 수 없는 칸인가. squareSize가 1보다 작으면 거짓.
    /// 지난 판정의 근거가 그대로면 다시 훑지 않는다 (찾은 열린 칸이 아직 사각형 안에서 열려 있음 · 찬 뒤로 지금 칸과 칸 상태 판 번호가 그대로).
    /// 다시 훑을 때는 가까운 둘레부터 보고 열린 칸을 찾는 즉시 끝낸다. O(1) (기억 적중) · O(squareSize²) (다시 훑음)
    /// </summary>
    /// <param name="squareSize">확인할 사각형의 한 변 칸 수다.</param>
    public bool IsSquareClaimed(int squareSize)
    {
        if (squareSize < 1)
            return false;
        MapManager map = Managers.Map;
        Vector2Int center = _stepper.CurrentCell;
        int version = CellStateVersion(map);
        if (_squareSize == squareSize)
        {
            if (_squareClaimed)
            {
                if (_squareCell == center && _squareVersion == version)
                    return true;
            }
            else if (IsInSquare(_squareCell - center, squareSize) &&
                (_squareVersion == version || IsOpenCell(map, _squareCell)))
            {
                _squareVersion = version;
                return false;
            }
        }

        _squareSize = squareSize;
        _squareVersion = version;
        _squareClaimed = !TryFindOpenCellInSquare(map, center, squareSize, out Vector2Int openCell);
        _squareCell = _squareClaimed ? center : openCell;
        return _squareClaimed;
    }

    /// <summary>
    /// 가장 가까운 열린 칸까지의 다음 한 칸을 내준다. 지금 길을 그대로 쓸 수 있으면 (지금 칸이 길 위 · 지형 그대로 · 목적지가 아직 열린 칸 · 다음 칸에 지금 들어갈 수 있음) BFS 없이 쓰고, 아니면 BFS로 다시 찾는다.
    /// 길은 다른 캐릭터의 선점까지 보는 통행 조회 (MonsterTileStepper.CanEnter)로 찾는다. 갈 수 있는 열린 칸이 없으면 거짓이며, 그 근거가 그대로인 동안은 BFS 없이 거짓이다.
    /// </summary>
    /// <param name="direction">다음 한 칸 방향이며 실패하면 0이다.</param>
    /// <param name="reachesGoal">이 한 칸의 도착 칸이 목적지면 참이다.</param>
    public bool TryGetNextStep(out Vector2Int direction, out bool reachesGoal)
    {
        MapManager map = Managers.Map;
        Vector2Int cell = _stepper.CurrentCell;
        if (!IsPathUsable(map, cell) && !TryPlan(map, cell))
        {
            direction = Vector2Int.zero;
            reachesGoal = false;
            return false;
        }
        direction = _path[_pathIndex] - cell;
        reachesGoal = _pathIndex == _path.Count - 1;
        return true;
    }

    /// <summary>지금 길을 그대로 쓸 수 있는가 — 내준 한 칸에 도착했으면 다음 차례로 넘긴 뒤 본다.</summary>
    /// <param name="map">지형 판 번호 · 칸 주인 · 통행을 조회할 지금 맵이다.</param>
    /// <param name="cell">몬스터가 지금 선점한 칸이다.</param>
    private bool IsPathUsable(MapManager map, Vector2Int cell)
    {
        if (_pathIndex < _path.Count && _path[_pathIndex] == cell)
            _pathIndex++;
        if (_pathIndex >= _path.Count || _pathTraversalVersion != map.TraversalVersion)
            return false;
        Vector2Int expected = _pathIndex == 0 ? _pathStart : _path[_pathIndex - 1];
        return cell == expected && IsOpenCell(map, _path[_path.Count - 1]) && _stepper.CanEnter(_path[_pathIndex]);
    }

    /// <summary>BFS로 가장 가까운 열린 칸까지의 길을 다시 찾는다. 길 없음 기억의 근거가 그대로면 BFS 없이 거짓이고, 새로 실패하면 근거를 기억한다.</summary>
    /// <param name="map">판 번호를 조회할 지금 맵이다.</param>
    /// <param name="cell">길을 찾기 시작할 지금 칸이다.</param>
    private bool TryPlan(MapManager map, Vector2Int cell)
    {
        int version = CellStateVersion(map);
        if (_noPathVersion == version &&
            (_noPath == ENoPath.Unreachable ||
             (_noPath == ENoPath.Blocked && _noPathOccupancy == map.OccupancyVersion && _noPathCell == cell)))
            return false;

        _pathStart = cell;
        _pathIndex = 0;
        _pathTraversalVersion = map.TraversalVersion;
        if (s_search.TryFindPathToNearest(cell, s_isOpenCell, _stepper.CanEnter, _path))
        {
            _noPath = ENoPath.None;
            return true;
        }
        // 다른 캐릭터를 무시해도 닿을 열린 칸이 없으면 선점이 바뀌어도 다시 찾지 않는다.
        _noPath = HasStaticOpenCell(map, cell) ? ENoPath.Blocked : ENoPath.Unreachable;
        _noPathVersion = version;
        _noPathOccupancy = map.OccupancyVersion;
        _noPathCell = cell;
        return false;
    }

    /// <summary>
    /// 다른 캐릭터를 무시하면 닿는 열린 칸이 있는가. 지난번 찾은 그런 칸이 지형 그대로인 동안 아직 열린 칸이면 BFS 없이 참이다 (같은 지형에서 걸어 다닌 몸은 같은 연결 구역에 있다).
    /// </summary>
    /// <param name="map">지형 판 번호 · 칸 주인 · 통행을 조회할 지금 맵이다.</param>
    /// <param name="cell">찾기 시작할 지금 칸이다.</param>
    private bool HasStaticOpenCell(MapManager map, Vector2Int cell)
    {
        if (_hasStaticOpenCell && _staticOpenTraversalVersion == map.TraversalVersion && IsOpenCell(map, _staticOpenCell))
            return true;
        _hasStaticOpenCell = s_search.TryFindNearest(cell, s_isOpenCell, s_isWalkable, out _staticOpenCell);
        _staticOpenTraversalVersion = map.TraversalVersion;
        return _hasStaticOpenCell;
    }

    /// <summary>사각형에서 열린 칸을 가까운 둘레부터 찾고 찾는 즉시 끝낸다. 가운데 칸은 도착하며 몬스터 땅이 되므로 마지막에 본다.</summary>
    /// <param name="map">칸 주인과 통행을 조회할 지금 맵이다.</param>
    /// <param name="center">사각형의 가운데 칸이다.</param>
    /// <param name="squareSize">사각형의 한 변 칸 수다.</param>
    /// <param name="openCell">찾은 열린 칸이며 없으면 가운데 칸이다.</param>
    private static bool TryFindOpenCellInSquare(MapManager map, Vector2Int center, int squareSize, out Vector2Int openCell)
    {
        GetSquareRange(squareSize, out int low, out int high);
        for (int ring = 1; ring <= -low; ring++)
        {
            // 위 · 아래 줄이다 (모서리 포함). 짝수 크기의 바깥 둘레는 위쪽 줄이 사각형 밖이다.
            for (int dx = -ring, toX = Mathf.Min(ring, high); dx <= toX; dx++)
            {
                if (ring <= high && IsOpenCellAt(map, center, dx, ring, out openCell))
                    return true;
                if (IsOpenCellAt(map, center, dx, -ring, out openCell))
                    return true;
            }
            // 왼쪽 · 오른쪽 열이다 (모서리 제외). 짝수 크기의 바깥 둘레는 오른쪽 열이 사각형 밖이다.
            for (int dy = 1 - ring, toY = Mathf.Min(ring - 1, high); dy <= toY; dy++)
            {
                if (IsOpenCellAt(map, center, -ring, dy, out openCell))
                    return true;
                if (ring <= high && IsOpenCellAt(map, center, ring, dy, out openCell))
                    return true;
            }
        }
        openCell = center;
        return IsOpenCell(map, center);
    }

    /// <summary>가운데 칸에서 (dx, dy)만큼 떨어진 칸이 열린 칸인가.</summary>
    private static bool IsOpenCellAt(MapManager map, Vector2Int center, int dx, int dy, out Vector2Int cell)
    {
        cell = new Vector2Int(center.x + dx, center.y + dy);
        return IsOpenCell(map, cell);
    }

    /// <summary>열린 칸인가 — 몬스터 땅이면 통행 조회 없이 거짓이다 (주인 조회가 더 싸고, 판정 대부분이 여기서 끝난다).</summary>
    private static bool IsOpenCell(MapManager map, Vector2Int cell)
    {
        return map.GetTileOwner(cell) != TileOwner.Monster && map.IsWalkableCell(cell);
    }

    /// <summary>가운데 칸 기준 사각형 양 끝까지의 거리 — 짝수 크기는 좌표가 작은 쪽에 한 칸 더 둔다 (MonsterEscapePathfinder.TryFindPathBeyondSquare와 같은 규칙).</summary>
    private static void GetSquareRange(int squareSize, out int low, out int high)
    {
        low = -(squareSize / 2);
        high = low + squareSize - 1;
    }

    /// <summary>가운데 칸에서 offset만큼 떨어진 칸이 사각형 안인가.</summary>
    private static bool IsInSquare(Vector2Int offset, int squareSize)
    {
        GetSquareRange(squareSize, out int low, out int high);
        return offset.x >= low && offset.x <= high && offset.y >= low && offset.y <= high;
    }

    /// <summary>땅 주인 또는 지형 (벽 · 영역 · 박스 · 막힌 칸)이 바뀔 때마다 커지는 번호 — 두 판 번호 모두 줄지 않으므로 합이 같으면 둘 다 그대로다.</summary>
    private static int CellStateVersion(MapManager map)
    {
        return map.TerritoryVersion + map.TraversalVersion;
    }
}
