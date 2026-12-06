using UnityEngine;

/// <summary>
/// 폭탄 한 개의 상태 — 폭탄이 있는 칸, 소유한 크리처, 남은 도화선. 바닥에 있으면 그림이 보이고 크리처가 소유하면 그림이 사라진다.
/// 놓기 · 줍기 · 내려놓기 · 터지기는 라운드의 폭탄을 모두 아는 BombRunner가 정하고, 이 컴포넌트는 폭탄 한 개의 상태와 그림만 바꾼다.
/// 그림(SpriteRenderer)은 자식 Visual에 둔다 — 자기와 자식의 Renderer를 모두 찾아 소유 상태에 맞춰 켜고 끈다.
/// </summary>
[DisallowMultipleComponent]
public sealed class GridBomb : MonoBehaviour
{
    /// <summary>놓인 순간부터 터질 때까지의 시간(초) — 소유되거나 내려놓여도 이어서 탄다.</summary>
    public const float FUSE_SECONDS = 5f;

    /// <summary>소유 상태에 맞춰 켜고 끌 자기와 자식의 렌더러다.</summary>
    private Renderer[] _renderers;
    /// <summary>칸 크기를 곱할 저작 크기다.</summary>
    private Vector3 _authoredScale;

    /// <summary>폭탄이 있는 칸이며 터지는 중심이다 — 바닥에 있으면 놓인 칸, 소유 중이면 소유한 크리처가 선 칸(BombRunner가 맞춘다)이다.</summary>
    public Vector2Int Cell { get; private set; }
    /// <summary>터지는 시각 — 라운드 진행 시간(초)이다.</summary>
    public float ExplodesAt { get; private set; }
    /// <summary>크리처가 소유 중인지 나타낸다.</summary>
    public bool IsCarried { get; private set; }
    /// <summary>소유한 크리처이며 바닥에 있으면 null이다.</summary>
    public CreatureBase Carrier { get; private set; }
    /// <summary>소유한 크리처의 이동이며 선 칸과 내려놓을 칸을 읽는다.</summary>
    public CreatureMovement CarrierMovement { get; private set; }
    /// <summary>소유한 생애의 스폰 번호이며 디스폰 뒤 풀에서 다시 쓰인 개체를 가린다.</summary>
    public int CarrierSerial { get; private set; }

    /// <summary>렌더러와 저작 크기를 한 번 캐시한다.</summary>
    private void Awake()
    {
        _renderers = GetComponentsInChildren<Renderer>(true);
        _authoredScale = transform.localScale;
    }

    /// <summary>스폰 직후 1회 — 놓인 시각부터 FUSE_SECONDS초 뒤에 터지게 하고 칸 크기에 맞춰 칸 중앙에 놓는다.</summary>
    /// <param name="cell">놓을 칸이다.</param>
    /// <param name="center">놓을 칸 중앙의 월드 좌표다.</param>
    /// <param name="cellSize">현재 맵의 칸 크기다.</param>
    /// <param name="now">놓는 시각 — 라운드 진행 시간(초)이다.</param>
    public void SetInfo(Vector2Int cell, Vector2 center, float cellSize, float now)
    {
        ExplodesAt = now + FUSE_SECONDS;
        transform.localScale = _authoredScale * cellSize;
        Place(cell, center);
    }

    /// <summary>칸 중앙에 놓는다 — 소유가 풀리고 그림이 보인다.</summary>
    /// <param name="cell">놓을 칸이다.</param>
    /// <param name="center">놓을 칸 중앙의 월드 좌표다.</param>
    public void Place(Vector2Int cell, Vector2 center)
    {
        Cell = cell;
        IsCarried = false;
        Carrier = null;
        CarrierMovement = null;
        CarrierSerial = 0;
        transform.position = new Vector3(center.x, center.y, transform.position.z);
        SetVisible(true);
    }

    /// <summary>carrier가 소유한다 — 그림이 사라진다.</summary>
    /// <param name="carrier">폭탄 칸에 진입한 크리처다.</param>
    /// <param name="movement">carrier의 이동이다.</param>
    public void PickUp(CreatureBase carrier, CreatureMovement movement)
    {
        IsCarried = true;
        Carrier = carrier;
        CarrierMovement = movement;
        CarrierSerial = carrier.SpawnSerial;
        SetVisible(false);
    }

    /// <summary>소유 중 폭탄이 있는 칸을 소유한 크리처가 선 칸으로 맞춘다.</summary>
    /// <param name="cell">소유한 크리처가 선 칸이다.</param>
    public void Follow(Vector2Int cell)
    {
        Cell = cell;
    }

    /// <summary>자기와 자식의 렌더러를 모두 켜거나 끈다.</summary>
    /// <param name="visible">참이면 그림을 보인다.</param>
    private void SetVisible(bool visible)
    {
        for (int i = 0; i < _renderers.Length; i++)
        {
            if (_renderers[i] != null)
                _renderers[i].enabled = visible;
        }
    }
}
