using Data;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;
using static Define;

/// <summary>맵 데이터와 라운드 영역, 도착 후 선점과 지속적인 타일 소유권을 관리한다.</summary>
public partial class MapManager
{
    /// <summary>현재 로드한 타일과 스테이지 데이터다.</summary>
    public Data.MapData CurrentMap { get; private set; }
    /// <summary>현재 맵 데이터가 사용 가능한지 나타낸다.</summary>
    public bool IsLoaded { get { return CurrentMap != null; } }

    /// <summary>현재 맵과 라운드의 화면 표시를 담당한다.</summary>
    private readonly MapView _view = new MapView();

    /// <summary>현재 맵의 좌표 변환과 크기 규약을 제공한다.</summary>
    public ref readonly GridSpec Grid { get { return ref _grid; } }
    /// <summary>맵 데이터에서 복사한 현재 격자 규약이다.</summary>
    private GridSpec _grid;

    private TerrainArea _area; // 현재 라운드의 영역
    /// <summary>현재 라운드의 영역. 맵이 없거나 라운드가 시작되기 전이면 null.</summary>
    public TerrainArea Area { get { return _area; } }

    /// <summary>맵에서 지정한 플레이어 스폰 타일 정보다.</summary>
    private ETileType[,] _playerSpawnPoint;

    /// <summary>
    /// 도착을 완료하여 각 타일을 선점한 캐릭터의 이동 컴포넌트다. 키는 (칸, 플레이어 쪽인지)다 —
    /// 플레이어 쪽과 몬스터 쪽은 같은 칸에 함께 있을 수 있고, 같은 쪽끼리만 서로 막는다.
    /// </summary>
    private readonly Dictionary<(Vector2Int Cell, bool PlayerSide), CreatureMovement> _occupants = new();

    /// <summary>플레이어와 몬스터가 닿았다고 알린 뒤 다음 닿음을 알리지 않는 시간(초)이다.</summary>
    private const float CONTACT_IGNORE_SECONDS = 1f;

    /// <summary>이 시각(Time.time) 전의 닿음은 알리지 않는다. 맵을 내리거나 라운드가 바뀌면 처음으로 돌아간다.</summary>
    private float _contactIgnoredUntil = float.NegativeInfinity;

    /// <summary>
    /// 플레이어와 몬스터가 같은 칸에 함께 서게 된 순간 (한쪽이 다른 쪽이 선점한 칸에 도착) 알린다 — 벌칙은 없고 표시용이다.
    /// 알린 뒤 CONTACT_IGNORE_SECONDS 동안의 닿음은 알리지 않는다. 인자 = 닿은 칸, 플레이어, 몬스터.
    /// </summary>
    public event System.Action<Vector2Int, CreatureMovement, CreatureMovement> CreatureContact;

    /// <summary>현재 라운드의 플레이어 시작 칸(SpawnPoint)이며 라운드 전에는 null이다. 박스가 이 칸에 등록되지 않게 한다.</summary>
    private Vector2Int? _roundPlayerSpawn;

    /// <summary>박스의 별도 등록과 무관하게 외부 시스템이 벽으로 지정한 추가 차단 타일이다 (없앤 발판 칸 포함). 라운드가 바뀌면 모두 풀린다.</summary>
    private readonly HashSet<Vector2Int> _blockedCells = new();

    /// <summary>캐릭터의 도착 선점과 별개로 보관하는 이번 라운드의 타일 소유권이다.</summary>
    private readonly TileTerritory _territory = new();

    /// <summary>현재 맵에서 점령 라운드를 시작한 적이 있는지 나타낸다.</summary>
    public bool HasTerritoryRound => _territory.HasRound;
    /// <summary>정산으로 잠기지 않아 점령과 탈취를 허용하는지 나타낸다.</summary>
    public bool IsTerritoryOpen => _territory.IsOpen;
    /// <summary>현재 플레이어가 소유한 타일 수다.</summary>
    public int PlayerTerritoryCount => _territory.PlayerTiles;
    /// <summary>현재 몬스터가 소유한 타일 수다.</summary>
    public int MonsterTerritoryCount => _territory.MonsterTiles;
    /// <summary>타일 소유권이 바뀔 때마다 커지며 줄지 않는 번호다 (TileTerritory.Version).</summary>
    public int TerritoryVersion => _territory.Version;

    /// <summary>현재 타일의 소유권을 선점 주체와 독립적으로 조회한다.</summary>
    /// <param name="cell">소유권을 조회할 타일의 정수 좌표다.</param>
    public TileOwner GetTileOwner(Vector2Int cell)
    {
        return _territory.GetOwner(cell);
    }

    /// <summary>소유권과 표시를 초기화하고 각 캐릭터가 서 있는 칸부터 점령을 시작한다.</summary>
    public void BeginTerritoryRound()
    {
        _territory.BeginRound();
        _view.ClearTerritory();
        // entry는 라운드 시작에 현재 위치를 점령할 선점 타일과 이동 주체다.
        foreach (KeyValuePair<(Vector2Int Cell, bool PlayerSide), CreatureMovement> entry in _occupants)
        {
            if (entry.Value == null || !entry.Value.CanOccupyCell)
                continue;
            entry.Value.CancelToCurrentCell();
            TryCaptureCell(entry.Key.Cell, entry.Value);
        }
    }

    /// <summary>추가 점령과 이동을 잠그고 정산 순간의 소유 수를 반환한다.</summary>
    public TerritoryScore FinishTerritoryRound()
    {
        _roundEvents?.Stop();
        // mover는 마지막 물리 진행부터 정산 사이에 발생한 실제 진입을 먼저 반영할 주체다.
        foreach (CreatureMovement mover in _occupants.Values)
        {
            if (mover != null)
                mover.CaptureCurrentTileEntry();
        }
        // score는 이동 취소와 디스폰 이후에도 유지할 정산 순간의 소유 수다.
        TerritoryScore score = _territory.FinishRound();
        // mover는 결과 화면에서 이동과 남은 입력을 정리할 현재 선점 주체다.
        foreach (CreatureMovement mover in _occupants.Values)
        {
            if (mover != null)
                mover.CancelToCurrentCell();
        }
        return score;
    }

    /// <summary>실제 진입 또는 현재 배치된 칸만 점령하고 소유권이 바뀐 칸의 표시를 갱신한다.</summary>
    /// <param name="cell">실제로 진입하거나 현재 서 있는 타일 좌표다.</param>
    /// <param name="requester">타일 소유권을 얻으려는 생존 캐릭터의 이동 컴포넌트다.</param>
    public bool TryCaptureCell(Vector2Int cell, CreatureMovement requester)
    {
        if (!_territory.IsOpen || requester == null || !requester.HasCell ||
            !requester.CanOccupyCell || requester.TerritoryOwner == TileOwner.Neutral ||
            !CanEnterCell(cell, requester))
            return false;
        if (cell != requester.CurrentCell &&
            (!requester.IsMoving || requester.IsReturning || requester.TargetCell != cell ||
             ShouldYieldDestination(requester, cell)))
            return false;
        // 이 진입의 점령 판정은 소비한다. 같은 칸에서 다음 물리 틱에 다시 점령하면 안 된다.
        if (requester.TerritoryOwner == TileOwner.Player && RemovePatternSnow(cell))
            return true;
        if (_territory.TryCapture(cell, requester.TerritoryOwner))
        {
            _view.SetTerritoryOwner(cell, requester.TerritoryOwner);
            requester.Monster?.OnPatternCapture(cell);
        }
        return true;
    }

    /// <summary>맵, 라운드 영역, 벽 배치가 변경될 때 증가하는 경로 환경 버전이다.</summary>
    public int TraversalVersion { get; private set; }

    /// <summary>캐릭터의 선점 등록과 해제 시 증가하는 동적 장애물 버전이다.</summary>
    public int OccupancyVersion { get; private set; }

    /// <summary>맵 경계와 벽, 현재 라운드 영역을 기준으로 통과 가능한 타일인지 확인한다.</summary>
    /// <param name="cell">검사할 타일의 정수 좌표다.</param>
    public bool IsWalkableCell(Vector2Int cell)
    {
        return IsTerrainCellWalkable(cell) && IsBoxCellAccessible(cell, null);
    }

    /// <summary>
    /// 정적 장애물과 다른 캐릭터의 도착 후 선점을 함께 검사한다. 플레이어 쪽과 몬스터 쪽은 서로의 선점 칸에 들어갈 수 있어 같은 쪽의 선점만 막고,
    /// 주체가 없으면 (스폰 · 박스 판단) 어느 쪽의 선점이든 막는다.
    /// </summary>
    /// <param name="cell">진입을 시도할 타일 좌표다.</param>
    /// <param name="requester">자신의 선점은 장애물로 취급하지 않을 이동 주체이며 없으면 null이다.</param>
    public bool CanEnterCell(Vector2Int cell, CreatureMovement requester)
    {
        if (!IsTerrainCellWalkable(cell) || !IsBoxCellAccessible(cell, requester))
            return false;
        return requester != null
            ? IsClaimFree(cell, requester.IsPlayerControlled, requester)
            : IsClaimFree(cell, false, null) && IsClaimFree(cell, true, null);
    }

    /// <summary>한쪽 (플레이어 쪽 · 몬스터 쪽)의 선점이 이 칸에 없거나, 죽은 캐릭터 · 요청한 자신의 것인지 확인한다.</summary>
    /// <param name="cell">검사할 타일 좌표다.</param>
    /// <param name="playerSide">참이면 플레이어 쪽, 거짓이면 몬스터 쪽 선점을 본다.</param>
    /// <param name="requester">자신의 선점은 장애물로 취급하지 않을 이동 주체이며 없으면 null이다.</param>
    private bool IsClaimFree(Vector2Int cell, bool playerSide, CreatureMovement requester)
    {
        // occupant는 검사 칸의 그쪽에 실제 도착하여 선점한 이동 주체다.
        return !_occupants.TryGetValue((cell, playerSide), out CreatureMovement occupant) ||
            occupant == null || !occupant.CanOccupyCell || occupant == requester;
    }

    /// <summary>출발 시 예약하지 않고 실제 도착 또는 스폰 시점에 자기 쪽의 타일 선점을 등록한다. 다른 쪽 캐릭터가 선점한 칸이면 닿음을 알린다 (CreatureContact).</summary>
    /// <param name="cell">현재 캐릭터가 도착한 타일 좌표다.</param>
    /// <param name="requester">해당 칸을 선점하려는 이동 주체다.</param>
    public bool TryClaimCell(Vector2Int cell, CreatureMovement requester)
    {
        if (requester == null || !CanEnterCell(cell, requester))
            return false;
        // key는 요청한 주체 쪽의 선점 자리다.
        (Vector2Int, bool) key = (cell, requester.IsPlayerControlled);
        // occupant는 같은 칸의 중복 등록 여부를 확인할 기존 소유자다.
        if (_occupants.TryGetValue(key, out CreatureMovement occupant) && occupant == requester)
            return true;
        _occupants[key] = requester;
        OccupancyVersion++;
        NotifyContact(cell, requester);
        return true;
    }

    /// <summary>방금 선점한 칸에 다른 쪽 (플레이어 ↔ 몬스터)의 생존 캐릭터가 선점해 있으면 닿음을 알린다. 마지막 알림 뒤 CONTACT_IGNORE_SECONDS 안이면 알리지 않는다.</summary>
    /// <param name="cell">방금 선점한 칸이다.</param>
    /// <param name="arrived">방금 그 칸을 선점한 이동 주체다.</param>
    private void NotifyContact(Vector2Int cell, CreatureMovement arrived)
    {
        // other는 같은 칸의 다른 쪽에 먼저 선점해 있던 캐릭터다.
        if (!_occupants.TryGetValue((cell, !arrived.IsPlayerControlled), out CreatureMovement other) ||
            other == null || !other.CanOccupyCell || !arrived.CanOccupyCell)
            return;
        // player · monster는 닿은 두 캐릭터를 쪽에 따라 나눈 것이며 몬스터가 아닌 주체와의 겹침은 알리지 않는다.
        CreatureMovement player = arrived.IsPlayerControlled ? arrived : other;
        CreatureMovement monster = arrived.IsPlayerControlled ? other : arrived;
        if (monster.Monster == null || Time.time < _contactIgnoredUntil)
            return;
        _contactIgnoredUntil = Time.time + CONTACT_IGNORE_SECONDS;
        LogContact(cell, monster);
        CreatureContact?.Invoke(cell, player, monster);
    }

    /// <summary>편집기 로그 — 닿은 칸과 몬스터</summary>
    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private static void LogContact(Vector2Int cell, CreatureMovement monster)
    {
        LogPrinter.Log($"[충돌] {cell} | {monster.name}");
    }

    /// <summary>요청한 캐릭터가 실제로 소유한 선점만 해제하여 다른 캐릭터의 기록을 보호한다.</summary>
    /// <param name="cell">해제할 이전 도착 타일이다.</param>
    /// <param name="requester">해당 선점을 해제하려는 이동 주체다.</param>
    public void ReleaseCell(Vector2Int cell, CreatureMovement requester)
    {
        if (requester == null)
            return;
        // key는 요청한 주체 쪽의 선점 자리다.
        (Vector2Int, bool) key = (cell, requester.IsPlayerControlled);
        // occupant는 타인의 선점이 해제되지 않도록 비교할 현재 소유자다.
        if (_occupants.TryGetValue(key, out CreatureMovement occupant) && occupant == requester)
        {
            _occupants.Remove(key);
            OccupancyVersion++;
        }
    }

    /// <summary>
    /// 이동 중인 주체가 목적지를 양보해야 하는지 확인한다. 플레이어가 아닌 주체는 같은 칸으로 오는 같은 쪽의 다른 캐릭터가 있으면 양보하고, 플레이어는 양보하지 않는다.
    /// 플레이어와 몬스터는 같은 칸에 함께 도착할 수 있어 서로 양보하지 않는다. O(캐릭터 수)
    /// </summary>
    /// <param name="requester">현재 목적지 충돌을 검사하는 이동 주체다.</param>
    /// <param name="target">아직 도착 선점하지 않은 이동 목적지다.</param>
    public bool ShouldYieldDestination(CreatureMovement requester, Vector2Int target)
    {
        return requester != null && !requester.IsPlayerControlled && HasIncoming(target, requester, true);
    }

    /// <summary>
    /// 이 칸으로 한 칸 이동을 시작할 수 있는지 확인한다. 진입 가능(CanEnterCell)해야 하고, 플레이어가 아니면 같은 쪽의 다른 캐릭터가 이미 오는 중인 칸이 아니어야 한다 —
    /// 같은 쪽끼리는 먼저 출발한 쪽이 우선이고, 플레이어와 몬스터는 서로 막지 않는다. 주체가 없으면 어느 쪽이든 서 있거나 오는 중인 칸은 막힌다.
    /// 순찰 · 탈출 BFS · 유인 이동의 통행 판단과 스폰 빈 칸 판단도 이 규칙을 쓴다. O(캐릭터 수)
    /// </summary>
    /// <param name="cell">한 칸 이동의 목적지 후보다.</param>
    /// <param name="requester">출발하려는 이동 주체이며 스폰 판단처럼 주체가 없으면 null이다.</param>
    public bool CanStartStep(Vector2Int cell, CreatureMovement requester)
    {
        return CanEnterCell(cell, requester) &&
            ((requester != null && requester.IsPlayerControlled) || !HasIncoming(cell, requester, true));
    }

    /// <summary>
    /// 다른 캐릭터가 아직 도착하지 않은 채 이 칸으로 오고 있는지 확인한다 (복귀 중 · 사망은 제외, 플레이어 쪽 · 몬스터 쪽 모두).
    /// 이동 목적지는 각 이동 주체에만 두고 선점 목록으로 훑는다 — 이동 중에도 출발 칸 선점은 유지되므로 모든 이동 주체가 목록에 있다. O(캐릭터 수)
    /// </summary>
    /// <param name="cell">도착 예정 여부를 확인할 칸이다.</param>
    /// <param name="except">검사에서 뺄 자기 자신이며 없으면 null이다.</param>
    public bool HasIncomingCreature(Vector2Int cell, CreatureMovement except)
    {
        return HasIncoming(cell, except, false);
    }

    /// <summary>HasIncomingCreature와 같고, sameSideOnly가 참이면 except와 같은 쪽 (플레이어 쪽 · 몬스터 쪽) 캐릭터만 센다 — except가 없으면 어느 쪽이든 센다. O(캐릭터 수)</summary>
    /// <param name="cell">도착 예정 여부를 확인할 칸이다.</param>
    /// <param name="except">검사에서 뺄 자기 자신이며 없으면 null이다.</param>
    /// <param name="sameSideOnly">참이면 except와 같은 쪽 캐릭터만 센다.</param>
    private bool HasIncoming(Vector2Int cell, CreatureMovement except, bool sameSideOnly)
    {
        // sideFilter는 한쪽만 셀지이며 playerSide는 그때 셀 쪽이다.
        bool sideFilter = sameSideOnly && except != null;
        bool playerSide = sideFilter && except.IsPlayerControlled;
        // movement는 실제 칸을 선점하고 있으며 아직 도착하지 않은 목적지가 겹치는지 검사할 주체다.
        foreach (CreatureMovement movement in _occupants.Values)
        {
            if (movement != null && movement != except && movement.CanOccupyCell &&
                movement.IsMoving && !movement.IsReturning && movement.TargetCell == cell &&
                (!sideFilter || movement.IsPlayerControlled == playerSide))
                return true;
        }
        return false;
    }

    /// <summary>박스 등이 차지하는 정적 차단 칸을 갱신하고 몬스터의 이전 경로 판단을 무효화한다. 라운드가 바뀌면(SetRound) 모두 풀린다.</summary>
    /// <param name="cell">벽으로 추가하거나 해제할 타일 좌표다.</param>
    /// <param name="blocked">참이면 차단 칸으로 등록하고 거짓이면 해제한다.</param>
    public void SetCellBlocked(Vector2Int cell, bool blocked)
    {
        // 같은 등록을 반복할 때는 경로 기록을 불필요하게 초기화하지 않는다.
        bool changed = blocked ? _blockedCells.Add(cell) : _blockedCells.Remove(cell);
        if (changed)
            TraversalVersion++;
    }

    /// <summary>
    /// 맵 데이터(JSON)를 읽고, mapPrefabKey가 있으면 Stage Prefab도 스폰한다.
    /// 실패하면 아무것도 남기지 않고 false를 돌려준다 — 이전 맵의 데이터로 진행되는 일을 막는다.
    /// </summary>
    /// <param name="mapDataKey">맵 좌표와 라운드 정보가 저장된 JSON 리소스 키다.</param>
    /// <param name="mapPrefabKey">null이면 프리팹을 스폰하지 않는다 (맵이 Scene에 직접 놓여 있는 기존 방식).</param>
    public bool LoadMap(string mapDataKey, string mapPrefabKey = null)
    {
        UnloadMap(); // 이전 맵을 먼저 비운다 — 아래에서 실패해도 이전 데이터가 남지 않는다

        // 맵 격자와 스폰 정보가 직렬화된 원본 텍스트 에셋이다.
        TextAsset json = Managers.Resource.Load<TextAsset>(mapDataKey);
        if (json == null)
        {
            LogPrinter.LogError($"[MapManager] MapData 로드 실패: {mapDataKey}. Addressable 등록 확인.");
            return false;
        }

        // 원본 텍스트에서 복원하여 형식을 확인할 맵 데이터다.
        Data.MapData map = JsonConvert.DeserializeObject<Data.MapData>(json.text);
        if (IsValidMapData(map, mapDataKey) == false)
            return false;

        // 데이터를 확인한 뒤에 프리팹을 스폰한다 — 데이터가 깨졌는데 맵만 보이는 상태를 만들지 않는다
        if (string.IsNullOrEmpty(mapPrefabKey) == false && _view.Spawn(mapPrefabKey) == false)
            return false;

        CurrentMap = map;
        _grid = map.Grid;
        _view.InitializeTerritory(in _grid);
        _view.InitializeBoxes(this);

        _playerSpawnPoint = new ETileType[_grid.Width, _grid.Height];

        // CollisionRows >> 2D 배열 (로드 시 1회 파싱, 이후 질의는 배열만)
        //_collision = new ECellCollisionType[_grid.Width, _grid.Height];

        for (int y = 0; y < _grid.Height; y++)
        {
            // 현재 세로 타일 번호에 대응하는 벽과 스폰 표시 문자열이다.
            string row = map.CollisionRows[y];
            for (int x = 0; x < _grid.Width; x++)
            {
                //_collision[x, z] = CharToCollision(row[x]);
                _playerSpawnPoint[x, y] = row[x] == MAP_PLAYER_SPAWNPOINT ? ETileType.SpawnPoint : ETileType.None; // 'S' 리터럴 → Exporter와 같은 상수
            }
        }

        //Occupancy.Clear();

        LogPrinter.Log($"<color=Cyan>[MapManager] '{map.Name}' 로드 — {_grid.Width}x{_grid.Height}</color>");
        return true;
    }

    /// <summary>행 개수와 행 길이가 Grid와 맞는지 확인. 손으로 고친 JSON이나 형식이 다른 파일 방어.</summary>
    private static bool IsValidMapData(Data.MapData map, string mapDataKey)
    {
        if (map == null || map.CollisionRows == null || map.CollisionRows.Count != map.Grid.Height)
        {
            LogPrinter.LogError($"[MapManager] MapData 형식 오류: {mapDataKey} — CollisionRows 개수가 Grid.Height와 다름. 재Export 필요");
            return false;
        }

        for (int y = 0; y < map.CollisionRows.Count; y++)
        {
            // 격자의 가로 타일 수와 길이가 같은지 검증할 행 문자열이다.
            string row = map.CollisionRows[y];
            if (row == null || row.Length != map.Grid.Width)
            {
                LogPrinter.LogError($"[MapManager] MapData 형식 오류: {mapDataKey} — CollisionRows[{y}] 길이가 Grid.Width와 다름. 재Export 필요");
                return false;
            }
        }
        return true;
    }

    #region Coordinate — 월드 to 셀 변환
    /// <summary>월드 좌표 to 셀. Origin/CellSize 반영.</summary>
    public Vector2Int WorldToCell(Vector3 worldPos)
    {
        return GridUtil.WorldToCell(in _grid, worldPos);
    }

    /// <summary>셀 to 셀 중심 월드 좌표. Gizmo/이동 목적지 계산용.</summary>
    public Vector2 CellCenterToWorld(Vector2Int cell)
    {
        return GridUtil.CellCenterToWorld(in _grid, cell);
    }
    #endregion

    /// <summary>맵 표시와 좌표, 선점 및 점령 상태를 정리하여 다음 맵으로 이전 기록이 넘어가지 않게 한다.</summary>
    public void UnloadMap()
    {
        _roundEvents?.Stop();
        CancelBoxPushes();
        ClearPatternSnow();
        _view.Despawn();

        CurrentMap = null;
        _grid = default;
        _playerSpawnPoint = null;
        _area = null;
        _roundPlayerSpawn = null;
        _occupants.Clear();
        _contactIgnoredUntil = float.NegativeInfinity;
        _blockedCells.Clear();
        _boxes.Clear();
        _boxDestinations.Clear();
        _boxPushers.Clear();
        _territory.Clear();
        TraversalVersion++;
        OccupancyVersion++;
        /*_collision = null;
        _clearanceCaches.Clear();   // 맵 교체 시 캐시 폐기 — 배열 크기가 달라질 수 있음
        _occupancy.Clear();
        _collisionVersion = 0;*/
    }

    /// <summary>
    /// 라운드 전환의 유일한 경로 — 보이는 것(라운드 루트)과 영역 데이터를 함께 바꾼다.
    /// 둘을 따로 바꿀 수 있게 열어 두면 한쪽만 바뀐 상태가 생긴다.
    /// </summary>
    /// <param name="round">보이게 할 라운드 루트의 구분 값이다.</param>
    /// <param name="area">새 라운드에서 이동과 점령을 허용하는 타일 집합이다.</param>
    /// <param name="playerSpawn">새 라운드를 시작할 때 플레이어를 둘 칸이다. 박스는 이 칸에 등록되지 않는다.</param>
    public void SetRound(ERound round, TerrainArea area, Vector2Int playerSpawn)
    {
        _roundEvents?.Stop();
        CancelBoxPushes();
        ClearPatternSnow();
        _area = area;
        _roundPlayerSpawn = playerSpawn;
        _contactIgnoredUntil = float.NegativeInfinity;
        _blockedCells.Clear(); // 추가 차단(없앤 발판 칸 등)은 라운드 수명 — 라운드마다 다른 영역을 쓴다
        _view.ShowRound(round);
        _view.ResetBoxes(this);
        _territory.Clear();
        _view.ClearTerritory();
        TraversalVersion++;
        RoundChanged?.Invoke(); // 라운드 수명 상태(부서진 발판 등)를 처음으로
    }

    /// <summary>
    /// 셀이 현재 라운드의 영역 밖인가.
    /// 영역이 정해지지 않았으면(라운드 시작 전, 기존 방식의 맵) 제한이 없으므로 false.
    /// </summary>
    public bool IsOutsideArea(Vector2Int cell)
    {
        return _area != null && _area.Contains(cell) == false;
    }
}
