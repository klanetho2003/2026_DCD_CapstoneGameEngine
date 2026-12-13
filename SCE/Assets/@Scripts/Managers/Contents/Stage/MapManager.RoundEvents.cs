using System.Collections.Generic;
using UnityEngine;

public partial class MapManager
{
    private RoundEventGimmicks _roundEvents;
    internal RoundEventGimmicks RoundEvents => _roundEvents ??= new(this);

    /// <summary>캐릭터가 한 칸을 걸어 도착한 것을 라운드 기믹에 알린다 — 털실 · 가속 아이템 · 붓 줍기, 붓 궤적, 걸음 주기의 차례, 공 차기 · 공에 맞음을 본다.</summary>
    /// <param name="mover">방금 도착한 이동 주체다.</param>
    /// <param name="fromCell">떠나온 칸이며 도착한 칸과 함께 이동 방향을 정한다.</param>
    /// <param name="stepSpeed">방금 간 한 칸의 속도(월드 단위/초)다.</param>
    internal void NotifyRoundEventArrival(CreatureMovement mover, Vector2Int fromCell, float stepSpeed) =>
        _roundEvents?.OnArrival(mover, fromCell, stepSpeed);

    /// <summary>입력 이동이 막힌 것을 라운드 기믹에 알린다 — 가속 중인 플레이어가 벽 · 밀리지 않는 박스 쪽이면 가속이 기본으로 돌아가고 (붓 배율은 그대로), 남은 가속 시간 동안 같은 곡선을 처음부터 다시 오른다.</summary>
    /// <param name="mover">입력으로 다음 칸에 가려다 막힌 이동 주체다.</param>
    /// <param name="direction">가려던 한 칸 방향이다.</param>
    internal void NotifyRoundEventBlocked(CreatureMovement mover, Vector2Int direction) => _roundEvents?.OnBlocked(mover, direction);

    /// <summary>
    /// 가속 기믹이 플레이어의 속도를 바꿨다 — 인자 = 플레이어 이동 주체, 그 칸, 가속 아이템을 주웠으면 참 (막혀 기본 속도로 돌아갔으면 거짓).
    /// UI(MapFeedbackPresenter)가 듣는다. 가속 지속 시간 · 라운드가 끝나 조용히 되돌린 것과, 막힌 채 계속 눌러 잃는 속도가 거의 없는 것은 알리지 않는다.
    /// </summary>
    public event System.Action<CreatureMovement, Vector2Int, bool> PlayerSpeedChanged;

    private void NotifyPlayerSpeedChanged(CreatureMovement player, bool boosted) =>
        PlayerSpeedChanged?.Invoke(player, player.CurrentCell, boosted);

    /// <summary>
    /// 라운드 기믹 — 털실 · 유성우 · 가속 · 공 · 붓 (공은 MapManager.RoundEvents.Ball.cs, 붓은 MapManager.RoundEvents.Brush.cs). 규칙은 상호작용 효과(털실 · 유성우 · 가속 · 공 · 붓)가 켜고 끄며 (Push · Remove), 켠 주체마다 하나를 두고 가장 나중 규칙을 쓴다.
    /// 규칙이 없는 기믹은 일어나지 않는다. 차례는 규칙의 주기 부품이 정한다 — 시각 차례는 Tick, 걸음 차례는 플레이어 도착(OnArrival)에서 본다 (붓은 처음 시각과 꺼진 뒤 다시 나오는 시간으로 Tick에서 본다).
    /// StageManager가 라운드 시작에 Begin, Playing 동안 매 프레임 Tick을 부르고, 라운드 끝 · 라운드 전환 · 맵 정리에 MapManager가 Stop을 부른다.
    /// </summary>
    internal sealed partial class RoundEventGimmicks
    {
        private const float MeteorFallSeconds = 0.35f;
        private const float ImpactFlashSeconds = 0.28f;
        /// <summary>
        /// 가속 곡선의 세기 — 가속 지속 시간 동안 속도 가중치가 0에서 상한까지 지수 곡선 (e^(세기 × 진행) − 1) ÷ (e^세기 − 1)로 오른다.
        /// 클수록 처음엔 더 천천히, 끝으로 갈수록 더 가파르게 오른다 (3이면 지속 시간의 60%까지 상한의 약 26%, 80%까지 약 53%). 0보다 커야 한다.
        /// </summary>
        private const float SpeedBoostCurveSharpness = 3f;
        /// <summary>막혀 기본 속도로 돌아갈 때 "감속"을 알리는 가장 작은 잃은 가중치다 — 이보다 적으면 (막힌 채 계속 누르는 동안 등) 알리지 않고 곡선만 처음부터 다시 오른다.</summary>
        private const float SpeedResetNoticeMinWeight = 0.01f;
        /// <summary>털실 프리팹의 Addressable 주소다 (PreLoad label) — 그림은 Yarn_All 시트의 Yarn_Item이며 털실이 놓인 칸에 띄운다.</summary>
        private const string YarnItemPrefabKey = "YarnItem";

        /// <summary>털실 규칙 하나 — 털실 효과가 켤 때 넘긴 부품이다.</summary>
        private readonly struct YarnRule
        {
            public readonly RoundEventPeriod Period;
            public readonly TileRange SpawnRange;
            public readonly TileRange CaptureRange;
            /// <summary>참이면 플레이어 둘레 놓는 범위 안에서, 거짓이면 위치 목록이 든 칸 가운데에서 털실 칸을 고른다.</summary>
            public readonly bool RandomPositions;
            /// <summary>털실을 놓을 수 있는 월드 좌표 목록이며 무작위 위치를 껐을 때만 쓴다.</summary>
            public readonly IReadOnlyList<WorldPoint> Positions;

            public YarnRule(RoundEventPeriod period, TileRange spawnRange, TileRange captureRange, bool randomPositions, IReadOnlyList<WorldPoint> positions)
            {
                Period = period;
                SpawnRange = spawnRange;
                CaptureRange = captureRange;
                RandomPositions = randomPositions;
                Positions = positions;
            }
        }

        /// <summary>가속 규칙 하나 — 가속 효과가 켤 때 넘긴 부품과 값이다.</summary>
        private readonly struct SpeedRule
        {
            public readonly RoundEventPeriod Period;
            /// <summary>아이템 차례가 온 때 플레이어가 있는 칸 기준으로 아이템을 놓는 범위다.</summary>
            public readonly TileRange SpawnRange;
            /// <summary>가속 지속 시간(초)이다 — 아이템을 주운 뒤 이 시간 동안 가중치가 0에서 상한까지 곡선으로 오르고, 끝나면 기본 속도로 돌아간다.</summary>
            public readonly float DurationSeconds;
            /// <summary>가속 가중치의 상한이다.</summary>
            public readonly float MaxWeightBonus;

            public SpeedRule(RoundEventPeriod period, TileRange spawnRange, float durationSeconds, float maxWeightBonus)
            {
                Period = period;
                SpawnRange = spawnRange;
                DurationSeconds = durationSeconds;
                MaxWeightBonus = maxWeightBonus;
            }
        }

        /// <summary>유성우 규칙 하나 — 유성우 효과가 켤 때 넘긴 부품과 값이다.</summary>
        private readonly struct MeteorRule
        {
            public readonly RoundEventPeriod Period;
            public readonly int Count;
            public readonly float WarningSeconds;
            public readonly TileRange ImpactRange;
            public readonly float StunSeconds;
            public readonly bool RandomPositions;
            public readonly IReadOnlyList<WorldPoint> Positions;

            public MeteorRule(RoundEventPeriod period, int count, float warningSeconds, TileRange impactRange, float stunSeconds,
                bool randomPositions, IReadOnlyList<WorldPoint> positions)
            {
                Period = period;
                Count = count;
                WarningSeconds = warningSeconds;
                ImpactRange = impactRange;
                StunSeconds = stunSeconds;
                RandomPositions = randomPositions;
                Positions = positions;
            }
        }

        private readonly MapManager _map;
        private readonly TileDistanceField _playerDistances = new();
        private readonly TileDistanceField _yarnDistances = new();
        private readonly List<Vector2Int> _candidates = new();
        private readonly HashSet<Vector2Int> _impactCells = new();
        private readonly List<SpriteRenderer> _meteorMarkers = new();
        private readonly List<(SpriteRenderer Marker, Vector3 Target)> _meteorDrops = new();
        private readonly List<CreatureMovement> _hitMovers = new();
        /// <summary>켜진 털실 규칙 — 켠 효과마다 하나이며 가장 나중 규칙을 쓴다.</summary>
        private readonly OverrideStack<YarnRule> _yarnRules = new(2);
        /// <summary>켜진 유성우 규칙 — 켠 효과마다 하나이며 가장 나중 규칙을 쓴다.</summary>
        private readonly OverrideStack<MeteorRule> _meteorRules = new(2);
        /// <summary>켜진 가속 규칙 — 켠 효과마다 하나이며 가장 나중 규칙을 쓴다.</summary>
        private readonly OverrideStack<SpeedRule> _speedRules = new(2);
        /// <summary>유성에 맞은 크리처를 맡길 라운드의 기절 추적기이며 Begin에서 StageManager가 넘긴다.</summary>
        private StunTracker _stuns;

        private bool _active;
        private int _playerSteps;
        private bool _hasYarn;
        /// <summary>놓인 털실의 그림 (털실 프리팹 루트의 SpriteRenderer)이며 프리팹을 못 찾았거나 털실이 없으면 null이다.</summary>
        private SpriteRenderer _yarnMarker;
        /// <summary>털실 프리팹을 찾지 못했다는 에러를 이번 라운드에 남겼는지 나타낸다 — 라운드마다 한 번만 남긴다.</summary>
        private bool _yarnPrefabErrorLogged;
        /// <summary>털실 위치 목록의 걸을 수 없는 칸을 이미 경고했는지 나타낸다 — 라운드가 끝나거나 쓰는 털실 규칙이 바뀌면 다시 경고한다.</summary>
        private bool _yarnPositionsWarned;
        private bool _hasSpeedItem;
        /// <summary>놓인 가속 아이템의 칸이다.</summary>
        private Vector2Int _speedItemCell;
        private SpriteRenderer _speedItemMarker;
        /// <summary>가속 중인 플레이어 이동 주체다 — 가속 중이 아니면 null이다.</summary>
        private CreatureMovement _boostMover;
        /// <summary>지금 가속 곡선이 0에서 시작한 라운드 진행 시간(초)이다 — 막히면 그때로 다시 정한다.</summary>
        private float _boostCurveStartedAt;
        /// <summary>가속이 끝나는 라운드 진행 시간(초)이다 — 아이템을 주울 때마다 그때부터 지속 시간 뒤로 다시 정한다.</summary>
        private float _boostEndsAt;
        /// <summary>가속 곡선이 0에서 상한까지 오르는 시간(초)이며 아이템을 주울 때의 규칙의 지속 시간이다.</summary>
        private float _boostCurveSeconds;
        /// <summary>가속 가중치의 상한이며 아이템을 주울 때의 규칙 값이다.</summary>
        private float _boostMaxWeightBonus;
        /// <summary>지금 곡선이 상한에 닿았는지 나타낸다 — 최고 속도 소리를 곡선마다 한 번만 낸다.</summary>
        private bool _boostReachedMax;
        /// <summary>가속 가중치다 — 곡선 높이 × 상한이며 가속 중이 아니면 0이다 (ApplyPlayerSpeed가 붓 배율과 곱해 이동 주체에 둔다).</summary>
        private float _boostWeight;
        private float _duration;
        /// <summary>마지막 Tick의 라운드 진행 시간(초)이다 — 걸음 차례가 예고를 시작하는 시각이다.</summary>
        private float _now;
        /// <summary>다음 털실 차례(0부터)이다.</summary>
        private int _yarnTurn;
        /// <summary>다음 가속 아이템 차례(0부터)이다.</summary>
        private int _speedTurn;
        /// <summary>아직 예고하지 않은 다음 유성우 차례(0부터)이다.</summary>
        private int _meteorTurn;
        private bool _meteorWarned;
        /// <summary>예고한 유성이 떨어지는 라운드 진행 시간(초)이다.</summary>
        private float _meteorLandAt;
        /// <summary>예고한 유성에 맞은 크리처의 기절 시간(초)이며 예고할 때의 규칙 값이다.</summary>
        private float _volleyStunSeconds;
        private float _clearMeteorMarkersAt;

        public RoundEventGimmicks(MapManager map) => _map = map;

        /// <summary>라운드 시작 — 켜진 규칙의 털실 · 유성우 · 가속 아이템 · 공을 차례 0부터 세고, 붓은 규칙의 처음 시각에 놓는다. 유성 · 공에 맞은 크리처는 stuns에 맡겨 기절시킨다.</summary>
        /// <param name="duration">라운드 길이(초)이며 이 시각을 넘는 유성은 예고하지 않고, 이 시각을 넘는 공의 남은 초는 알리지 않는다.</param>
        /// <param name="stuns">StageManager가 라운드마다 두는 기절 추적기다.</param>
        public void Begin(float duration, StunTracker stuns)
        {
            Stop();
            _stuns = stuns;
            _duration = duration;
            _now = 0f;
            _yarnTurn = 0;
            _meteorTurn = 0;
            _speedTurn = 0;
            _ballCycleStarted = false;
            _active = true;
        }

        /// <summary>라운드 끝 · 전환 · 맵 정리 — 놓인 털실 · 가속 아이템 · 공 · 붓과 예고 중인 유성, 붓 궤적을 거두고 플레이어 속도를 기본으로 되돌린다.</summary>
        public void Stop()
        {
            if (!_active)
                return;
            _active = false;
            _playerSteps = 0;
            _meteorWarned = false;
            RemoveYarn();
            _yarnPrefabErrorLogged = false;
            _yarnPositionsWarned = false;
            RemoveSpeedItem();
            ClearSpeedBoost();
            ClearMeteorMarkers();
            ClearBalls();
            ClearBrush();
        }

        #region 규칙
        /// <summary>token이 끌 때까지 털실 규칙을 켠다. 쓰는 규칙이 바뀌면 지난 차례는 건너뛰고 다음 차례부터 센다.</summary>
        /// <param name="token">켜고 끄는 주체다 (같은 참조로 RemoveYarnRule을 부른다).</param>
        /// <param name="period">털실이 돌아오는 주기다.</param>
        /// <param name="spawnRange">털실 차례가 온 때 플레이어가 있는 칸 기준으로 털실을 놓는 범위이며 randomPositions가 참일 때만 쓴다.</param>
        /// <param name="captureRange">털실 칸에 닿은 쪽(몬스터 · 플레이어)의 땅이 되는 털실 칸 기준 범위다.</param>
        /// <param name="randomPositions">참이면 차례마다 플레이어 둘레 놓는 범위 안의 빈 칸 가운데, 거짓이면 positions가 든 칸 가운데 지금 놓을 수 있는 칸 하나를 무작위로 고른다.</param>
        /// <param name="positions">털실을 놓을 수 있는 월드 좌표 목록이며 randomPositions가 거짓일 때만 쓴다.</param>
        public void PushYarnRule(object token, RoundEventPeriod period, TileRange spawnRange, TileRange captureRange, bool randomPositions, IReadOnlyList<WorldPoint> positions)
        {
            object before = _yarnRules.TopToken;
            _yarnRules.Push(token, new YarnRule(period, spawnRange, captureRange, randomPositions, positions));
            if (!ReferenceEquals(before, _yarnRules.TopToken))
                OnYarnRuleChanged();
        }

        /// <summary>token이 켠 털실 규칙을 끈다. 남은 규칙이 없으면 놓인 털실도 거둔다.</summary>
        /// <param name="token">PushYarnRule에 넘긴 주체다.</param>
        public void RemoveYarnRule(object token)
        {
            object before = _yarnRules.TopToken;
            if (_yarnRules.Remove(token) && !ReferenceEquals(before, _yarnRules.TopToken))
                OnYarnRuleChanged();
        }

        /// <summary>token이 끌 때까지 가속 규칙을 켠다. 쓰는 규칙이 바뀌면 지난 차례는 건너뛰고 다음 차례부터 센다.</summary>
        /// <param name="token">켜고 끄는 주체다 (같은 참조로 RemoveSpeedRule을 부른다).</param>
        /// <param name="period">가속 아이템이 돌아오는 주기다.</param>
        /// <param name="spawnRange">아이템 차례가 온 때 플레이어가 있는 칸 기준으로 아이템을 놓는 범위다.</param>
        /// <param name="durationSeconds">가속 지속 시간(초)이다 — 아이템을 주운 뒤 이 시간 동안 가중치가 0에서 상한까지 곡선으로 오른다.</param>
        /// <param name="maxWeightBonus">가속 가중치의 상한이다.</param>
        public void PushSpeedRule(object token, RoundEventPeriod period, TileRange spawnRange, float durationSeconds, float maxWeightBonus)
        {
            object before = _speedRules.TopToken;
            _speedRules.Push(token, new SpeedRule(period, spawnRange, durationSeconds, maxWeightBonus));
            if (!ReferenceEquals(before, _speedRules.TopToken))
                OnSpeedRuleChanged();
        }

        /// <summary>token이 켠 가속 규칙을 끈다. 남은 규칙이 없으면 놓인 아이템을 거두고 플레이어 속도를 기본으로 되돌린다.</summary>
        /// <param name="token">PushSpeedRule에 넘긴 주체다.</param>
        public void RemoveSpeedRule(object token)
        {
            object before = _speedRules.TopToken;
            if (_speedRules.Remove(token) && !ReferenceEquals(before, _speedRules.TopToken))
                OnSpeedRuleChanged();
        }

        /// <summary>token이 끌 때까지 유성우 규칙을 켠다. 쓰는 규칙이 바뀌면 예고 중인 유성을 거두고 지난 차례는 건너뛴다.</summary>
        /// <param name="token">켜고 끄는 주체다 (같은 참조로 RemoveMeteorRule을 부른다).</param>
        /// <param name="period">유성우 주기다.</param>
        /// <param name="count">한 번에 떨어지는 유성 수다 — 무작위 위치일 때만 쓴다.</param>
        /// <param name="warningSeconds">떨어지기 전에 자리를 보여 주는 시간(초)이다.</param>
        /// <param name="impactRange">유성 하나가 떨어지는 칸 기준으로 영향을 주는 범위다.</param>
        /// <param name="stunSeconds">맞은 크리처의 기절 시간(초)이며 0이면 기절시키지 않는다.</param>
        /// <param name="randomPositions">참이면 차례마다 걸을 수 있는 칸 가운데 count곳을 무작위로, 거짓이면 positions가 든 칸마다 떨어진다.</param>
        /// <param name="positions">무작위 위치가 아닐 때 떨어지는 월드 좌표 목록이다.</param>
        public void PushMeteorRule(object token, RoundEventPeriod period, int count, float warningSeconds, TileRange impactRange, float stunSeconds,
            bool randomPositions, IReadOnlyList<WorldPoint> positions)
        {
            object before = _meteorRules.TopToken;
            _meteorRules.Push(token, new MeteorRule(period, count, warningSeconds, impactRange, stunSeconds, randomPositions, positions));
            if (!ReferenceEquals(before, _meteorRules.TopToken))
                OnMeteorRuleChanged();
        }

        /// <summary>token이 켠 유성우 규칙을 끈다.</summary>
        /// <param name="token">PushMeteorRule에 넘긴 주체다.</param>
        public void RemoveMeteorRule(object token)
        {
            object before = _meteorRules.TopToken;
            if (_meteorRules.Remove(token) && !ReferenceEquals(before, _meteorRules.TopToken))
                OnMeteorRuleChanged();
        }

        /// <summary>쓰는 털실 규칙이 바뀌었다 — 규칙이 없으면 털실을 거두고, 있으면 이미 지난 차례를 건너뛴다. 위치 목록의 경고는 새 규칙으로 다시 한다.</summary>
        private void OnYarnRuleChanged()
        {
            _yarnPositionsWarned = false;
            if (!_yarnRules.TryPeek(out YarnRule rule))
            {
                RemoveYarn();
                return;
            }
            _yarnTurn = FirstTurnFrom(rule.Period, _now, _playerSteps);
        }

        /// <summary>쓰는 가속 규칙이 바뀌었다 — 규칙이 없으면 아이템을 거두고 플레이어 속도를 기본으로 되돌리며, 있으면 이미 지난 차례를 건너뛴다.</summary>
        private void OnSpeedRuleChanged()
        {
            if (!_speedRules.TryPeek(out SpeedRule rule))
            {
                RemoveSpeedItem();
                ClearSpeedBoost();
                return;
            }
            _speedTurn = FirstTurnFrom(rule.Period, _now, _playerSteps);
        }

        /// <summary>쓰는 유성우 규칙이 바뀌었다 — 예고 중인 유성을 거두고, 규칙이 있으면 이미 지난 차례를 건너뛴다.</summary>
        private void OnMeteorRuleChanged()
        {
            if (_meteorWarned)
            {
                ClearMeteorMarkers();
                _meteorWarned = false;
            }
            if (_meteorRules.TryPeek(out MeteorRule rule))
                _meteorTurn = FirstTurnFrom(rule.Period, _now, _playerSteps);
        }

        /// <summary>규칙을 켠 순간의 첫 차례 — 지금 시각보다 앞선 시각 차례, 이미 걸은 걸음 수까지의 걸음 차례는 지난 것으로 친다. O(건너뛴 차례 수)</summary>
        private static int FirstTurnFrom(RoundEventPeriod period, float now, int steps)
        {
            int turn = 0;
            while (period.SecondsOf(turn) < now || period.StepsOf(turn) <= steps)
                turn++;
            return turn;
        }

        /// <summary>차례를 쓴 뒤의 다음 차례 — 그 사이 지난 차례는 한 번으로 친다 (디버그로 시간을 건너뛰어도 한꺼번에 일어나지 않는다). O(건너뛴 차례 수)</summary>
        private static int NextTurn(RoundEventPeriod period, int turn, float now, int steps)
        {
            turn++;
            while (period.SecondsOf(turn) <= now || period.StepsOf(turn) <= steps)
                turn++;
            return turn;
        }
        #endregion

        /// <summary>
        /// 캐릭터가 한 칸을 걸어 도착했다 — 털실 칸이면 털실을 거두고, 플레이어 · 몬스터면 공을 차거나 공에 맞으며 (TouchBalls),
        /// 플레이어면 가속 아이템을 줍고, 붓을 줍거나 붓 궤적을 늘리며 (TouchBrush), 걸음 주기의 차례 (털실 · 유성우 · 가속 아이템)를 센다.
        /// </summary>
        /// <param name="mover">방금 도착한 이동 주체다.</param>
        /// <param name="fromCell">떠나온 칸이다.</param>
        /// <param name="stepSpeed">방금 간 한 칸의 속도(월드 단위/초)다.</param>
        public void OnArrival(CreatureMovement mover, Vector2Int fromCell, float stepSpeed)
        {
            if (!_active || !_map.IsTerritoryOpen)
                return;

            bool isPlayer = mover == Managers.Object.PossessedTarget?.Movement;
            bool hadYarn = _hasYarn;
            if (hadYarn && mover.CurrentCell == _yarnDistances.Goal)
            {
                if (mover.Monster != null)
                    CaptureYarn(TileOwner.Monster);
                else if (isPlayer)
                    CaptureYarn(TileOwner.Player);
            }
            TouchBalls(mover, isPlayer, fromCell, stepSpeed);

            if (!isPlayer)
                return;
            _playerSteps++;
            bool hadSpeedItem = _hasSpeedItem;
            if (hadSpeedItem && mover.CurrentCell == _speedItemCell)
                PickUpSpeedItem(mover);
            TouchBrush(mover);

            // 걸음 주기의 차례 — 시각 주기는 StepsOf가 늘 int.MaxValue라 여기서 오지 않는다
            if (_yarnRules.TryPeek(out YarnRule yarn) && _playerSteps >= yarn.Period.StepsOf(_yarnTurn))
            {
                _yarnTurn = NextTurn(yarn.Period, _yarnTurn, _now, _playerSteps);
                if (!hadYarn)
                    SpawnYarn(yarn, mover.CurrentCell);
            }
            if (_meteorRules.TryPeek(out MeteorRule meteor) && _playerSteps >= meteor.Period.StepsOf(_meteorTurn))
            {
                _meteorTurn = NextTurn(meteor.Period, _meteorTurn, _now, _playerSteps);
                float landAt = _now + meteor.WarningSeconds;
                if (!_meteorWarned && landAt <= _duration) // 떨어지는 중이거나 라운드 안에 떨어지지 못하면 이 차례는 건너뛴다
                    WarnMeteors(meteor, landAt);
            }
            if (_speedRules.TryPeek(out SpeedRule speed) && _playerSteps >= speed.Period.StepsOf(_speedTurn))
            {
                _speedTurn = NextTurn(speed.Period, _speedTurn, _now, _playerSteps);
                if (!hadSpeedItem)
                    SpawnSpeedItem(speed, mover.CurrentCell);
            }
        }

        /// <summary>
        /// 입력 이동이 막혔다 — 가속 중인 플레이어가 벽 · 맵 끝 · 영역 밖이나 밀 수 없는 박스 쪽으로 가려 했으면 가속 가중치가 0이 된다 (기본 속도 — 붓이 켜져 있으면 붓 배율은 그대로 곱한다).
        /// 가속은 끝나지 않고, 남은 시간 동안 같은 곡선을 처음부터 다시 오른다. 밀 수 있는 박스면 밀기가 이어지므로 그대로 둔다.
        /// 막힌 동안 매 물리 갱신마다 올 수 있다 — 그때마다 곡선을 처음부터 다시 시작하고, 잃은 가중치가 SpeedResetNoticeMinWeight 이상일 때만 알린다.
        /// </summary>
        /// <param name="mover">입력으로 다음 칸에 가려다 막힌 이동 주체다.</param>
        /// <param name="direction">가려던 한 칸 방향이다.</param>
        public void OnBlocked(CreatureMovement mover, Vector2Int direction)
        {
            if (!_active || mover != _boostMover || mover != Managers.Object.PossessedTarget?.Movement)
                return;
            Vector2Int cell = mover.CurrentCell + direction;
            bool blocked = !_map.IsTerrainCellWalkable(cell) ||
                (_map.TryGetBox(cell, out GridBox box) && !_map.CanPushBox(box, mover, direction));
            if (!blocked)
                return;
            // lost는 막혀 잃는 가속 가중치다.
            float lost = _boostWeight;
            _boostCurveStartedAt = _now;
            _boostReachedMax = false;
            _boostWeight = 0f;
            ApplyPlayerSpeed(mover);
            if (lost < SpeedResetNoticeMinWeight)
                return;
            _map.NotifyPlayerSpeedChanged(mover, false);
            UISound.Play(Sfx.SpeedBlock); // 가속 중 막혀 속도가 처음으로
        }

        /// <summary>
        /// 칸이 이번 라운드의 타일 데이터에서 빠졌다 (부서지는 발판) — 그 칸의 털실 · 가속 아이템 · 붓 (줍기 전)과 공 · 붓 궤적을 거둔다.
        /// 털실 · 가속 아이템은 다음 차례에, 공은 그 지정 위치의 간격 뒤에 다시 놓고 (빠진 칸에는 놓지 않는다), 붓은 지금부터 규칙의 다시 나오는 시간 뒤에 놓는다. O(공 수)
        /// </summary>
        /// <param name="cell">빠진 칸이다.</param>
        public void RemoveItemsAt(Vector2Int cell)
        {
            if (!_active)
                return;
            if (_hasYarn && _yarnDistances.Goal == cell)
            {
                RemoveYarn();
                LogPrinter.Log($"[털실] 사라짐 {cell} — 발판이 부서짐");
            }
            if (_hasSpeedItem && _speedItemCell == cell)
            {
                RemoveSpeedItem();
                LogPrinter.Log($"[가속] 아이템 사라짐 {cell} — 발판이 부서짐");
            }
            RemoveBrushAt(cell);
            RemoveBallsAt(cell);
        }

        /// <summary>
        /// 이번 라운드 영역에서 걸을 수 있는 모든 칸 (박스 밑 칸 포함, 벽 · 영역 밖 · 없앤 칸 제외)을 플레이어 땅으로 만든다 — 전체 점령 효과 (RoundCaptureAll)가 켜질 때 부른다.
        /// 몬스터 땅도 플레이어 땅이 되고, 눈 칸은 눈을 치운 뒤 플레이어 땅이 된다. 점령이 열려 있지 않으면 (라운드 시작 전 · 정산 뒤) 아무 일도 하지 않고 거짓이다. O(영역 상자 칸 수)
        /// </summary>
        /// <returns>점령이 열려 있어 영역의 칸을 훑었으면 참이다.</returns>
        public bool CaptureAllForPlayer()
        {
            if (!_map.IsTerritoryOpen || _map.Area == null)
                return false;
            int changed = 0;
            foreach (Vector2Int cell in _map.Area.Bounds.allPositionsWithin)
            {
                if (!_map.IsTerrainCellWalkable(cell))
                    continue;
                _map.RemovePatternSnow(cell);
                if (_map._territory.TryCapture(cell, TileOwner.Player))
                {
                    _map._view.SetTerritoryOwner(cell, TileOwner.Player);
                    changed++;
                }
            }
            LogPrinter.Log($"[전체 점령] 플레이어 땅으로 바꾼 칸 {changed}");
            return true;
        }

        public void Tick(float elapsed)
        {
            if (!_active)
                return;
            _now = elapsed;

            if (_clearMeteorMarkersAt > 0f && elapsed >= _clearMeteorMarkersAt)
                ClearMeteorMarkers();

            TickYarn(elapsed);
            TickSpeedBoost(elapsed);
            TickBrush(elapsed);
            TickSpeedItem(elapsed);
            TickMeteors(elapsed);
            TickBalls(elapsed);
        }

        /// <summary>
        /// 가속을 지금 시각으로 갱신한다 — 지속 시간이 끝났거나 가속 중인 이동 주체가 꺼졌으면 알리지 않고 기본 속도로 돌아가고,
        /// 아니면 곡선 높이 × 상한을 가속 가중치로 두고 붓 배율과 함께 속도에 맞춘다 (ApplyPlayerSpeed — 다음 한 칸부터 적용). 곡선이 상한에 닿으면 최고 속도 소리를 곡선마다 한 번 낸다. O(1)
        /// </summary>
        /// <param name="elapsed">라운드 진행 시간(초)이다.</param>
        private void TickSpeedBoost(float elapsed)
        {
            if (_boostMover == null)
                return;
            if (elapsed >= _boostEndsAt || !_boostMover.isActiveAndEnabled)
            {
                EndSpeedBoost();
                return;
            }
            // progress는 지금 곡선의 진행이며 1 이상이면 상한에 닿았다.
            float progress = (elapsed - _boostCurveStartedAt) / _boostCurveSeconds;
            _boostWeight = _boostMaxWeightBonus * SpeedBoostCurve(progress);
            ApplyPlayerSpeed(_boostMover);
            if (!_boostReachedMax && progress >= 1f)
            {
                _boostReachedMax = true;
                UISound.Play(Sfx.SpeedMax); // 최고 속도에 닿음
            }
        }

        /// <summary>가속 곡선 — 진행 (0 ~ 1)에서 높이 (0 ~ 1)를 돌려준다. 지수 곡선이라 처음엔 천천히, 끝으로 갈수록 가파르게 오른다 (SpeedBoostCurveSharpness).</summary>
        /// <param name="progress">곡선의 진행이며 0 ~ 1 밖은 가까운 끝으로 맞춘다.</param>
        private static float SpeedBoostCurve(float progress)
        {
            float p = Mathf.Clamp01(progress);
            return (Mathf.Exp(SpeedBoostCurveSharpness * p) - 1f) / (Mathf.Exp(SpeedBoostCurveSharpness) - 1f);
        }

        /// <summary>가속 곡선의 역 — 높이 (0 ~ 1)에 닿는 진행 (0 ~ 1)을 돌려준다 (SpeedBoostCurve의 역함수).</summary>
        /// <param name="height">곡선 높이이며 0 ~ 1 밖은 가까운 끝으로 맞춘다.</param>
        private static float SpeedBoostCurveProgressOf(float height)
        {
            float h = Mathf.Clamp01(height);
            return Mathf.Log(1f + h * (Mathf.Exp(SpeedBoostCurveSharpness) - 1f)) / SpeedBoostCurveSharpness;
        }

        /// <summary>시각 주기의 가속 아이템 차례 — 걸음 주기는 OnArrival에서 본다. 아이템이 이미 있으면 그 차례는 건너뛴다.</summary>
        private void TickSpeedItem(float elapsed)
        {
            if (!_speedRules.TryPeek(out SpeedRule rule) || elapsed < rule.Period.SecondsOf(_speedTurn))
                return;
            _speedTurn = NextTurn(rule.Period, _speedTurn, elapsed, _playerSteps);
            if (_hasSpeedItem)
                return;

            CreatureMovement player = Managers.Object.PossessedTarget?.Movement;
            if (player != null && player.HasCell)
                SpawnSpeedItem(rule, player.CurrentCell);
        }

        /// <summary>시각 주기의 털실 차례 — 걸음 주기는 SecondsOf가 늘 PositiveInfinity라 여기서 오지 않는다. 털실이 이미 있으면 그 차례는 건너뛴다.</summary>
        private void TickYarn(float elapsed)
        {
            if (!_yarnRules.TryPeek(out YarnRule rule) || elapsed < rule.Period.SecondsOf(_yarnTurn))
                return;
            _yarnTurn = NextTurn(rule.Period, _yarnTurn, elapsed, _playerSteps);
            if (_hasYarn)
                return;

            CreatureMovement player = Managers.Object.PossessedTarget?.Movement;
            if (player != null && player.HasCell)
                SpawnYarn(rule, player.CurrentCell);
        }

        /// <summary>예고한 유성을 떨어뜨리고, 시각 주기면 다음 차례를 예고 시간만큼 앞서 예고한다.</summary>
        private void TickMeteors(float elapsed)
        {
            if (_meteorWarned && elapsed >= _meteorLandAt)
            {
                LandMeteors(elapsed);
                _meteorWarned = false;
            }

            if (!_meteorWarned && _meteorRules.TryPeek(out MeteorRule rule))
            {
                // 디버그에서 라운드 시간을 건너뛰어도 예고가 없었던 유성이 연속으로 떨어지지 않는다.
                while (rule.Period.SecondsOf(_meteorTurn) <= elapsed)
                    _meteorTurn++;
                float landAt = rule.Period.SecondsOf(_meteorTurn);
                if (landAt <= _duration && elapsed >= landAt - rule.WarningSeconds)
                {
                    _meteorTurn++;
                    WarnMeteors(rule, landAt);
                }
            }
            if (_meteorWarned)
                UpdateMeteorDrops(elapsed);
        }

        /// <summary>
        /// 털실을 놓는다 — 무작위 위치면 플레이어 칸 기준 놓는 범위 안에서, 아니면 위치 목록이 든 칸 가운데에서 플레이어가 갈 수 있는 빈 칸 하나를 무작위로 고른다 (플레이어 칸 · 다른 캐릭터가 있거나 오는 중인 칸은 빠진다).
        /// 플레이어와 같은 연결 구역에 몬스터가 없거나 고를 칸이 없으면 놓지 않는다. O(격자 칸 수 + 캐릭터 수 + 범위 칸 수 (또는 지정 수²)) — 플레이어 기준 거리 BFS 한 번
        /// </summary>
        /// <param name="rule">지금 쓰는 털실 규칙이다.</param>
        /// <param name="playerCell">털실 차례가 온 때 플레이어가 있는 칸이며 놓는 범위의 기준이다.</param>
        private void SpawnYarn(YarnRule rule, Vector2Int playerCell)
        {
            if (_map.Area == null)
                return;
            _playerDistances.SetGoal(playerCell);

            // 플레이어와 같은 연결 구역에 몬스터가 있을 때만 놓는다.
            bool hasReachableMonster = false;
            foreach (CreatureMovement mover in _map._occupants.Values)
            {
                if (mover != null && mover.Monster != null && mover.CanOccupyCell &&
                    _playerDistances.TryGetDistance(_map, mover.CurrentCell, out _))
                {
                    hasReachableMonster = true;
                    break;
                }
            }
            if (!hasReachableMonster)
                return;

            _candidates.Clear();
            if (rule.RandomPositions)
            {
                TileRange range = rule.SpawnRange;
                for (int y = -range.Radius; y <= range.Radius; y++)
                for (int x = -range.Radius; x <= range.Radius; x++)
                {
                    if (!range.Contains(x, y))
                        continue;
                    Vector2Int cell = playerCell + new Vector2Int(x, y);
                    if (_map.CanStartStep(cell, null) && _playerDistances.TryGetDistance(_map, cell, out _))
                        _candidates.Add(cell);
                }
            }
            else
            {
                AddYarnPositionCandidates(rule.Positions);
            }
            if (_candidates.Count == 0)
                return;

            Vector2Int target = _candidates[Random.Range(0, _candidates.Count)];
            _yarnDistances.SetGoal(target);
            _hasYarn = true;
            _yarnMarker = CreateYarnMarker(target);
            UISound.Play(Sfx.GimmickSpawn); // 이속 아이템과 같은 기믹 등장음
        }

        /// <summary>
        /// 위치 목록 (월드 좌표)이 든 칸 가운데 지금 털실을 놓을 수 있는 칸 — 범위 방식과 같이 빈 칸이고 플레이어가 갈 수 있는 칸 — 을 후보에 넣는다 (같은 칸은 한 번만).
        /// 그 라운드에 걸을 수 없는 칸 (벽 · 영역 밖 · 없앤 칸)은 건너뛰고, 경고는 라운드 (또는 규칙)마다 처음 고를 때 한 번만 남긴다. O(지정 수²) — 지정 수는 몇 곳이라 후보는 목록으로 본다
        /// </summary>
        /// <param name="positions">털실 규칙의 위치 목록이다.</param>
        private void AddYarnPositionCandidates(IReadOnlyList<WorldPoint> positions)
        {
            bool warn = !_yarnPositionsWarned;
            _yarnPositionsWarned = true;
            for (int i = 0; positions != null && i < positions.Count; i++)
            {
                WorldPoint point = positions[i];
                if (point == null)
                    continue;
                Vector2Int cell = _map.WorldToCell(new Vector3(point.X, point.Y, 0f));
                if (!_map.IsTerrainCellWalkable(cell))
                {
                    if (warn)
                        LogPrinter.LogWarning($"[털실] 위치 목록 ({point.X}, {point.Y})의 칸 {cell}가 이번 라운드에 걸을 수 있는 칸이 아님 — 그 자리는 건너뜀");
                    continue;
                }
                if (!_candidates.Contains(cell) && _map.CanStartStep(cell, null) && _playerDistances.TryGetDistance(_map, cell, out _))
                    _candidates.Add(cell);
            }
        }

        /// <summary>
        /// 털실 칸에 닿은 쪽(몬스터 · 플레이어)이 털실을 거두고 지금 규칙의 점령 범위를 자기 땅으로 만든다.
        /// 플레이어는 눈 칸을 한 번 밟은 것처럼 눈만 치운다 — 눈 칸은 두 번 밟아야 뺏는 규칙 (TryCaptureCell과 같다).
        /// </summary>
        /// <param name="owner">털실에 닿은 진영이다 — Monster 또는 Player.</param>
        private void CaptureYarn(TileOwner owner)
        {
            Vector2Int center = _yarnDistances.Goal;
            RemoveYarn();
            UISound.Play(owner == TileOwner.Player ? Sfx.PlayerMass : Sfx.YarnEat);
            if (!_yarnRules.TryPeek(out YarnRule rule))
                return;

            TileRange range = rule.CaptureRange;
            for (int y = -range.Radius; y <= range.Radius; y++)
            for (int x = -range.Radius; x <= range.Radius; x++)
            {
                if (!range.Contains(x, y))
                    continue;
                Vector2Int cell = center + new Vector2Int(x, y);
                if (!_map.IsTerrainCellWalkable(cell))
                    continue;
                if (owner == TileOwner.Player && _map.RemovePatternSnow(cell))
                    continue;
                if (_map._territory.TryCapture(cell, owner))
                    _map._view.SetTerritoryOwner(cell, owner);
            }
        }

        private void RemoveYarn()
        {
            _hasYarn = false;
            DestroyMarker(_yarnMarker);
            _yarnMarker = null;
        }

        /// <summary>
        /// 가속 아이템을 놓는다 — 플레이어 칸 기준 놓는 범위 안에서 플레이어가 걸어서 갈 수 있는 빈 칸 (IsFreeItemCell) 가운데 하나를 무작위로 고른다
        /// (플레이어 칸 · 라운드 영역 밖은 빠진다). 고를 칸이 없으면 놓지 않는다. O(격자 칸 수 + 범위 칸 수 × (캐릭터 수 + 공 수)) — 플레이어 기준 거리 BFS 한 번
        /// </summary>
        /// <param name="rule">지금 쓰는 가속 규칙이다.</param>
        /// <param name="playerCell">아이템 차례가 온 때 플레이어가 있는 칸이며 놓는 범위와 걸어서 갈 수 있는지의 기준이다.</param>
        private void SpawnSpeedItem(SpeedRule rule, Vector2Int playerCell)
        {
            if (_map.Area == null)
                return;
            _playerDistances.SetGoal(playerCell);
            TileRange range = rule.SpawnRange;
            _candidates.Clear();
            for (int y = -range.Radius; y <= range.Radius; y++)
            for (int x = -range.Radius; x <= range.Radius; x++)
            {
                if (!range.Contains(x, y))
                    continue;
                Vector2Int cell = playerCell + new Vector2Int(x, y);
                if (IsFreeItemCell(cell) && _playerDistances.TryGetDistance(_map, cell, out _))
                    _candidates.Add(cell);
            }
            if (_candidates.Count == 0)
                return;

            _speedItemCell = _candidates[Random.Range(0, _candidates.Count)];
            _hasSpeedItem = true;
            _speedItemMarker = CreateMarker(_speedItemCell, MonsterPatternMark.SpeedItem, 7);
            UISound.Play(Sfx.GimmickSpawn); // 이속 아이템 등장
        }

        /// <summary>
        /// 아이템 (가속 아이템 · 공)을 새로 놓을 수 있는 빈 칸인지 — 캐릭터가 서 있거나 오는 중이 아닌 걸을 수 있는 칸이며 (박스 칸 아님),
        /// 털실 · 가속 아이템 · 붓 · 공이 있는 칸과 예고 중인 유성 범위가 아니다. O(캐릭터 수 + 공 수)
        /// </summary>
        /// <param name="cell">볼 칸이다.</param>
        private bool IsFreeItemCell(Vector2Int cell)
        {
            return _map.CanStartStep(cell, null) && !(_hasYarn && cell == _yarnDistances.Goal) &&
                !(_hasSpeedItem && cell == _speedItemCell) && !(_hasBrushItem && cell == _brushItemCell) && !IsBallCell(cell) &&
                !(_meteorWarned && _impactCells.Contains(cell));
        }

        /// <summary>
        /// 플레이어가 가속 아이템을 줍는다 — 아이템을 거두고 지금 규칙의 지속 시간 동안 가속한다 (가중치가 0에서 상한까지 곡선으로 오른다).
        /// 이미 가속 중이면 지속 시간만 처음부터 다시 세고, 속도는 지금 가중치에서 같은 곡선으로 이어 오른다 (상한을 넘지 않고, 닿으면 끝날 때까지 상한).
        /// </summary>
        /// <param name="player">아이템 칸에 도착한 플레이어 이동 주체다.</param>
        private void PickUpSpeedItem(CreatureMovement player)
        {
            RemoveSpeedItem();
            UISound.Play(Sfx.GimmickTake); // 이속 아이템 줍기
            if (!_speedRules.TryPeek(out SpeedRule rule))
                return;
            // continuing은 이 플레이어가 이미 가속 중인지다 — 그러면 지금 가중치에서 이어 오른다.
            bool continuing = _boostMover == player;
            if (!continuing)
                EndSpeedBoost(); // 다른 이동 주체의 가속이 남아 있으면 끝낸다 (빙의가 바뀐 경우)
            // progress는 곡선을 이어 갈 진행이다 — 이어 오르면 지금 가중치가 새 상한의 곡선에서 닿는 진행, 아니면 처음 (0)이다.
            float progress = continuing ? SpeedBoostCurveProgressOf(_boostWeight / rule.MaxWeightBonus) : 0f;
            _boostReachedMax = continuing && _boostWeight >= rule.MaxWeightBonus;
            _boostMover = player;
            _boostCurveSeconds = rule.DurationSeconds;
            _boostMaxWeightBonus = rule.MaxWeightBonus;
            _boostCurveStartedAt = _now - progress * rule.DurationSeconds;
            _boostEndsAt = _now + rule.DurationSeconds;
            _boostWeight = rule.MaxWeightBonus * SpeedBoostCurve(progress);
            ApplyPlayerSpeed(player);
            _map.NotifyPlayerSpeedChanged(player, true);
        }

        private void RemoveSpeedItem()
        {
            _hasSpeedItem = false;
            DestroyMarker(_speedItemMarker);
            _speedItemMarker = null;
        }

        /// <summary>가속을 끝낸다 — 가속 중이던 이동 주체의 가속 가중치를 알리지 않고 0으로 되돌린다 (붓이 켜져 있으면 붓 배율만 남는다). O(1)</summary>
        private void EndSpeedBoost()
        {
            CreatureMovement mover = _boostMover;
            _boostMover = null;
            _boostWeight = 0f;
            ApplyPlayerSpeed(mover);
        }

        /// <summary>
        /// 가속을 끝내고 가속 가중치를 더한 이동 주체의 속도를 알리지 않고 기본으로 되돌린다 — 라운드 끝 · 규칙이 꺼질 때.
        /// 가중치는 이동 주체에만 두므로 선점 목록으로 훑는다 (빙의가 바뀌어 예전 플레이어가 가속한 채 남은 경우도 되돌린다). 붓이 켜진 이동 주체는 붓 배율을 남긴다. O(캐릭터 수)
        /// </summary>
        private void ClearSpeedBoost()
        {
            EndSpeedBoost();
            foreach (CreatureMovement mover in _map._occupants.Values)
            {
                if (mover != null && mover != _brushMover && mover.SpeedWeightBonus > 0f)
                    mover.SetSpeedWeightBonus(0f);
            }
        }

        /// <summary>
        /// 이동 주체의 속도를 가속 · 붓에 맞춘다 — 이동 속도 = 기본 속도 × 가속 배율 × 붓 배율 (가속 배율 = 기본 입력 배율 + 가속 가중치).
        /// 가속 · 붓 중이 아닌 쪽은 배율 1로 보며, 붓이 꺼져 있으면 가속 가중치를 그대로 둔다. 다음 한 칸부터 적용한다. O(1)
        /// </summary>
        /// <param name="mover">맞출 이동 주체이며 null이면 아무 일도 없다.</param>
        private void ApplyPlayerSpeed(CreatureMovement mover)
        {
            if (mover == null)
                return;
            const float baseWeight = Villager.DEFAULT_MOVE_SPEED_WEIGHT;
            // boost는 가속 가중치, brush는 붓 배율이다.
            float boost = mover == _boostMover ? _boostWeight : 0f;
            float brush = mover == _brushMover ? _brushMultiplier : 1f;
            mover.SetSpeedWeightBonus(brush == 1f ? boost : (baseWeight + boost) * brush - baseWeight);
        }

        /// <summary>유성 자리를 정해 예고하고 landAt에 떨어지게 한다 — 무작위 위치면 걸을 수 있는 칸 가운데 rule.Count곳, 아니면 지정 위치가 든 칸마다 (WarnPlacedMeteors).</summary>
        /// <param name="rule">예고할 때 쓰는 유성우 규칙이다 — 자리 · 개수 · 범위 · 기절 시간.</param>
        /// <param name="landAt">유성이 떨어지는 라운드 진행 시간(초)이다.</param>
        private void WarnMeteors(MeteorRule rule, float landAt)
        {
            ClearMeteorMarkers();
            _meteorWarned = true;
            _meteorLandAt = landAt;
            _volleyStunSeconds = rule.StunSeconds;
            if (_map.Area == null)
                return;
            UISound.Play(Sfx.MeteorWarn);
            if (!rule.RandomPositions)
            {
                WarnPlacedMeteors(rule);
                return;
            }

            _candidates.Clear();
            foreach (Vector2Int cell in _map.Area.Bounds.allPositionsWithin)
            {
                if (_map.IsTerrainCellWalkable(cell))
                    _candidates.Add(cell);
            }

            for (int i = 0; i < rule.Count && _candidates.Count > 0; i++)
            {
                int index = Random.Range(0, _candidates.Count);
                Vector2Int center = _candidates[index];
                _candidates[index] = _candidates[_candidates.Count - 1];
                _candidates.RemoveAt(_candidates.Count - 1);
                WarnMeteorAt(center, rule.ImpactRange);
            }
        }

        /// <summary>
        /// 지정 위치 (월드 좌표)가 든 칸마다 유성을 예고한다 — 이번 라운드에 걸을 수 없는 칸 (벽 · 영역 밖 · 없앤 칸)이면 그 자리는 건너뛰고 (편집기 경고), 같은 칸은 한 번만.
        /// O(지정 수² + 지정 수 × 범위 칸 수) — 지정 수는 몇 곳이라 고른 칸은 목록으로 본다
        /// </summary>
        /// <param name="rule">지정 위치 · 영향 범위를 가진 유성우 규칙이다.</param>
        private void WarnPlacedMeteors(MeteorRule rule)
        {
            _candidates.Clear(); // 이번 차례에 고른 칸
            IReadOnlyList<WorldPoint> positions = rule.Positions;
            for (int i = 0; positions != null && i < positions.Count; i++)
            {
                WorldPoint point = positions[i];
                if (point == null)
                    continue;
                Vector2Int center = _map.WorldToCell(new Vector3(point.X, point.Y, 0f));
                if (!_map.IsTerrainCellWalkable(center))
                {
                    LogPrinter.LogWarning($"[유성우] 지정 위치 ({point.X}, {point.Y})의 칸 {center}가 이번 라운드에 걸을 수 있는 칸이 아님 — 그 자리는 건너뜀");
                    continue;
                }
                if (_candidates.Contains(center))
                    continue;
                _candidates.Add(center);
                WarnMeteorAt(center, rule.ImpactRange);
            }
        }

        /// <summary>center에 떨어질 유성 하나를 예고한다 — 떨어지는 표시 (떨어지기 직전까지 숨김)와 영향 범위 안의 걸을 수 있는 칸 표시를 만든다 (겹친 칸은 한 번).</summary>
        /// <param name="center">유성이 떨어지는 칸이다.</param>
        /// <param name="range">유성 하나가 영향을 주는 범위다.</param>
        private void WarnMeteorAt(Vector2Int center, TileRange range)
        {
            SpriteRenderer drop = CreateMarker(center, MonsterPatternMark.Meteor, 8);
            if (drop != null)
            {
                drop.enabled = false;
                _meteorDrops.Add((drop, drop.transform.position));
            }
            for (int y = -range.Radius; y <= range.Radius; y++)
            for (int x = -range.Radius; x <= range.Radius; x++)
            {
                if (!range.Contains(x, y))
                    continue;
                Vector2Int cell = center + new Vector2Int(x, y);
                if (!_map.IsTerrainCellWalkable(cell) || !_impactCells.Add(cell))
                    continue;
                SpriteRenderer marker = CreateMarker(cell, MonsterPatternMark.MeteorTile, 4);
                if (marker != null)
                {
                    marker.color = new Color(1f, 0.68f, 0.14f, 0.86f);
                    _meteorMarkers.Add(marker);
                }
            }
        }

        private void UpdateMeteorDrops(float elapsed)
        {
            float secondsLeft = _meteorLandAt - elapsed;
            if (secondsLeft > MeteorFallSeconds)
                return;
            Vector3 offset = new Vector3(1.3f, 3.2f) * (_map.Grid.CellSize * secondsLeft / MeteorFallSeconds);
            foreach (var drop in _meteorDrops)
            {
                if (drop.Marker == null)
                    continue;
                drop.Marker.enabled = true;
                drop.Marker.transform.position = drop.Target + offset;
            }
        }

        /// <summary>예고한 칸에 유성을 떨어뜨린다 — 그 칸의 눈을 치우고 위의 플레이어 · 몬스터를 기절시킨다. 땅의 주인은 바꾸지 않는다.</summary>
        /// <param name="elapsed">라운드 진행 시간(초)이며 기절 시작 시각과 표시를 거둘 시각의 기준이다.</param>
        private void LandMeteors(float elapsed)
        {
            foreach (Vector2Int cell in _impactCells)
            {
                if (!_map.IsTerrainCellWalkable(cell))
                    continue;
                _map.RemovePatternSnow(cell);
            }

            bool stunnedAny = false; // 누가 맞아 기절했으면 쾅 대신 기절음(StunTracker)만 낸다
            if (_volleyStunSeconds > 0f)
            {
                CreatureMovement player = Managers.Object.PossessedTarget?.Movement;
                foreach (CreatureMovement mover in _map._occupants.Values)
                {
                    if (mover != null && mover.RB2D != null && mover.CanOccupyCell && (mover == player || mover.Monster != null) &&
                        _impactCells.Contains(_map.WorldToCell(mover.RB2D.position)))
                        _hitMovers.Add(mover);
                }
                foreach (CreatureMovement mover in _hitMovers)
                {
                    // creature는 기절시킬 조종 캐릭터 · 몬스터이며 이동과 같은 오브젝트에 있다.
                    if (mover.TryGetComponent(out CreatureBase creature))
                        _stuns.Stun(creature, _volleyStunSeconds, elapsed);
                }
                stunnedAny = _hitMovers.Count > 0;
                _hitMovers.Clear();
            }
            if (!stunnedAny && _impactCells.Count > 0)
                UISound.Play(Sfx.MeteorImpact);

            foreach (SpriteRenderer marker in _meteorMarkers)
            {
                if (marker != null)
                    marker.color = new Color(1f, 0.32f, 0.07f, 1f);
            }
            foreach (var drop in _meteorDrops)
                DestroyMarker(drop.Marker);
            _meteorDrops.Clear();
            _clearMeteorMarkersAt = elapsed + ImpactFlashSeconds;
        }

        private void ClearMeteorMarkers()
        {
            foreach (SpriteRenderer marker in _meteorMarkers)
                DestroyMarker(marker);
            _meteorMarkers.Clear();
            foreach (var drop in _meteorDrops)
                DestroyMarker(drop.Marker);
            _meteorDrops.Clear();
            _impactCells.Clear();
            _clearMeteorMarkersAt = 0f;
        }

        private SpriteRenderer CreateMarker(Vector2Int cell, MonsterPatternMark mark, int sortingOrder)
        {
            if (_map.PatternVisualRoot == null)
                return null;
            SpriteRenderer marker = MonsterPatternVisuals.Create(_map.PatternVisualRoot, mark, sortingOrder);
            marker.transform.position = _map.CellCenterToWorld(cell);
            marker.transform.localScale = Vector3.one * _map.Grid.CellSize;
            return marker;
        }

        /// <summary>
        /// 털실 프리팹 (그림: Yarn_All의 Yarn_Item)을 칸 가운데에 띄운다 (패턴 표시 루트 아래). SpriteRenderer는 프리팹 루트에 있어야 한다 — 거둘 때 DestroyMarker가 루트째 없앤다.
        /// 프리팹이나 루트의 SpriteRenderer를 못 찾으면 null이고 에러는 라운드마다 한 번만 남긴다 — 털실은 표시 없이 그대로 동작한다.
        /// </summary>
        /// <param name="cell">털실을 놓은 칸이다.</param>
        private SpriteRenderer CreateYarnMarker(Vector2Int cell)
        {
            if (_map.PatternVisualRoot == null)
                return null;
            GameObject instance = Managers.Resource.Instantiate(YarnItemPrefabKey, _map.PatternVisualRoot);
            if (instance != null && instance.TryGetComponent(out SpriteRenderer marker))
            {
                instance.transform.position = _map.CellCenterToWorld(cell);
                instance.transform.localScale = Vector3.one * _map.Grid.CellSize;
                return marker;
            }
            if (instance != null)
            {
                instance.SetActive(false);
                if (Application.isPlaying)
                    Object.Destroy(instance);
                else
                    Object.DestroyImmediate(instance);
            }
            if (!_yarnPrefabErrorLogged)
                LogPrinter.LogError($"[털실] 프리팹 '{YarnItemPrefabKey}' 또는 그 루트의 SpriteRenderer를 찾지 못함 — Addressable 주소 · PreLoad label · 프리팹 구조 확인. 털실은 표시 없이 동작한다");
            _yarnPrefabErrorLogged = true;
            return null;
        }

        private static void DestroyMarker(SpriteRenderer marker)
        {
            if (marker == null)
                return;
            marker.enabled = false;
            if (Application.isPlaying)
                Object.Destroy(marker.gameObject);
            else
                Object.DestroyImmediate(marker.gameObject);
        }
    }
}
