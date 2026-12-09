using DG.Tweening;
using DG.Tweening.Core;
using TMPro;
using UnityEngine;

/// <summary>
/// 월드에 잠깐 떠올랐다 사라지는 글자 하나다 (예: 플레이어와 몬스터가 닿은 칸의 "충돌").
/// 나타나며 또렷해지고(fade in) 일정한 속도로 위로 오르다가(linear) 흐려지며(fade out) 사라진 뒤 풀로 돌아간다.
/// 그림자 글자(Txt_FloatingShadow)는 PixelTextShadow가 본문 글자(Txt_Floating)의 내용 · 투명도를 따라가게 한다.
/// </summary>
public class UI_FloatingText : UI_Base
{
    private enum Texts
    {
        Txt_Floating,
        Txt_FloatingShadow,
    }

    /// <summary>떠올라 사라지기까지의 시간(초)이다.</summary>
    private const float DURATION_SECONDS = 0.8f;
    /// <summary>처음 또렷해지는 시간(초)이다.</summary>
    private const float FADE_IN_SECONDS = 0.15f;
    /// <summary>끝에서 흐려지는 시간(초)이다.</summary>
    private const float FADE_OUT_SECONDS = 0.3f;
    /// <summary>DURATION_SECONDS 동안 오르는 높이(월드 단위 — 칸 한 변이 1)다.</summary>
    private const float RISE_DISTANCE = 0.5f;
    /// <summary>그림자 글자가 본문 글자에서 떨어진 거리(캔버스 단위)다.</summary>
    private static readonly Vector2 SHADOW_OFFSET = new Vector2(3f, -3f);

    /// <summary>내용과 투명도를 바꿀 본문 글자다.</summary>
    private TMP_Text _text;
    /// <summary>떠오르기 시작한 월드 위치다.</summary>
    private Vector3 _origin;
    /// <summary>진행 중인 떠오르기 트윈이며 없으면 null이다.</summary>
    private Tween _tween;
    /// <summary>트윈마다 새 델리게이트를 만들지 않도록 한 번 만든 진행 적용 · 끝 처리다.</summary>
    private DOSetter<float> _apply;
    private TweenCallback _release;

    public override bool Init()
    {
        if (base.Init() == false)
            return false;

        BindTexts(typeof(Texts));
        _text = GetText(Texts.Txt_Floating);
        TMP_Text shadowText = GetText(Texts.Txt_FloatingShadow);
        if (shadowText != null && shadowText.TryGetComponent(out PixelTextShadow shadow))
            shadow.Init(_text, SHADOW_OFFSET);
        _apply = Apply;
        _release = Release;
        return true;
    }

    /// <summary>message를 worldPosition에 띄우고 떠오르기를 시작한다 — 다 끝나면 스스로 풀로 돌아간다. 일시정지 중에도 끝까지 간다.</summary>
    /// <param name="message">띄울 글자다.</param>
    /// <param name="worldPosition">떠오르기 시작할 월드 위치다.</param>
    public void Play(string message, Vector3 worldPosition)
    {
        Init();
        _tween?.Kill();
        _text.text = message;
        _origin = worldPosition;
        Apply(0f);
        _tween = DOTween.To(() => 0f, _apply, 1f, DURATION_SECONDS)
            .SetEase(Ease.Linear)
            .SetUpdate(true)
            .SetLink(gameObject)
            .OnComplete(_release);
    }

    /// <summary>진행도(0~1)에 맞춰 높이와 투명도를 정한다 — 높이는 일정하게 오르고, 투명도는 처음 FADE_IN_SECONDS 동안 0→1, 끝 FADE_OUT_SECONDS 동안 1→0이다.</summary>
    /// <param name="progress">떠오르기 진행도(0~1)다.</param>
    private void Apply(float progress)
    {
        // seconds는 떠오르기 시작부터 지난 시간(초)이다.
        float seconds = progress * DURATION_SECONDS;
        transform.position = _origin + Vector3.up * (RISE_DISTANCE * progress);
        _text.alpha = Mathf.Clamp01(Mathf.Min(seconds / FADE_IN_SECONDS, (DURATION_SECONDS - seconds) / FADE_OUT_SECONDS));
    }

    /// <summary>떠오르기를 마치면 풀로 돌아간다.</summary>
    private void Release()
    {
        _tween = null;
        Managers.Resource.Destroy(gameObject);
    }

    /// <summary>풀로 돌아가거나 씬과 함께 꺼질 때 남은 트윈을 지운다.</summary>
    private void OnDisable()
    {
        _tween?.Kill();
        _tween = null;
    }
}
