using UnityEngine;

/// <summary>
/// 몬스터 눈 패턴 (MapManager.LeavePatternSnow)이 칸에 까는 눈 그림 — 생길 때 무늬 중 하나를 무작위로 고른다.
/// 그림은 프리팹 (SnowTile)의 인스펙터에서 바꿀 수 있다. 눈 칸의 규칙 (점령 막기 · 밟으면 치움)은 MapManager가 맡고 여기는 그림만 다룬다.
/// </summary>
[DisallowMultipleComponent]
public sealed class SnowTileView : MonoBehaviour
{
    [SerializeField, Tooltip("눈을 그리는 렌더러. 비우면 자신과 자식에서 찾는다")]
    private SpriteRenderer _renderer;

    [SerializeField, Tooltip("눈 무늬 — 생길 때마다 이 중 하나를 무작위로 보인다")]
    private Sprite[] _variants;

    /// <summary>눈을 그리는 렌더러다 — MapManager가 눈 칸 목록에 넣어 두었다가 치울 때 쓴다.</summary>
    public SpriteRenderer Renderer
    {
        get
        {
            if (_renderer == null)
                _renderer = GetComponentInChildren<SpriteRenderer>(true);
            return _renderer;
        }
    }

    private void Awake()
    {
        PickVariant();
    }

    /// <summary>무늬 중 하나를 무작위로 골라 보인다. 무늬가 비어 있으면 프리팹에 넣어 둔 그림을 그대로 둔다.</summary>
    public void PickVariant()
    {
        if (Renderer == null || _variants == null || _variants.Length == 0)
            return;
        // sprite는 이번 칸에 보일 눈 무늬다.
        Sprite sprite = _variants[Random.Range(0, _variants.Length)];
        if (sprite != null)
            _renderer.sprite = sprite;
    }
}
