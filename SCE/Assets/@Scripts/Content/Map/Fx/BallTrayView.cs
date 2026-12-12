using UnityEngine;

/// <summary>
/// 공 기믹 (MapManager.RoundEvents.Ball)의 지정 칸 접시 그림 — 그 칸에 멈춘 공이 있으면 공이 든 접시, 공이 아직 생기지 않았거나 차서 떠났으면 빈 접시를 보인다.
/// 그림은 프리팹 (BallTray)의 인스펙터에서 바꿀 수 있다.
/// </summary>
[DisallowMultipleComponent]
public sealed class BallTrayView : MonoBehaviour
{
    [SerializeField, Tooltip("접시를 그리는 렌더러. 비우면 자식에서 찾는다")]
    private SpriteRenderer _renderer;

    [SerializeField, Tooltip("빈 접시 — 공이 아직 생기지 않았거나 차서 떠났을 때")]
    private Sprite _empty;

    [SerializeField, Tooltip("공이 든 접시 — 멈춘 공이 올라 있을 때")]
    private Sprite _full;

    /// <summary>공이 든 접시 (full이 참) 또는 빈 접시를 보인다.</summary>
    /// <param name="full">그 칸에 멈춘 공이 있는지 나타낸다.</param>
    public void SetFull(bool full)
    {
        if (_renderer == null)
            _renderer = GetComponentInChildren<SpriteRenderer>(true);
        if (_renderer == null)
            return;
        // sprite는 보일 접시 그림이다.
        Sprite sprite = full ? _full : _empty;
        if (_renderer.sprite != sprite)
            _renderer.sprite = sprite;
    }
}
