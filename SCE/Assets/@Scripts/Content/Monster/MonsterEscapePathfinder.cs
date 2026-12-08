using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// BFS로 시작 칸에서 가장 가까운 목적지 칸을 찾는다 — 탈출은 기록 타일의 통과를 허용하면서 기록 밖의 가장 가까운 타일까지의 경로를,
/// 스폰은 차 있는 칸을 지나 가장 가까운 빈 칸을 (CreatureSpawnHelper), 몬스터 땅 밖 찾기는 몬스터 땅이 아닌 가장 가까운 칸까지의 경로를 구한다 (MonsterTerritorySeeker).
/// 세 탐색이 같은 본체(Search)를 쓴다.
/// </summary>
public sealed class MonsterEscapePathfinder
{
    /// <summary>같은 거리의 경로는 위, 오른쪽, 아래, 왼쪽 순서로 탐색한다.</summary>
    private static readonly Vector2Int[] Directions =
    {
        Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left
    };

    /// <summary>BFS의 방문 대기 칸이며 경로 탐색마다 비워서 재사용한다.</summary>
    private readonly Queue<Vector2Int> _frontier = new();

    /// <summary>방문 여부와 도착 경로 복원을 위한 이전 칸을 함께 저장한다.</summary>
    private readonly Dictionary<Vector2Int, Vector2Int> _parents = new(64);

    /// <summary>이동 가능한 칸 중 제외 집합 밖의 가장 가까운 목적지를 찾아 경로를 반환한다.</summary>
    /// <param name="start">실제로 도착한 현재 타일이다.</param>
    /// <param name="excluded">통과할 수 있지만 최종 목적지로 삼지 않을 기록 타일이다.</param>
    /// <param name="canEnter">벽, 영역, 다른 캐릭터 선점을 확인할 공통 조회 함수다.</param>
    /// <param name="path">시작 칸을 제외한 이동 순서로 채우며 실패하면 비운다.</param>
    public bool TryFindPath(Vector2Int start, ISet<Vector2Int> excluded,
        Func<Vector2Int, bool> canEnter, List<Vector2Int> path)
    {
        path.Clear();
        if (!Search(start, excluded, null, canEnter, out Vector2Int goal))
            return false;
        BuildPath(start, goal, path);
        return true;
    }

    /// <summary>통과할 수 있는 칸을 따라 시작 칸에서 가장 가까운, 조건을 만족하는 칸을 찾는다 (시작 칸 자신은 보지 않는다). 같은 거리면 위, 오른쪽, 아래, 왼쪽 순서다. O(칸 수)</summary>
    /// <param name="start">탐색을 시작할 칸이다.</param>
    /// <param name="isGoal">목적지로 삼을 칸인지 판정한다.</param>
    /// <param name="canPass">탐색이 지나갈 수 있는 칸인지 판정한다.</param>
    /// <param name="goal">찾은 가장 가까운 칸이며 실패하면 시작 칸이다.</param>
    public bool TryFindNearest(Vector2Int start, Func<Vector2Int, bool> isGoal,
        Func<Vector2Int, bool> canPass, out Vector2Int goal)
    {
        return Search(start, null, isGoal, canPass, out goal);
    }

    /// <summary>통과할 수 있는 칸을 따라 시작 칸에서 가장 가까운, 조건을 만족하는 칸까지의 경로를 찾는다 (시작 칸 자신은 보지 않는다). 같은 거리면 위, 오른쪽, 아래, 왼쪽 순서다. O(칸 수)</summary>
    /// <param name="start">탐색을 시작할 칸이다.</param>
    /// <param name="isGoal">목적지로 삼을 칸인지 판정한다.</param>
    /// <param name="canPass">탐색이 지나갈 수 있는 칸인지 판정한다.</param>
    /// <param name="path">시작 칸을 제외한 이동 순서로 채우며 실패하면 비운다.</param>
    public bool TryFindPathToNearest(Vector2Int start, Func<Vector2Int, bool> isGoal,
        Func<Vector2Int, bool> canPass, List<Vector2Int> path)
    {
        path.Clear();
        if (!Search(start, null, isGoal, canPass, out Vector2Int goal))
            return false;
        BuildPath(start, goal, path);
        return true;
    }

    /// <summary>정사각형 밖의 가장 가까운 목적지를 우선하며, 없으면 안쪽에서 경로가 가장 긴 목적지를 찾는다.</summary>
    public bool TryFindPathBeyondSquare(Vector2Int start, int squareSize, Func<Vector2Int, bool> isGoal,
        Func<Vector2Int, bool> canPass, List<Vector2Int> path)
    {
        path.Clear();
        BeginSearch(start);
        int halfSize = squareSize / 2;
        // 짝수 크기는 좌표가 작은 방향에 한 칸 더 둬 정확히 squareSize칸을 포함한다.
        var nearby = new RectInt(start.x - halfSize, start.y - halfSize, squareSize, squareSize);
        Vector2Int fallback = start;
        while (_frontier.Count > 0)
        {
            int layerCount = _frontier.Count;
            int outsideGoals = 0;
            int insideGoals = 0;
            Vector2Int goal = start;
            for (int i = 0; i < layerCount; i++)
            {
                Vector2Int cell = _frontier.Dequeue();
                if (cell != start && isGoal(cell))
                {
                    if (!nearby.Contains(cell))
                    {
                        if (++outsideGoals == 1 || UnityEngine.Random.Range(0, outsideGoals) == 0)
                            goal = cell;
                    }
                    else if (++insideGoals == 1 || UnityEngine.Random.Range(0, insideGoals) == 0)
                    {
                        // 거리가 더 먼 층에 안쪽 후보가 있으면 이전 층의 후보를 교체한다.
                        fallback = cell;
                    }
                }
                if (outsideGoals == 0)
                    EnqueueNeighbors(cell, canPass);
            }
            if (outsideGoals != 0)
            {
                BuildPath(start, goal, path);
                return true;
            }
        }
        if (fallback == start)
            return false;
        BuildPath(start, fallback, path);
        return true;
    }

    /// <summary>임시 캐릭터 선점을 제외한 통행 그래프가 작은 막힌 영역인지 확인한다.</summary>
    public bool IsPocket(Vector2Int start, Func<Vector2Int, bool> canPass, int maxCells)
    {
        BeginSearch(start);
        while (_frontier.Count > 0)
        {
            EnqueueNeighbors(_frontier.Dequeue(), canPass);
            if (_parents.Count > maxCells)
                return false;
        }
        return true;
    }

    private void BeginSearch(Vector2Int start)
    {
        _frontier.Clear();
        _parents.Clear();
        _frontier.Enqueue(start);
        _parents.Add(start, start);
    }

    private void EnqueueNeighbors(Vector2Int cell, Func<Vector2Int, bool> canPass)
    {
        foreach (Vector2Int direction in Directions)
        {
            Vector2Int next = cell + direction;
            if (_parents.ContainsKey(next) || !canPass(next))
                continue;
            _parents.Add(next, cell);
            _frontier.Enqueue(next);
        }
    }

    /// <summary>BFS 본체 — 목적지 판정은 isGoal이 있으면 그것으로, 없으면 제외 집합 밖인지로 한다. 대기열과 이전 칸 기록은 재사용하며 할당하지 않는다.</summary>
    /// <param name="start">탐색을 시작할 칸이다.</param>
    /// <param name="excluded">isGoal이 없을 때 목적지에서 뺄 칸 집합이다.</param>
    /// <param name="isGoal">목적지 판정이며 없으면 null이다.</param>
    /// <param name="canPass">탐색이 지나갈 수 있는 칸인지 판정한다.</param>
    /// <param name="goal">찾은 목적지이며 실패하면 시작 칸이다.</param>
    private bool Search(Vector2Int start, ISet<Vector2Int> excluded, Func<Vector2Int, bool> isGoal,
        Func<Vector2Int, bool> canPass, out Vector2Int goal)
    {
        BeginSearch(start);

        while (_frontier.Count > 0)
        {
            // 시작 칸에서 가까운 순서로 꺼낸 현재 탐색 칸이다.
            Vector2Int cell = _frontier.Dequeue();
            // direction은 거리 우선 탐색에서 사용할 상, 우, 하, 좌 중 한 방향이다.
            foreach (Vector2Int direction in Directions)
            {
                // 이번 칸에서 한 번의 4방향 이동으로 도달할 이웃 칸이다.
                Vector2Int next = cell + direction;
                if (_parents.ContainsKey(next) || !canPass(next))
                    continue;
                _parents.Add(next, cell);
                if (isGoal != null ? isGoal(next) : !excluded.Contains(next))
                {
                    goal = next;
                    return true;
                }
                _frontier.Enqueue(next);
            }
        }
        goal = start;
        return false;
    }

    /// <summary>발견한 목적지에서 부모 칸을 역추적한 뒤 실제 이동 순서로 뒤집는다.</summary>
    /// <param name="start">경로에 포함하지 않을 출발 칸이다.</param>
    /// <param name="goal">BFS가 선택한 기록 밖의 목적지다.</param>
    /// <param name="path">복원한 경로를 저장할 재사용 목록이다.</param>
    private void BuildPath(Vector2Int start, Vector2Int goal, List<Vector2Int> path)
    {
        // 부모를 따라 출발 칸까지 거슬러 올라가는 현재 칸이다.
        Vector2Int cursor = goal;
        while (cursor != start)
        {
            path.Add(cursor);
            cursor = _parents[cursor];
        }
        path.Reverse();
    }
}
