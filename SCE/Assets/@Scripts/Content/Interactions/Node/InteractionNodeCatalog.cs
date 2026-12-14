/// <summary>
/// 노드 등록 목록. 새 조건/효과/주기 부품을 만들면 여기에 한 줄 추가한다.
/// 키는 각 클래스의 [InteractionNode] 어트리뷰트에서 읽으므로 여기서 문자열을 쓰지 않는다.
/// </summary>
public static class InteractionNodeCatalog
{
    /// <summary>상호작용 편집기와 JSON 로더에서 선택할 수 있는 조건 · 효과 · 주기 부품을 등록한다.</summary>
    public static void RegisterAll()
    {
        // Conditions
        InteractionNodeRegistry.RegisterCondition<DistanceCondition>();
        InteractionNodeRegistry.RegisterCondition<InZoneCondition>();
        InteractionNodeRegistry.RegisterCondition<StatThresholdCondition>();
        InteractionNodeRegistry.RegisterCondition<NotCondition>();
        InteractionNodeRegistry.RegisterCondition<StateValueCondition>();
        InteractionNodeRegistry.RegisterCondition<DayCondition>();
        InteractionNodeRegistry.RegisterCondition<DayPeriodCondition>();
        InteractionNodeRegistry.RegisterCondition<StagePlayingCondition>();
        InteractionNodeRegistry.RegisterCondition<StageRoundCondition>();
        InteractionNodeRegistry.RegisterCondition<CanPushBoxCondition>();
        InteractionNodeRegistry.RegisterCondition<OnCrumbleTileCondition>();
        InteractionNodeRegistry.RegisterCondition<CrumbleTileStepsCondition>();
        InteractionNodeRegistry.RegisterCondition<InstigatorTypeCondition>();
        InteractionNodeRegistry.RegisterCondition<ButtonStateCondition>();
        InteractionNodeRegistry.RegisterCondition<LureStateCondition>();

        // Effects
        InteractionNodeRegistry.RegisterEffect<ShowMarkerEffect>();
        InteractionNodeRegistry.RegisterEffect<KillVillagerEffect>();
        InteractionNodeRegistry.RegisterEffect<PossessEffect>();
        InteractionNodeRegistry.RegisterEffect<PrintLogEffect>();
        InteractionNodeRegistry.RegisterEffect<SpawnUIEffect>();
        InteractionNodeRegistry.RegisterEffect<PlayAnimationEffect>();
        InteractionNodeRegistry.RegisterEffect<RaiseSignalEffect>();
        InteractionNodeRegistry.RegisterEffect<SwapCreatureDataEffect>();
        InteractionNodeRegistry.RegisterEffect<PushBoxEffect>();
        InteractionNodeRegistry.RegisterEffect<StepCrumbleTileEffect>();
        InteractionNodeRegistry.RegisterEffect<BreakCrumbleTileEffect>();
        InteractionNodeRegistry.RegisterEffect<PressButtonEffect>();
        InteractionNodeRegistry.RegisterEffect<ActivateLureEffect>();
        InteractionNodeRegistry.RegisterEffect<DeactivateLureEffect>();
        InteractionNodeRegistry.RegisterEffect<CameraOrthographicSizeEffect>();
        InteractionNodeRegistry.RegisterEffect<RoundYarnEffect>();
        InteractionNodeRegistry.RegisterEffect<RoundMeteorShowerEffect>();
        InteractionNodeRegistry.RegisterEffect<RoundSpeedUpEffect>();
        InteractionNodeRegistry.RegisterEffect<RoundBallEffect>();
        InteractionNodeRegistry.RegisterEffect<RoundBrushEffect>();
        InteractionNodeRegistry.RegisterEffect<RoundCaptureAllEffect>();

        // Periods — 라운드 기믹 효과(털실 · 유성우 · 가속)의 period 칸에 끼우는 부품
        InteractionNodeRegistry.RegisterPeriod<SecondsPeriod>();
        InteractionNodeRegistry.RegisterPeriod<PlayerStepsPeriod>();
    }
}
