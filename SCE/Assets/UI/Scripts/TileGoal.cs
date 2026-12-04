using UnityEngine;

/// <summary>
/// 라운드마다의 타일 목표 (표시만 — 성공/실패 판정은 게임 쪽).
/// 라운드마다 0 부터 세고, 목표는 매 라운드 같다. 누적 합계는 마지막 CLEAR 화면에만.
///   HUD 왼쪽 아래 "현재 / 목표", 라운드 정보창 깃발 옆 숫자가 같이 쓴다.
///   게임에 목표 값이 생기면 TileGoal.PerRound = 값; (또는 UI_Panel_HUD.SetGoalTiles)
/// </summary>
public static class TileGoal
{
    private static int s_perRound = 80;

    public static int PerRound
    {
        get { return s_perRound; }
        set { s_perRound = Mathf.Max(0, value); }
    }
}
