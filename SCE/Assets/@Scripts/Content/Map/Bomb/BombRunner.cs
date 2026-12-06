using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 한 라운드의 폭탄 — 빈 칸에 폭탄을 놓고, 폭탄 칸에 진입한 크리처가 소유하게 하고, 도화선이 다 타면 폭탄 칸 중심 3x3에 선 크리처를 기절시킨 뒤 폭탄을 없앤다.
/// 폭탄 칸은 바닥에 있으면 놓인 칸, 소유 중이면 소유한 크리처가 선 칸이다. 조종 캐릭터는 내려놓기 입력으로 소유를 풀어 지금 칸에 놓는다.
/// StageManager가 라운드 시작에 Begin, Playing 동안 매 프레임 Tick, 라운드가 끝나거나 Stage를 나가면 Stop을 부른다 — 도화선 · 기절 · 놓는 간격은 모두 라운드 진행 시간(StageManager.RoundElapsedSeconds)으로 잰다.
/// 기절은 StageManager가 넘긴 라운드의 기절 추적기(StunTracker)에 맡긴다 — 끝난 기절을 풀고 라운드가 끝나면 모두 푸는 일은 StageManager가 한다.
/// </summary>
public sealed class BombRunner
{
    /// <summary>폭탄 프리팹의 Addressable 주소다.</summary>
    public const string PREFAB_KEY = "GridBomb";
    /// <summary>한 번에 있을 수 있는 폭탄 수다 (소유 중인 폭탄 포함). 0이면 놓지 않는다.</summary>
    public const int MAX_BOMBS = 0;
    /// <summary>라운드 시작 뒤 첫 폭탄을 놓기까지의 시간(초)이다.</summary>
    public const float FIRST_SPAWN_DELAY_SECONDS = 3f;
    /// <summary>폭탄을 놓거나 폭탄이 터진 뒤 다음 폭탄을 놓기까지의 시간(초)이며, 놓을 빈 칸이 없을 때 다시 찾기까지의 시간이다.</summary>
    public const float SPAWN_INTERVAL_SECONDS = 3f;
    /// <summary>터지는 범위의 반지름(칸)이며 1이면 중심을 포함한 3x3이다.</summary>
    public const int BLAST_RADIUS = 1;
    /// <summary>터진 범위에 선 크리처가 기절하는 시간(초)이다.</summary>
    public const float STUN_SECONDS = 3f;

    /// <summary>로그의 출처 표기다.</summary>
    private const string LOG_CONTEXT = "Bomb";

    /// <summary>이번 라운드에 놓은 폭탄이며 소유 중인 폭탄도 포함한다.</summary>
    private readonly List<GridBomb> _bombs = new List<GridBomb>();
    /// <summary>폭발로 기절시킨 크리처를 맡길 라운드의 기절 추적기이며 StageManager가 넘긴다.</summary>
    private readonly StunTracker _stuns;
    /// <summary>칸 진입 알림 구독 · 해제에 같은 인스턴스를 쓰도록 1회 만든 처리기다.</summary>
    private readonly Action<Vector2Int, CreatureMovement> _onCellEntering;

    /// <summary>라운드가 진행 중이라 폭탄을 놓고 태우는지 나타낸다.</summary>
    private bool _isRunning;
    /// <summary>다음 폭탄을 놓을 수 있는 시각 — 라운드 진행 시간(초)이다.</summary>
    private float _nextSpawnAt;

    /// <summary>라운드가 진행 중이라 폭탄을 놓고 태우는지 나타낸다.</summary>
    public bool IsRunning => _isRunning;

    /// <summary>기절 추적기를 받고 칸 진입 처리기를 한 번 만든다.</summary>
    /// <param name="stuns">폭발로 기절시킨 크리처를 맡길 라운드의 기절 추적기다.</param>
    public BombRunner(StunTracker stuns)
    {
        _stuns = stuns;
        _onCellEntering = OnCellEntering;
    }

    #region Begin / Tick / Stop
    /// <summary>라운드 시작 — 이전 라운드의 폭탄을 정리하고 칸 진입 알림을 구독한다.</summary>
    /// <param name="now">라운드 진행 시간(초)이다.</param>
    public void Begin(float now)
    {
        Stop();
        _isRunning = true;
        _nextSpawnAt = now + FIRST_SPAWN_DELAY_SECONDS;
        CreatureMovement.CellEntering += _onCellEntering;
    }

    /// <summary>소유 중인 폭탄을 소유한 크리처의 칸에 맞추고, 터질 시각이 된 폭탄을 터뜨리고, 차례가 되면 새 폭탄을 놓는다. O(폭탄 수)</summary>
    /// <param name="now">라운드 진행 시간(초)이다.</param>
    public void Tick(float now)
    {
        if (!_isRunning)
            return;

        // map은 칸 좌표 변환과 빈 칸 판단을 맡는 현재 맵이다.
        MapManager map = Managers.Map;
        for (int i = _bombs.Count - 1; i >= 0; i--)
        {
            // bomb은 터질 시각을 볼 폭탄이며 맵과 함께 파괴됐으면 목록에서 뺀다.
            GridBomb bomb = _bombs[i];
            if (bomb == null)
            {
                _bombs.RemoveAt(i);
                continue;
            }
            TrackCarrier(bomb, map);
            if (now < bomb.ExplodesAt)
                continue;
            _bombs.RemoveAt(i);
            Explode(bomb.Cell, now);
            Managers.Resource.Destroy(bomb.gameObject);
            _nextSpawnAt = Mathf.Max(_nextSpawnAt, now + SPAWN_INTERVAL_SECONDS);
        }

        if (_bombs.Count < MAX_BOMBS && now >= _nextSpawnAt)
            Spawn(map, now);
    }

    /// <summary>정지 — 라운드 끝 · 실패 · Stage 이탈. 폭탄을 모두 없애고 칸 진입 알림 구독을 해제한다 (기절은 StageManager가 푼다). 여러 번 불러도 안전하다.</summary>
    public void Stop()
    {
        CreatureMovement.CellEntering -= _onCellEntering;
        _isRunning = false;
        for (int i = 0; i < _bombs.Count; i++)
        {
            if (_bombs[i] != null)
                Managers.Resource.Destroy(_bombs[i].gameObject);
        }
        _bombs.Clear();
    }
    #endregion

    #region 내려놓기
    /// <summary>
    /// carrier가 소유한 폭탄을 모두 carrier가 선점한 칸에 놓고 놓은 수를 돌려준다.
    /// 놓은 칸은 carrier가 서 있는 칸이라 그 칸을 떠났다가 다시 진입해야 다시 소유한다. O(폭탄 수)
    /// </summary>
    /// <param name="carrier">소유를 풀 크리처다.</param>
    public int DropCarried(CreatureBase carrier)
    {
        if (!_isRunning || carrier == null)
            return 0;

        // map은 놓을 칸 중앙을 계산할 현재 맵이다.
        MapManager map = Managers.Map;
        // dropped는 이번에 놓은 폭탄 수다.
        int dropped = 0;
        for (int i = 0; i < _bombs.Count; i++)
        {
            // bomb은 carrier가 소유했는지 볼 폭탄이다.
            GridBomb bomb = _bombs[i];
            if (bomb == null || !bomb.IsCarried || bomb.Carrier != carrier)
                continue;
            // movement는 놓을 칸(선점한 칸)을 읽을 carrier의 이동이다.
            CreatureMovement movement = bomb.CarrierMovement;
            if (movement == null || !movement.HasCell)
                continue;
            bomb.Place(movement.CurrentCell, map.CellCenterToWorld(movement.CurrentCell));
            dropped++;
            LogPrinter.Log($"[{LOG_CONTEXT}] {carrier.name}이(가) {movement.CurrentCell}에 폭탄을 내려놓음");
        }
        return dropped;
    }
    #endregion

    #region 놓기 · 줍기 · 터지기
    /// <summary>
    /// 빈 칸 하나를 골라 폭탄을 놓는다. 놓을 칸이 없으면 SPAWN_INTERVAL_SECONDS 뒤에 다시 찾고,
    /// 프리팹을 스폰하지 못하면(Addressable 미등록 · GridBomb 컴포넌트 없음) 이번 라운드는 더 놓지 않는다.
    /// </summary>
    /// <param name="map">폭탄을 놓을 현재 맵이다.</param>
    /// <param name="now">라운드 진행 시간(초)이다.</param>
    private void Spawn(MapManager map, float now)
    {
        _nextSpawnAt = now + SPAWN_INTERVAL_SECONDS;
        if (!TryPickEmptyCell(map, out Vector2Int cell))
        {
            LogPrinter.LogWarning($"[{LOG_CONTEXT}] 폭탄을 놓을 빈 칸 없음 — {SPAWN_INTERVAL_SECONDS}초 뒤 다시 찾음");
            return;
        }

        // go는 맵 루트 아래에 만든 폭탄 프리팹 인스턴스다.
        GameObject go = Managers.Resource.Instantiate(PREFAB_KEY, map.PatternVisualRoot);
        // bomb은 go의 폭탄 상태 컴포넌트다.
        GridBomb bomb = go != null ? go.GetComponent<GridBomb>() : null;
        if (bomb == null)
        {
            LogPrinter.LogError($"[{LOG_CONTEXT}] 폭탄 프리팹 '{PREFAB_KEY}' 스폰 실패 — Addressable 주소 · PreLoad label과 GridBomb 컴포넌트 확인. 이번 라운드는 폭탄을 놓지 않음");
            if (go != null)
                Managers.Resource.Destroy(go);
            _nextSpawnAt = float.PositiveInfinity;
            return;
        }

        bomb.SetInfo(cell, map.CellCenterToWorld(cell), map.Grid.CellSize, now);
        _bombs.Add(bomb);
        LogPrinter.Log($"[{LOG_CONTEXT}] {cell}에 폭탄 — {GridBomb.FUSE_SECONDS}초 뒤 폭발");
    }

    /// <summary>
    /// 이번 라운드 영역에서 폭탄을 놓을 빈 칸을 고르게 하나 고른다 — 크리처 스폰과 같은 빈 칸 판단(MapManager.CanStartStep: 벽 · 박스 · 막힌 칸 · 영역 밖이 아니고 크리처가 서 있거나 오는 중이 아님)에 바닥에 놓인 폭탄이 없는 칸이다.
    /// 후보를 모으지 않고 하나씩 세며 뽑는다 (할당 없음). O(영역 사각형 칸 수 × 크리처 수)
    /// </summary>
    /// <param name="map">빈 칸을 판단할 현재 맵이다.</param>
    /// <param name="picked">고른 칸이며 없으면 기본값이다.</param>
    private bool TryPickEmptyCell(MapManager map, out Vector2Int picked)
    {
        picked = default;
        if (map == null || !map.IsLoaded || map.Area == null)
            return false;

        // count는 지금까지 센 빈 칸 수이며 count번째 빈 칸은 1/count 확률로 고른 칸을 바꾼다.
        int count = 0;
        foreach (Vector2Int cell in map.Area.Bounds.allPositionsWithin)
        {
            if (!map.CanStartStep(cell, null) || HasPlacedBomb(cell))
                continue;
            if (++count == 1 || UnityEngine.Random.Range(0, count) == 0)
                picked = cell;
        }
        return count > 0;
    }

    /// <summary>바닥에 놓인 폭탄이 있는 칸인지 확인한다. O(폭탄 수)</summary>
    /// <param name="cell">확인할 칸이다.</param>
    private bool HasPlacedBomb(Vector2Int cell)
    {
        for (int i = 0; i < _bombs.Count; i++)
        {
            // bomb은 바닥에 놓였는지 볼 폭탄이다.
            GridBomb bomb = _bombs[i];
            if (bomb != null && !bomb.IsCarried && bomb.Cell == cell)
                return true;
        }
        return false;
    }

    /// <summary>
    /// 크리처의 앞쪽이 칸에 들어간 순간(CreatureMovement.CellEntering — 그 칸을 점령하는 순간) 그 칸 바닥의 폭탄을 모두 그 크리처가 소유하게 한다.
    /// 지금 서 있는 칸에는 진입할 수 없으므로 폭탄을 놓은(스폰 · 내려놓기) 칸에 서 있던 크리처는 그 칸을 떠났다가 다시 들어와야 소유한다. O(폭탄 수)
    /// </summary>
    /// <param name="cell">크리처가 들어간 칸이다.</param>
    /// <param name="mover">칸에 들어간 크리처의 이동이다.</param>
    private void OnCellEntering(Vector2Int cell, CreatureMovement mover)
    {
        if (!_isRunning || mover == null || !mover.CanOccupyCell)
            return;

        // carrier는 칸에 들어간 크리처이며 그 칸에 폭탄이 있을 때만 찾는다.
        CreatureBase carrier = null;
        for (int i = 0; i < _bombs.Count; i++)
        {
            // bomb은 들어간 칸의 바닥에 놓였는지 볼 폭탄이다.
            GridBomb bomb = _bombs[i];
            if (bomb == null || bomb.IsCarried || bomb.Cell != cell)
                continue;
            if (carrier == null && !mover.TryGetComponent(out carrier))
                return;
            bomb.PickUp(carrier, mover);
            LogPrinter.Log($"[{LOG_CONTEXT}] {carrier.name}이(가) {cell}의 폭탄을 소유");
        }
    }

    /// <summary>
    /// 소유 중인 폭탄의 칸을 소유한 크리처가 선 칸으로 맞춘다.
    /// 소유한 크리처가 없어졌으면(디스폰 · 파괴 · 풀에서 새 생애로 다시 쓰임) 마지막으로 맞춘 칸에 다시 놓는다.
    /// </summary>
    /// <param name="bomb">소유 상태를 확인할 폭탄이다.</param>
    /// <param name="map">다시 놓을 칸 중앙을 계산할 현재 맵이다.</param>
    private static void TrackCarrier(GridBomb bomb, MapManager map)
    {
        if (!bomb.IsCarried)
            return;
        // movement는 선 칸을 읽을 소유한 크리처의 이동이다.
        CreatureMovement movement = bomb.CarrierMovement;
        if (bomb.Carrier.IsValid() && bomb.Carrier.SpawnSerial == bomb.CarrierSerial &&
            movement != null && movement.HasCell)
        {
            bomb.Follow(StandingCell(movement));
            return;
        }
        bomb.Place(bomb.Cell, map.CellCenterToWorld(bomb.Cell));
        LogPrinter.Log($"[{LOG_CONTEXT}] 소유한 크리처가 없어져 {bomb.Cell}에 폭탄이 떨어짐");
    }

    /// <summary>center 중심 (BLAST_RADIUS × 2 + 1)칸 정사각형에 선 조종 캐릭터 · 몬스터를 STUN_SECONDS초 기절시킨다. 소유한 크리처는 중심에 서 있으므로 함께 기절한다. O(크리처 수 × 기절 중인 수)</summary>
    /// <param name="center">터지는 중심 칸이다.</param>
    /// <param name="now">라운드 진행 시간(초)이다.</param>
    private void Explode(Vector2Int center, float now)
    {
        // stunned는 이번 폭발로 기절한 크리처 수다.
        int stunned = 0;
        foreach (Villager villager in Managers.Object.Villagers)
        {
            if (TryStun(villager, villager.Movement, center, now))
                stunned++;
        }
        foreach (MonsterBase monster in Managers.Object.Monsters)
        {
            if (TryStun(monster, monster.Movement, center, now))
                stunned++;
        }
        LogPrinter.Log($"[{LOG_CONTEXT}] {center} 폭발 — {stunned}개체 {STUN_SECONDS}초 기절");
    }

    /// <summary>살아서 칸을 가진 크리처가 선 칸이 center 중심 범위 안이면 기절시킨다.</summary>
    /// <param name="creature">기절시킬지 볼 크리처다.</param>
    /// <param name="movement">creature의 이동이다.</param>
    /// <param name="center">터지는 중심 칸이다.</param>
    /// <param name="now">라운드 진행 시간(초)이다.</param>
    private bool TryStun(CreatureBase creature, CreatureMovement movement, Vector2Int center, float now)
    {
        if (!creature.IsValid() || movement == null || !movement.HasCell || !movement.CanOccupyCell)
            return false;
        // cell은 creature가 선 칸이다.
        Vector2Int cell = StandingCell(movement);
        if (Mathf.Abs(cell.x - center.x) > BLAST_RADIUS || Mathf.Abs(cell.y - center.y) > BLAST_RADIUS)
            return false;
        _stuns.Stun(creature, STUN_SECONDS, now);
        return true;
    }

    /// <summary>크리처가 선 칸 — 한 칸을 가는 중이면 들어가는 칸(기절해도 가던 한 칸은 끝까지 간다), 아니면 선점한 칸이다.</summary>
    /// <param name="movement">선 칸을 읽을 이동이다.</param>
    private static Vector2Int StandingCell(CreatureMovement movement)
    {
        return movement.IsMoving ? movement.TargetCell : movement.CurrentCell;
    }
    #endregion
}
