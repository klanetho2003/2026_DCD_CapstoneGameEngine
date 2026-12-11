using System;
using System.Collections.Generic;
using Data;
using UnityEngine;
using Unity.Profiling;
using static Define;

/// <summary>
/// Stage 흐름과 Stage 한 판의 수명.
///
/// 흐름: Selecting → Playing(A) → RoundResult → Playing(B) → RoundResult → Playing(C) → StageResult → Selecting
///
/// 규칙
///   1. 화면에 무엇이 떠야 하는지의 원본은 Phase 하나다. UI는 PhaseChanged를 구독해 따라온다 (이 클래스는 UI를 모른다).
///   2. 외부 요청(RequestEnter, RequestProceed)과 사망 통지는 플래그만 세우고 OnUpdate에서 실행한다.
///      UI·입력 콜백이나 피해 처리 도중에 스폰·디스폰·맵 교체가 끼어들지 않게 하기 위함.
///   3. 상태 전이는 ChangePhase 한 곳. 순서: 내부 상태 완성 → PhaseChanged 통지.
///   4. 라운드 시작은 BeginRound 한 곳 — A·B·C가 같은 함수를 지난다.
///   5. Stage 한 판의 상태는 ResetSession 한 곳에서 초기화한다.
/// </summary>
public class StageManager
{
    private static readonly ProfilerMarker s_updateMarker = new ProfilerMarker("StageManager.OnUpdate");

    private const string LOG_CONTEXT = "Stage"; // 상시 오브젝트 스폰 에러 로그의 출처 표기
    private const ERound LAST_ROUND = (ERound)(ROUND_COUNT - 1);

    #region 공개 상태
    public EStagePhase Phase { get; private set; } = EStagePhase.None;
    public ERound CurrentRound { get; private set; }
    public EStageResult Result { get; private set; }

    /// <summary>진행 중인 Stage의 목록 항목. Stage 밖이면 null.</summary>
    public StageInfoData CurrentStageInfo { get; private set; }

    /// <summary>진행 중인 Stage의 목표 점령 타일 수 (StageCatalog의 GoalTiles) — 마지막 라운드까지의 플레이어 타일 합계 (TotalPlayerTiles)가 이 값 이상이어야 클리어다. 0 이하 · Stage 밖이면 목표 없음. UI가 읽어 표시한다.</summary>
    public int GoalTiles => CurrentStageInfo != null ? CurrentStageInfo.GoalTiles : 0;

    /// <summary>Stage 한 판이 진행 중인가 (맵과 플레이어가 존재하는 구간).</summary>
    public bool IsRunning
    {
        get { return Phase == EStagePhase.Playing || Phase == EStagePhase.RoundResult || Phase == EStagePhase.StageResult; }
    }

    public float RoundRemainingSeconds { get { return _roundRunner.RemainingSeconds; } }
    public float RoundElapsedSeconds => _roundRunner.ElapsedSeconds;

    /// <summary>지금 라운드의 폭탄. 조종 캐릭터의 내려놓기 입력이 쓴다.</summary>
    public BombRunner Bombs => _bombRunner;

    /// <summary>가장 최근 제한시간 종료 시 확정한 라운드 점령 점수다.</summary>
    public TerritoryScore LastRoundScore { get; private set; }
    /// <summary>정산을 마친 모든 라운드의 플레이어 소유 타일 수를 더한 점수다.</summary>
    public int TotalPlayerTiles { get; private set; }
    /// <summary>정산을 마친 모든 라운드의 몬스터 소유 타일 수를 더한 점수다.</summary>
    public int TotalMonsterTiles { get; private set; }
    /// <summary>제한시간 종료로 정상 정산한 라운드 수다.</summary>
    public int CompletedRoundCount { get; private set; }

    /// <summary>Stage마다의 최고 기록이다. 판이 끝나면 결과 상태로 바뀌기 직전에 넣으며 Stage 한 판보다 오래 산다 (진행 파일에 저장).</summary>
    public StageRecordBook Records { get; } = new StageRecordBook();

    /// <summary>
    /// (이전 상태, 새 상태). 내부 상태가 모두 갱신된 뒤 호출된다.
    /// 이 매니저는 씬이 바뀌어도 살아 있으므로, 씬 객체가 구독했다면 씬을 떠날 때 반드시 해제할 것.
    /// </summary>
    public event Action<EStagePhase, EStagePhase> PhaseChanged;
    #endregion

    #region 내부 상태
    private readonly RoundRunner _roundRunner = new();
    private readonly StunTracker _stuns = new();                   // 라운드 동안의 기절 — 폭탄 · 유성이 함께 쓰고, 라운드 시작 · 끝 · 실패 · 이탈에 모두 푼다
    private readonly BombRunner _bombRunner;                       // 라운드 동안의 폭탄 — BeginRound가 시작하고 라운드가 끝나면 멈춘다
    private readonly List<CreatureBase> _persistentSpawns = new(); // Stage 수명 오브젝트 — 재사용
    private readonly List<CreatureBase> _roundSpawns = new();      // 지금 라운드의 오브젝트 — 다음 라운드 시작 때 교체, 재사용
    private readonly Action<CombatCreature> _onPlayerDied;         // 1회 캐싱

    private StagePlayData _playData;
    private Villager _spawnedPlayer; // 지금 라운드에 스폰한 Villager. 빙의가 다른 대상으로 옮겨가도 라운드 끝 · 이탈 때 정리한다
    private Villager _deathHooked;   // 사망을 감시 중인 대상 (= 마지막으로 확인한 빙의 대상)

    // 요청 — 플래그만 세우고 OnUpdate에서 실행
    private StageInfoData _pendingEnter;
    private bool _pendingProceed;
    private bool _pendingFail;

    /// <summary>동일 라운드의 종료 통지가 반복되어도 점수를 한 번만 누적하도록 막는다.</summary>
    private bool _roundSettled;
    #endregion

    public StageManager()
    {
        _onPlayerDied = OnPlayerDied;
        _bombRunner = new BombRunner(_stuns);
        _roundRunner.SetInfo(OnRoundEnded, OnRoundTick);
    }

    #region 요청 (외부 진입점)
    /// <summary>GameScene 진입 시 1회. Stage 선택 상태로 들어간다.</summary>
    public void OpenSelect()
    {
        if (Phase != EStagePhase.None)
        {
            LogPrinter.LogWarning($"[StageManager] OpenSelect 무시 — 현재 {Phase}");
            return;
        }
        ChangePhase(EStagePhase.Selecting);
    }

    /// <summary>Stage 선택 UI가 호출하는 트리거. 다음 OnUpdate에서 진입한다.</summary>
    public void RequestEnter(StageInfoData info)
    {
        if (Phase != EStagePhase.Selecting)
        {
            LogPrinter.LogWarning($"[StageManager] RequestEnter 무시 — 현재 {Phase}");
            return;
        }
        if (info == null)
        {
            LogPrinter.LogError("[StageManager] RequestEnter(null)");
            return;
        }
        _pendingEnter = info; // 같은 프레임에 여러 번 오면 마지막 것만 남는다
    }

    /// <summary>
    /// 결과 팝업의 버튼이 호출. 무엇이 일어날지는 현재 상태가 정한다 —
    /// RoundResult면 다음 라운드, StageResult면 Stage 선택으로.
    /// </summary>
    public void RequestProceed()
    {
        if (Phase != EStagePhase.RoundResult && Phase != EStagePhase.StageResult)
        {
            LogPrinter.LogWarning($"[StageManager] RequestProceed 무시 — 현재 {Phase}");
            return;
        }
        _pendingProceed = true;
    }

    /// <summary>target을 지금 라운드 시각부터 seconds초 동안 기절시킨다 — 라운드 진행 중에만이며, 라운드가 끝나면 다른 기절과 함께 풀린다. 유인 칸에 도착한 몬스터 · 박스 목표 돌진이 부딪힌 몬스터 등이 쓴다.</summary>
    /// <param name="target">기절시킬 크리처다.</param>
    /// <param name="seconds">기절 시간(초)이며 0 이하면 아무 일도 없다.</param>
    /// <param name="playSound">공용 기절음을 낼지다 — 부딪힘처럼 제 소리를 따로 내면 끈다.</param>
    public void Stun(CreatureBase target, float seconds, bool playSound = true)
    {
        if (Phase == EStagePhase.Playing)
            _stuns.Stun(target, seconds, RoundElapsedSeconds, playSound);
    }
    #endregion

    #region Update

    /// <summary>Managers.Update가 구동. 매 프레임 비용 = 상태 분기 + (Playing일 때) 참조 비교 1회와 RoundRunner.Tick.</summary>
    public void OnUpdate()
    {
        using (s_updateMarker.Auto())
            UpdatePhase();
    }

    private void UpdatePhase()
    {
        switch (Phase)
        {
            case EStagePhase.Selecting:
                if (_pendingEnter != null)
                {
                    StageInfoData info = _pendingEnter;
                    _pendingEnter = null;
                    EnterStage(info);
                }
                break;

            case EStagePhase.Playing:
                if (_pendingFail)
                {
                    FailStage();
                    break;
                }
                UpdateDeathHook();
                _roundRunner.Tick(Time.deltaTime); // 라운드 이벤트는 이 안에서 OnRoundTick으로 갱신되고, 시간이 다 되면 OnRoundEnded가 불린다
                _stuns.Tick(RoundElapsedSeconds); // 끝난 기절을 푼다 — 라운드가 끝났으면 이미 비어 있다
                _bombRunner.Tick(RoundElapsedSeconds); // 라운드가 끝났으면 이미 멈춰 아무 일도 없다
                break;

            case EStagePhase.RoundResult:
                if (_pendingFail) // 팝업이 떠 있는 동안 남은 투사체 등으로 사망한 경우
                {
                    FailStage();
                    break;
                }
                UpdateDeathHook();
                if (_pendingProceed)
                {
                    _pendingProceed = false;
                    BeginRound(CurrentRound + 1);
                }
                break;

            case EStagePhase.StageResult:
                if (_pendingProceed)
                {
                    _pendingProceed = false;
                    ExitStage();
                    ChangePhase(EStagePhase.Selecting);
                }
                break;
        }
    }
    #endregion

    #region Stage 진입 / 이탈
    /// <summary>실패하면 아무것도 남기지 않고 Selecting에 머문다 — 선택 UI가 그대로 남는다.</summary>
    private void EnterStage(StageInfoData info)
    {
        // 1. 맵 (데이터 + Stage Prefab)
        if (Managers.Map.LoadMap(info.MapDataKey, info.MapPrefabKey) == false)
        {
            LogPrinter.LogError($"[StageManager] Stage {info.StageId} 진입 실패 — 맵 로드 실패");
            return;
        }

        // 2. 실행용 데이터
        if (StagePlayData.TryBuild(Managers.Map.CurrentMap, out StagePlayData playData, out string error) == false)
        {
            LogPrinter.LogError($"[StageManager] Stage {info.StageId} 진입 실패 — {error}");
            Managers.Map.UnloadMap();
            return;
        }

        ResetSession();
        _playData = playData;
        CurrentStageInfo = info;

        // 3. 상시 오브젝트
        SpawnAll(_playData.Persistent, _persistentSpawns);

        LogPrinter.Log($"[StageManager] Stage {info.StageId} '{info.DisplayName}' 진입");

        // 4. 라운드 A 즉시 시작 — 플레이어를 Round A의 SpawnPoint에 스폰하고 여기서 Playing으로 바뀐다 (스폰에 실패하면 Stage를 정리하고 Selecting에 머문다)
        BeginRound(ERound.A);
    }

    /// <summary>Stage 한 판을 정리한다. 진입의 역순: 라운드 → 플레이어 → 상시 오브젝트 → 맵.</summary>
    private void ExitStage()
    {
        _roundRunner.Stop();
        _bombRunner.Stop();
        _stuns.Clear();
        CreatureSpawnHelper.DespawnAll(_roundSpawns);

        if (_deathHooked.IsValid())
            _deathHooked.SetDeathListener(null);

        DespawnPlayer(); // 라운드가 끝날 때 이미 거뒀으면 아무 일도 없다

        CreatureSpawnHelper.DespawnAll(_persistentSpawns);
        Managers.Map.UnloadMap();

        ResetSession();
    }

    /// <summary>Stage 한 판의 상태를 처음 값으로. 정리할 요소가 생기면 이 함수에 추가한다.</summary>
    private void ResetSession()
    {
        _pendingEnter = null;
        _pendingProceed = false;
        _pendingFail = false;

        _playData = null;
        _spawnedPlayer = null;
        _deathHooked = null;
        _persistentSpawns.Clear();
        _roundSpawns.Clear();

        CurrentStageInfo = null;
        CurrentRound = ERound.A;
        Result = EStageResult.Cleared;
        LastRoundScore = default;
        TotalPlayerTiles = 0;
        TotalMonsterTiles = 0;
        CompletedRoundCount = 0;
        _roundSettled = false;
    }

    /// <summary>스폰 목록을 차례로 스폰하고 성공한 개체를 정리 목록에 넣는다 (상시 오브젝트 · 라운드 오브젝트 공용).</summary>
    /// <param name="infos">스폰할 오브젝트 목록이다.</param>
    /// <param name="into">스폰한 개체를 모아 나중에 디스폰할 목록이다.</param>
    private static void SpawnAll(IReadOnlyList<SpawnInfo> infos, List<CreatureBase> into)
    {
        for (int i = 0; i < infos.Count; i++)
        {
            CreatureBase creature = CreatureSpawnHelper.Spawn(infos[i], LOG_CONTEXT);
            if (creature != null)
                into.Add(creature);
        }
    }

    /// <summary>그 라운드의 SpawnPoint에 플레이어를 스폰하고 빙의한다 — 라운드를 시작할 때마다 BeginRound가 부르고, 라운드가 끝나면 DespawnPlayer가 거둔다.</summary>
    /// <param name="round">스폰할 칸과 캐릭터(SpawnPoint)를 정하는 라운드다.</param>
    private bool SpawnPlayer(ERound round)
    {
        SpawnInfo info = _playData.GetPlayerSpawn(round);
        Vector3 position = Managers.Map.CellCenterToWorld(info.Cell);

        Villager player = Managers.Object.Spawn<Villager>(info.DataId, position);
        if (player == null)
            return false;

        _spawnedPlayer = player;
        Managers.Object.SetPossession(player);

        // 구역 설정 적용 — 기존 StageManager.OnStageEntered의 내용
        EUserInputState inputState = _playData.Settings.ZoneType == EZoneType.Village
            ? EUserInputState.Movement
            : EUserInputState.Combat;
        player.StateMachine.SetState(inputState);

        return true;
    }

    /// <summary>
    /// 플레이어를 거둔다 — 라운드 끝 · Stage 이탈. 빙의 대상과 스폰한 Villager가 다르면 둘 다 거둔다.
    /// 빙의 해제가 디스폰보다 먼저 — InputManager.Release가 살아 있는 대상에게 호출되고, DespawnAll이 빙의 대상을 건너뛰지 않는다.
    /// </summary>
    private void DespawnPlayer()
    {
        Villager possessed = Managers.Object.PossessedTarget;
        Managers.Object.SetPossession(null);

        DespawnVillager(possessed);
        if (ReferenceEquals(_spawnedPlayer, possessed) == false)
            DespawnVillager(_spawnedPlayer);
        _spawnedPlayer = null;
    }

    private static void DespawnVillager(Villager villager)
    {
        if (villager.IsValid())
            Managers.Object.Despawn(villager);
    }
    #endregion

    #region 라운드
    /// <summary>라운드 시작의 유일한 경로 — A·B·C가 모두 이 함수를 지난다. 플레이어를 스폰하지 못하면 Stage를 정리하고 Selecting으로 돌아간다.</summary>
    /// <param name="round">새로 시작하고 점령 상태를 초기화할 라운드다.</param>
    private void BeginRound(ERound round)
    {
        CurrentRound = round;
        _roundSettled = false;

        // 순서 1: 이전 라운드의 오브젝트를 정리한다 — 라운드 오브젝트는 다음 라운드가 시작될 때 교체된다
        CreatureSpawnHelper.DespawnAll(_roundSpawns);

        // 순서 2: 보이는 것과 영역, 플레이어 시작 칸을 이 라운드의 것으로. RoundRunner의 스폰 검사가 이 영역을 본다
        // area는 이번 라운드에서 이동과 점령이 가능한 바닥 타일 집합이다.
        TerrainArea area = _playData.GetArea(round);
        // spawnCell은 이번 라운드를 시작할 때 플레이어를 둘 칸(이 라운드의 SpawnPoint)이다.
        Vector2Int spawnCell = _playData.GetPlayerSpawn(round).Cell;
        Managers.Map.SetRound(round, area, spawnCell);

        // 순서 3: 플레이어를 이 라운드의 SpawnPoint에 스폰한다 (지난 라운드의 플레이어는 라운드가 끝날 때 거뒀다). 그 뒤 등록하지 못한 박스를 마저 등록한다
        if (SpawnPlayer(round) == false)
        {
            LogPrinter.LogError($"[StageManager] Stage {CurrentStageInfo.StageId} Round {round} 시작 실패 — 플레이어 스폰 실패 (DataId={_playData.GetPlayerSpawn(round).DataId})");
            ExitStage();
            ChangePhase(EStagePhase.Selecting); // Stage 진입 중이었으면 이미 Selecting이라 그대로다
            return;
        }
        Managers.Map.RefreshBoxes();
        UpdateDeathHook();

        // 순서 4: 이 라운드의 오브젝트 (라운드 루트 아래 Tilemap_Stage_Object)
        SpawnAll(_playData.GetRoundObjects(round), _roundSpawns);

        // 순서 5: 라운드 실행 — 시작 조건은 "호출 즉시"
        _roundRunner.Begin(_playData.GetRound(round), ROUND_DURATION_SECONDS, CurrentStageInfo.StageId, round);
        Managers.Map.BeginTerritoryRound();
        _stuns.Clear();
        Managers.Map.RoundEvents.Begin(ROUND_DURATION_SECONDS, _stuns); // 털실 · 유성우 · 가속 — 규칙(상호작용 효과)이 켜진 기믹만 일어난다
        _bombRunner.Begin(RoundElapsedSeconds);

        LogPrinter.Log($"[StageManager] Round {round} 시작 — {ROUND_DURATION_SECONDS}s, 영역 {area.CellCount}셀");
        ChangePhase(EStagePhase.Playing);
    }

    /// <summary>RoundRunner가 Playing 동안 매 프레임 호출 (Tick 안, 종료 통지보다 먼저). 라운드 이벤트(털실 · 유성)를 갱신한다.</summary>
    /// <param name="elapsed">라운드 진행 시간(초)이며 라운드 길이를 넘지 않는다.</param>
    private void OnRoundTick(float elapsed)
    {
        Managers.Map.RoundEvents.Tick(elapsed);
    }

    /// <summary>RoundRunner가 시간 종료 시 호출 (Tick 안). 몬스터 정리는 RoundRunner가 이미 끝낸 뒤다. 플레이어는 정산 뒤에 여기서 거둔다.</summary>
    private void OnRoundEnded()
    {
        if (Phase != EStagePhase.Playing || _roundSettled)
            return;
        _roundSettled = true;
        _bombRunner.Stop();
        _stuns.Clear();
        LastRoundScore = Managers.Map.FinishTerritoryRound();
        TotalPlayerTiles += LastRoundScore.PlayerTiles;
        TotalMonsterTiles += LastRoundScore.MonsterTiles;
        CompletedRoundCount++;
        DespawnPlayer(); // 다음 라운드는 BeginRound가 그 라운드의 SpawnPoint에 새로 스폰한다

        if (CurrentRound == LAST_ROUND)
        {
            Result = GoalTiles <= 0 || TotalPlayerTiles >= GoalTiles ? EStageResult.Cleared : EStageResult.GoalMissed;
            if (Result == EStageResult.GoalMissed)
                LogPrinter.Log($"[StageManager] Stage 목표 미달 — 플레이어 타일 {TotalPlayerTiles} / 목표 {GoalTiles}");
            ReportResult();
            ChangePhase(EStagePhase.StageResult);
        }
        else
        {
            ChangePhase(EStagePhase.RoundResult);
        }
    }

    #endregion

    #region 사망 / 실패
    /// <summary>사망 감시 대상을 현재 빙의 대상에 맞춘다. 바뀌지 않았으면 참조 비교 1회로 끝난다.</summary>
    private void UpdateDeathHook()
    {
        Villager possessed = Managers.Object.PossessedTarget;
        if (ReferenceEquals(possessed, _deathHooked))
            return;

        if (_deathHooked.IsValid())
            _deathHooked.SetDeathListener(null);

        _deathHooked = possessed;
        if (possessed.IsValid())
            possessed.SetDeathListener(_onPlayerDied);
    }

    /// <summary>피해 처리 도중에 불린다 — 여기서 디스폰·상태 전이를 하지 않고 예약만 한다.</summary>
    private void OnPlayerDied(CombatCreature _)
    {
        if (Phase != EStagePhase.Playing && Phase != EStagePhase.RoundResult)
            return; // 이미 끝나는 중이거나 Stage 밖

        _pendingFail = true;
    }

    private void FailStage()
    {
        _pendingFail = false;
        _pendingProceed = false;

        _roundRunner.Stop(); // 통지 없이 정리 — 실패는 "라운드가 끝났다"가 아니다
        _bombRunner.Stop();
        _stuns.Clear();
        Managers.Map.FinishTerritoryRound();
        Result = EStageResult.Failed;

        LogPrinter.Log($"[StageManager] Round {CurrentRound}에서 실패");
        ReportResult();
        ChangePhase(EStagePhase.StageResult);
    }

    /// <summary>
    /// 이번 판의 결과(클리어 여부, 정산한 라운드의 점령 타일 합)를 기록에 넣는다. 결과 상태로 바꾸기 직전에 불러
    /// PhaseChanged의 자동 저장이 이 기록을 쓰게 한다. Stage 밖이면 아무것도 하지 않는다.
    /// </summary>
    private void ReportResult()
    {
        if (CurrentStageInfo == null)
            return;

        var record = new StageRecord(Result == EStageResult.Cleared, new TerritoryScore(TotalPlayerTiles, TotalMonsterTiles));
        Records.Report(CurrentStageInfo.StageId, record);
    }
    #endregion

    #region 상태 전이 / 정리
    /// <summary>상태 전이의 유일한 경로. 호출 전에 내부 상태를 모두 맞춰 둘 것.</summary>
    private void ChangePhase(EStagePhase next)
    {
        EStagePhase previous = Phase;
        if (previous == next)
            return;

        Phase = next;
        LogPrinter.Log($"[StageManager] {previous} → {next}");
        PhaseChanged?.Invoke(previous, next);
    }

    /// <summary>
    /// 씬 전환 시. 진행 중인 Stage를 정리하고 처음 상태로 돌아간다.
    /// 통지하지 않는다 — 구독자인 씬 객체는 이미 정리 중이다.
    /// </summary>
    public void Clear()
    {
        if (IsRunning)
            ExitStage();
        else
            ResetSession();

        Phase = EStagePhase.None;
    }
    #endregion

#if UNITY_EDITOR
    #region 검증용 (Step 7에서 제거)
    /// <summary>현재 라운드를 즉시 시간 종료시킨다.</summary>
    public void DebugSkipRound()
    {
        if (Phase == EStagePhase.Playing)
            _roundRunner.Tick(ROUND_DURATION_SECONDS);
    }

    /// <summary>플레이어 사망과 같은 경로로 실패를 예약한다.</summary>
    public void DebugFailStage()
    {
        OnPlayerDied(null);
    }
    #endregion
#endif
}
