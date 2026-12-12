using System;
using UnityEngine;
using static Define;

/// <summary>
/// 스테이지 결과 (Popup): 목표 달성 = CLEAR! + 깃발, 미달 = FAILED (깃발 없음). 아무 키나 클릭 → 닫히고 콜백.
///   Managers.UI.ShowPopupUI&lt;UI_Panel_Clear&gt;().SetInfo(tiles, target, cleared, onConfirmed);
///   Stage 목표 달성이면 Img_Clear, 미달이면 Img_Fail 을 켠다 (미달은 클리어가 아니라 다음 Stage 가 열리지 않는다).
/// </summary>
public class UI_Panel_Clear : UI_Popup
{
    private Action _onConfirmed;
    private int _openedFrame;

    private const float INPUT_DELAY = 0.8f;
    private float _acceptInputAt;

    private PixelDigits _result;
    private PixelDigits _resultTotal;
    private GameObject _clearImage; // Img_Clear — Stage 목표 달성
    private GameObject _failImage;  // Img_Fail — Stage 목표 미달 (FAILED 글자)
    private GameObject _flag;       // Img_Flag — 클리어했을 때만 행성에 꽂힌다

    [Tooltip("깃발 아래 큰 행성: planet_*_big (수성, 금성, 지구, 화성, 목성, 토성 = StageCatalog 순서)")]
    [SerializeField] private Sprite[] _planetSprites;
    private UnityEngine.UI.Image _planet;

    public override bool Init()
    {
        if (base.Init() == false)
            return false;

        GameObject planet = UIPanelInput.FindDeep(gameObject, "Img_Planet");
        if (planet != null) _planet = planet.GetComponent<UnityEngine.UI.Image>();

        _clearImage = UIPanelInput.FindDeep(gameObject, "Img_Clear");
        _failImage = UIPanelInput.FindDeep(gameObject, "Img_Fail");
        if (_clearImage == null) LogPrinter.LogWarning("[UI_Panel_Clear] Img_Clear 없음");
        if (_failImage == null) LogPrinter.LogWarning("[UI_Panel_Clear] Img_Fail 없음");
        _flag = UIPanelInput.FindDeep(gameObject, "Img_Flag");

        // 프리팹 이름: Row_Result / Txt_Got (얻은 타일 수), Txt_Goal ("/목표")
        GameObject go;
        go = UIPanelInput.FindDeep(gameObject, "Txt_Got");  if (go != null) _result = go.GetComponent<PixelDigits>();
        go = UIPanelInput.FindDeep(gameObject, "Txt_Goal"); if (go != null) _resultTotal = go.GetComponent<PixelDigits>();
        if (_result == null) LogPrinter.LogWarning("[UI_Panel_Clear] Txt_Got(PixelDigits) 없음");
        return true;
    }

    /// <param name="tiles">3라운드 동안 얻은 타일 수 합계 (StageManager.TotalPlayerTiles)</param>
    /// <param name="target">Stage 목표 (StageManager.GoalTiles). 0 이하면 "/목표" 를 숨긴다 (목표가 없는 Stage)</param>
    /// <param name="cleared">Stage 목표를 달성했는지 — 참이면 Img_Clear, 거짓이면 Img_Fail 을 켠다</param>
    public void SetInfo(int tiles, int target, bool cleared, Action onConfirmed)
    {
        Init();
        _onConfirmed = onConfirmed;
        _openedFrame = Time.frameCount;
        _acceptInputAt = Time.unscaledTime + INPUT_DELAY;

        if (_clearImage != null) _clearImage.SetActive(cleared);
        if (_failImage != null) _failImage.SetActive(!cleared);

        if (_flag != null) _flag.SetActive(cleared); // 실패하면 깃발 없음

        UISound.Play(cleared ? Sfx.ClearJingle : Sfx.Died);

        // 아래 행성 = 방금 플레이한 Stage 의 행성 (클리어면 깃발이 꽂힌다)
        StagePlanet.Apply(_planet, _planetSprites, StagePlanet.Current(), "CLEAR 행성");

        if (_result != null) _result.Text = tiles.ToString();
        if (_resultTotal != null)
        {
            // 목표가 없으면(0 이하) "/목표" 부분은 숨김
            _resultTotal.gameObject.SetActive(target > 0);
            if (target > 0) _resultTotal.Text = "/" + target;
        }
    }

    private void Update()
    {
        if (_onConfirmed == null || Time.frameCount == _openedFrame)
            return;
        // 라운드가 끝나는 순간 이동 키를 누르고 있었으면 CLEAR 가 바로 넘어가 버리므로 잠깐 입력을 받지 않는다
        if (Time.unscaledTime < _acceptInputAt)
            return;

        if (UIPanelInput.AnyKeyPressed())
        {
            Action callback = _onConfirmed;
            _onConfirmed = null;
            if (Managers.UI.ClosePopupUI(this))
                callback.Invoke();
        }
    }

    /// <summary>버튼 없이 닫아야 할 때. 콜백을 부르지 않는다.</summary>
    public void Dismiss()
    {
        _onConfirmed = null;
        if (gameObject.activeSelf)
            Managers.UI.ClosePopupUI(this);
    }
}
