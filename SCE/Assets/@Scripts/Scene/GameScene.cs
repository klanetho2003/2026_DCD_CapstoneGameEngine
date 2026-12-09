using static Define;

/// <summary>
/// 게임 Scene. Stage 흐름 · 맵 알림의 UI 배선만 소유한다 — 진행은 StageManager, 화면 전환은 StageFlowPresenter, 맵 알림 글자는 MapFeedbackPresenter.
/// 들어올 때: Presenter 구독 → OpenSelect. 떠날 때(Clear): Presenter 해제 → StageManager 정리.
/// </summary>
public class GameScene : BaseScene
{
    private readonly StageFlowPresenter _presenter = new StageFlowPresenter();
    private readonly MapFeedbackPresenter _mapFeedback = new MapFeedbackPresenter();

    public override bool Init()
    {
        if (base.Init() == false)
            return false;

        SceneType = EScene.GameScene;
        return true;
    }

    private void Start()
    {
        // 데이터 로드 없이 GameScene에서 바로 Play한 경우
        if (Managers.Data.IsDataLoaded == false)
        {
            Managers.Scene.LoadScene(EScene.TitleScene);
            return;
        }

        _presenter.SetInfo();        // 순서: 구독이 먼저
        _mapFeedback.SetInfo();
        Managers.Stage.OpenSelect(); // 그 다음 첫 상태 진입

#if UNITY_EDITOR
        gameObject.AddComponent<StageDebugTool>(); // 에디터 전용 검증 도구 — 씬에 저장되지 않는다
#endif
    }

    /// <summary>
    /// SceneManagerEx.Clear가 Pool·UI 정리보다 먼저 호출한다.
    /// 이 순서라야 StageManager가 살아 있는 풀로 디스폰한다.
    /// </summary>
    public override void Clear()
    {
        _presenter.Clear();     // 구독 해제가 먼저 — 정리 중에 UI 콜백이 오지 않도록
        _mapFeedback.Clear();
        Managers.Stage.Clear(); // 진행 중인 Stage 정리 + Phase None — 다음 진입 때 OpenSelect가 통한다
    }

    private void OnDestroy()
    {
        _presenter.Clear(); // 안전망 — 두 번 불려도 안전
        _mapFeedback.Clear();
    }
}