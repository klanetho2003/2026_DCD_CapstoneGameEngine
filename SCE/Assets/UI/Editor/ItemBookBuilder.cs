using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// 아이템 도감 (Pixel/12_GimmickGuide 시안)을 Panel_PlanetSelect 프리팹에 넣는다.
///   Btn_ItemBook  — 착륙 버튼 위 6px, 착륙과 같은 80x20 (착륙 버튼을 복사해 화살표를 빼고 글자를 바꿈) + Img_New
///   Panel_ItemBook — 팝업 (꺼진 채로). UI_ItemBook 이 목록·NEW·GIF 를 돌린다
/// 그림·GIF 프레임·아이템 목록(items.json)은 Assets/UI/Sprites/ItemBook (Pixel 스크립트가 내보냄).
/// 두 오브젝트만 지우고 다시 만든다 — 다른 오브젝트는 건드리지 않는다.
/// 다시 만들기: Tools > Soko UI > Panels > ItemBook. Temp/Captures/ItemBook.rebuild 가 있으면 에디터가 켜질 때 다시 만들고,
/// Temp/Captures/ItemBook.request 가 있으면 확인용 캡처를 Temp/Captures 에 저장한다.
/// </summary>
[InitializeOnLoad]
public static class ItemBookBuilder
{
    const string Root = "Assets/UI/Sprites/ItemBook";
    const string PanelPath = "Assets/UI/Prefabs/Panel_PlanetSelect.prefab";
    const string WrapperPath = "Assets/UI/Prefabs/UI_Panel_PlanetSelect.prefab";
    const string Font9Path = "Assets/UI/Fonts/Galmuri9 Pixel.asset";
    const string Font12Path = "Assets/UI/Fonts/Galmuri11 Pixel.asset";
    const string Font15Path = "Assets/UI/Fonts/Galmuri14 Pixel.asset";
    const string CaptureDir = "Temp/Captures";
    const string CaptureRequest = CaptureDir + "/ItemBook.request";
    const string RebuildRequest = CaptureDir + "/ItemBook.rebuild";

    static readonly Vector2 Screen = new Vector2(640, 360);
    static readonly Vector2 TL = new Vector2(0, 1), TC = new Vector2(0.5f, 1), TR = new Vector2(1, 1), C = new Vector2(0.5f, 0.5f);

    static readonly Color White = Hex("FFFFFF"), Grey = Hex("B4B8C4"), Shadow = Hex("0E122A"), Desc = Hex("D0D0D0");
    static readonly Color Dim = Hex("080A18"), Line = Hex("464C68"), PanelFill = Hex("1E2850");

    // 시안 배치 (640x360, 왼쪽 위 원점) — Pixel/12_GimmickGuide/layout.json
    const int FX = 48, FY = 17, FW = 544, FH = 325;
    const int CX0 = 64, CX1 = 576, ICON_X = 72, DIV_X = 120;
    const int Y_TITLE = 33, Y_LINE_TOP = 57, Y_NAME = 69, Y_LINE_BOT = 311, Y_HINT = 317;
    const int ROW_STEP = 44, ROWS = 5, SEL_PAD = 3, NEW_DY = -5;
    const int GX = 202, GY = 95, GW = 304, GH = 152, Y_DESC = 263, DESC_STEP = 18;
    const int SCROLL_UP_Y = 61, SCROLL_DN_Y = 294;
    const float DimAlpha = 0.85f, PanelAlpha = 0.25f;

    // TMP 글자 상자 위쪽과 실제 글자 위쪽 사이 (폰트마다, 캡처로 맞춘 값). 시안 좌표는 글자 위쪽 기준
    const float TOP_PAD_9 = 1, TOP_PAD_12 = 1, TOP_PAD_15 = 1;

    [System.Serializable] class ItemList { public Item[] items; }
    [System.Serializable] class Item { public string key, name, gif; public int stage, frames; public string[] desc; public int[] durations_ms; }

    static ItemBookBuilder()
    {
        EditorApplication.delayCall += () =>
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            if (NeedsBuild())
                Build();
            HandleRequests();
        };
        // 스크립트를 다시 불러오지 않아도 (그림만 바뀐 경우 등) 요청 파일을 1초마다 확인한다
        EditorApplication.update += () =>
        {
            if (EditorApplication.timeSinceStartup < s_nextPoll)
                return;
            s_nextPoll = EditorApplication.timeSinceStartup + 1.0;
            HandleRequests();
        };
    }

    static double s_nextPoll;

    static void HandleRequests()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
            return;
        if (File.Exists(RebuildRequest))
        {
            File.Delete(RebuildRequest);
            Build();
        }
        if (File.Exists(CaptureRequest))
        {
            File.Delete(CaptureRequest);
            Capture();
        }
    }

    static bool NeedsBuild()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PanelPath);
        return prefab != null && prefab.GetComponentInChildren<UI_ItemBook>(true) == null && File.Exists(Root + "/items.json");
    }

    [MenuItem("Tools/Soko UI/Panels/ItemBook")]
    public static void Build()
    {
        ImportSprites();

        var font9 = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Font9Path);
        var font12 = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Font12Path);
        var font15 = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(Font15Path);
        var json = AssetDatabase.LoadAssetAtPath<TextAsset>(Root + "/items.json");
        if (font9 == null || font12 == null || font15 == null || json == null)
        {
            Debug.LogError("[ItemBook] 폰트 / items.json 을 찾지 못해 만들지 않았습니다.");
            return;
        }
        var list = JsonUtility.FromJson<ItemList>(json.text);

        var root = PrefabUtility.LoadPrefabContents(PanelPath);
        try
        {
            foreach (var name in new[] { "Btn_ItemBook", "Panel_ItemBook" })
            {
                var old = UIPanelInput.FindDeep(root, name);
                if (old != null)
                    Object.DestroyImmediate(old);
            }

            var land = UIPanelInput.FindDeep(root, "Btn_Land");
            if (land == null)
            {
                Debug.LogError("[ItemBook] Btn_Land 를 찾지 못해 만들지 않았습니다.");
                return;
            }
            var button = BuildButton(land, font9);
            var book = BuildPopup((RectTransform)root.transform, list, font9, font12, font15);
            book.gameObject.SetActive(false);

            PrefabUtility.SaveAsPrefabAsset(root, PanelPath);
            Debug.Log("[ItemBook] Panel_PlanetSelect 에 Btn_ItemBook / Panel_ItemBook 을 넣었습니다 (아이템 " + list.items.Length + "개).");
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>Assets/UI/Sprites/ItemBook 안 PNG: Sprite, PPU 100, Point, 압축 없음, 밉맵 끔</summary>
    static void ImportSprites()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Root }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (AssetImporter.GetAtPath(path) is not TextureImporter ti)
                continue;
            bool same = ti.textureType == TextureImporterType.Sprite && ti.spriteImportMode == SpriteImportMode.Single
                        && Mathf.Approximately(ti.spritePixelsPerUnit, 100) && ti.filterMode == FilterMode.Point
                        && ti.textureCompression == TextureImporterCompression.Uncompressed && ti.mipmapEnabled == false && ti.alphaIsTransparency;
            if (same)
                continue;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.spritePixelsPerUnit = 100;
            ti.filterMode = FilterMode.Point;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.SaveAndReimport();
        }
    }

    // ── 착륙 위 도감 버튼 ──
    static RectTransform BuildButton(GameObject land, TMP_FontAsset font9)
    {
        var go = Object.Instantiate(land, land.transform.parent);
        go.name = "Btn_ItemBook";
        go.transform.SetSiblingIndex(land.transform.GetSiblingIndex()); // 착륙 바로 앞
        var rt = (RectTransform)go.transform;
        var landRt = (RectTransform)land.transform;
        rt.anchoredPosition = landRt.anchoredPosition + new Vector2(0, landRt.sizeDelta.y + 6); // 착륙 위 6px

        var arrow = UIPanelInput.FindDeep(go, "Img_Arrow");
        if (arrow != null)
            Object.DestroyImmediate(arrow);

        foreach (var t in go.GetComponentsInChildren<TMP_Text>(true))
        {
            t.text = "아이템 도감";
            t.font = font9;
            t.fontSize = 10;
            t.alignment = TextAlignmentOptions.Top;
        }
        var label = UIPanelInput.FindDeep(go, "Txt_Label");
        if (label != null)
        {
            var lrt = (RectTransform)label.transform;
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.pivot = C;
            lrt.offsetMin = new Vector2(0, 0);
            lrt.offsetMax = new Vector2(0, -4); // 글자 위쪽 = 버튼 위 5px (시안과 캡처로 맞춤)
        }
        foreach (var s in go.GetComponentsInChildren<PixelTextShadow>(true))
            s.Sync();

        // 안 본 아이템이 있을 때: 왼쪽 위 모서리 NEW (0.4초마다 1px 통통)
        var f0 = Load("badge_new_f0.png");
        var f1 = Load("badge_new_f1.png");
        var badge = Img(rt, "Img_New", f0);
        badge.rectTransform.anchorMin = badge.rectTransform.anchorMax = badge.rectTransform.pivot = TL;
        badge.rectTransform.sizeDelta = f0.rect.size;
        badge.rectTransform.anchoredPosition = new Vector2(-4, 5);
        badge.gameObject.AddComponent<SpriteBlink>().Init(new[] { f0, f1 }, 0.4f);
        return rt;
    }

    // ── 팝업 ──
    static UI_ItemBook BuildPopup(RectTransform parent, ItemList list, TMP_FontAsset font9, TMP_FontAsset font12, TMP_FontAsset font15)
    {
        var panel = Node(parent, "Panel_ItemBook");
        panel.anchorMin = panel.anchorMax = panel.pivot = C;
        panel.anchoredPosition = Vector2.zero;
        panel.sizeDelta = Screen;
        panel.SetAsLastSibling();

        // 화면 전체 어둡게 — 뒤의 행성·버튼으로 클릭이 가지 않게
        var dim = Box(panel, "Img_Dim", -160, -90, 960, 540, Dim, DimAlpha);
        dim.raycastTarget = true;

        Box(panel, "Img_Panel", FX, FY, FW, FH, PanelFill, PanelAlpha);
        SpriteAt(panel, "Img_HoloScan", Load("holo_scan.png"), FX, FY);
        SpriteAt(panel, "Img_FrameCorners", Load("frame_corners.png"), FX, FY);

        Txt(panel, "Txt_Title", "아이템 도감", font15, 15, White, TOP_PAD_15, TextAlignmentOptions.TopLeft, CX0, Y_TITLE, 200, true);
        Box(panel, "Line_Top", CX0, Y_LINE_TOP, CX1 - CX0, 1, Line, 1);
        Box(panel, "Line_Mid", DIV_X, Y_LINE_TOP + 1, 1, Y_LINE_BOT - Y_LINE_TOP - 1, Line, 1);
        Box(panel, "Line_Bottom", CX0, Y_LINE_BOT, CX1 - CX0, 1, Line, 1);

        // 왼쪽 목록: 5줄. 줄 = 투명 클릭 영역(세로선 앞까지) + 고른 표시 + 아이콘 + NEW
        var sel = Load("sel_corners.png");
        var newF0 = Load("badge_new_f0.png");
        var buttons = new Button[ROWS];
        var selected = new Image[ROWS];
        var icons = new Image[ROWS];
        var news = new Image[ROWS];
        for (int r = 0; r < ROWS; r++)
        {
            int y = Y_NAME + ROW_STEP * r;
            var hit = Box(panel, "Btn_Item_" + r, CX0, y, DIV_X - CX0, 32, Color.white, 0);
            hit.raycastTarget = true;
            var b = hit.gameObject.AddComponent<Button>();
            b.transition = Selectable.Transition.None;
            b.navigation = new Navigation { mode = Navigation.Mode.None };
            buttons[r] = b;
            var rowRt = hit.rectTransform;
            selected[r] = SpriteAt(rowRt, "Img_Selected", sel, ICON_X - CX0 - SEL_PAD, -SEL_PAD, 32 + SEL_PAD * 2);
            icons[r] = SpriteAt(rowRt, "Img_Icon", Load("Icons/icon_" + list.items[Mathf.Min(r, list.items.Length - 1)].key + ".png"), ICON_X - CX0, 0, 32);
            news[r] = SpriteAt(rowRt, "Img_New", newF0, ICON_X - CX0 + (32 - (int)newF0.rect.width) / 2, NEW_DY, 32);
        }
        var up = Load("scroll_up.png");
        var down = Load("scroll_down.png");
        var scrollUp = SpriteAt(panel, "Img_ScrollUp", up, ICON_X + 16 - 2, SCROLL_UP_Y);
        var scrollDown = SpriteAt(panel, "Img_ScrollDown", down, ICON_X + 16 - 2, SCROLL_DN_Y);

        // 오른쪽: 이름 · GIF 재생 영역 · 설명 2줄
        var name = Txt(panel, "Txt_ItemName", list.items[0].name, font12, 12, White, TOP_PAD_12, TextAlignmentOptions.Top, (GX + GW / 2) - 150, Y_NAME, 300, true);
        var gifBg = Box(panel, "Img_GifBg", GX, GY, GW, GH, Dim, 1);
        var gif = Img(gifBg.rectTransform, "Img_Gif", null);
        gif.rectTransform.anchorMin = gif.rectTransform.anchorMax = gif.rectTransform.pivot = TL;
        var desc1 = Txt(panel, "Txt_Desc1", "", font9, 10, Desc, TOP_PAD_9, TextAlignmentOptions.TopLeft, GX, Y_DESC, GW, false);
        var desc2 = Txt(panel, "Txt_Desc2", "", font9, 10, Desc, TOP_PAD_9, TextAlignmentOptions.TopLeft, GX, Y_DESC + DESC_STEP, GW, false);

        Txt(panel, "Txt_HintMove", "↑↓ 기믹", font9, 10, Grey, TOP_PAD_9, TextAlignmentOptions.TopLeft, CX0, Y_HINT, 100, true);
        Txt(panel, "Txt_HintClose", "ESC 닫기", font9, 10, Grey, TOP_PAD_9, TextAlignmentOptions.TopRight, CX1 - 100, Y_HINT, 100, true);

        // 아이템 목록 (스테이지 순서)
        var book = panel.gameObject.AddComponent<UI_ItemBook>();
        var so = new SerializedObject(book);
        var entries = so.FindProperty("_entries");
        entries.arraySize = list.items.Length;
        for (int i = 0; i < list.items.Length; i++)
        {
            var it = list.items[i];
            var e = entries.GetArrayElementAtIndex(i);
            e.FindPropertyRelative("key").stringValue = it.key;
            e.FindPropertyRelative("name").stringValue = it.name;
            e.FindPropertyRelative("stage").intValue = it.stage;
            e.FindPropertyRelative("icon").objectReferenceValue = Load("Icons/icon_" + it.key + ".png");
            var d = e.FindPropertyRelative("desc");
            d.arraySize = it.desc != null ? it.desc.Length : 0;
            for (int k = 0; k < d.arraySize; k++)
                d.GetArrayElementAtIndex(k).stringValue = it.desc[k];
            var frames = e.FindPropertyRelative("frames");
            var durations = e.FindPropertyRelative("durations");
            int n = string.IsNullOrEmpty(it.gif) ? 0 : it.frames;
            frames.arraySize = n;
            durations.arraySize = n;
            for (int k = 0; k < n; k++)
            {
                frames.GetArrayElementAtIndex(k).objectReferenceValue = Load(string.Format("Gif/{0}/{0}_{1:00}.png", it.gif, k));
                durations.GetArrayElementAtIndex(k).floatValue = (it.durations_ms != null && k < it.durations_ms.Length ? it.durations_ms[k] : 100) / 1000f;
            }
        }
        SetArray(so.FindProperty("_newFrames"), new Object[] { newF0, Load("badge_new_f1.png") });
        so.FindProperty("_buttonReadNormal").objectReferenceValue = Load("button_itembook_normal.png");
        so.FindProperty("_buttonReadHover").objectReferenceValue = Load("button_itembook_hover.png");
        SetArray(so.FindProperty("_rowButtons"), buttons);
        SetArray(so.FindProperty("_rowSelected"), selected);
        SetArray(so.FindProperty("_rowIcons"), icons);
        SetArray(so.FindProperty("_rowNews"), news);
        so.FindProperty("_scrollUp").objectReferenceValue = scrollUp;
        so.FindProperty("_scrollDown").objectReferenceValue = scrollDown;
        so.FindProperty("_name").objectReferenceValue = name;
        so.FindProperty("_gif").objectReferenceValue = gif;
        SetArray(so.FindProperty("_desc"), new Object[] { desc1, desc2 });
        so.ApplyModifiedPropertiesWithoutUndo();
        return book;
    }

    /// <summary>행성 선택 화면을 1920x1080 으로 그려 Temp/Captures 에 저장: 버튼 / 도감(스테이지 1, 2, 3 열림). 씬은 건드리지 않는다</summary>
    [MenuItem("Tools/Soko UI/Capture/ItemBook")]
    public static void Capture()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(WrapperPath);
        if (prefab == null)
            return;
        Directory.CreateDirectory(CaptureDir);

        var scene = EditorSceneManager.NewPreviewScene();
        var target = new RenderTexture(1920, 1080, 24);
        try
        {
            var camGo = new GameObject("CaptureCamera", typeof(Camera));
            SceneManager.MoveGameObjectToScene(camGo, scene);
            var cam = camGo.GetComponent<Camera>();
            cam.scene = scene;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.orthographic = true;
            cam.targetTexture = target;

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            var canvas = inst.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 10;
            canvas.scaleFactor = 1;

            var book = inst.GetComponentInChildren<UI_ItemBook>(true);
            var button = UIPanelInput.FindDeep(inst, "Btn_ItemBook");
            var land = UIPanelInput.FindDeep(inst, "Btn_Land");
            book.BindButton(button, land);

            book.RefreshButton(1);
            book.gameObject.SetActive(false);
            RenderTo(cam, target, inst, CaptureDir + "/itembook_button.png");

            book.Open(2);
            RenderTo(cam, target, inst, CaptureDir + "/itembook_unlock2.png");
            book.PreviewSelect(6);
            RenderTo(cam, target, inst, CaptureDir + "/itembook_unlock2_brush.png");
            book.PreviewHover(1); // 털실 줄에 마우스
            RenderTo(cam, target, inst, CaptureDir + "/itembook_hover.png");
            book.PreviewHover(-1);
            book.Open(1);
            book.PreviewSelect(2);
            RenderTo(cam, target, inst, CaptureDir + "/itembook_unlock1_meteor.png");
            Debug.Log("[ItemBook] 캡처 저장: " + CaptureDir);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
            Object.DestroyImmediate(target);
        }
    }

    static void RenderTo(Camera cam, RenderTexture target, GameObject root, string path)
    {
        foreach (var t in root.GetComponentsInChildren<TMP_Text>(true))
            t.ForceMeshUpdate(true, true);
        foreach (var s in root.GetComponentsInChildren<PixelTextShadow>(true))
            s.Sync();
        Canvas.ForceUpdateCanvases();
        cam.Render();

        var prev = RenderTexture.active;
        RenderTexture.active = target;
        var tex = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
        tex.Apply();
        RenderTexture.active = prev;
        File.WriteAllBytes(path, tex.EncodeToPNG());
        Object.DestroyImmediate(tex);
    }

    #region 도우미

    static Sprite Load(string rel)
    {
        var s = AssetDatabase.LoadAssetAtPath<Sprite>(Root + "/" + rel);
        if (s == null)
            Debug.LogError("[ItemBook] Sprite not found: " + Root + "/" + rel);
        return s;
    }

    static void SetArray(SerializedProperty prop, Object[] values)
    {
        prop.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++)
            prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
    }

    static RectTransform Node(Transform parent, string name)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = LayerMask.NameToLayer("UI");
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static Image Img(Transform parent, string name, Sprite sprite)
    {
        var rt = Node(parent, name);
        rt.gameObject.AddComponent<CanvasRenderer>();
        var img = rt.gameObject.AddComponent<Image>();
        img.raycastTarget = false;
        img.sprite = sprite;
        return img;
    }

    // 부모 왼쪽 위 기준 (x, y) 에 왼쪽 위가 오게. 부모가 패널이면 시안 좌표 그대로
    static void PlaceTL(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = TL;
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = new Vector2(x, -y);
    }

    static Image Box(Transform parent, string name, float x, float y, float w, float h, Color color, float alpha)
    {
        var img = Img(parent, name, null);
        img.color = new Color(color.r, color.g, color.b, alpha);
        PlaceTL(img.rectTransform, x, y, w, h);
        return img;
    }

    // 스프라이트 원래 크기. rowParent 이면 줄 안 좌표 (줄 높이 rowH 기준 위쪽)
    static Image SpriteAt(Transform parent, string name, Sprite sprite, float x, float y, float _ = 0)
    {
        var img = Img(parent, name, sprite);
        var size = sprite != null ? sprite.rect.size : Vector2.zero;
        PlaceTL(img.rectTransform, x, y, size.x, size.y);
        return img;
    }

    // 글자: (x, y) = 글자 위쪽 (시안 좌표). shadow 면 "<이름>_Shadow" 를 앞 형제로 (1px 오른쪽 아래)
    static TextMeshProUGUI Txt(Transform parent, string name, string text, TMP_FontAsset font, float size, Color color, float topPad,
        TextAlignmentOptions align, float x, float y, float w, bool shadow)
    {
        TextMeshProUGUI sh = shadow ? CreateText(parent, name + "_Shadow", text, font, size, Shadow, align) : null;
        var main = CreateText(parent, name, text, font, size, color, align);
        PlaceTL(main.rectTransform, x, y - topPad, w, size + 8);
        if (sh != null)
            sh.gameObject.AddComponent<PixelTextShadow>().Init(main, new Vector2(1, -1));
        return main;
    }

    static TextMeshProUGUI CreateText(Transform parent, string name, string text, TMP_FontAsset font, float size, Color color, TextAlignmentOptions align)
    {
        var t = Node(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
        t.font = font;
        t.fontSize = size;
        t.color = color;
        t.alignment = align;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Overflow;
        t.raycastTarget = false;
        t.text = text;
        return t;
    }

    static Color Hex(string hex)
    {
        ColorUtility.TryParseHtmlString("#" + hex, out var c);
        return c;
    }

    #endregion
}
