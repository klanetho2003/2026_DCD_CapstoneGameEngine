using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using static Define;

/// <summary>
/// Stage 시작 VS 화면 (Popup, 라운드 1 시작 때만). 3초 뒤 스스로 닫히고 콜백을 부른다.
///   Managers.UI.ShowPopupUI&lt;UI_Panel_StageStart&gt;().SetInfo(round, onFinished);
/// 제목 = "STAGE n" (Img_Round = text_STAGE, Img_RoundNum = Stage 번호. 오브젝트 이름은 예전 그대로)
/// </summary>
public class UI_Panel_StageStart : UI_Popup
{
    private enum Images
    {
        Img_RoundNum,
        Img_Planet,
    }

    [SerializeField] private float _showSeconds = 3f;
    [Tooltip("STAGE 옆 숫자: digits_s3_white_1 … 6 (Stage 1 … 6 = StageCatalog 순서)")]
    [SerializeField] private Sprite[] _stageNumSprites;
    [Tooltip("고양이 아래 큰 행성: planet_*_big (수성, 금성, 지구, 화성, 목성, 토성 = StageCatalog 순서)")]
    [SerializeField] private Sprite[] _planetSprites;

    private Action _onFinished;

    public override bool Init()
    {
        if (base.Init() == false)
            return false;

        BindImages(typeof(Images));
        return true;
    }

    public void SetInfo(ERound round, Action onFinished)
    {
        Init();
        _onFinished = onFinished;
        UISound.Play(Sfx.StageIntro);

        // STAGE 번호와 고양이 아래 행성 = 지금 Stage (목록 순서, 0 = Stage 1)
        int stage = StagePlanet.Current();
        StagePlanet.Apply(GetImage(Images.Img_RoundNum), _stageNumSprites, stage, "시작 화면 Stage 번호");
        StagePlanet.Apply(GetImage(Images.Img_Planet), _planetSprites, stage, "시작 화면 행성");

        // 깃발 옆 숫자 = 이번 라운드 목표 타일 수 (매 라운드 같다. 누적 합계는 마지막 CLEAR 화면에만)
        GameObject target = UIPanelInput.FindDeep(gameObject, "Txt_Target");
        if (target != null && target.TryGetComponent(out PixelDigits tiles))
            tiles.Text = TileGoal.PerRound.ToString();

        // 제한 시간 = 인게임 라운드 시간 (라운드가 막 시작된 시점이라 남은 시간 = 전체 시간)
        GameObject timeLimit = UIPanelInput.FindDeep(gameObject, "Txt_TimeLimit");
        if (timeLimit != null && timeLimit.TryGetComponent(out PixelDigits digits))
        {
            float seconds = Managers.Stage != null ? Managers.Stage.RoundRemainingSeconds : 0f;
            if (seconds <= 0f)
                seconds = ROUND_DURATION_SECONDS;
            digits.Text = Mathf.CeilToInt(seconds) + "s";
        }

        StopAllCoroutines();
        StartCoroutine(CoClose());
    }

    private IEnumerator CoClose()
    {
        yield return new WaitForSecondsRealtime(_showSeconds);

        Action callback = _onFinished;
        _onFinished = null;
        Managers.UI.ClosePopupUI(this);
        callback?.Invoke();
    }
}
