using UnityEngine;

/// <summary>
/// 공 기믹 (MapManager.RoundEvents.Ball)의 공 그림 — 멈춘 공은 멈춘 공 그림을, 굴러가는 공은 굴러가는 방향의 프레임을 굴러간 칸 수만큼 넘겨 보인다.
/// 접시가 있는 지정 칸에 멈춘 공은 접시 그림 (BallTrayView의 공이 든 접시)이 대신 그리므로 숨긴다. 그림은 프리팹 (BallItem)의 인스펙터에서 바꿀 수 있다.
/// </summary>
[DisallowMultipleComponent]
public sealed class BallView : MonoBehaviour
{
    [SerializeField, Tooltip("공을 그리는 렌더러. 비우면 자식에서 찾는다")]
    private SpriteRenderer _renderer;

    [SerializeField, Tooltip("멈춘 공 — 접시가 없는 칸에 멈춰 있을 때 보인다")]
    private Sprite _idle;

    [SerializeField, Tooltip("굴러가는 방향마다 차례로 넘길 프레임과 한 칸에 넘기는 프레임 수")]
    private DirectionalSpriteFrames _rolling = new DirectionalSpriteFrames(2.2f);

    /// <summary>멈춘 공을 보인다 — visible이 거짓이면 숨긴다 (접시 그림이 공을 그릴 때).</summary>
    /// <param name="visible">멈춘 공 그림을 보일지 나타낸다.</param>
    public void ShowIdle(bool visible)
    {
        SpriteRenderer target = Renderer;
        if (target == null)
            return;
        Show(target, _idle);
        target.enabled = visible;
    }

    /// <summary>굴러가는 공을 보인다 — direction 쪽 프레임을 cellsRolled칸만큼 넘긴다. 그 방향의 프레임이 없으면 멈춘 공 그림이다. O(1)</summary>
    /// <param name="direction">굴러가는 상하좌우 방향이다.</param>
    /// <param name="cellsRolled">찬 뒤 굴러간 거리(칸)다.</param>
    public void ShowRolling(Vector2Int direction, float cellsRolled)
    {
        SpriteRenderer target = Renderer;
        if (target == null)
            return;
        // frame은 굴러가는 방향의 지금 프레임이다.
        Sprite frame = _rolling.Pick(direction, cellsRolled);
        Show(target, frame != null ? frame : _idle);
        target.enabled = true;
    }

    /// <summary>공을 그리는 렌더러 — 인스펙터에서 비웠으면 자식에서 찾는다.</summary>
    private SpriteRenderer Renderer
    {
        get
        {
            if (_renderer == null)
                _renderer = GetComponentInChildren<SpriteRenderer>(true);
            return _renderer;
        }
    }

    /// <summary>그림이 바뀔 때만 렌더러에 넣는다.</summary>
    private static void Show(SpriteRenderer target, Sprite sprite)
    {
        if (target.sprite != sprite)
            target.sprite = sprite;
    }
}
