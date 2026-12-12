using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Define;

/// <summary>
/// 아이템 도감 팝업 (Pixel/12_GimmickGuide 시안). Panel_PlanetSelect 안의 Panel_ItemBook 에 붙는다.
///   Open(열린 스테이지 수) / Close(). 닫히면 Closed 이벤트.
/// 목록: 열린 스테이지에 나오는 아이템이 처음 나온 순서대로 쌓인다 (_entries 순서 = 스테이지 순서).
/// NEW: 플레이어가 한 번도 고르지 않은 아이템. 클릭·↑↓·휠로 고르면 사라지고 PlayerPrefs 에 저장된다.
///      팝업을 열 때 자동으로 골라진 줄(첫 NEW)은 지우지 않는다.
/// 목록은 한 번에 5줄, 고른 줄을 따라 한 줄씩 밀린다. 위·아래에 더 있으면 ▲▼.
/// 오른쪽: 이름 · GIF(1배 프레임을 시간대로 재생, 재생 영역 가운데) · 설명(최대 2줄).
/// 프리팹은 Assets/UI/Editor/ItemBookBuilder.cs 가 만든다.
/// </summary>
public class UI_ItemBook : MonoBehaviour
{
    [Serializable]
    public class Entry
    {
        public string key;
        public string name;
        [Tooltip("처음 나오는 스테이지 (1 = 수성)")]
        public int stage = 1;
        public Sprite icon;
        [Tooltip("한 줄에 한 문장, 최대 2줄")]
        public string[] desc;
        [Tooltip("GIF 프레임 (1배). 없으면 재생 영역만 보인다")]
        public Sprite[] frames;
        [Tooltip("프레임마다 보여 주는 시간 (초)")]
        public float[] durations;
    }

    [SerializeField] private Entry[] _entries;
    [SerializeField] private Sprite[] _newFrames;      // badge_new_f0 (아래), f1 (1px 위)

    [Header("행성 선택의 도감 버튼 — 다 읽으면 이 어두운 그림으로 (안 본 것이 있으면 착륙 버튼 그림)")]
    [SerializeField] private Sprite _buttonReadNormal;  // button_itembook_normal (테두리 #464C68)
    [SerializeField] private Sprite _buttonReadHover;   // button_itembook_hover (테두리 #B4B8C4)

    [Header("화면 (빌더가 채움)")]
    [SerializeField] private Button[] _rowButtons;     // Btn_Item_0 … 4
    [SerializeField] private Image[] _rowSelected;
    [SerializeField] private Image[] _rowIcons;
    [SerializeField] private Image[] _rowNews;
    [SerializeField] private Image _scrollUp;
    [SerializeField] private Image _scrollDown;
    [SerializeField] private TMP_Text _name;
    [SerializeField] private Image _gif;
    [SerializeField] private TMP_Text[] _desc;          // Txt_Desc1, Txt_Desc2

    private const string SEEN_KEY = "ItemBook.Seen.";
    private const float NEW_FRAME_SEC = 0.4f;
    private const float UNSELECTED_ALPHA = 0.45f;
    private const float HOVER_CORNER_ALPHA = 0.5f; // 마우스를 올린 줄: 아이콘은 밝게, 모서리 표시는 반투명 (고른 줄과 구분)

    private readonly List<int> _list = new List<int>(); // 지금 보이는 목록 (_entries 번호)
    private int _sel;
    private int _top;
    private int _hoverRow = -1; // 마우스가 올라간 줄 (화면 줄 번호 0~4), 없으면 -1
    private int _gifFrame;
    private float _gifTime;

    public event Action Closed;

    private static readonly Color LabelUnread = new Color32(0xFF, 0xFF, 0xFF, 0xFF);
    private static readonly Color LabelRead = new Color32(0xB4, 0xB8, 0xC4, 0xFF);
    private Image _buttonImage;
    private Button _button;
    private TMP_Text _buttonLabel;
    private Image _buttonNew;
    private Sprite _unreadNormal;
    private SpriteState _unreadState;

    public bool IsOpen => gameObject.activeSelf;

    private void Awake()
    {
        for (int r = 0; r < _rowButtons.Length; r++)
        {
            int row = r;
            if (_rowButtons[r] == null)
                continue;
            _rowButtons[r].onClick.AddListener(() => OnClickRow(row));

            // 마우스를 올리면 그 줄이 밝아진다 (누를 수 있다는 표시)
            var trigger = _rowButtons[r].gameObject.GetComponent<EventTrigger>();
            if (trigger == null)
                trigger = _rowButtons[r].gameObject.AddComponent<EventTrigger>();
            AddTrigger(trigger, EventTriggerType.PointerEnter, () => SetHover(row));
            AddTrigger(trigger, EventTriggerType.PointerExit, () => { if (_hoverRow == row) SetHover(-1); });
        }
    }

    private static void AddTrigger(EventTrigger trigger, EventTriggerType type, Action action)
    {
        var entry = new EventTrigger.Entry { eventID = type };
        entry.callback.AddListener(_ => action());
        trigger.triggers.Add(entry);
    }

    private void SetHover(int row)
    {
        if (row == _hoverRow)
            return;
        _hoverRow = row;
        if (row >= 0 && _top + row != _sel && _top + row < _list.Count)
            UISound.Play(Sfx.UiHover);
        Refresh();
    }

    /// <summary>에디터 캡처용: 마우스를 올린 모습</summary>
    public void PreviewHover(int row)
    {
        _hoverRow = row;
        Refresh();
    }

    private void OnDisable()
    {
        _hoverRow = -1;
    }

    /// <summary>열린 스테이지 수만큼 목록을 채우고 연다. 첫 NEW 줄을 골라 둔다 (없으면 첫 줄).</summary>
    public void Open(int unlockedStages)
    {
        _list.Clear();
        if (_entries != null)
        {
            for (int i = 0; i < _entries.Length; i++)
                if (_entries[i] != null && _entries[i].stage <= unlockedStages)
                    _list.Add(i);
        }

        int first = 0;
        for (int k = 0; k < _list.Count; k++)
        {
            if (IsSeen(_entries[_list[k]]) == false) { first = k; break; }
        }

        gameObject.SetActive(true);
        transform.SetAsLastSibling(); // 행성·버튼보다 위
        _top = 0;
        SetSelected(first, byPlayer: false);
    }

    public void Close()
    {
        if (gameObject.activeSelf == false)
            return;
        gameObject.SetActive(false);
        Closed?.Invoke();
    }

    /// <summary>열린 스테이지 중 아직 안 본 아이템이 있는지 (행성 선택의 도감 버튼 NEW)</summary>
    public bool HasUnseen(int unlockedStages)
    {
        if (_entries == null)
            return false;
        foreach (var e in _entries)
            if (e != null && e.stage <= unlockedStages && IsSeen(e) == false)
                return true;
        return false;
    }

    /// <summary>행성 선택의 도감 버튼을 넘겨받는다. 안 본 것이 있을 때 쓰는 밝은 그림은 착륙 버튼(land)에서 가져온다.</summary>
    public void BindButton(GameObject button, GameObject land)
    {
        _buttonImage = button.GetComponent<Image>();
        _button = button.GetComponent<Button>();
        var label = UIPanelInput.FindDeep(button, "Txt_Label");
        _buttonLabel = label != null ? label.GetComponent<TMP_Text>() : null;
        var badge = UIPanelInput.FindDeep(button, "Img_New");
        _buttonNew = badge != null ? badge.GetComponent<Image>() : null;

        if (land != null && land.TryGetComponent(out Button landButton) && land.TryGetComponent(out Image landImage))
        {
            _unreadNormal = landImage.sprite;
            _unreadState = landButton.spriteState;
        }
        else if (_buttonImage != null && _button != null)
        {
            _unreadNormal = _buttonImage.sprite;
            _unreadState = _button.spriteState;
        }
    }

    /// <summary>안 본 아이템이 있으면 착륙처럼 밝게 + NEW, 다 읽으면 어둡게 (NEW 없음)</summary>
    public void RefreshButton(int unlockedStages)
    {
        bool unread = HasUnseen(unlockedStages);
        if (_buttonImage != null)
            _buttonImage.sprite = unread ? _unreadNormal : _buttonReadNormal;
        if (_button != null)
        {
            var state = _unreadState;
            if (unread == false)
                state = new SpriteState { highlightedSprite = _buttonReadHover, pressedSprite = _buttonReadHover, selectedSprite = _buttonReadNormal, disabledSprite = _buttonReadNormal };
            _button.spriteState = state;
        }
        if (_buttonLabel != null)
            _buttonLabel.color = unread ? LabelUnread : LabelRead;
        if (_buttonNew != null)
            _buttonNew.gameObject.SetActive(unread);
    }

    private static bool IsSeen(Entry e) => PlayerPrefs.GetInt(SEEN_KEY + e.key, 0) == 1;

    private void Update()
    {
        if (UIPanelInput.ConsumeEsc())
        {
            UISound.Play(Sfx.UiBack);
            Close();
            return;
        }

        int move = UIPanelInput.ArrowPressed().y;
        if (move == 0)
            move = WheelStep();
        if (move != 0 && _list.Count > 0)
        {
            int next = Mathf.Clamp(_sel + move, 0, _list.Count - 1);
            if (next != _sel)
            {
                UISound.Play(Sfx.UiHover);
                SetSelected(next, byPlayer: true);
            }
        }

        AnimateNew();
        AnimateGif();
    }

    /// <summary>휠 한 칸 = 한 줄. 아래로 굴리면 +1</summary>
    private static int WheelStep()
    {
#if ENABLE_INPUT_SYSTEM
        var ms = UnityEngine.InputSystem.Mouse.current;
        float y = ms != null ? ms.scroll.ReadValue().y : 0f;
#else
        float y = Input.mouseScrollDelta.y;
#endif
        return y > 0.01f ? -1 : y < -0.01f ? 1 : 0;
    }

    private void OnClickRow(int row)
    {
        int index = _top + row;
        if (index < 0 || index >= _list.Count)
            return;
        UISound.Play(Sfx.UiSelect);
        SetSelected(index, byPlayer: true);
    }

    private void SetSelected(int index, bool byPlayer)
    {
        if (_list.Count == 0)
        {
            _sel = 0;
            Refresh();
            return;
        }

        _sel = Mathf.Clamp(index, 0, _list.Count - 1);
        int rows = _rowButtons.Length;
        if (_sel < _top) _top = _sel;
        if (_sel >= _top + rows) _top = _sel - rows + 1;
        _top = Mathf.Clamp(_top, 0, Mathf.Max(0, _list.Count - rows));

        if (byPlayer)
        {
            PlayerPrefs.SetInt(SEEN_KEY + _entries[_list[_sel]].key, 1);
            PlayerPrefs.Save();
        }

        _gifFrame = 0;
        _gifTime = 0f;
        Refresh();
    }

    private void Refresh()
    {
        int rows = _rowButtons.Length;
        for (int r = 0; r < rows; r++)
        {
            int index = _top + r;
            bool has = index < _list.Count;
            if (_rowButtons[r] != null)
                _rowButtons[r].gameObject.SetActive(has);
            if (has == false)
                continue;

            Entry e = _entries[_list[index]];
            bool selected = index == _sel;
            bool hovered = r == _hoverRow && selected == false;
            float alpha = selected || hovered ? 1f : UNSELECTED_ALPHA;

            _rowSelected[r].enabled = selected || hovered;
            _rowSelected[r].color = new Color(1f, 1f, 1f, selected ? 1f : HOVER_CORNER_ALPHA);
            _rowIcons[r].sprite = e.icon;
            _rowIcons[r].SetNativeSize();
            _rowIcons[r].color = new Color(1f, 1f, 1f, alpha);
            _rowNews[r].enabled = IsSeen(e) == false;
            _rowNews[r].color = new Color(1f, 1f, 1f, alpha);
        }

        _scrollUp.enabled = _top > 0;
        _scrollDown.enabled = _top + rows < _list.Count;

        Entry cur = _list.Count > 0 ? _entries[_list[_sel]] : null;
        _name.text = cur != null ? cur.name : "";
        for (int i = 0; i < _desc.Length; i++)
            _desc[i].text = cur != null && cur.desc != null && i < cur.desc.Length ? cur.desc[i] : "";
        ShowGifFrame(cur);
        AnimateNew();
    }

    private void ShowGifFrame(Entry e)
    {
        bool has = e != null && e.frames != null && e.frames.Length > 0;
        _gif.enabled = has;
        if (has == false)
            return;
        _gif.sprite = e.frames[Mathf.Clamp(_gifFrame, 0, e.frames.Length - 1)];
        _gif.SetNativeSize(); // 1배 그대로

        // 재생 영역(부모 Img_GifBg) 가운데. 크기가 홀수여도 도트가 반 칸 어긋나지 않게 정수 위치 (_gif 는 왼쪽 위 기준)
        var area = ((RectTransform)_gif.transform.parent).rect.size;
        var size = _gif.rectTransform.sizeDelta;
        _gif.rectTransform.anchoredPosition = new Vector2(Mathf.Floor((area.x - size.x) / 2f), -Mathf.Floor((area.y - size.y) / 2f));
    }

    /// <summary>에디터 캡처용: 고른 줄만 바꾼다 (본 것으로 저장하지 않음)</summary>
    public void PreviewSelect(int index) => SetSelected(index, byPlayer: false);

    private void AnimateGif()
    {
        if (_list.Count == 0)
            return;
        Entry e = _entries[_list[_sel]];
        if (e.frames == null || e.frames.Length < 2)
            return;

        _gifTime += Time.unscaledDeltaTime;
        float dur = e.durations != null && _gifFrame < e.durations.Length ? e.durations[_gifFrame] : 0.1f;
        if (_gifTime < dur)
            return;
        _gifTime -= dur;
        _gifFrame = (_gifFrame + 1) % e.frames.Length;
        _gif.sprite = e.frames[_gifFrame];
    }

    /// <summary>NEW 두 장을 0.4초마다 번갈아 (1px 통통)</summary>
    private void AnimateNew()
    {
        if (_newFrames == null || _newFrames.Length < 2)
            return;
        Sprite s = _newFrames[(int)(Time.unscaledTime / NEW_FRAME_SEC) % 2];
        foreach (var n in _rowNews)
            if (n != null && n.sprite != s) n.sprite = s;
    }
}
