using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 맵에서 일어난 일(MapManager의 알림)을 월드 UI로 옮긴다. GameScene이 소유한다.
/// 플레이어와 몬스터가 닿으면 그 칸에 "충돌" 글자를 띄운다 (UI_FloatingText). 1초 안에 다시 닿은 것은 MapManager가 알리지 않는다.
/// 박스 목표 돌진의 예고 중에는 그 몬스터 머리 위에 예상 실점 ("-12")을 띄워 두고, 바뀌면 고치고, 예고가 끝나면 거둔다 (UI_WorldLabel — 몬스터마다 하나).
/// 가속 기믹이 플레이어 속도를 올리면 "가속!", 기본 속도로 되돌리면 "감속"을 플레이어 칸에 띄운다 (UI_FloatingText).
/// 박스 목표 돌진이 박스 · 벽에 부딪혀 멈추면 그 몬스터 머리 위에 "아야!"를 띄운다 (UI_FloatingText).
/// 공 기믹이 다음 공까지 남은 초를 알리면 (1초마다) 플레이어 머리 위에 "공 3"처럼 띄운다 (UI_FloatingText).
/// 의존 방향: Presenter → MapManager. MapManager는 이 클래스를 모른다.
/// 사용 순서: SetInfo() ... 씬을 떠날 때 Clear()
/// </summary>
public sealed class MapFeedbackPresenter
{
    /// <summary>플레이어와 몬스터가 닿은 칸에 띄울 글자다.</summary>
    private const string CONTACT_TEXT = "충돌";
    /// <summary>닿은 칸의 가운데에서 글자를 띄우기 시작할 높이(월드 단위 — 칸 한 변이 1)다.</summary>
    private const float CONTACT_TEXT_HEIGHT = 0.3f;
    /// <summary>예고 중인 몬스터가 선 칸의 가운데에서 예상 실점을 띄울 높이(월드 단위)다 — 머리 위.</summary>
    private const float DASH_LOSS_TEXT_HEIGHT = 0.75f;
    /// <summary>플레이어가 가속 아이템을 주워 속도가 올랐을 때 띄울 글자다.</summary>
    private const string SPEED_UP_TEXT = "가속!";
    /// <summary>가속 중 벽 · 밀리지 않는 박스에 막혀 기본 속도로 돌아갔을 때 띄울 글자다.</summary>
    private const string SPEED_RESET_TEXT = "감속";
    /// <summary>박스 목표 돌진이 박스 · 벽에 부딪혔을 때 몬스터 머리 위에 띄울 글자다.</summary>
    private const string BUMP_TEXT = "아야!";
    /// <summary>부딪혀 멈춘 몬스터가 선 칸의 가운데에서 글자를 띄우기 시작할 높이(월드 단위)다 — 머리 위.</summary>
    private const float BUMP_TEXT_HEIGHT = 0.75f;
    /// <summary>다음 공까지 남은 초 앞에 붙이는 글자다 ("공 3").</summary>
    private const string BALL_COUNTDOWN_PREFIX = "공 ";
    /// <summary>플레이어 위치에서 남은 초를 띄우기 시작할 높이(월드 단위)다 — 머리 위.</summary>
    private const float BALL_COUNTDOWN_TEXT_HEIGHT = 0.75f;

    // 1회 캐싱 — 구독 · 해제에 같은 인스턴스를 쓴다
    private readonly System.Action<Vector2Int, CreatureMovement, CreatureMovement> _onCreatureContact;
    private readonly System.Action<MonsterBase, Vector2Int, int> _onDashWarningChanged;
    private readonly System.Action<MonsterBase> _onDashWarningEnded;
    private readonly System.Action<CreatureMovement, Vector2Int, bool> _onPlayerSpeedChanged;
    private readonly System.Action<MonsterBase, Vector2Int> _onDashBumped;
    private readonly System.Action<CreatureMovement, int> _onBallCountdownChanged;
    /// <summary>예고 중인 몬스터마다 띄운 예상 실점 글자다.</summary>
    private readonly Dictionary<MonsterBase, UI_WorldLabel> _dashLabels = new();
    private bool _isBound;

    public MapFeedbackPresenter()
    {
        _onCreatureContact = OnCreatureContact;
        _onDashWarningChanged = OnDashWarningChanged;
        _onDashWarningEnded = OnDashWarningEnded;
        _onPlayerSpeedChanged = OnPlayerSpeedChanged;
        _onDashBumped = OnDashBumped;
        _onBallCountdownChanged = OnBallCountdownChanged;
    }

    public void SetInfo()
    {
        if (_isBound)
            return;
        _isBound = true;

        Managers.Map.CreatureContact += _onCreatureContact;
        Managers.Map.DashWarningChanged += _onDashWarningChanged;
        Managers.Map.DashWarningEnded += _onDashWarningEnded;
        Managers.Map.PlayerSpeedChanged += _onPlayerSpeedChanged;
        Managers.Map.DashBumped += _onDashBumped;
        Managers.Map.BallCountdownChanged += _onBallCountdownChanged;
    }

    /// <summary>씬을 떠날 때. 매니저는 씬보다 오래 살므로 구독을 반드시 해제한다. 예상 실점 글자는 풀로 돌려보내고, 떠오르는 글자는 씬과 함께 정리된다.</summary>
    public void Clear()
    {
        if (_isBound == false)
            return;
        _isBound = false;

        if (Managers.Map != null)
        {
            Managers.Map.CreatureContact -= _onCreatureContact;
            Managers.Map.DashWarningChanged -= _onDashWarningChanged;
            Managers.Map.DashWarningEnded -= _onDashWarningEnded;
            Managers.Map.PlayerSpeedChanged -= _onPlayerSpeedChanged;
            Managers.Map.DashBumped -= _onDashBumped;
            Managers.Map.BallCountdownChanged -= _onBallCountdownChanged;
        }
        foreach (UI_WorldLabel label in _dashLabels.Values)
        {
            if (label != null)
                label.Hide();
        }
        _dashLabels.Clear();
    }

    /// <summary>플레이어와 몬스터가 닿은 칸의 조금 위에 "충돌"을 띄운다.</summary>
    /// <param name="cell">닿은 칸이다.</param>
    /// <param name="player">닿은 플레이어다.</param>
    /// <param name="monster">닿은 몬스터다.</param>
    private void OnCreatureContact(Vector2Int cell, CreatureMovement player, CreatureMovement monster)
    {
        // position은 글자를 띄우기 시작할 월드 위치다.
        Vector3 position = (Vector3)Managers.Map.CellCenterToWorld(cell) + Vector3.up * CONTACT_TEXT_HEIGHT;
        // text는 풀에서 꺼낸 떠오르는 글자이며 프리팹을 찾지 못하면 null이다.
        UI_FloatingText text = Managers.UI.MakeWorldSpaceUI<UI_FloatingText>(pooling: true);
        if (text != null)
            text.Play(CONTACT_TEXT, position);
    }

    /// <summary>예고 중인 몬스터의 머리 위에 예상 실점을 띄우거나 고친다 — 몬스터마다 글자 하나를 풀에서 꺼내 쓴다.</summary>
    /// <param name="monster">박스 목표 돌진을 예고하는 몬스터다.</param>
    /// <param name="cell">몬스터가 선 칸이다.</param>
    /// <param name="expectedLoss">예상 실점 (범위 안 플레이어 땅 칸 수)이다.</param>
    private void OnDashWarningChanged(MonsterBase monster, Vector2Int cell, int expectedLoss)
    {
        if (_dashLabels.TryGetValue(monster, out UI_WorldLabel label) == false || label == null)
        {
            label = Managers.UI.MakeWorldSpaceUI<UI_WorldLabel>(pooling: true);
            if (label == null)
                return;
            _dashLabels[monster] = label;
        }
        // position은 몬스터 머리 위의 월드 위치다.
        Vector3 position = (Vector3)Managers.Map.CellCenterToWorld(cell) + Vector3.up * DASH_LOSS_TEXT_HEIGHT;
        label.Show(expectedLoss > 0 ? "-" + expectedLoss : "0", position);
    }

    /// <summary>플레이어 속도가 바뀐 칸의 조금 위에 "가속!" 또는 "감속"을 띄운다.</summary>
    /// <param name="player">속도가 바뀐 플레이어 이동 주체다.</param>
    /// <param name="cell">그때 플레이어가 있는 칸이다.</param>
    /// <param name="boosted">가속했으면 참, 기본 속도로 돌아갔으면 거짓이다.</param>
    private void OnPlayerSpeedChanged(CreatureMovement player, Vector2Int cell, bool boosted)
    {
        // position은 글자를 띄우기 시작할 월드 위치다.
        Vector3 position = (Vector3)Managers.Map.CellCenterToWorld(cell) + Vector3.up * CONTACT_TEXT_HEIGHT;
        UI_FloatingText text = Managers.UI.MakeWorldSpaceUI<UI_FloatingText>(pooling: true);
        if (text != null)
            text.Play(boosted ? SPEED_UP_TEXT : SPEED_RESET_TEXT, position);
    }

    /// <summary>박스 목표 돌진이 부딪혀 멈춘 몬스터의 머리 위에 "아야!"를 띄운다.</summary>
    /// <param name="monster">부딪힌 몬스터다.</param>
    /// <param name="cell">몬스터가 멈춘 칸이다.</param>
    private void OnDashBumped(MonsterBase monster, Vector2Int cell)
    {
        // position은 글자를 띄우기 시작할 월드 위치다.
        Vector3 position = (Vector3)Managers.Map.CellCenterToWorld(cell) + Vector3.up * BUMP_TEXT_HEIGHT;
        UI_FloatingText text = Managers.UI.MakeWorldSpaceUI<UI_FloatingText>(pooling: true);
        if (text != null)
            text.Play(BUMP_TEXT, position);
    }

    /// <summary>플레이어 머리 위에 다음 공까지 남은 초를 띄운다 ("공 3") — 한 칸 가는 중이어도 지금 보이는 위치에서.</summary>
    /// <param name="player">지금 조종하는 플레이어 이동 주체다.</param>
    /// <param name="secondsLeft">다음 공까지 남은 초 (1 이상)다.</param>
    private void OnBallCountdownChanged(CreatureMovement player, int secondsLeft)
    {
        if (player == null)
            return;
        // position은 글자를 띄우기 시작할 월드 위치다.
        Vector3 position = player.transform.position + Vector3.up * BALL_COUNTDOWN_TEXT_HEIGHT;
        UI_FloatingText text = Managers.UI.MakeWorldSpaceUI<UI_FloatingText>(pooling: true);
        if (text != null)
            text.Play(BALL_COUNTDOWN_PREFIX + secondsLeft, position);
    }

    /// <summary>예고가 끝난 몬스터의 예상 실점 글자를 풀로 돌려보낸다.</summary>
    /// <param name="monster">예고가 끝난 몬스터다.</param>
    private void OnDashWarningEnded(MonsterBase monster)
    {
        if (_dashLabels.Remove(monster, out UI_WorldLabel label) && label != null)
            label.Hide();
    }
}
