using TMPro;
using UnityEngine;

/// <summary>
/// 월드의 한 자리에 머무는 글자 하나다 (예: 박스 목표 돌진을 예고하는 몬스터 머리 위의 예상 실점 "-12").
/// 띄운 동안 내용 · 자리를 바꿀 수 있고, 숨기면 풀로 돌아간다.
/// 그림자 글자(Txt_LabelShadow)는 PixelTextShadow가 본문 글자(Txt_Label)의 내용을 따라가게 한다.
/// </summary>
public class UI_WorldLabel : UI_Base
{
    private enum Texts
    {
        Txt_Label,
        Txt_LabelShadow,
    }

    /// <summary>그림자 글자가 본문 글자에서 떨어진 거리(캔버스 단위)다.</summary>
    private static readonly Vector2 SHADOW_OFFSET = new Vector2(3f, -3f);

    /// <summary>내용을 바꿀 본문 글자다.</summary>
    private TMP_Text _text;

    public override bool Init()
    {
        if (base.Init() == false)
            return false;

        BindTexts(typeof(Texts));
        _text = GetText(Texts.Txt_Label);
        TMP_Text shadowText = GetText(Texts.Txt_LabelShadow);
        if (shadowText != null && shadowText.TryGetComponent(out PixelTextShadow shadow))
            shadow.Init(_text, SHADOW_OFFSET);
        return true;
    }

    /// <summary>message를 worldPosition에 띄운다 — 이미 띄웠으면 내용과 자리만 바꾼다.</summary>
    /// <param name="message">띄울 글자다.</param>
    /// <param name="worldPosition">글자 가운데의 월드 위치다.</param>
    public void Show(string message, Vector3 worldPosition)
    {
        Init();
        _text.text = message;
        transform.position = worldPosition;
    }

    /// <summary>글자를 숨기고 풀로 돌아간다.</summary>
    public void Hide()
    {
        Managers.Resource.Destroy(gameObject);
    }
}
