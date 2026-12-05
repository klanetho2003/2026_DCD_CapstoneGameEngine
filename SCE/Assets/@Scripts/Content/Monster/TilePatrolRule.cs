using System;
using UnityEngine;

/// <summary>정면, 오른쪽, 왼쪽, 뒤쪽 순서로 처음 진입 가능한 방향을 고른다.</summary>
public static class TilePatrolRule
{
    /// <summary>현재 시선을 기준으로 실제 진입 가능한 방향을 선택한다.</summary>
    /// <param name="cell">다음 이동을 판단하는 현재 타일이다.</param>
    /// <param name="facing">정면으로 삼을 현재 시선 방향이다.</param>
    /// <param name="canEnter">벽, 영역, 다른 캐릭터 선점을 확인할 공통 조회 함수다.</param>
    /// <param name="selected">통행 가능한 다음 한 칸 방향이며 실패 시 0이다.</param>
    /// <param name="turnLeftFirst">폭설의 방향 전환 차례라면 왼쪽, 오른쪽, 정면, 뒤쪽 순서로 고른다.</param>
    public static bool TryChooseDirection(Vector2Int cell, Vector2Int facing,
        Func<Vector2Int, bool> canEnter, out Vector2Int selected, bool turnLeftFirst = false)
    {
        Vector2Int right = TurnRight(facing);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            Vector2Int direction = attempt switch
            {
                0 => turnLeftFirst ? -right : facing,
                1 => right,
                2 => turnLeftFirst ? facing : -right,
                _ => -facing,
            };
            if (canEnter(cell + direction))
            {
                selected = direction;
                return true;
            }
        }
        selected = Vector2Int.zero;
        return false;
    }

    /// <summary>y가 위쪽인 타일 좌표에서 방향을 오른쪽으로 90도 돌린다.</summary>
    /// <param name="direction">돌리기 전의 한 칸 방향이다.</param>
    public static Vector2Int TurnRight(Vector2Int direction)
    {
        return new Vector2Int(direction.y, -direction.x);
    }
}
