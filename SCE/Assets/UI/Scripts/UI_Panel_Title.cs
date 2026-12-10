using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Define;

public class UI_Panel_Title : UI_Scene
{
    #region Bind UI
    private enum Buttons
    {
        Btn_Play,
        Btn_Settings,
        Btn_Quit,
    }
    #endregion

    private bool _isCompeleteLoad = false;

    private string _titleText { get { return _isCompeleteLoad ? "Title Scene" : "Title Scene (Unloaded)"; } }

    // 마우스를 올린 메뉴만 흰 글씨 + 화살표
    private UIMenuSelection _menu;

    // Title → 게임 전환 페이드 시간 (CoroutineFade 기본값 1.5초보다 짧게)
    private const float StartFadeDuration = 0.8f;
    private bool _isStarting = false;

    // 게임을 켰을 때 한 번만 타이틀 앞에 오프닝 (Resources/Opening/Panel_Opening).
    // 끝나거나 아무 키로 건너뛰면 타이틀 음악·대사·메뉴가 시작된다. 데이터 로드는 오프닝 동안 같이 진행
    private const string OpeningPrefabPath = "Opening/Panel_Opening";
    private static bool s_openingPlayed;
    private GameObject _opening;
    private int _openingEndFrame = -1;
    private bool _pendingDialogue;
    private bool IsOpeningPlaying => _opening != null;

    // 오프닝 끝 → 타이틀 이어 붙이기: 흰 화면 6장이 끝나면 오프닝 그림을 감추고(하늘은 타이틀 배경과 같은 그림),
    // 진짜 로고(Img_Logo)를 오프닝과 같은 박자·움직임으로 떨어뜨린다. 메뉴·음악은 오프닝이 끝날 때 나온다
    // 값은 오프닝 그림 u118~u122 의 로고 높이를 잰 것 (도착 자리 기준, 아래가 +, px). 1/12초에 한 칸
    private static readonly int[] LogoDropY = { -54, 2, -2, 1, 0 };
    private const int LogoDropDelayFrames = 0; // 넘겨받는 장(흰 화면 다음 장)에 로고가 바로 -54 에서 나오고, 다음 장에 착지 + 흔들림
    private OpeningPlayer _openingPlayer;
    private RectTransform _logo;
    private Vector2 _logoHome;
    private GameObject _menuGroup;
    private Coroutine _logoDrop;

    public override bool Init()
    {
        if (base.Init() == false)
            return false;

        // UI Bind
        BindButtons(typeof(Buttons));

        GetButton(Buttons.Btn_Play).BindEvent((evt) => { OnClickStartButton(); }, UIEvent.Click);

        Button settings = GetButton(Buttons.Btn_Settings);
        if (settings != null)
            settings.BindEvent((evt) => { OnClickSettingsButton(); }, UIEvent.Click);

        Button quit = GetButton(Buttons.Btn_Quit);
        if (quit != null)
            quit.BindEvent((evt) => { UISound.Play(Sfx.UiSelect); Application.Quit(); }, UIEvent.Click);

        _menu = new UIMenuSelection(
            GetButton(Buttons.Btn_Play)?.gameObject,
            settings?.gameObject,
            quit?.gameObject);
        _menu.BindHover();

        if (!TryPlayOpening())
            UIMusic.Play(Bgm.Title); // 타이틀 배경음악 (오프닝이 있으면 끝난 뒤에)

        // Loading 시작
        StartLoadAssets();

        return true;
    }

    void StartLoadAssets()
    {
        // 게임에서 Back 으로 돌아온 경우: 이미 다 불러왔다.
        // LoadGameData 를 다시 부르면 IsDataLoaded 가 true 라 완료 콜백이 오지 않아 Play 가 막힌다
        if (Managers.Data.IsDataLoaded)
        {
            OnCompeleteLoad();
            return;
        }

        // 리소스 → 시트 데이터 → 진행 파일 순서는 Managers.LoadGameData가 맡는다
        Managers.LoadGameData(OnCompeleteLoad);
    }

    private void OnCompeleteLoad()
    {
        LogPrinter.Log("<color=Cyan> Load Compeleted </color>");

        _isCompeleteLoad = true;

        // 오프닝 위에 대사창이 뜨지 않게, 오프닝이 끝난 뒤로 미룬다
        if (IsOpeningPlaying)
            _pendingDialogue = true;
        else
            ShowTempDialogue();
    }

    private void ShowTempDialogue()
    {
        var ui = Managers.UI.ShowBaseUI<UI_Dialogue>();
        ui.StartTempTextSequence(new List<string> { "안녕하 나는 김성호야.", "반갑고", "잘 지내보자" });
    }

    private bool TryPlayOpening()
    {
        if (s_openingPlayed)
            return false;
        s_openingPlayed = true;

        var prefab = Resources.Load<GameObject>(OpeningPrefabPath);
        if (prefab == null)
            return false;

        _opening = Instantiate(prefab, transform, false);
        _opening.name = prefab.name;
        _opening.transform.SetAsLastSibling(); // 타이틀 위에 그린다

        // 오프닝 중 클릭이 아래 타이틀 버튼으로 가지 않게 막는다
        Transform bg = _opening.transform.Find("Img_Bg");
        if (bg != null && bg.TryGetComponent(out Image bgImage))
            bgImage.raycastTarget = true;

        if (!_opening.TryGetComponent(out OpeningPlayer player))
        {
            Destroy(_opening);
            _opening = null;
            return false;
        }
        player.onFinished.AddListener(OnOpeningFinished);

        // 로고·메뉴는 오프닝 동안 숨겨 두고, 로고 장면에서 넘겨받는다
        _openingPlayer = player;
        _logo = FindDeep(transform, "Img_Logo") as RectTransform;
        _menuGroup = FindDeep(transform, "MenuGroup")?.gameObject;
        if (_logo != null)
        {
            _logoHome = _logo.anchoredPosition;
            _logo.gameObject.SetActive(false);
            player.handoffToTitle = true;
            player.onHandoff.AddListener(OnOpeningHandoff);
        }
        if (_menuGroup != null)
            _menuGroup.SetActive(false);
        return true;
    }

    private void OnOpeningHandoff()
    {
        if (_openingPlayer == null || _logo == null)
            return;
        // 오프닝 시계에 맞춰 시작 (넘겨받는 순간이 프레임 경계보다 조금 늦어도 박자가 밀리지 않게)
        double handoffAt = Time.unscaledTimeAsDouble - (_openingPlayer.ElapsedSeconds - _openingPlayer.HandoffSeconds);
        _logoDrop = StartCoroutine(LogoDrop(handoffAt, _openingPlayer.Fps));
    }

    private IEnumerator LogoDrop(double handoffAt, int fps)
    {
        while (true)
        {
            int step = (int)((Time.unscaledTimeAsDouble - handoffAt) * fps) - LogoDropDelayFrames;
            if (step >= 0)
            {
                int i = Mathf.Min(step, LogoDropY.Length - 1);
                _logo.gameObject.SetActive(true);
                _logo.anchoredPosition = _logoHome + new Vector2(0, -LogoDropY[i]);
                if (step >= LogoDropY.Length - 1)
                    break;
            }
            yield return null;
        }
        _logoDrop = null;
    }

    private static Transform FindDeep(Transform parent, string name)
    {
        foreach (Transform child in parent)
        {
            if (child.name == name)
                return child;
            Transform found = FindDeep(child, name);
            if (found != null)
                return found;
        }
        return null;
    }

    private void OnOpeningFinished()
    {
        if (_opening == null)
            return;

        // 화면은 바로 치우고, 끝까지 재생된 경우 마지막 소리 꼬리가 잘리지 않게 오브젝트는 조금 뒤에 지운다
        foreach (Transform child in _opening.transform)
            child.gameObject.SetActive(false);
        Destroy(_opening, 2f);
        _opening = null;
        _openingPlayer = null;
        _openingEndFrame = Time.frameCount; // 건너뛰기 키(ESC 등)가 타이틀 메뉴에 또 먹히지 않게

        // 건너뛴 경우에도 로고는 제자리, 메뉴 보이기
        if (_logoDrop != null)
        {
            StopCoroutine(_logoDrop);
            _logoDrop = null;
        }
        if (_logo != null)
        {
            _logo.anchoredPosition = _logoHome;
            _logo.gameObject.SetActive(true);
        }
        if (_menuGroup != null)
            _menuGroup.SetActive(true);

        UIMusic.Play(Bgm.Title);
        if (_pendingDialogue)
        {
            _pendingDialogue = false;
            ShowTempDialogue();
        }
    }

    private void OnClickStartButton()
    {
        if (_isCompeleteLoad == false || _isStarting || IsOpeningPlaying)
            return;

        // 페이드 중에 다시 눌러도 처음부터 다시 시작하지 않게
        _isStarting = true;
        UISound.Play(Sfx.UiSelect);

        // LoadAsyncScene(…, true) 와 같은 순서: 어두워짐 → 씬 로드 → 밝아짐. 시간만 짧게
        CoroutineFade.FadeOut(() =>
        {
            Managers.Scene.LoadAsyncScene(EScene.GameScene, () => CoroutineFade.FadeIn(null, StartFadeDuration), false);
        }, StartFadeDuration);
    }

    // ESC = 설정창. 다른 Popup(설정창 포함)이 떠 있으면 그쪽이 ESC 를 쓴다
    private void Update()
    {
        if (_isCompeleteLoad == false || _isStarting)
            return;
        if (IsOpeningPlaying || Time.frameCount <= _openingEndFrame + 1)
            return;

        if (Managers.UI.GetPopupCount() == 0 && UIPanelInput.ConsumeEsc())
            OnClickSettingsButton();
    }

    // 설정창 프리팹은 PreLoad 로 불러오므로, 로드가 끝나기 전에는 열 수 없다
    private void OnClickSettingsButton()
    {
        if (_isCompeleteLoad == false || _isStarting || IsOpeningPlaying)
            return;

        UISound.Play(Sfx.UiSelect);
        Managers.UI.ShowPopupUI<UI_Panel_Settings>();
    }
}

/*public class UI_PanelTitle : UI_Base
{
    #region 예시
    enum GameObjects
    {
        Btn_Play,
    }

    enum Buttons
    {
        Btn_Play,
    }

    enum Texts
    {
        Txt_Label,
    }
    

    public override bool Init()
    {
        if (base.Init() == false)
            return false;

        // Prefab에 있는 객체 연결하기
        BindObjects(typeof(GameObjects));
        BindButtons(typeof(Buttons));
        BindTexts(typeof(Texts));


        // 가져온 객체에 있는 값 수정
        GameObject go = GetObject(GameObjects.Btn_Play);
        Button button = GetButton(Buttons.Btn_Play);
        TMP_Text t = GetText(Texts.Txt_Label);



        button.BindEvent(OnClickTestButton, UIEvent.Click);


        return true;
    }

    void OnClickTestButton(PointerEventData evt)
    {
        Managers.Scene.LoadAsyncScene(EScene.GameScene, () => CoroutineFade.FadeIn(), true);
    }
    #endregion
}*/
