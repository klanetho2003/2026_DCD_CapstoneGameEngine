using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

/// <summary>
/// 켜져 있는 동안 라운드에 털실이 돌아오게 하는 효과다. Latched 전용 — 꺼지면 털실 규칙이 빠지고 놓인 털실도 거둔다.
/// 여러 털실 효과가 함께 켜져 있으면 가장 나중에 켜진 규칙을 쓴다 (MapManager.RoundEvents). 효과 인스턴스가 켜고 끄는 열쇠다.
/// </summary>
[Serializable]
[InteractionNode("RoundYarn", "털실", "켜져 있는 동안 주기마다 털실이 없으면 털실을 놓는다 — 무작위 위치면 플레이어 둘레 놓는 범위 안의 빈 칸에, 아니면 위치 목록 (월드 좌표)이 든 칸 가운데 지금 놓을 수 있는 칸 하나를 무작위로 골라 그 칸 가운데에. 털실 칸에 먼저 닿은 쪽의 땅이 된다: 몬스터가 닿으면 점령 범위가 몬스터 땅, 플레이어가 닿으면 플레이어 땅 (눈 칸은 눈만 치운다). Latched 전용")]
public sealed class RoundYarnEffect : InteractionEffect, IInteractionNodeLoadHook
{
    [Tooltip("털실이 돌아오는 주기 — 초 주기 또는 걸음 주기. 차례가 왔을 때 털실이 이미 있으면 그 차례는 건너뛴다")]
    [JsonProperty("period"), SerializeReference]
    public RoundEventPeriod Period = new PlayerStepsPeriod();

    [Tooltip("무작위 위치 — 켜면 차례마다 플레이어 둘레 놓는 범위 (spawnRange) 안의 빈 칸 가운데 하나를 고르고, 끄면 차례마다 위치 목록 (positions)이 든 칸 가운데 지금 놓을 수 있는 칸 하나를 무작위로 고른다")]
    [JsonProperty("randomPositions")]
    public bool RandomPositions = true;

    [Tooltip("털실을 놓는 범위 — 무작위 위치일 때만 쓴다. 털실 차례가 온 때 플레이어가 있는 칸 기준. 범위 안의 빈 칸 가운데 하나를 고르며 플레이어가 걸어서 갈 수 없는 칸 (벽 · 박스 너머)도 된다 (플레이어 칸은 빠지므로 반지름 0이면 놓이지 않는다)")]
    [JsonProperty("spawnRange")]
    public TileRange SpawnRange = new TileRange();

    [Tooltip("위치 목록 — 무작위 위치를 껐을 때 털실을 놓을 수 있는 월드 좌표 목록이며 1곳 이상 (좌표가 든 칸(타일)의 가운데에 맞춰 놓는다). 차례마다 이 가운데 지금 놓을 수 있는 칸 (빈 칸 — 플레이어가 걸어서 갈 수 없는 칸도 된다) 하나를 무작위로 고르고, 없으면 그 차례는 놓지 않는다. 그 라운드에 걸을 수 없는 칸 (벽 · 영역 밖)이면 그 자리는 건너뛰고, 같은 칸을 가리키는 좌표가 여럿이면 한 칸으로 본다")]
    [JsonProperty("positions")]
    public List<WorldPoint> Positions = new List<WorldPoint>();

    [Tooltip("털실 칸에 닿은 쪽(몬스터 · 플레이어)의 땅이 되는 범위 — 털실 칸 기준. 플레이어가 닿으면 눈 칸은 눈만 치운다 (두 번 밟아야 뺏는 규칙)")]
    [JsonProperty("captureRange")]
    public TileRange CaptureRange = new TileRange();

    [JsonIgnore] public override bool SupportsDeactivate { get { return true; } }

    [JsonIgnore] public override bool RequiresLatched { get { return true; } }

    /// <summary>JSON을 손으로 고쳐 들어온 빈 부품 · 잘못된 값을 로드 때 막는다.</summary>
    public void OnLoad(StateKeyRegistry stateKeys, string where, List<string> errors)
    {
        RoundEventRuleChecks.Period(Period, $"{where}.period", errors);
        RoundEventRuleChecks.Range(SpawnRange, $"{where}.spawnRange", errors);
        RoundEventRuleChecks.Range(CaptureRange, $"{where}.captureRange", errors);
        if (RandomPositions == false)
        {
            if (Positions == null || Positions.Count == 0)
                errors.Add($"{where}: RoundYarn randomPositions를 껐으면 positions가 1곳 이상이어야 함");
            for (int i = 0; Positions != null && i < Positions.Count; i++)
            {
                if (Positions[i] == null)
                    errors.Add($"{where}.positions[{i}]: 비어 있음");
                else
                    Positions[i].Validate($"{where}.positions[{i}]", errors);
            }
        }
    }

    /// <summary>이 효과 인스턴스를 열쇠로 털실 규칙을 켠다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnActivate(in InteractionContext ctx)
    {
        Managers.Map?.RoundEvents.PushYarnRule(this, Period, SpawnRange, CaptureRange, RandomPositions, Positions);
    }

    /// <summary>이 효과 인스턴스가 켠 털실 규칙을 끈다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnDeactivate(in InteractionContext ctx)
    {
        Managers.Map?.RoundEvents.RemoveYarnRule(this);
    }
}

/// <summary>
/// 켜져 있는 동안 라운드에 유성우가 떨어지게 하는 효과다. Latched 전용 — 꺼지면 유성우 규칙이 빠지고 예고 중인 유성도 거둔다.
/// 여러 유성우 효과가 함께 켜져 있으면 가장 나중에 켜진 규칙을 쓴다 (MapManager.RoundEvents). 효과 인스턴스가 켜고 끄는 열쇠다.
/// </summary>
[Serializable]
[InteractionNode("RoundMeteorShower", "유성우", "켜져 있는 동안 주기마다 떨어질 자리를 예고한 뒤 떨어뜨린다 — 무작위 위치면 걸을 수 있는 칸 가운데 count곳, 아니면 지정 위치 (월드 좌표)가 든 칸마다. 맞은 범위 위의 플레이어 · 몬스터는 기절하고 땅의 주인은 바뀌지 않는다. Latched 전용")]
public sealed class RoundMeteorShowerEffect : InteractionEffect, IInteractionNodeLoadHook
{
    [Tooltip("유성우 주기 — 초 주기면 그 시각에 떨어지고 예고는 그보다 예고 시간만큼 앞선다. 걸음 주기면 그 걸음에 예고를 시작한다. 라운드가 끝나기 전에 떨어지지 못하는 차례는 건너뛴다")]
    [JsonProperty("period"), SerializeReference]
    public RoundEventPeriod Period = new SecondsPeriod();

    [Tooltip("무작위 위치 — 켜면 라운드가 끝날 때까지 차례마다 걸을 수 있는 칸 가운데 count곳을 무작위로 고르고, 끄면 라운드가 끝날 때까지 차례마다 지정 위치 (positions)마다 떨어진다")]
    [JsonProperty("randomPositions")]
    public bool RandomPositions = true;

    [Tooltip("한 번에 떨어지는 유성 수 — 무작위 위치일 때만 쓴다. 1 이상. 걸을 수 있는 칸보다 많으면 칸 수만큼만")]
    [JsonProperty("count"), Min(1)]
    public int Count = 2;

    [Tooltip("지정 위치 — 무작위 위치를 껐을 때 차례마다 유성이 떨어지는 월드 좌표 목록 (좌표가 든 칸). 그 라운드에 걸을 수 없는 칸 (벽 · 영역 밖)이면 그 자리는 건너뛰고, 같은 칸은 한 번만 떨어진다")]
    [JsonProperty("positions")]
    public List<WorldPoint> Positions = new List<WorldPoint>();

    [Tooltip("떨어지기 전에 자리를 보여 주는 예고 시간 (초) — 0 이상")]
    [JsonProperty("warningSeconds"), Min(0f)]
    public float WarningSeconds = 3f;

    [Tooltip("유성 하나가 영향을 주는 범위 — 떨어지는 칸 기준")]
    [JsonProperty("impactRange")]
    public TileRange ImpactRange = new TileRange { Shape = ETileRangeShape.Diamond };

    [Tooltip("맞은 플레이어 · 몬스터가 기절하는 시간 (초) — 0이면 기절시키지 않는다")]
    [JsonProperty("stunSeconds"), Min(0f)]
    public float StunSeconds = 2f;

    [JsonIgnore] public override bool SupportsDeactivate { get { return true; } }

    [JsonIgnore] public override bool RequiresLatched { get { return true; } }

    /// <summary>JSON을 손으로 고쳐 들어온 빈 부품 · 잘못된 값을 로드 때 막는다.</summary>
    public void OnLoad(StateKeyRegistry stateKeys, string where, List<string> errors)
    {
        RoundEventRuleChecks.Period(Period, $"{where}.period", errors);
        RoundEventRuleChecks.Range(ImpactRange, $"{where}.impactRange", errors);
        if (Count < 1)
            errors.Add($"{where}: RoundMeteorShower count는 1 이상 (현재 {Count})");
        if (RandomPositions == false)
        {
            if (Positions == null || Positions.Count == 0)
                errors.Add($"{where}: RoundMeteorShower randomPositions를 껐으면 positions가 1곳 이상이어야 함");
            for (int i = 0; Positions != null && i < Positions.Count; i++)
            {
                if (Positions[i] == null)
                    errors.Add($"{where}.positions[{i}]: 비어 있음");
                else
                    Positions[i].Validate($"{where}.positions[{i}]", errors);
            }
        }
        if (WarningSeconds < 0f)
            errors.Add($"{where}: RoundMeteorShower warningSeconds는 0 이상 (현재 {WarningSeconds})");
        if (StunSeconds < 0f)
            errors.Add($"{where}: RoundMeteorShower stunSeconds는 0 이상 (현재 {StunSeconds})");
    }

    /// <summary>이 효과 인스턴스를 열쇠로 유성우 규칙을 켠다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnActivate(in InteractionContext ctx)
    {
        Managers.Map?.RoundEvents.PushMeteorRule(this, Period, Count, WarningSeconds, ImpactRange, StunSeconds, RandomPositions, Positions);
    }

    /// <summary>이 효과 인스턴스가 켠 유성우 규칙을 끈다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnDeactivate(in InteractionContext ctx)
    {
        Managers.Map?.RoundEvents.RemoveMeteorRule(this);
    }
}

/// <summary>
/// 켜져 있는 동안 라운드에 가속 아이템이 돌아오게 하는 효과다. Latched 전용 — 꺼지면 가속 규칙이 빠지고 놓인 아이템을 거두며 플레이어 속도를 기본으로 되돌린다.
/// 여러 가속 효과가 함께 켜져 있으면 가장 나중에 켜진 규칙을 쓴다 (MapManager.RoundEvents). 효과 인스턴스가 켜고 끄는 열쇠다.
/// </summary>
[Serializable]
[InteractionNode("RoundSpeedUp", "가속", "켜져 있는 동안 주기마다 가속 아이템이 없으면 플레이어 둘레 놓는 범위 안에서 플레이어가 걸어서 갈 수 있는 빈 칸에 하나를 놓는다 — 플레이어가 그 칸에 도착하면 durationSeconds 동안 이동 속도 가중치가 0에서 maxSpeedWeightBonus까지 지수 곡선으로 오르고 (처음엔 천천히, 끝으로 갈수록 빠르게), 끝나면 기본 속도로 돌아간다. 가속 중 벽 · 맵 끝 · 밀리지 않는 박스 쪽으로 가려 하면 기본 속도로 돌아가 남은 시간 동안 같은 곡선을 처음부터 다시 오른다. 가속 중에 또 주우면 지속 시간만 처음부터 다시 세고 속도는 이어서 오른다 (상한까지). Latched 전용")]
public sealed class RoundSpeedUpEffect : InteractionEffect, IInteractionNodeLoadHook
{
    [Tooltip("가속 아이템이 돌아오는 주기 — 초 주기 또는 걸음 주기. 차례가 왔을 때 아이템이 이미 있으면 그 차례는 건너뛴다")]
    [JsonProperty("period"), SerializeReference]
    public RoundEventPeriod Period = new SecondsPeriod { FirstSeconds = 5f, EverySeconds = 5f };

    [Tooltip("가속 아이템을 놓는 범위 — 아이템 차례가 온 때 플레이어가 있는 칸 기준. 플레이어가 걸어서 갈 수 있는 빈 칸 가운데 하나를 골라 그 칸 가운데에 놓는다 (플레이어 칸 · 라운드 영역 밖은 빠지므로 반지름 0이면 놓이지 않는다)")]
    [JsonProperty("spawnRange")]
    public TileRange SpawnRange = new TileRange();

    [Tooltip("가속 지속 시간 (초) — 아이템을 주운 뒤 이 시간 동안 속도 가중치가 0에서 상한 (maxSpeedWeightBonus)까지 지수 곡선으로 오르고 (처음엔 천천히, 끝으로 갈수록 빠르게), 끝나면 기본 속도로 돌아간다. 막혀 기본 속도로 돌아가면 남은 시간 동안 같은 곡선을 처음부터 다시 오른다. 0보다 커야 한다")]
    [JsonProperty("durationSeconds"), Min(0.01f)]
    public float DurationSeconds = 5f;

    [Tooltip("속도 가중치 상한 — 이동 속도 = MoveSpeed (칸/초) × (기본 가중치 1 + 가중치). 지속 시간이 끝날 때 이 값에 닿는다 (MoveSpeed 6이면 0.5가 최대 9칸/초). 0보다 커야 한다")]
    [JsonProperty("maxSpeedWeightBonus"), Min(0.01f)]
    public float MaxSpeedWeightBonus = 0.5f;

    [JsonIgnore] public override bool SupportsDeactivate { get { return true; } }

    [JsonIgnore] public override bool RequiresLatched { get { return true; } }

    /// <summary>JSON을 손으로 고쳐 들어온 빈 부품 · 잘못된 값을 로드 때 막는다.</summary>
    public void OnLoad(StateKeyRegistry stateKeys, string where, List<string> errors)
    {
        RoundEventRuleChecks.Period(Period, $"{where}.period", errors);
        RoundEventRuleChecks.Range(SpawnRange, $"{where}.spawnRange", errors);
        if (!(DurationSeconds > 0f) || float.IsInfinity(DurationSeconds))
            errors.Add($"{where}.durationSeconds: 0보다 큰 유한한 값이어야 함 (현재 {DurationSeconds})");
        if (!(MaxSpeedWeightBonus > 0f) || float.IsInfinity(MaxSpeedWeightBonus))
            errors.Add($"{where}.maxSpeedWeightBonus: 0보다 큰 유한한 값이어야 함 (현재 {MaxSpeedWeightBonus})");
    }

    /// <summary>이 효과 인스턴스를 열쇠로 가속 규칙을 켠다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnActivate(in InteractionContext ctx)
    {
        Managers.Map?.RoundEvents.PushSpeedRule(this, Period, SpawnRange, DurationSeconds, MaxSpeedWeightBonus);
    }

    /// <summary>이 효과 인스턴스가 켠 가속 규칙을 끈다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnDeactivate(in InteractionContext ctx)
    {
        Managers.Map?.RoundEvents.RemoveSpeedRule(this);
    }
}

/// <summary>
/// 켜져 있는 동안 라운드에 공이 생기게 하는 효과다. Latched 전용 — 꺼지면 공 규칙이 빠지고, 남은 공 규칙이 없으면 놓인 공을 모두 거둔다.
/// 여러 공 효과가 함께 켜져 있으면 가장 나중에 켜진 규칙을 쓴다 (MapManager.RoundEvents). 효과 인스턴스가 켜고 끄는 열쇠다.
/// </summary>
[Serializable]
[InteractionNode("RoundBall", "공", "켜져 있는 동안 라운드 시작 뒤 startSeconds부터 생성 주기를 시작해, 지정 위치마다 그 자리 (월드 좌표)가 든 칸 가운데에 공을 하나 놓는다 — 처음은 생성 주기 시작 뒤 그 자리의 firstSeconds초, 그 뒤는 그 자리의 공이 사라진 때부터 everySeconds초 뒤다. 그때 칸이 비어 있지 않으면 (공 · 박스 · 캐릭터 · 털실 · 가속 아이템 · 붓이 있으면) 빌 때 바로 놓는다. 지정 위치마다 다음 공까지 남은 초를 1초마다 그 칸에 띄운다 (그 자리의 공이 있는 동안은 띄우지 않는다). 멈춘 공 칸에 플레이어가 도착하면 공이 그 이동 방향으로 굴러간다 — 속도는 도착한 한 칸의 속도 × speedMultiplier이며 rollSeconds초 뒤 사라진다. 굴러가다 앞 칸이 박스면 그 차례는 제자리에서 오른쪽으로 꺾고, 벽 · 맵 끝 · 영역 밖은 그대로 지나간다 (맵 밖으로도 간다). 굴러가는 공이 도착한 칸의 버튼은 플레이어가 밟은 것처럼 눌리고, 털실이면 플레이어가 밟은 것처럼 점령 범위가 플레이어 땅이 된다. 굴러가는 공과 같은 칸이 된 플레이어 · 몬스터는 움직이지 못한다 (기절). 굴러가는 공은 몬스터와 같은 칸이 되면 사라진다 (몬스터가 서 있는 멈춘 공을 차도 같다). 멈춘 공은 몬스터와 같은 칸이 되어도 그대로다 — 몬스터는 공을 차지도 없애지도 않는다. Latched 전용")]
public sealed class RoundBallEffect : InteractionEffect, IInteractionNodeLoadHook
{
    [Tooltip("생성 주기 시작 (초) — 라운드 시작 뒤 이 초가 지나야 생성 주기를 시작한다. 그 전에는 남은 초도 띄우지 않고 공도 놓지 않는다. 지정 위치마다의 주기는 이때부터 센다 (시작 10초 · 처음 7 · 간격 7이면 10초부터 7 → 1을 띄우고 17초에 처음 놓는다). 0 이상")]
    [JsonProperty("startSeconds"), Min(0f)]
    public float StartSeconds = 0f;

    [Tooltip("지정 위치 — 공이 생기는 자리 목록이며 1곳 이상. 자리마다 월드 좌표 (x · y — 좌표가 든 칸(타일)의 가운데에 맞춰 놓는다)와 생성 주기 (period — 처음은 생성 주기 시작 뒤 firstSeconds초, 그 뒤는 그 자리의 공이 사라진 때부터 everySeconds초)를 정한다. 그 자리의 공이 있는 동안은 또 놓지 않고, 놓을 때 공 · 박스 · 캐릭터 · 털실 · 가속 아이템 · 붓이 있으면 빌 때 바로 놓는다. 다음 공까지 남은 초를 1초마다 그 칸에 띄운다 (그 자리의 공이 있는 동안 · 라운드가 끝나기 전에 생기지 못하는 공은 띄우지 않는다). 그 라운드에 걸을 수 없는 칸 (벽 · 영역 밖)이면 그 자리는 건너뛰고, 같은 칸을 가리키는 자리가 여럿이면 처음 자리만 쓴다")]
    [JsonProperty("positions")]
    public List<BallSpawnPoint> Positions = new List<BallSpawnPoint>();

    [Tooltip("공 속도 배율 — 굴러가는 속도 = 멈춘 공 칸에 도착한 플레이어가 방금 간 한 칸의 속도 × 이 값 (6칸/초로 도착했으면 1.5배는 9칸/초). 0보다 커야 한다")]
    [JsonProperty("speedMultiplier"), Min(0.01f)]
    public float SpeedMultiplier = 1.5f;

    [Tooltip("굴러가는 공과 같은 칸이 된 플레이어가 움직이지 못하는 시간 (초) — 0이면 기절시키지 않는다")]
    [JsonProperty("playerStunSeconds"), Min(0f)]
    public float PlayerStunSeconds = 2f;

    [Tooltip("굴러가는 공과 같은 칸이 된 몬스터가 움직이지 못하는 시간 (초) — 그 뒤 공은 사라진다. 0이면 기절시키지 않고 공만 사라진다")]
    [JsonProperty("monsterStunSeconds"), Min(0f)]
    public float MonsterStunSeconds = 5f;

    [Tooltip("굴러가는 시간 (초) — 찬 공은 굴러가기 시작한 때부터 이 초가 지나면 사라진다. 그 자리의 다음 공은 사라진 때부터 그 자리의 간격 (everySeconds) 뒤에 놓는다. 0보다 커야 한다")]
    [JsonProperty("rollSeconds"), Min(0.01f)]
    public float RollSeconds = 7f;

    [JsonIgnore] public override bool SupportsDeactivate { get { return true; } }

    [JsonIgnore] public override bool RequiresLatched { get { return true; } }

    /// <summary>JSON을 손으로 고쳐 들어온 빈 부품 · 잘못된 값을 로드 때 막는다.</summary>
    public void OnLoad(StateKeyRegistry stateKeys, string where, List<string> errors)
    {
        if (!(StartSeconds >= 0f) || float.IsInfinity(StartSeconds))
            errors.Add($"{where}.startSeconds: 0 이상의 유한한 값이어야 함 (현재 {StartSeconds})");
        if (Positions == null || Positions.Count == 0)
            errors.Add($"{where}: RoundBall positions가 1곳 이상이어야 함");
        for (int i = 0; Positions != null && i < Positions.Count; i++)
        {
            if (Positions[i] == null)
                errors.Add($"{where}.positions[{i}]: 비어 있음");
            else
                Positions[i].Validate($"{where}.positions[{i}]", errors);
        }
        if (!(SpeedMultiplier > 0f) || float.IsInfinity(SpeedMultiplier))
            errors.Add($"{where}.speedMultiplier: 0보다 큰 유한한 값이어야 함 (현재 {SpeedMultiplier})");
        if (!(PlayerStunSeconds >= 0f) || float.IsInfinity(PlayerStunSeconds))
            errors.Add($"{where}.playerStunSeconds: 0 이상의 유한한 값이어야 함 (현재 {PlayerStunSeconds})");
        if (!(MonsterStunSeconds >= 0f) || float.IsInfinity(MonsterStunSeconds))
            errors.Add($"{where}.monsterStunSeconds: 0 이상의 유한한 값이어야 함 (현재 {MonsterStunSeconds})");
        if (!(RollSeconds > 0f) || float.IsInfinity(RollSeconds))
            errors.Add($"{where}.rollSeconds: 0보다 큰 유한한 값이어야 함 (현재 {RollSeconds})");
    }

    /// <summary>이 효과 인스턴스를 열쇠로 공 규칙을 켠다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnActivate(in InteractionContext ctx)
    {
        Managers.Map?.RoundEvents.PushBallRule(this, StartSeconds, Positions, SpeedMultiplier, PlayerStunSeconds, MonsterStunSeconds, RollSeconds);
    }

    /// <summary>이 효과 인스턴스가 켠 공 규칙을 끈다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnDeactivate(in InteractionContext ctx)
    {
        Managers.Map?.RoundEvents.RemoveBallRule(this);
    }
}

/// <summary>
/// 켜져 있는 동안 라운드에 붓이 돌아오게 하는 효과다. Latched 전용 — 꺼지면 붓 규칙이 빠지고 놓인 붓 · 켜진 붓 (궤적)도 거둔다.
/// 여러 붓 효과가 함께 켜져 있으면 가장 나중에 켜진 규칙을 쓴다 (MapManager.RoundEvents). 효과 인스턴스가 켜고 끄는 열쇠다.
/// </summary>
[Serializable]
[InteractionNode("RoundBrush", "붓", "켜져 있는 동안 라운드 시작 뒤 startSeconds에 플레이어가 걸어서 갈 수 있는 빈 칸 가운데 무작위로 붓을 하나 놓는다. 플레이어가 붓 칸에 도착하면 durationSeconds 동안 붓이 켜진다 — 이동 속도 배율이 speedMultiplier에서 1까지 가속과 같은 지수 곡선 모양으로 줄어들고 (처음엔 천천히, 끝으로 갈수록 빠르게), 가속 중이면 가속 배율과 곱한다. 붓이 켜진 동안 지나간 칸에 궤적이 생기고, 이미 궤적인 칸을 다시 밟으면 궤적과 그 안쪽이 모두 플레이어 땅이 되고 (눈 칸은 눈만 치운다) 붓이 꺼진다. 붓이 꺼지면 (지속 시간이 끝나거나 안쪽을 채우면) 궤적이 사라지고 속도가 돌아오며, 꺼진 때부터 respawnSeconds 뒤에 새 붓을 놓는다. Latched 전용")]
public sealed class RoundBrushEffect : InteractionEffect, IInteractionNodeLoadHook
{
    [Tooltip("처음 놓는 시각 (초) — 라운드 시작 뒤 이 초가 지나면 플레이어가 걸어서 갈 수 있는 빈 칸 가운데 무작위로 붓을 놓는다. 0 이상")]
    [JsonProperty("startSeconds"), Min(0f)]
    public float StartSeconds = 0f;

    [Tooltip("다시 나오는 시간 (초) — 붓이 꺼진 때 (지속 시간이 끝나거나 궤적 안쪽을 채운 때)부터 이 초가 지나면 새 붓을 놓는다. 0 이상")]
    [JsonProperty("respawnSeconds"), Min(0f)]
    public float RespawnSeconds = 10f;

    [Tooltip("붓 지속 시간 (초) — 붓을 주운 뒤 이 시간 동안 켜져 있다. 속도 배율이 speedMultiplier에서 1까지 가속과 같은 지수 곡선 모양으로 줄어들고 (처음엔 천천히, 끝으로 갈수록 빠르게), 끝나면 궤적이 사라진다. 0보다 커야 한다")]
    [JsonProperty("durationSeconds"), Min(0.01f)]
    public float DurationSeconds = 5f;

    [Tooltip("주운 순간의 속도 배율 — 이동 속도 = 기본 속도 × 가속 배율 × 이 배율 (기본 6칸/초에 2배면 12칸/초에서 시작해 지속 시간 동안 6칸/초로 돌아온다). 1 이상")]
    [JsonProperty("speedMultiplier"), Min(1f)]
    public float SpeedMultiplier = 2f;

    [JsonIgnore] public override bool SupportsDeactivate { get { return true; } }

    [JsonIgnore] public override bool RequiresLatched { get { return true; } }

    /// <summary>JSON을 손으로 고쳐 들어온 잘못된 값을 로드 때 막는다.</summary>
    public void OnLoad(StateKeyRegistry stateKeys, string where, List<string> errors)
    {
        if (!(StartSeconds >= 0f) || float.IsInfinity(StartSeconds))
            errors.Add($"{where}.startSeconds: 0 이상의 유한한 값이어야 함 (현재 {StartSeconds})");
        if (!(RespawnSeconds >= 0f) || float.IsInfinity(RespawnSeconds))
            errors.Add($"{where}.respawnSeconds: 0 이상의 유한한 값이어야 함 (현재 {RespawnSeconds})");
        if (!(DurationSeconds > 0f) || float.IsInfinity(DurationSeconds))
            errors.Add($"{where}.durationSeconds: 0보다 큰 유한한 값이어야 함 (현재 {DurationSeconds})");
        if (!(SpeedMultiplier >= 1f) || float.IsInfinity(SpeedMultiplier))
            errors.Add($"{where}.speedMultiplier: 1 이상의 유한한 값이어야 함 (현재 {SpeedMultiplier})");
    }

    /// <summary>이 효과 인스턴스를 열쇠로 붓 규칙을 켠다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnActivate(in InteractionContext ctx)
    {
        Managers.Map?.RoundEvents.PushBrushRule(this, StartSeconds, RespawnSeconds, DurationSeconds, SpeedMultiplier);
    }

    /// <summary>이 효과 인스턴스가 켠 붓 규칙을 끈다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnDeactivate(in InteractionContext ctx)
    {
        Managers.Map?.RoundEvents.RemoveBrushRule(this);
    }
}

/// <summary>
/// 켜지는 순간 이번 라운드 영역의 모든 칸을 플레이어 땅으로 만드는 효과다. Latched 전용 — 라운드 시작에 쓰려면 Tick 트리거 + StageRound 조건과 함께 둔다 (그 라운드가 시작할 때 한 번).
/// 꺼져도 땅은 그대로 둔다. Fire로 두면 Tick마다 다시 점령하게 되므로 Latched로만 쓴다.
/// </summary>
[Serializable]
[InteractionNode("RoundCaptureAll", "전체 점령", "켜지는 순간 이번 라운드 영역에서 걸을 수 있는 모든 칸 (박스 밑 칸 포함, 벽 · 영역 밖 · 없앤 칸 제외)을 플레이어 땅으로 만든다 — 몬스터 땅도 플레이어 땅이 되고, 눈 칸은 눈을 치운 뒤 플레이어 땅이 된다. 라운드 시작에 쓰려면 Tick 트리거 + StageRound 조건 + Latched로 둔다 (그 라운드가 시작할 때 한 번). 꺼져도 땅은 그대로다. Latched 전용")]
public sealed class RoundCaptureAllEffect : InteractionEffect
{
    [JsonIgnore] public override bool SupportsDeactivate { get { return true; } }

    [JsonIgnore] public override bool RequiresLatched { get { return true; } }

    /// <summary>이번 라운드 영역의 모든 칸을 플레이어 땅으로 만든다. 점령이 열려 있지 않은 때 (라운드 시작 전 · 정산 뒤) 켜지면 아무 일도 하지 않고 경고를 남긴다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnActivate(in InteractionContext ctx)
    {
        MapManager map = Managers.Map;
        if (map != null && !map.RoundEvents.CaptureAllForPlayer())
            LogPrinter.LogWarning("[전체 점령] 점령이 열려 있지 않은 때 켜짐 (라운드 시작 전 · 정산 뒤) — 아무 일도 없음. Tick 트리거 + StageRound 조건 + Latched로 두었는지 확인");
    }

    /// <summary>꺼져도 땅은 그대로 둔다.</summary>
    /// <param name="ctx">이번 상호작용의 평가 정보다 (읽지 않는다).</param>
    public override void OnDeactivate(in InteractionContext ctx)
    {
    }
}

/// <summary>라운드 기믹 효과들이 함께 쓰는 부품 검사 — 빈 부품은 오류, 아니면 부품 자신의 검사를 부른다.</summary>
internal static class RoundEventRuleChecks
{
    public static void Period(RoundEventPeriod period, string where, List<string> errors)
    {
        if (period == null)
            errors.Add($"{where}: 주기 부품이 비어 있음");
        else
            period.Validate(where, errors);
    }

    public static void Range(TileRange range, string where, List<string> errors)
    {
        if (range == null)
            errors.Add($"{where}: 범위가 비어 있음");
        else
            range.Validate(where, errors);
    }
}
