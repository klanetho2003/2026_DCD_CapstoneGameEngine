using System;
using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// 라운드 결과 (Popup, 닫으면 꺼 두고 재사용된다). 라운드가 끝나면 TIME UP → 결과 연출 → 아무 키를 누르면 닫히고 콜백.
///   Managers.UI.ShowPopupUI&lt;UI_Panel_RoundResult&gt;().SetInfo(roundIndex, roundTiles, totalBefore, goal, onFinished);
///
/// 화면 (판·띠 없이 화면 전체만 어둡게):
///   1층  ROUND n + 이번 라운드 점령 칸 수 (노랑, 0 부터 세어 올라감)
///   2층  누적 막대 (지난 누적 = 진한 노랑, 이번 라운드 = 밝은 노랑, 막대 끝 = 목표) + 아래 양 끝 "누적" / "⚑ 115/240"
///   3층  남은 목표 N칸 (넘으면 "목표 달성!")
/// 표시만 한다. 점수 계산·클리어 판정은 StageManager 가 한다.
/// </summary>
public class UI_Panel_RoundResult : UI_Popup
{
    [SerializeField] private float _timeUpSeconds = 0.8f;
    [Tooltip("결과를 보여 준 뒤 저절로 넘어가기까지 (초). 0 이하 = 아무 키를 누를 때까지 기다림 (화면에 PRESS ANY KEY)")]
    [SerializeField] private float _holdSeconds = 0f;
    [Tooltip("text_round_num_1, 2, 3 순서 (ERound A, B, C)")]
    [SerializeField] private Sprite[] _roundNumSprites;

    // 결과 연출 시각 (결과가 나타난 뒤 초)
    private const float FADE_IN = 0.15f;
    private const float GOT_START = 0.25f, GOT_TIME = 0.35f;   // 이번 라운드 숫자 세어 올리기
    private const float BAR_START = 0.6f, BAR_TIME = 0.35f;    // 막대 늘리기 + 누적·남은 목표 갱신
    private const float ANIM_END = BAR_START + BAR_TIME;
    private const float FLAG_GAP = 4f;                         // 깃발 ↔ 누적 숫자

    private Image _timeUp;
    private RectTransform _gotRow;
    private float _gotRowCenter;
    private CanvasGroup _result;
    private Image _roundNum;
    private PixelDigits _got;
    private RectTransform _barPrev, _barNew;
    private float _barInner;
    private TMP_Text _total, _goal, _left;
    private RectTransform _flag;
    private float _rowRight;

    private int _roundTiles, _totalBefore, _goalTiles;
    private Action _onFinished;
    private bool _initDone;

    public override bool Init()
    {
        if (base.Init() == false)
            return false;

        GameObject go = UIPanelInput.FindDeep(gameObject, "Img_TimeUp"); if (go != null) _timeUp = go.GetComponent<Image>();
        go = UIPanelInput.FindDeep(gameObject, "Row_Got");
        if (go != null) { _gotRow = (RectTransform)go.transform; _gotRowCenter = _gotRow.anchoredPosition.x; }
        go = UIPanelInput.FindDeep(gameObject, "Group_Result");
        if (go != null) _result = go.GetComponent<CanvasGroup>();
        go = UIPanelInput.FindDeep(gameObject, "Img_RoundNum"); if (go != null) _roundNum = go.GetComponent<Image>();
        go = UIPanelInput.FindDeep(gameObject, "Txt_Got"); if (go != null) _got = go.GetComponent<PixelDigits>();
        go = UIPanelInput.FindDeep(gameObject, "Img_BarPrev"); if (go != null) _barPrev = (RectTransform)go.transform;
        go = UIPanelInput.FindDeep(gameObject, "Img_BarNew"); if (go != null) _barNew = (RectTransform)go.transform;
        go = UIPanelInput.FindDeep(gameObject, "Img_BarFrame"); if (go != null) _barInner = ((RectTransform)go.transform).sizeDelta.x - 2f;
        go = UIPanelInput.FindDeep(gameObject, "Txt_Total"); if (go != null) _total = go.GetComponent<TMP_Text>();
        go = UIPanelInput.FindDeep(gameObject, "Txt_Goal"); if (go != null) _goal = go.GetComponent<TMP_Text>();
        go = UIPanelInput.FindDeep(gameObject, "Txt_Left"); if (go != null) _left = go.GetComponent<TMP_Text>();
        go = UIPanelInput.FindDeep(gameObject, "Img_Flag"); if (go != null) _flag = (RectTransform)go.transform;
        if (_goal != null) _rowRight = _goal.rectTransform.anchoredPosition.x; // 오른쪽 끝 (막대 오른쪽 끝)

        if (_result == null || _got == null || _total == null)
            LogPrinter.LogWarning("[UI_Panel_RoundResult] Group_Result / Txt_Got / Txt_Total 없음 — 프리팹 이름 확인");
        _initDone = true;
        return true;
    }

    /// <param name="roundIndex">끝난 라운드 (0 = 라운드 1)</param>
    /// <param name="roundTiles">이번 라운드 점령 칸 수 (StageManager.LastRoundScore.PlayerTiles)</param>
    /// <param name="totalBefore">이번 라운드 전까지의 누적</param>
    /// <param name="goal">목표 합계. 막대 끝이 이 값이다</param>
    public void SetInfo(int roundIndex, int roundTiles, int totalBefore, int goal, Action onFinished)
    {
        if (_initDone == false) Init();
        _roundTiles = Mathf.Max(0, roundTiles);
        _totalBefore = Mathf.Max(0, totalBefore);
        _goalTiles = Mathf.Max(1, goal);
        _onFinished = onFinished;

        if (_roundNum != null && _roundNumSprites != null && roundIndex >= 0 && roundIndex < _roundNumSprites.Length && _roundNumSprites[roundIndex] != null)
        {
            _roundNum.sprite = _roundNumSprites[roundIndex];
            _roundNum.SetNativeSize();
        }
        if (_goal != null) _goal.text = "/" + _goalTiles;
        LayoutTotalRow(); // 팝업은 재사용되므로 지난 값으로 맞춰진 자리를 다시 맞춘다
        PinGotRow();

        StopAllCoroutines();
        StartCoroutine(CoPlay());
    }

    private IEnumerator CoPlay()
    {
        // 1) TIME UP — 이 동안은 입력을 받지 않는다 (라운드가 끝나는 순간 누른 키로 넘어가 버리지 않게)
        if (_result != null) _result.alpha = 0f;
        ShowState(0f);
        if (_result != null) _result.alpha = 0f;
        SetTimeUpAlpha(1f);
        yield return new WaitForSecondsRealtime(_timeUpSeconds);

        // 2) 결과 연출 — 키를 누르면 끝 상태로 바로
        float t = 0f;
        while (t < ANIM_END)
        {
            ShowState(t);
            yield return null;
            if (UIPanelInput.AnyKeyPressed())
                break;
            t += Time.unscaledDeltaTime;
        }
        ShowState(ANIM_END);
        yield return null; // 끝내려고 누른 키가 아래에서 한 번 더 읽히지 않게

        // 3) 기다리기 — 아무 키를 누르면 닫는다 (_holdSeconds 가 0 보다 크면 그 시간이 지나도 닫는다)
        float wait = 0f;
        while ((_holdSeconds <= 0f || wait < _holdSeconds) && UIPanelInput.AnyKeyPressed() == false)
        {
            yield return null;
            wait += Time.unscaledDeltaTime;
        }

        Action callback = _onFinished;
        _onFinished = null;
        if (Managers.UI.ClosePopupUI(this))
            callback?.Invoke();
    }

    /// <summary>결과가 나타난 뒤 t 초의 모습</summary>
    private void ShowState(float t)
    {
        float fade = Ease(t / FADE_IN);
        if (_result != null) _result.alpha = fade;
        SetTimeUpAlpha(1f - fade); // 결과가 나타나는 동안 TIME UP 은 사라진다

        int got = Mathf.RoundToInt(_roundTiles * Ease((t - GOT_START) / GOT_TIME));
        if (_got != null) _got.Text = got.ToString();

        float g = Ease((t - BAR_START) / BAR_TIME);
        int total = _totalBefore + Mathf.RoundToInt(_roundTiles * g);
        SetBar(_totalBefore, total);
        if (_total != null && _total.text != total.ToString())
        {
            _total.text = total.ToString();
            LayoutTotalRow();
        }

        int left = _goalTiles - total;
        if (_left != null) _left.text = left > 0 ? "남은 목표 " + left + "칸" : "목표 달성!";
    }

    private void SetTimeUpAlpha(float a)
    {
        if (_timeUp == null)
            return;
        Color c = _timeUp.color;
        c.a = a;
        _timeUp.color = c;
        _timeUp.enabled = a > 0f;
    }

    /// <summary>점령 숫자가 0 → N 으로 자라는 동안 줄이 흔들리지 않게, 마지막 값 기준 가운데 자리에 왼쪽 끝을 고정한다</summary>
    private void PinGotRow()
    {
        if (_gotRow == null || _got == null)
            return;
        _got.Text = _roundTiles.ToString();
        _gotRow.pivot = new Vector2(0.5f, _gotRow.pivot.y);
        _gotRow.anchoredPosition = new Vector2(_gotRowCenter, _gotRow.anchoredPosition.y);
        LayoutRebuilder.ForceRebuildLayoutImmediate(_gotRow);
        float width = _gotRow.rect.width;
        _gotRow.pivot = new Vector2(0f, _gotRow.pivot.y);
        _gotRow.anchoredPosition = new Vector2(Mathf.Round(_gotRowCenter - width / 2f), _gotRow.anchoredPosition.y);
    }

    private void SetBar(int before, int total)
    {
        int pa = Mathf.RoundToInt(_barInner * Mathf.Min(before, _goalTiles) / _goalTiles);
        int pb = Mathf.RoundToInt(_barInner * Mathf.Min(total, _goalTiles) / _goalTiles);
        if (_barPrev != null)
        {
            _barPrev.gameObject.SetActive(pa > 0);
            _barPrev.sizeDelta = new Vector2(pa, _barPrev.sizeDelta.y);
        }
        if (_barNew != null)
        {
            _barNew.gameObject.SetActive(pb > pa);
            _barNew.anchoredPosition = new Vector2(1 + pa, _barNew.anchoredPosition.y);
            _barNew.sizeDelta = new Vector2(pb - pa, _barNew.sizeDelta.y);
        }
    }

    /// <summary>"⚑ 115/240" 을 막대 오른쪽 끝에 맞춰 오른쪽부터 채운다 (숫자 길이가 바뀌어도 오른쪽 끝 고정)</summary>
    private void LayoutTotalRow()
    {
        if (_goal == null || _total == null)
            return;
        float goalWidth = Mathf.Ceil(_goal.preferredWidth);
        float totalWidth = Mathf.Ceil(_total.preferredWidth);
        RectTransform goal = _goal.rectTransform, total = _total.rectTransform;
        goal.sizeDelta = new Vector2(goalWidth, goal.sizeDelta.y);
        goal.anchoredPosition = new Vector2(_rowRight, goal.anchoredPosition.y);
        total.sizeDelta = new Vector2(totalWidth, total.sizeDelta.y);
        total.anchoredPosition = new Vector2(_rowRight - goalWidth, total.anchoredPosition.y);
        if (_flag != null)
            _flag.anchoredPosition = new Vector2(_rowRight - goalWidth - totalWidth - FLAG_GAP, _flag.anchoredPosition.y);
    }

    private static float Ease(float x)
    {
        x = Mathf.Clamp01(x);
        return 1f - (1f - x) * (1f - x) * (1f - x);
    }

    /// <summary>버튼 없이 닫아야 할 때 (상태가 갑자기 바뀐 경우). 콜백을 부르지 않는다.</summary>
    public void Dismiss()
    {
        _onFinished = null;
        StopAllCoroutines();
        if (gameObject.activeSelf)
            Managers.UI.ClosePopupUI(this);
    }
}
